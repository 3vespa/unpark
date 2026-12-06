using System.Buffers.Binary;
using System.Text;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Une valeur de capteur publiée par HWiNFO (type 1 = température, 2 = tension, 3 = ventilateur, 5 = puissance, 6 = fréquence…).</summary>
public sealed record HwinfoReading(int Type, string Sensor, string Label, string Unit, double Value);

/// <summary>Température du processeur et d'où elle vient.</summary>
/// <param name="Exact">Vrai : capteur du processeur (HWiNFO). Faux : zone thermique ACPI de la carte mère, approximative.</param>
public sealed record CpuTemperature(double Celsius, string Source, bool Exact);

/// <summary>
/// Lecture de la mémoire partagée de HWiNFO (« Global\HWiNFO_SENS_SM2 », option « Shared Memory Support » de HWiNFO) : format public du SDK
/// de HWiNFO (structures alignées sur 1 octet). Unpark ne fait que la LIRE : rien n'est installé, HWiNFO reste un programme lancé par l'utilisateur.
/// Sans accès au PC : testé sous Linux avec une mémoire fabriquée.
/// </summary>
public static class HwinfoSensors
{
    public const string MappingName = @"Global\HWiNFO_SENS_SM2";
    public const uint Signature = 0x53695748;          // « HWiS »
    public const uint Stopped = 0x44414544;            // « DEAD » : HWiNFO a arrêté le partage (version gratuite après 12 h, ou fermé)
    public const int HeaderSize = 44;

    // En-tête : signature, version, révision, heure (8 octets), puis section capteurs (décalage, taille d'un élément, nombre)
    // et section valeurs (décalage, taille d'un élément, nombre).
    // Capteur : id, instance, nom d'origine (128), nom choisi (128). Valeur : type, n° du capteur, id, libellé d'origine (128),
    // libellé choisi (128), unité (16), valeur, min, max, moyenne (doubles).
    private const int LabelOrig = 12, Unit = 268, Value = 284, MinReadingSize = 316, SensorName = 8, MinSensorSize = 136;

    /// <summary>Taille à lire pour avoir toutes les valeurs, d'après l'en-tête ; 0 si l'en-tête n'est pas celui de HWiNFO.</summary>
    public static long RequiredSize(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderSize || U32(header, 0) != Signature) return 0;
        var sensors = (long)U32(header, 20) + (long)U32(header, 24) * U32(header, 28);
        var readings = (long)U32(header, 32) + (long)U32(header, 36) * U32(header, 40);
        return Math.Max(sensors, readings);
    }

    /// <summary>Toutes les valeurs, ou une liste vide (signature absente, « DEAD », tailles incohérentes).</summary>
    public static IReadOnlyList<HwinfoReading> Parse(ReadOnlySpan<byte> memory)
    {
        if (RequiredSize(memory) is var need && (need == 0 || need > memory.Length)) return [];
        int sOffset = (int)U32(memory, 20), sSize = (int)U32(memory, 24), sCount = (int)U32(memory, 28);
        int rOffset = (int)U32(memory, 32), rSize = (int)U32(memory, 36), rCount = (int)U32(memory, 40);
        if (rSize < MinReadingSize || rCount > 10_000 || (sCount > 0 && sSize < MinSensorSize) || sCount > 1_000) return [];
        var sensors = new string[sCount];
        for (var i = 0; i < sCount; i++) sensors[i] = Text(memory.Slice(sOffset + i * sSize + SensorName, 128));
        var list = new List<HwinfoReading>(rCount);
        for (var i = 0; i < rCount; i++)
        {
            var r = memory.Slice(rOffset + i * rSize, rSize);
            var sensor = (int)U32(r, 4);
            list.Add(new((int)U32(r, 0), sensor < sCount ? sensors[sensor] : "", Text(r.Slice(LabelOrig, 128)), Text(r.Slice(Unit, 16)),
                BinaryPrimitives.ReadDoubleLittleEndian(r.Slice(Value, 8))));
        }
        return list;
    }

    /// <summary>Libellés de la température du processeur, du plus fiable au moins fiable (AMD puis Intel).</summary>
    private static readonly string[] CpuLabels =
        ["CPU (Tctl/Tdie)", "CPU Package", "CPU (Tdie)", "CPU Die (average)", "CPU (Tctl)", "Core Max", "CPU"];

    /// <summary>Température du processeur parmi les valeurs de HWiNFO (en °C, convertie si HWiNFO affiche des °F), ou null.</summary>
    public static CpuTemperature? CpuTemperature(IReadOnlyList<HwinfoReading> readings)
    {
        foreach (var label in CpuLabels)
            foreach (var r in readings)
                if (r.Type == 1 && r.Label.Equals(label, StringComparison.OrdinalIgnoreCase) && !r.Sensor.Contains("GPU", StringComparison.OrdinalIgnoreCase))
                {
                    var c = r.Unit.Contains('F') ? (r.Value - 32) * 5 / 9 : r.Value;
                    if (c is > 5 and < 125) return new(Math.Round(c, 1), $"HWiNFO, « {r.Label} »", Exact: true);
                }
        return null;
    }

    /// <summary>Zones thermiques ACPI (dixièmes de kelvin) : la plus chaude plausible, en °C, ou null. 3 010 (≈ 27,8 °C fixe) = valeur factice de nombreux BIOS.</summary>
    public static double? AcpiCelsius(IEnumerable<long> deciKelvin)
    {
        var values = deciKelvin.Where(k => k != 3010).Select(k => Math.Round(k / 10.0 - 273.15, 1)).Where(c => c is >= 15 and <= 115).ToList();
        return values.Count > 0 ? values.Max() : null;
    }

    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at, 4));

    private static string Text(ReadOnlySpan<byte> b)
    {
        var end = b.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end >= 0 ? b[..end] : b).Trim();
    }
}
