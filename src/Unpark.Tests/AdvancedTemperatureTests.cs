using System.Buffers.Binary;
using System.Text;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;

namespace Unpark.Tests;

/// <summary>Étape 5 : température du processeur (HWiNFO, puis zones ACPI de Windows, sinon « non disponible »).</summary>
public class AdvancedTemperatureTests
{
    // Mémoire partagée au format du SDK HWiNFO : en-tête 44 octets, capteurs (264 octets), valeurs (316 octets, ou plus dans les versions récentes).
    private static byte[] Hwinfo(uint signature, int readingSize, params (string Sensor, int Type, string Label, string Unit, double Value)[] readings)
    {
        var sensors = readings.Select(r => r.Sensor).Distinct().ToList();
        const int sensorSize = 264;
        var sOffset = 44;
        var rOffset = sOffset + sensors.Count * sensorSize;
        var mem = new byte[rOffset + readings.Length * readingSize];
        void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(mem.AsSpan(at), v);
        void Str(int at, string v) => Encoding.Latin1.GetBytes(v).CopyTo(mem, at);
        U32(0, signature); U32(4, 2); U32(8, 0);
        U32(20, (uint)sOffset); U32(24, sensorSize); U32(28, (uint)sensors.Count);
        U32(32, (uint)rOffset); U32(36, (uint)readingSize); U32(40, (uint)readings.Length);
        for (var i = 0; i < sensors.Count; i++) { Str(sOffset + i * sensorSize + 8, sensors[i]); Str(sOffset + i * sensorSize + 136, sensors[i]); }
        for (var i = 0; i < readings.Length; i++)
        {
            var at = rOffset + i * readingSize;
            var r = readings[i];
            U32(at, (uint)r.Type); U32(at + 4, (uint)sensors.IndexOf(r.Sensor)); U32(at + 8, (uint)i);
            Str(at + 12, r.Label); Str(at + 140, r.Label); Str(at + 268, r.Unit);
            BinaryPrimitives.WriteDoubleLittleEndian(mem.AsSpan(at + 284), r.Value);
        }
        return mem;
    }

    private const string Deg = "°C";

    [Fact]
    public void HWiNFO_Ryzen_temperature_Tctl_Tdie_trouvee()
    {
        var mem = Hwinfo(HwinfoSensors.Signature, 316,
            ("CPU [#0]: AMD Ryzen 5 5500", 6, "Core 0 Clock (perf #1/1)", "MHz", 4200),
            ("GPU [#0]: NVIDIA GeForce GTX 1660 SUPER", 1, "GPU Temperature", Deg, 59),
            ("CPU [#0]: AMD Ryzen 5 5500: Enhanced", 1, "CPU (Tctl/Tdie)", Deg, 71.4),
            ("CPU [#0]: AMD Ryzen 5 5500: Enhanced", 1, "CPU Die (average)", Deg, 69.9));
        Assert.Equal(4, HwinfoSensors.Parse(mem).Count);
        var t = HwinfoSensors.CpuTemperature(HwinfoSensors.Parse(mem));
        Assert.Equal(new CpuTemperature(71.4, "HWiNFO, « CPU (Tctl/Tdie) »", true), t);
    }

    [Fact]
    public void HWiNFO_Intel_package_versions_recentes_et_degres_Fahrenheit()
    {
        var mem = Hwinfo(HwinfoSensors.Signature, 460, ("CPU [#0]: Intel Core i5-13600K: DTS", 1, "CPU Package", "°F", 176));
        Assert.Equal(80, HwinfoSensors.CpuTemperature(HwinfoSensors.Parse(mem))!.Celsius);
    }

    [Fact]
    public void HWiNFO_arrete_ou_memoire_incoherente_ignores()
    {
        var reading = ("CPU", 1, "CPU Package", Deg, 60.0);
        Assert.Empty(HwinfoSensors.Parse(Hwinfo(HwinfoSensors.Stopped, 316, reading)));               // « DEAD »
        Assert.Empty(HwinfoSensors.Parse(Hwinfo(HwinfoSensors.Signature, 316, reading)[..100]));    // tronquée
        var small = Hwinfo(HwinfoSensors.Signature, 316, reading);
        BinaryPrimitives.WriteUInt32LittleEndian(small.AsSpan(36), 200);
        Assert.Empty(HwinfoSensors.Parse(small));                                                   // élément annoncé trop petit
        Assert.Empty(HwinfoSensors.Parse(new byte[10]));
        Assert.Null(HwinfoSensors.CpuTemperature(HwinfoSensors.Parse(Hwinfo(HwinfoSensors.Signature, 316, ("GPU [#0]", 1, "GPU Temperature", Deg, 60)))));
    }

    [Fact]
    public void Zones_ACPI_valeur_factice_et_absurdes_ignorees()
    {
        Assert.Equal(47.9, HwinfoSensors.AcpiCelsius([3010, 3210]));     // 27,8 °C (factice) ignoré, 47,9 °C gardé
        Assert.Null(HwinfoSensors.AcpiCelsius([3010]));
        Assert.Null(HwinfoSensors.AcpiCelsius([0, 5000]));
    }

    [Theory]
    [InlineData("AMD Ryzen 5 5500", 90, false)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", 90, false)]
    [InlineData("AMD Ryzen 5 3600 6-Core Processor", 95, false)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 95, true)]
    [InlineData("AMD Ryzen 9 9950X 16-Core Processor", 95, true)]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13600KF", 100, true)]
    [InlineData("Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz", 100, false)]
    [InlineData("Intel(R) Core(TM) Ultra 7 265K", 100, true)]
    [InlineData(null, 90, false)]
    public void Limite_de_temperature_selon_le_processeur(string? name, int limit, bool reaches) =>
        Assert.Equal((limit, reaches), CpuReference.TemperatureLimit(name));

    [Fact]
    public void Temperature_exacte_verte_orange_ou_normale_pour_les_processeurs_qui_vont_a_la_limite()
    {
        var ok = AdvancedRules.CpuTemperatureText(new(71.4, "HWiNFO, « CPU (Tctl/Tdie) »", true), "AMD Ryzen 5 5500");
        Assert.Equal(DiagStatus.Green, ok.Status);
        Assert.Equal("Température : 71 °C au maximum pendant la charge (HWiNFO, « CPU (Tctl/Tdie) » ; limite du processeur : 90 °C).", ok.Text);
        var hot = AdvancedRules.CpuTemperatureText(new(87, "HWiNFO, « CPU (Tctl/Tdie) »", true), "AMD Ryzen 5 5500");
        Assert.Equal(DiagStatus.Orange, hot.Status);
        Assert.Contains("pâte thermique", hot.Text);
        var design = AdvancedRules.CpuTemperatureText(new(95, "HWiNFO, « CPU (Tctl/Tdie) »", true), "AMD Ryzen 7 7800X3D 8-Core Processor");
        Assert.Equal(DiagStatus.Green, design.Status);
        Assert.Contains("accélère jusqu'à sa limite", design.Text);
    }

    [Fact]
    public void Zone_ACPI_indicative_et_non_disponible_avec_conseil_HWiNFO()
    {
        var acpi = AdvancedRules.CpuTemperatureText(new(92, "zone thermique ACPI de Windows", false), "AMD Ryzen 5 5500");
        Assert.Equal(DiagStatus.Green, acpi.Status);                                  // approximatif : jamais orange
        Assert.StartsWith("Température approximative : 92 °C", acpi.Text);
        Assert.Contains("Shared Memory Support", acpi.Text);
        var none = AdvancedRules.CpuTemperatureText(null, "AMD Ryzen 5 5500");
        Assert.StartsWith("Température du processeur non disponible", none.Text);
        Assert.Contains("hwinfo.com", none.Text);
    }

    [Fact]
    public void Arret_de_securite_seulement_au_dessus_de_la_limite_et_avec_HWiNFO()
    {
        Assert.Null(AdvancedRules.CpuTooHot(new(90, "HWiNFO", true), "AMD Ryzen 5 5500"));
        Assert.StartsWith("Arrêté : le processeur a atteint 95 °C", AdvancedRules.CpuTooHot(new(95, "HWiNFO", true), "AMD Ryzen 5 5500"));
        Assert.Null(AdvancedRules.CpuTooHot(new(110, "zone thermique ACPI de Windows", false), "AMD Ryzen 5 5500"));
        Assert.Null(AdvancedRules.CpuTooHot(null, null));
    }

    [Fact]
    public void Resultat_du_processeur_affiche_la_temperature_exacte()
    {
        var m = new CpuMeasures(new(1000, 0, TimeSpan.FromSeconds(20), 1), new(16000, 0, TimeSpan.FromSeconds(45), 12), 3600, 4200, 4200, 100, 0,
            new(71.4, "HWiNFO, « CPU (Tctl/Tdie) »", true), "AMD Ryzen 5 5500");
        var r = AdvancedRules.Processor(m);
        Assert.EndsWith(" · 71 °C", r.Value);
        Assert.Contains("limite du processeur : 90 °C", r.Explanation);
        Assert.DoesNotContain(" °C", AdvancedRules.Processor(m with { Temperature = null }).Value);
        Assert.Contains("Shared Memory Support", AdvancedRules.BeforeStartText);
    }
}
