using System.Text.RegularExpressions;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Génération PCIe des lignes du processeur (celles de la carte graphique et de l'emplacement M.2 principal), et nom court du processeur.</summary>
public sealed record CpuPcie(int Gen, string Name);

/// <summary>
/// Génération PCIe gérée par les processeurs de bureau, d'après leur nom Windows (« AMD Ryzen 5 5500 6-Core Processor »,
/// « 13th Gen Intel(R) Core(TM) i5-13600K »). Portables exclus (leur câblage dépend du fabricant du PC) : null.
/// AMD : Ryzen 1000, 2000, 3000G, 4000 et APU 5000 (5300G, 5600G, 5700G, 5500GT, 5600GT, et 5500 / 5700 sans X, même puce « Cezanne ») : PCIe 3.0 ;
/// Ryzen 3000 (hors G), 5000 « Vermeer » (5600, 5600X, 5800X3D…) et 8000G : 4.0 ; Ryzen 7000 et 9000 : 5.0.
/// Intel Core jusqu'à la 10e génération : 3.0 ; 11e à 14e : 4.0 (M.2 relié au processeur) ; Core Ultra 200S : 5.0.
/// </summary>
public static class CpuReference
{
    private static readonly Regex Ryzen = new(@"Ryzen\s+(?:\d|Threadripper)\s+(?:PRO\s+)?(\d)(\d{3})([A-Z0-9]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Core = new(@"\bi([3579])-(\d{4,5})([A-Z]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Ultra = new(@"Core\(?T?M?\)?\s*Ultra\s+([3579])\s+(\d)(\d{2})([A-Z]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static CpuPcie? PcieGen(string? cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName)) return null;
        if (Ryzen.Match(cpuName) is { Success: true } r && !cpuName.Contains("Threadripper", StringComparison.OrdinalIgnoreCase))
        {
            var series = r.Groups[1].Value[0] - '0';
            var model = int.Parse(r.Groups[1].Value + r.Groups[2].Value);
            var suffix = r.Groups[3].Value.ToUpperInvariant();
            if (Laptop(suffix)) return null;
            var name = $"Ryzen {Regex.Match(cpuName, @"Ryzen\s+(\d)").Groups[1].Value} {model}{r.Groups[3].Value}";
            int? gen = series switch
            {
                1 or 2 or 4 => 3,
                3 => suffix.Contains('G') ? 3 : 4,
                5 => suffix.Contains('G') || (suffix.Length == 0 && model is 5500 or 5700) ? 3 : 4,
                7 or 9 => 5,
                8 => 4,
                _ => null,
            };
            return gen is { } g ? new(g, name) : null;
        }
        if (Ultra.Match(cpuName) is { Success: true } u)
        {
            var suffix = u.Groups[4].Value.ToUpperInvariant();
            // Bureau : Core Ultra 200S (245K, 265KF, 285, 225F…) ; les portables (U, H, V) n'ont pas de valeur unique.
            if (u.Groups[2].Value != "2" || Laptop(suffix) || suffix.Contains('V')) return null;
            return new(5, $"Core Ultra {u.Groups[1].Value} {u.Groups[2].Value}{u.Groups[3].Value}{u.Groups[4].Value}");
        }
        if (Core.Match(cpuName) is { Success: true } c)
        {
            var digits = c.Groups[2].Value;
            var suffix = c.Groups[3].Value.ToUpperInvariant();
            if (Laptop(suffix)) return null;
            var generation = digits.Length == 5 ? int.Parse(digits[..2]) : digits[0] - '0';
            var name = $"Core i{c.Groups[1].Value}-{digits}{c.Groups[3].Value}";
            return generation switch
            {
                >= 2 and <= 10 => new(3, name),
                >= 11 and <= 14 => new(4, name),
                _ => null,
            };
        }
        return null;
    }

    /// <summary>
    /// Température maximale prévue par le fabricant (°C) et si le processeur est CONÇU pour l'atteindre sous charge (il accélère jusqu'à elle) :
    /// Ryzen 7000 / 9000 (95 °C) et Intel Core 12e à 14e génération et Core Ultra (100 °C). Ryzen 5000 : 90 °C ; Ryzen 1000 à 4000 et 8000G : 95 °C ;
    /// autres Intel : 100 °C ; inconnu : 90 °C (prudent).
    /// </summary>
    public static (int LimitC, bool ReachesLimit) TemperatureLimit(string? cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName)) return (90, false);
        if (Ryzen.Match(cpuName) is { Success: true } r)
            return (r.Groups[1].Value[0] - '0') switch
            {
                5 => (90, false),
                7 or 9 => (95, true),
                _ => (95, false),
            };
        if (Ultra.IsMatch(cpuName)) return (100, true);
        if (Core.Match(cpuName) is { Success: true } c)
        {
            var digits = c.Groups[2].Value;
            var generation = digits.Length == 5 ? int.Parse(digits[..2]) : digits[0] - '0';
            return (100, generation >= 12);
        }
        return cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? (100, false) : (90, false);
    }

    /// <summary>Suffixes des processeurs portables (U, H, HS, HX, HK, P, Y, M…).</summary>
    private static bool Laptop(string suffix) =>
        suffix.Length > 0 && (suffix.Contains('U') || suffix.Contains('H') || suffix.Contains('P') || suffix.Contains('Y') || suffix.Contains('M'));
}
