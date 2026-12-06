namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Fréquence de boost prévue des cartes graphiques NVIDIA de bureau courantes (fiches techniques de référence NVIDIA, en MHz),
/// revérifiée le 06/12/2026 (table de comparaison NVIDIA, fiches des séries 30, 40 et 50). Quand un nom couvre deux versions
/// (GTX 1650 GDDR5 1665 / GDDR6 1590, RTX 2060 6 Go 1680 / 12 Go 1650), la plus basse est gardée : jamais de fausse alerte.
/// Une carte personnalisée (OC d'usine) boost un peu plus haut : elle dépasse 100 %, c'est normal. Sous charge, GPU Boost monte en général
/// AU-DESSUS de cette valeur ; une carte qui reste nettement en dessous est bridée (chauffe, alimentation, pilote).
/// Portables (« Laptop GPU », Max-Q) exclus : leur fréquence dépend de la puissance choisie par le fabricant du PC, il n'y a pas de valeur unique.
/// Les cartes AMD et Intel viendront avec leurs capteurs ; la table complète (processeurs, PCIe, SSD) avec l'étape « tables de référence ».
/// </summary>
public static class GpuReference
{
    private static readonly (string Model, int BoostMhz)[] Nvidia =
    [
        ("GTX 1650 SUPER", 1725), ("GTX 1650", 1590), ("GTX 1660 SUPER", 1785), ("GTX 1660 Ti", 1770), ("GTX 1660", 1785),
        ("RTX 2060 SUPER", 1650), ("RTX 2060", 1650), ("RTX 2070 SUPER", 1770), ("RTX 2070", 1620),
        ("RTX 2080 SUPER", 1815), ("RTX 2080 Ti", 1545), ("RTX 2080", 1710),
        ("RTX 3050 6GB", 1470), ("RTX 3050", 1777), ("RTX 3060 Ti", 1665), ("RTX 3060", 1777), ("RTX 3070 Ti", 1770), ("RTX 3070", 1725),
        ("RTX 3080 Ti", 1665), ("RTX 3080", 1710), ("RTX 3090 Ti", 1860), ("RTX 3090", 1695),
        ("RTX 4060 Ti", 2535), ("RTX 4060", 2460), ("RTX 4070 Ti SUPER", 2610), ("RTX 4070 Ti", 2610), ("RTX 4070 SUPER", 2475),
        ("RTX 4070", 2475), ("RTX 4080 SUPER", 2550), ("RTX 4080", 2505), ("RTX 4090", 2520),
        ("RTX 5060 Ti", 2572), ("RTX 5060", 2497), ("RTX 5070 Ti", 2452), ("RTX 5070", 2512), ("RTX 5080", 2617), ("RTX 5090", 2407),
    ];

    /// <summary>Boost prévu pour ce nom de carte (« NVIDIA GeForce RTX 4070 SUPER »), ou null : modèle absent, portable, ou autre marque.</summary>
    public static int? BoostMhz(string? gpuName)
    {
        if (string.IsNullOrWhiteSpace(gpuName) || !gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return null;
        if (gpuName.Contains("Laptop", StringComparison.OrdinalIgnoreCase) || gpuName.Contains("Max-Q", StringComparison.OrdinalIgnoreCase)
            || gpuName.Contains("Mobile", StringComparison.OrdinalIgnoreCase)) return null;
        var name = " " + string.Join(' ', gpuName.Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
        // Le modèle le plus long d'abord : « RTX 4070 Ti SUPER » avant « RTX 4070 Ti » avant « RTX 4070 ».
        foreach (var (model, boost) in Nvidia.OrderByDescending(x => x.Model.Length))
            if (name.Contains(" " + model + " ", StringComparison.OrdinalIgnoreCase)) return boost;
        return null;
    }
}

/// <summary>Raisons de baisse de fréquence d'une carte NVIDIA (bits nvmlClocksThrottleReasons), utilisables hors Windows (règles, tests).</summary>
public static class NvmlGpuBits
{
    public const ulong GpuIdle = 0x1, SwPowerCap = 0x4, HwSlowdown = 0x8, SwThermal = 0x20, HwThermal = 0x40, HwPowerBrake = 0x80;
}
