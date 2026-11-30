using System.Text.RegularExpressions;

namespace Unpark.Core.Diagnostics;

/// <summary>Liaison PCIe maximale qu'une carte graphique supporte vraiment (fiche technique du fabricant).</summary>
public sealed record PcieSpec(int MaxWidth, int MaxGen);

/// <summary>
/// Largeur et génération PCIe maximales des cartes GeForce de bureau.
/// Pourquoi une table : nvidia-smi renvoie dans « pcie.link.width.max » la largeur possible avec ce système, et sur certaines
/// cartes x8 (RTX 4060, 5060…) il annonce x16 ; à l'inverse, une carte x16 dans un port x4 y apparaît comme « x4 maximum ».
/// Seule la fiche de la carte dit si une liaison x8 est normale (carte x8) ou un problème (carte x16 mal branchée).
/// Cartes inconnues (portables, dont les lignes dépendent du fabricant du PC, modèles futurs) : null, aucune affirmation.
/// La liaison des cartes AMD et Intel n'est pas lue (nvidia-smi seulement) : elles ne sont donc jamais signalées à tort.
/// </summary>
public static partial class GpuPcie
{
    /// <summary>Cartes de bureau câblées en x8 (Ti comprises) : RTX 5050, 5060 (Ti), 4060 (Ti), 3050.</summary>
    private static readonly HashSet<int> X8Models = [5050, 5060, 4060, 3050];

    public static PcieSpec? For(string gpuName)
    {
        if (LaptopRegex().IsMatch(gpuName)) return null;
        var m = GeForceRegex().Match(gpuName);
        if (!m.Success || !int.TryParse(m.Groups["n"].Value, out var model)) return null;
        int? gen = (model / 100) switch
        {
            50 => 5,
            40 or 30 => 4,
            20 or 16 => 3,
            10 when model >= 1050 => 3, // GTX 1050 à 1080 (pas les GT 1010/1030)
            _ => null,
        };
        if (gen is null || model == 1630) return null; // GTX 1630 : câblage variable selon les modèles, pas d'affirmation
        return new PcieSpec(X8Models.Contains(model) ? 8 : 16, gen.Value);
    }

    [GeneratedRegex(@"GeForce\s+(?:RTX|GTX)\s*(?<n>\d{4})\b", RegexOptions.IgnoreCase)]
    private static partial Regex GeForceRegex();

    [GeneratedRegex(@"Laptop|Max-Q|Mobile|Notebook", RegexOptions.IgnoreCase)]
    private static partial Regex LaptopRegex();
}
