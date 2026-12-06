using System.Text.RegularExpressions;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Un SSD connu : nom affiché, lecture séquentielle annoncée par le fabricant (Mo/s, plus grande capacité), NVMe ou SATA.</summary>
/// <param name="Qlc">Mémoire QLC : écriture rapide tant que le cache (SLC) n'est pas plein, puis très lente ; elle chauffe aussi plus vite.</param>
public sealed record SsdModel(string Name, int ReadMBps, bool Nvme, bool Qlc = false);

/// <summary>
/// Vitesses de lecture annoncées des SSD courants, reconnus par leur nom Windows : nom commercial (« Samsung SSD 980 PRO 1TB »,
/// « WD_BLACK SN850X 1000GB ») ou référence (« CT1000P3PSSD8 », « KINGSTON SNV2S1000G », « WDC WDS100T2B0C-00PXH0 »).
/// Les petites capacités (250 Go) sont parfois un peu plus lentes : l'efficacité appliquée dans AdvancedRules en tient compte ; quand la fiche
/// donne une vitesse nettement plus basse pour une capacité, elle a sa propre ligne (avant la ligne générale du modèle).
/// </summary>
public static class SsdReference
{
    private static readonly (Regex Pattern, SsdModel Model)[] Table =
    [
        // Samsung
        (R(@"990\s*PRO"), new("Samsung 990 PRO", 7450, true)),
        (R(@"990\s*EVO\s*PLUS"), new("Samsung 990 EVO Plus", 7250, true)),
        (R(@"990\s*EVO"), new("Samsung 990 EVO", 5000, true)),
        (R(@"980\s*PRO"), new("Samsung 980 PRO", 7000, true)),
        (R(@"SAMSUNG.*\b980\b|\bMZ-?V8V"), new("Samsung 980", 3500, true)),
        (R(@"970\s*EVO\s*PLUS"), new("Samsung 970 EVO Plus", 3500, true)),
        (R(@"970\s*EVO"), new("Samsung 970 EVO", 3400, true)),
        (R(@"970\s*PRO"), new("Samsung 970 PRO", 3500, true)),
        (R(@"870\s*EVO"), new("Samsung 870 EVO", 560, false)),
        (R(@"870\s*QVO"), new("Samsung 870 QVO", 560, false, Qlc: true)),
        (R(@"860\s*EVO"), new("Samsung 860 EVO", 550, false)),
        // Western Digital (nom commercial ou référence WDS…)
        (R(@"SN850X|WDS\d{3}T2X0E"), new("WD_BLACK SN850X", 7300, true)),
        (R(@"SN850\b|WDS\d{3}T1X0E"), new("WD_BLACK SN850", 7000, true)),
        (R(@"SN770|WDS\d{3}T3X0E"), new("WD_BLACK SN770", 5150, true)),
        (R(@"SN750|WDS\d{3}T3X0C"), new("WD_BLACK SN750", 3470, true)),
        (R(@"SN580|WDS\d{3}T3B0E"), new("WD Blue SN580", 4150, true)),
        (R(@"SN570|WDS\d{3}T3B0C"), new("WD Blue SN570", 3500, true)),
        (R(@"SN550|WDS\d{3}T2B0C"), new("WD Blue SN550", 2400, true)),
        (R(@"SA510|WDS\d{3}T3B0A"), new("WD Blue SA510", 560, false)),
        (R(@"WDS\d{3}T2B0A"), new("WD Blue 3D", 560, false)),
        // Crucial (références CT…)
        (R(@"T705|CT\d+T705"), new("Crucial T705", 14500, true)),
        (R(@"T700|CT\d+T700"), new("Crucial T700", 12400, true)),
        (R(@"CT\d+T500|CRUCIAL.*T500"), new("Crucial T500", 7400, true)),
        (R(@"CT250P310"), new("Crucial P310 250 Go", 6000, true, Qlc: true)),
        (R(@"CT500P310"), new("Crucial P310 500 Go", 6600, true, Qlc: true)),
        (R(@"CT\d+P310|CRUCIAL.*P310"), new("Crucial P310", 7100, true, Qlc: true)),
        (R(@"CT\d+P5PSSD|P5\s*PLUS"), new("Crucial P5 Plus", 6600, true)),
        (R(@"CT\d+P3PSSD|P3\s*PLUS"), new("Crucial P3 Plus", 5000, true, Qlc: true)),
        (R(@"CT\d+P3SSD|CRUCIAL.*\bP3\b"), new("Crucial P3", 3500, true, Qlc: true)),
        (R(@"CT\d+P2SSD"), new("Crucial P2", 2400, true)),
        (R(@"CT\d+P1SSD"), new("Crucial P1", 2000, true)),
        (R(@"CT\d+MX500|MX500"), new("Crucial MX500", 560, false)),
        (R(@"CT\d+BX500|BX500"), new("Crucial BX500", 540, false)),
        // Kingston
        (R(@"SKC3000|KC3000"), new("Kingston KC3000", 7000, true)),
        (R(@"SFYR[DS]|FURY\s*RENEGADE"), new("Kingston FURY Renegade", 7300, true)),
        (R(@"SNV3S|\bNV3\b"), new("Kingston NV3", 6000, true)),
        (R(@"SNV2S|\bNV2\b"), new("Kingston NV2", 3500, true)),
        (R(@"SNVS\d|\bNV1\b"), new("Kingston NV1", 2100, true)),
        (R(@"SA2000M8|\bA2000\b"), new("Kingston A2000", 2200, true)),
        (R(@"SKC2500|KC2500"), new("Kingston KC2500", 3500, true)),
        (R(@"SA400S|\bA400\b"), new("Kingston A400", 500, false)),
        (R(@"SKC600|KC600"), new("Kingston KC600", 550, false)),
        // SK hynix, Lexar, Seagate
        (R(@"SHPP41|PLATINUM\s*P41"), new("SK hynix Platinum P41", 7000, true)),
        (R(@"SHGP31|GOLD\s*P31"), new("SK hynix Gold P31", 3500, true)),
        (R(@"NM790"), new("Lexar NM790", 7400, true)),
        (R(@"NM620"), new("Lexar NM620", 3300, true)),
        (R(@"FIRECUDA\s*530|ZP\d+GM30013"), new("Seagate FireCuda 530", 7300, true)),
        (R(@"FIRECUDA\s*520|ZP\d+GM30002"), new("Seagate FireCuda 520", 5000, true)),
    ];

    private static Regex R(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Le SSD reconnu dans ce nom Windows, ou null. Les modèles les plus précis sont testés d'abord (ordre de la table).</summary>
    public static SsdModel? Find(string? diskName)
    {
        if (string.IsNullOrWhiteSpace(diskName)) return null;
        foreach (var (pattern, model) in Table)
            if (pattern.IsMatch(diskName)) return model;
        return null;
    }
}
