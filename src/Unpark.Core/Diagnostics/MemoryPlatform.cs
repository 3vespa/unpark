using System.Text.RegularExpressions;

namespace Unpark.Core.Diagnostics;

/// <summary>Vitesse de RAM plafonnée par la plateforme : modèle du processeur, sa vitesse officielle, et le chipset (non Z) de la carte mère.</summary>
public sealed record PlatformMemoryLimit(int Mts, string Cpu, string Chipset);

/// <summary>
/// Processeurs Intel de bureau de 6e à 10e génération sur une carte mère qui n'est pas en chipset Z (H110, B150, B250, H310, B360, B365,
/// H370, H410, B460…) : la RAM ne peut pas dépasser la vitesse officielle du processeur (fiches Intel), XMP ou pas.
/// Rien n'est supposé : sans modèle de processeur reconnu ET chipset non Z lu dans le nom de la carte mère, pas de limite.
/// </summary>
public static partial class MemoryPlatform
{
    /// <summary>Limite de la plateforme, ou null si elle ne s'applique pas (processeur AMD, Intel récent, chipset Z ou inconnu, portable…).</summary>
    public static PlatformMemoryLimit? Detect(string? cpuName, string? boardProduct)
    {
        if (string.IsNullOrWhiteSpace(cpuName) || !cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return null;
        if (LockedChipset(boardProduct) is not { } chipset) return null;
        return OfficialDdr4(cpuName) is { } cpu ? new PlatformMemoryLimit(cpu.Mts, cpu.Model, chipset) : null;
    }

    /// <summary>Chipset Intel non Z des 6e à 10e générations, lu dans le nom de la carte mère (« B365M DS3H », « H310CM-HDV »…), ou null.</summary>
    public static string? LockedChipset(string? boardProduct)
    {
        if (string.IsNullOrWhiteSpace(boardProduct)) return null;
        var m = LockedChipsetRegex().Match(boardProduct.ToUpperInvariant());
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// Vitesse DDR4 officielle d'un processeur Intel de bureau de 6e à 10e génération (Core i3 / i5 / i7 / i9, Pentium, Celeron), ou null.
    /// 6e : 2133 ; 7e : 2400 ; 8e et 9e : i3 2400, i5 / i7 / i9 2666 ; 10e : i3 / i5 2666, i7 / i9 2933.
    /// Processeurs pour portables (U, H, HK, Y…) exclus.
    /// </summary>
    public static (int Mts, string Model)? OfficialDdr4(string cpuName)
    {
        var core = CoreRegex().Match(cpuName);
        if (core.Success)
        {
            var tier = core.Groups[1].Value[0] - '0';
            var number = core.Groups[2].Value;
            if (!DesktopSuffixes.Contains(core.Groups[3].Value.ToUpperInvariant())) return null;
            var gen = number.Length == 5 ? (number.StartsWith("10", StringComparison.Ordinal) ? 10 : 0) : number[0] - '0';
            int? mts = gen switch
            {
                6 => 2133,
                7 => 2400,
                8 or 9 => tier == 3 ? 2400 : 2666,
                10 => tier <= 5 ? 2666 : 2933,
                _ => null,
            };
            return mts is { } v ? (v, $"Core i{tier}-{number}{core.Groups[3].Value}") : null;
        }

        var budget = BudgetRegex().Match(cpuName);
        if (!budget.Success) return null;
        var g = int.Parse(budget.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        int? speed = g switch
        {
            >= 3900 and <= 3929 => 2133, // Celeron G3900, G3920 (6e)
            >= 3930 and <= 3999 => 2400, // Celeron G3930, G3950 (7e)
            >= 4400 and <= 4559 => 2133, // Pentium G4400, G4500, G4520 (6e)
            >= 4560 and <= 4699 => 2400, // Pentium G4560, G4600, G4620 (7e)
            >= 4900 and <= 4999 => 2400, // Celeron G4900, G4930 (8e)
            >= 5400 and <= 5699 => 2400, // Pentium Gold G5400, G5600 (8e et 9e)
            >= 5900 and <= 5999 => 2666, // Celeron G5900, G5905 (10e)
            >= 6400 and <= 6699 => 2666, // Pentium Gold G6400, G6500 (10e)
            _ => null,
        };
        return speed is { } s ? (s, $"{budget.Groups[1].Value} G{g}") : null;
    }

    // "" (i5-9400), K, F, KF, KS, T : processeurs de bureau. Les autres suffixes (U, H, HK, HQ, Y…) sont des processeurs pour portables.
    private static readonly HashSet<string> DesktopSuffixes = ["", "K", "F", "KF", "KS", "T"];

    [GeneratedRegex(@"\bi([3579])-(\d{4,5})([A-Z]{0,2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreRegex();

    [GeneratedRegex(@"\b(Pentium|Celeron)\b.*?\bG(\d{4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BudgetRegex();

    // H310C : variante de H310 (cartes « H310CM »). Le « M » de « B365M » n'est pas un chiffre : accepté.
    [GeneratedRegex(@"(?<![A-Z0-9])(H110|B150|H170|Q150|Q170|B250|H270|Q250|Q270|H310C?|B360|B365|H370|Q370|H410|B460|H470|Q470)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex LockedChipsetRegex();
}
