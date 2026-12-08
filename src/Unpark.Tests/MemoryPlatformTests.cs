using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// « Vitesse (XMP / EXPO) » : Intel de 6e à 10e génération sur carte mère non Z = vitesse officielle du processeur au plus.
/// À ce maximum, la ligne est verte (« limité par le processeur et la carte mère, c'est le maximum possible »), jamais « active XMP ».
/// </summary>
public class MemoryPlatformTests
{
    private const long Gb = 1L << 30;

    private static RamData Ram(int rated, int configured) =>
        new([new(8 * Gb, rated, configured, 26, "DIMM", "ChannelA", ""), new(8 * Gb, rated, configured, 26, "DIMM", "ChannelB", "")], 16 * Gb, 8 * Gb);

    private static BoardData Board(string product, string cpu) => new("Gigabyte Technology Co., Ltd.", product, "Gigabyte", "B365M DS3H", "GenuineIntel", cpu);

    private static DiagCheck Speed(RamData ram, BoardData board) => DiagnosticAnalyzer.Ram(ram, board).Single(c => c.Title == "Vitesse (XMP / EXPO)");

    [Theory]
    [InlineData("Intel(R) Core(TM) i5-6500 CPU @ 3.20GHz", 2133, "Core i5-6500")]
    [InlineData("Intel(R) Core(TM) i7-7700K CPU @ 4.20GHz", 2400, "Core i7-7700K")]
    [InlineData("Intel(R) Core(TM) i3-8100 CPU @ 3.60GHz", 2400, "Core i3-8100")]
    [InlineData("Intel(R) Core(TM) i5-8400 CPU @ 2.80GHz", 2666, "Core i5-8400")]
    [InlineData("Intel(R) Core(TM) i3-9100F CPU @ 3.60GHz", 2400, "Core i3-9100F")]
    [InlineData("Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz", 2666, "Core i5-9400F")]
    [InlineData("Intel(R) Core(TM) i9-9900KF CPU @ 3.60GHz", 2666, "Core i9-9900KF")]
    [InlineData("Intel(R) Core(TM) i3-10100F CPU @ 3.60GHz", 2666, "Core i3-10100F")]
    [InlineData("Intel(R) Core(TM) i5-10400 CPU @ 2.90GHz", 2666, "Core i5-10400")]
    [InlineData("Intel(R) Core(TM) i7-10700 CPU @ 2.90GHz", 2933, "Core i7-10700")]
    [InlineData("Intel(R) Core(TM) i7-8700T CPU @ 2.40GHz", 2666, "Core i7-8700T")]
    [InlineData("Intel(R) Pentium(R) CPU G4400 @ 3.30GHz", 2133, "Pentium G4400")]
    [InlineData("Intel(R) Pentium(R) CPU G4560 @ 3.50GHz", 2400, "Pentium G4560")]
    [InlineData("Intel(R) Pentium(R) Gold G5400 CPU @ 3.70GHz", 2400, "Pentium G5400")]
    [InlineData("Intel(R) Pentium(R) Gold G6400 CPU @ 4.00GHz", 2666, "Pentium G6400")]
    [InlineData("Intel(R) Celeron(R) CPU G3900 @ 2.80GHz", 2133, "Celeron G3900")]
    [InlineData("Intel(R) Celeron(R) G5905 CPU @ 3.50GHz", 2666, "Celeron G5905")]
    public void Vitesse_officielle_des_Intel_de_6e_a_10e_generation(string cpu, int mts, string model)
    {
        Assert.Equal((mts, model), MemoryPlatform.OfficialDdr4(cpu));
    }

    [Theory]
    [InlineData("Intel(R) Core(TM) i7-10750H CPU @ 2.60GHz")] // portable
    [InlineData("Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz")]  // portable
    [InlineData("Intel(R) Core(TM) i7-1065G7 CPU @ 1.30GHz")] // portable (10e génération Ice Lake)
    [InlineData("12th Gen Intel(R) Core(TM) i5-12400F")]      // 12e génération : pas de limite de ce genre
    [InlineData("11th Gen Intel(R) Core(TM) i5-11400F @ 2.60GHz")]
    [InlineData("Intel(R) Core(TM) i7-4790K CPU @ 4.00GHz")]  // 4e génération, DDR3
    [InlineData("AMD Ryzen 5 3600 6-Core Processor")]
    public void Autres_processeurs_sans_limite(string cpu)
    {
        Assert.Null(MemoryPlatform.Detect(cpu, "B365M DS3H"));
    }

    [Theory]
    [InlineData("B365M DS3H", "B365")]
    [InlineData("PRIME B460M-A", "B460")]
    [InlineData("H310CM-HDV", "H310C")]
    [InlineData("H310M S2H 2.0", "H310")]
    [InlineData("TUF B360M-PLUS GAMING", "B360")]
    [InlineData("MAG B460M MORTAR (MS-7C83)", "B460")]
    [InlineData("H110M-K", "H110")]
    [InlineData("B250M-DS3H-CF", "B250")]
    [InlineData("ROG STRIX H370-F GAMING", "H370")]
    [InlineData("H410M H V2", "H410")]
    public void Chipsets_non_Z_reconnus(string product, string chipset) => Assert.Equal(chipset, MemoryPlatform.LockedChipset(product));

    [Theory]
    [InlineData("Z390 AORUS PRO")]
    [InlineData("ROG STRIX Z490-E GAMING")]
    [InlineData("PRIME Z370-A")]
    [InlineData("B550 AORUS ELITE")]   // AMD
    [InlineData("0X8DXD")]             // carte de PC de marque : chipset illisible
    [InlineData("")]
    [InlineData("H3100")]
    public void Chipset_Z_AMD_ou_illisible_jamais_suppose(string product) => Assert.Null(MemoryPlatform.LockedChipset(product));

    [Fact]
    public void Barrettes_3200_a_2666_sur_B365_avec_i5_9400F_ligne_verte_maximum_possible()
    {
        var check = Speed(Ram(3200, 2666), Board("B365M DS3H", "Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz"));
        Assert.Equal(DiagStatus.Green, check.Status);
        Assert.StartsWith("Limité par le processeur et la carte mère, c'est le maximum possible", check.Explanation);
        Assert.Contains("Core i5-9400F accepte au plus 2666 MT/s", check.Explanation);
        Assert.Contains("chipset B365", check.Explanation);
        Assert.Contains("prévues pour 3200", check.Explanation);
        Assert.Null(check.Action); // pas de guide XMP
        Assert.Equal(XmpState.PlatformLimited, DiagnosticAnalyzer.Xmp(Ram(3200, 2666).Modules, Board("B365M DS3H", "Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz")));
    }

    [Theory]
    [InlineData("H310CM-HDV", "Intel(R) Core(TM) i3-9100F CPU @ 3.60GHz", 3000, 2400)]
    [InlineData("H110M-K", "Intel(R) Core(TM) i5-6500 CPU @ 3.20GHz", 2400, 2133)]
    [InlineData("PRIME B460M-A", "Intel(R) Core(TM) i7-10700 CPU @ 2.90GHz", 3200, 2933)]
    [InlineData("B365M DS3H", "Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz", 2666, 2667)] // Windows lit parfois 2667
    public void Au_maximum_de_la_plateforme_ligne_verte(string product, string cpu, int rated, int configured)
    {
        Assert.Equal(DiagStatus.Green, Speed(Ram(rated, configured), Board(product, cpu)).Status);
    }

    [Fact]
    public void Sous_le_maximum_de_la_plateforme_ou_sur_carte_Z_regles_habituelles()
    {
        const string cpu = "Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz";
        // B365 mais RAM à 2133 alors que la plateforme permet 2666 : gain possible, ligne orange comme avant.
        Assert.Equal(DiagStatus.Orange, Speed(Ram(3200, 2133), Board("B365M DS3H", cpu)).Status);
        // Carte Z : XMP possible, 3200 prévues à 2666 = orange.
        Assert.Equal(DiagStatus.Orange, Speed(Ram(3200, 2666), Board("Z390 AORUS PRO", cpu)).Status);
        // Carte de PC de marque, chipset illisible : rien n'est supposé.
        Assert.Equal(DiagStatus.Orange, Speed(Ram(3200, 2666), Board("0X8DXD", cpu)).Status);
        // Sans carte mère connue (anciens diagnostics enregistrés) : comme avant.
        Assert.Equal(DiagStatus.Orange, DiagnosticAnalyzer.Ram(Ram(3200, 2666)).Single(c => c.Title.StartsWith("Vitesse")).Status);
    }

    [Fact]
    public void Diagnostic_avance_ne_conseille_jamais_XMP_quand_la_plateforme_limite()
    {
        Assert.DoesNotContain("XMP", AdvancedRules.LowBandwidthAdvice(2, 0.7, XmpState.PlatformLimited));
        Assert.Contains("XMP", AdvancedRules.LowBandwidthAdvice(2, 0.7, XmpState.Inactive));
        Assert.Contains("(overclock ou undervolt trop poussé)", AdvancedRules.HardwareErrors(2, TimeSpan.FromMinutes(5), XmpState.PlatformLimited).Explanation);
    }
}
