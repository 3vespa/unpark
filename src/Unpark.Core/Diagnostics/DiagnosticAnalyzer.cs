using System.Text;
using Unpark.Core.Network;

using Unpark.Core.Diagnostics.Latency;

namespace Unpark.Core.Diagnostics;

/// <summary>
/// Transforme les données du diagnostic en résultats vert / orange / rouge, avec une explication simple.
/// Fonctions pures : tout est testé sans Windows.
/// </summary>
public static class DiagnosticAnalyzer
{
    /// <summary>
    /// Lignes qui dépendent de réglages qu'Unpark (ou l'utilisateur) peut changer depuis l'appli : relues et mises à jour juste après chaque
    /// application ou annulation, sans relancer le Diagnostic. Les autres (mesures, matériel) gardent le résultat du dernier lancement.
    /// </summary>
    public static IReadOnlySet<string> LiveTitles { get; } = new HashSet<string>
    {
        "Plan d'alimentation", "Mode Jeu", "Planification GPU (HAGS)", "Intégrité de la mémoire", "Programmes au démarrage",
        "Optimisations pour les jeux en fenêtré", "Captures de la Xbox Game Bar", "Accélération de la souris", "Indexation des dossiers de jeux",
        "Fréquence d'actualisation variable (Windows)", "Arrêt du PC", "Confidentialité",
        "Économies d'énergie de la carte réseau", "Réglages Wi-Fi de la carte", "Envoi des mises à jour à d'autres PC",
    };

    public const string MeasureConditionsTitle = "Conditions de mesure";

    public const string UserDiagUrl = "https://userdiag.com/";
    public const string UserDiagTitle = "Réglages de Windows modifiés par d'autres outils";
    public const string BilanLinkTitle = "Réglages de base";

    /// <summary>
    /// Lignes déjà dans le Bilan du PC (v1.6.4 : retirées du Diagnostic pour ne pas faire doublon) : fréquence de l'écran, XMP / EXPO,
    /// âge du pilote graphique, emplacement des jeux, espace libre, applis au démarrage, Mode Jeu, planification GPU, VRR.
    /// </summary>
    public static bool IsInBilan(string title) =>
        title is "Vitesse (XMP / EXPO)" or "Fréquence de l'écran" or "Jeux sur disque dur" or "Emplacement des jeux" or "Mode Jeu"
            or "Planification GPU (HAGS)" or "Programmes au démarrage" or "Fréquence d'actualisation variable (Windows)" or "Processeur au repos"
        || title.StartsWith("Fréquence (", StringComparison.Ordinal) || title.EndsWith("Pilote graphique", StringComparison.Ordinal)
        || title.StartsWith("Espace libre", StringComparison.Ordinal);

    private static IReadOnlyList<DiagCheck> NotInBilan(IEnumerable<DiagCheck> checks) => checks.Where(c => !IsInBilan(c.Title)).ToList();

    /// <summary>
    /// Diagnostic (v1.6.4, 1 minute au plus) : Stabilité et Test de latence en tête, puis le matériel et le réseau. Ce qui est déjà dans
    /// le Bilan, les états des réglages d'Unpark et la liste des modifications de Windows (faite par UserDiag) n'y sont plus.
    /// </summary>
    public static IReadOnlyList<DiagSection> Analyze(DiagnosticData d)
    {
        var latency = d.Latency is { } l
            ? LatencyRules.Grade(l).Select(p => new DiagCheck(p.Title, p.Grade switch
            {
                LatencyGrade.Excellent or LatencyGrade.Correct => DiagStatus.Green,
                LatencyGrade.Review => DiagStatus.Orange,
                _ => DiagStatus.Info,
            }, $"{LatencyRules.GradeText(p.Grade)} — {p.Value}", p.Explanation)).ToList()
            : [];
        // Programmes laissés ouverts (« Continuer quand même ») : une ligne à part, visible aussi dans le rapport et la liste publique.
        if (d.Latency?.Background is { Count: > 0 } background)
            latency.Insert(0, new DiagCheck(MeasureConditionsTitle, DiagStatus.Orange,
                $"programmes en arrière-plan ({string.Join(", ", background)}), résultat moins fiable",
                LatencyRules.BackgroundWarning + " Ferme-les puis relance le test pour un résultat juste."));
        var sections = new List<DiagSection>
        {
            new("Stabilité (30 derniers jours)", StabilityRules.Checks(d.Stability)),
            new("Test de latence", latency),
            new("Mémoire (RAM)", NotInBilan(Ram(d.Ram, d.Board, d.Windows?.IsLaptop == true))),
            new("Écran", NotInBilan(DisplayGaming(d.Displays, d.Windows))),
            new("Carte graphique", [.. NotInBilan(Gpus(d.Gpus, d.Windows, d.Now)), .. ShaderCache(d.ShaderCache)]),
            new("Stockage", NotInBilan(Storage(d.Disks, d.Volumes, d.GameFolders))),
            new("Windows", [.. NotInBilan(Windows(d.Windows, d.Gpus)), .. Links()]),
            new("Réseau", Network(d.Network, d.Now)),
            new("Processeur", AmdChipsetCheck(d.Board, d.AmdChipset, d.Windows?.IsLaptop == true)),
            new(LegacySectionTitle, Legacy(d.Legacy)),
        };
        return sections.Where(s => s.Checks.Count > 0).ToList();
    }

    public const string LegacySectionTitle = "Anciens réglages d'Unpark";

    /// <summary>
    /// v1.7.0 : réglages qu'une ancienne version d'Unpark a appliqués et qu'Unpark ne propose plus (ancien mode Maximal, Intégrité de la mémoire,
    /// carte réseau, indexation, tâches de télémétrie, réglage d'un autre type de PC). Une ligne orange chacun, avec « Remettre comme avant »
    /// (la valeur exacte d'avant, sauvegardée). Rien en place : aucune ligne.
    /// </summary>
    public static IReadOnlyList<DiagCheck> Legacy(IReadOnlyList<LegacySettingData>? legacy) =>
        legacy is not { Count: > 0 } ? [] :
        legacy.Select(l => new DiagCheck(l.Name, DiagStatus.Orange, "Encore en place",
                (l.Reason ?? "Appliqué par une ancienne version d'Unpark, qui ne le propose plus : son effet n'est pas prouvé, ou il est risqué.") +
                " « Remettre comme avant » remet la valeur exacte d'avant Unpark.")
            { Action = new RevertLegacyAction(l.Id) })
        .ToList();

    /// <summary>Renvois vers le Bilan (réglages de base) et vers UserDiag (modifications de Windows par d'autres outils).</summary>
    public static IReadOnlyList<DiagCheck> Links() =>
    [
        new(BilanLinkTitle, DiagStatus.Info, "Voir le Bilan",
            "Fréquence de l'écran, XMP / EXPO, pilote graphique, emplacement des jeux, espace libre, applis au démarrage, Mode Jeu, planification GPU et VRR : " +
            "tout est dans le Bilan du PC.") { Action = new OpenBilanAction() },
        new(UserDiagTitle, DiagStatus.Info, "Voir avec UserDiag",
            "Pour la liste des réglages de Windows changés par d'autres outils (services, registre, tâches), utilise UserDiag, un outil gratuit fait pour ça. " +
            "Unpark ne refait pas ce travail.") { Action = new OpenWebPageAction(UserDiagUrl, "Ouvrir UserDiag") },
    ];

    /// <summary>
    /// Intégrité de la mémoire. Riot Vanguard installé : désactivée = orange avec bouton « Réactiver » (le jeu peut refuser
    /// de se lancer) ; activée = on ne propose pas de la désactiver.
    /// </summary>
    public static DiagCheck MemoryIntegrity(bool enabled, bool riotVanguard)
    {
        const string title = "Intégrité de la mémoire";
        if (riotVanguard && !enabled)
            return new(title, DiagStatus.Orange, "Désactivée (Riot Vanguard installé)",
                $"{Unpark.Core.Gaming.RiotVanguard.Warning} Réactive-la si tu joues à Valorant ou League of Legends (redémarrage nécessaire).")
            { Action = new MemoryIntegrityReenableAction() };
        if (riotVanguard)
            return new(title, DiagStatus.Green, "Activée",
                "Protection de sécurité active. Riot Vanguard (Valorant, League of Legends) est installé et peut l'exiger : garde-la activée si tu joues aux jeux Riot.");
        // v1.7.0 : Unpark ne propose plus de la désactiver (risqué pour la sécurité et les anti-triche, gain non constant).
        return enabled
            ? new(title, DiagStatus.Green, "Activée",
                "Protection de sécurité active, comme Windows le prévoit. Unpark ne propose pas de la désactiver : le gain en jeu va de rien à quelques %, " +
                "et certains anti-triche (Vanguard, FACEIT) l'exigent.")
            : new(title, DiagStatus.Info, "Désactivée",
                "Moins de protection contre les logiciels malveillants. Tu peux la réactiver dans Sécurité Windows → Sécurité de l'appareil → Isolation du noyau.");
    }

    // ---------- RAM ----------

    public static IReadOnlyList<DiagCheck> Ram(RamData? ram, BoardData? board = null, bool isLaptop = false)
    {
        if (ram is null || ram.Modules.Count == 0 && ram.TotalBytes == 0)
            return [new("Mémoire", DiagStatus.Info, "Illisible", "Windows n'a pas donné d'informations sur la mémoire.")];

        var checks = new List<DiagCheck>();
        var total = ram.TotalBytes > 0 ? ram.TotalBytes : ram.Modules.Sum(m => m.CapacityBytes);
        var gb = total / (1024.0 * 1024 * 1024);
        checks.Add(gb < 7.5
            ? new("Quantité", DiagStatus.Red, Format.Bytes(total), "Moins de 8 Go : la plupart des jeux récents vont saccader. 16 Go est le minimum conseillé.")
            : gb < 15
                ? new("Quantité", DiagStatus.Orange, Format.Bytes(total), "8 Go suffisent pour les jeux légers ; 16 Go sont conseillés pour les jeux récents.")
                : new("Quantité", DiagStatus.Green, Format.Bytes(total), "Quantité suffisante pour le jeu."));

        if (ram.TotalBytes > 0 && ram.AvailableBytes > 0)
        {
            var used = 1 - (double)ram.AvailableBytes / ram.TotalBytes;
            var usedText = $"{used * 100:0} % utilisée";
            checks.Add(used > 0.85
                ? new("Utilisation", DiagStatus.Orange, usedText, "La mémoire est presque pleine avant même de jouer : ferme les programmes inutiles ou réduis ceux du démarrage.", DiagFix.Startup)
                : new("Utilisation", DiagStatus.Green, usedText, "Assez de mémoire libre."));
        }

        var modules = ram.Modules.Where(m => m.CapacityBytes > 0).ToList();
        if (modules.Count > 0) checks.Add(RamSpeed(modules, board, isLaptop));
        if (modules.Count > 0) checks.Add(DualChannel(modules));
        return checks;
    }

    /// <summary>
    /// État du profil XMP / EXPO, avec les mêmes règles que la ligne « Vitesse (XMP / EXPO) » : inactif si la RAM tourne sous sa vitesse prévue
    /// ou à la vitesse de base du DDR4 / DDR5, actif au-dessus ; inconnu si Windows ne donne pas la vitesse ou le type de RAM.
    /// Sert au diagnostic avancé : ne jamais conseiller d'activer un XMP déjà actif, ni un XMP que la plateforme ne permet pas.
    /// </summary>
    public static XmpState Xmp(IReadOnlyList<RamModule>? modules, BoardData? board = null)
    {
        if (modules is null || modules.Count == 0) return XmpState.Unknown;
        var configured = modules.Where(m => m.ConfiguredMts > 0).Select(m => m.ConfiguredMts).DefaultIfEmpty(0).Min();
        if (configured == 0) return XmpState.Unknown;
        if (AtPlatformLimit(configured, board) is not null) return XmpState.PlatformLimited;
        var reported = modules.Select(m => m.RatedMts).DefaultIfEmpty(0).Max();
        var fromPart = modules.Select(m => DiagnosticParsers.RatedSpeedFromPartNumber(m.PartNumber) ?? 0).DefaultIfEmpty(0).Max();
        if (Math.Max(reported, fromPart) > configured + 100) return XmpState.Inactive;
        var jedecMax = modules[0].SmbiosType switch { 26 => 2666, 34 => 4800, _ => 0 };
        if (jedecMax == 0) return XmpState.Unknown;
        return configured <= jedecMax ? XmpState.Inactive : XmpState.Active;
    }

    /// <summary>
    /// Limite de la plateforme (Intel 6e à 10e génération sur carte mère non Z) si la RAM tourne à ce maximum (2666 lu « 2667 » compris), sinon null.
    /// </summary>
    private static PlatformMemoryLimit? AtPlatformLimit(int configured, BoardData? board) =>
        MemoryPlatform.Detect(board?.CpuName, board?.BoardProduct) is { } limit && configured >= limit.Mts - 50 && configured <= limit.Mts + 100 ? limit : null;

    private static DiagCheck RamSpeed(IReadOnlyList<RamModule> modules, BoardData? board, bool isLaptop)
    {
        var configured = modules.Where(m => m.ConfiguredMts > 0).Select(m => m.ConfiguredMts).DefaultIfEmpty(0).Min();
        var reported = modules.Select(m => m.RatedMts).DefaultIfEmpty(0).Max();
        var fromPart = modules.Select(m => DiagnosticParsers.RatedSpeedFromPartNumber(m.PartNumber) ?? 0).DefaultIfEmpty(0).Max();
        var rated = Math.Max(reported, fromPart);
        var ddr = modules.Select(m => m.SmbiosType).FirstOrDefault() switch { 26 => "DDR4", 34 => "DDR5", _ => "" };
        var value = configured > 0 ? $"{ddr} {configured} MT/s".Trim() + (rated > configured ? $" (prévue pour {rated})" : "") : "Vitesse illisible";

        if (configured == 0)
            return new("Vitesse (XMP / EXPO)", DiagStatus.Info, value, "Windows n'indique pas la vitesse actuelle de la mémoire.");
        if (AtPlatformLimit(configured, board) is { } limit)
            return new("Vitesse (XMP / EXPO)", DiagStatus.Green, value,
                $"Limité par le processeur et la carte mère, c'est le maximum possible : le {limit.Cpu} accepte au plus {limit.Mts} MT/s, et une carte mère " +
                $"en chipset {limit.Chipset} (pas un chipset Z) ne permet pas de monter plus haut, même avec XMP." +
                (rated > configured + 100 ? $" Tes barrettes prévues pour {rated} MT/s tournent donc à {configured} : c'est normal, rien à changer." : ""));
        var guide = new BiosGuideAction(BiosGuides.For(board, ddr, isLaptop));
        if (rated > configured + 100)
            return new DiagCheck("Vitesse (XMP / EXPO)", DiagStatus.Orange, value,
                $"Tes barrettes sont prévues pour {rated} MT/s mais tournent à {configured}. Active le profil XMP (Intel) ou EXPO (AMD) dans le BIOS : " +
                "souvent plusieurs % de FPS et de meilleurs 1 % low dans les jeux limités par le processeur. Windows ne peut pas le faire à ta place.") { Action = guide };
        var jedecMax = ddr == "DDR5" ? 4800 : ddr == "DDR4" ? 2666 : 0;
        if (jedecMax > 0 && configured <= jedecMax)
            return new DiagCheck("Vitesse (XMP / EXPO)", DiagStatus.Orange, value,
                $"{configured} MT/s est la vitesse de base du {ddr} : le profil XMP / EXPO est probablement désactivé. Si tes barrettes sont prévues plus " +
                "rapides (regarde leur étiquette ou leur fiche), active XMP / EXPO dans le BIOS.") { Action = guide };
        return new("Vitesse (XMP / EXPO)", DiagStatus.Green, value, "La mémoire tourne à sa vitesse prévue (XMP / EXPO actif ou inutile).");
    }

    private static DiagCheck DualChannel(IReadOnlyList<RamModule> modules)
    {
        if (modules.Count == 1)
            return new("Double canal (dual channel)", DiagStatus.Orange, "1 barrette",
                "Une seule barrette = simple canal : la mémoire a deux fois moins de débit. Dans les jeux limités par le processeur, " +
                "ça peut coûter 10 à 20 % de FPS. Ajoute une deuxième barrette identique (sur portable, si un emplacement est libre).");
        var channels = modules.Select(DiagnosticParsers.MemoryChannel).ToList();
        if (channels.All(c => c is not null) && channels.Distinct().Count() == 1)
            return new("Double canal (dual channel)", DiagStatus.Orange, $"{modules.Count} barrettes, même canal",
                "Les barrettes semblent installées sur le même canal. Vérifie les emplacements conseillés dans le manuel de la carte mère (souvent A2 et B2).");
        return new("Double canal (dual channel)", DiagStatus.Green, $"{modules.Count} barrettes", "Les barrettes fonctionnent en double canal.");
    }

    // ---------- Écran ----------

    public static IReadOnlyList<DiagCheck> Displays(IReadOnlyList<DisplayData> displays)
    {
        if (displays.Count == 0) return [new("Fréquence de l'écran", DiagStatus.Info, "Illisible", "Windows n'a pas donné la fréquence de l'écran.")];
        return displays.Select(s =>
        {
            var title = displays.Count > 1 ? $"Fréquence ({s.Name})" : "Fréquence de l'écran";
            var value = $"{s.CurrentHz} Hz (max {s.MaxHz} Hz) en {s.Width}×{s.Height}";
            if (s.MaxHz <= s.CurrentHz + 1) return new DiagCheck(title, DiagStatus.Green, value, "L'écran est réglé à sa fréquence maximale.");
            if (s.DeviceName.Length == 0)
                return new DiagCheck(title, DiagStatus.Red, value,
                    $"L'écran est réglé à {s.CurrentHz} Hz alors qu'il supporte {s.MaxHz} Hz : l'erreur la plus courante ! " +
                    "Paramètres → Affichage → Affichage avancé → Choisir une fréquence d'actualisation.", DiagFix.DisplaySettings);
            return new DiagCheck(title, DiagStatus.Red, value,
                $"L'écran est réglé à {s.CurrentHz} Hz alors qu'il supporte {s.MaxHz} Hz : l'erreur la plus courante ! " +
                $"« Passer à {s.MaxHz} Hz » le change tout de suite. Comme dans Windows, tu devras confirmer : sans réponse en 15 secondes " +
                $"(par exemple si l'écran devient noir), il revient tout seul à {s.CurrentHz} Hz.")
            {
                Action = new RefreshRateAction(s.DeviceName, s.Name, s.Width, s.Height, s.CurrentHz, s.MaxHz),
            };
        }).ToList();
    }

    // ---------- Carte graphique ----------

    public static IReadOnlyList<DiagCheck> Gpus(IReadOnlyList<GpuData> gpus, WindowsData? windows, DateTime now)
    {
        var checks = new List<DiagCheck>();
        foreach (var g in gpus.Where(g => !g.Name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase)))
        {
            var prefix = gpus.Count > 1 ? $"{g.Name} : " : "";
            if (g.DriverDate is { } date)
            {
                var months = (now - date).TotalDays / 30.4;
                var value = $"{g.Name} — pilote {g.DriverVersion} du {date:dd/MM/yyyy}";
                var page = DriverPages.For(g.Name);
                var where = page is { } p
                    ? $" « Mettre à jour » ouvre la page officielle {p.Vendor} : le téléchargement et l'installation se font depuis leur site, Unpark n'installe rien."
                    : "";
                var laptop = windows?.IsLaptop == true && DiagnosticParsers.IsIntegratedGpu(g.Name)
                    ? " Sur un portable, le site du fabricant du PC peut proposer un pilote adapté à ton modèle."
                    : "";
                var action = page is { } pg ? new DriverPageAction(pg.Vendor, pg.Url) : null;
                checks.Add(months > 12
                    ? new DiagCheck(prefix + "Pilote graphique", DiagStatus.Red, value, "Pilote de plus d'un an : installe le dernier depuis le site du fabricant (NVIDIA App, AMD Adrenalin, Intel). Gains et corrections pour les jeux récents." + where + laptop) { Action = action }
                    : months > 6
                        ? new DiagCheck(prefix + "Pilote graphique", DiagStatus.Orange, value, "Pilote de plus de 6 mois : une mise à jour peut améliorer les jeux récents." + where + laptop) { Action = action }
                        : new DiagCheck(prefix + "Pilote graphique", DiagStatus.Green, value, "Pilote récent."));
            }
            else
            {
                checks.Add(new(prefix + "Pilote graphique", DiagStatus.Info, $"{g.Name} — pilote {g.DriverVersion}", "Date du pilote illisible."));
            }

            if (g.Nvidia is { } nv) checks.AddRange(Nvidia(prefix, g.Name, nv));
            else if (g.NvidiaSmiMissing)
                checks.Add(new(prefix + "Détails NVIDIA", DiagStatus.Info, "Outil nvidia-smi absent", "Température, PCIe et Resizable BAR non lus : l'outil nvidia-smi du pilote NVIDIA est introuvable."));
        }

        var hybrid = gpus.Any(g => DiagnosticParsers.IsIntegratedGpu(g.Name)) && gpus.Any(g => !DiagnosticParsers.IsIntegratedGpu(g.Name) && !g.Name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase));
        if (windows?.IsLaptop == true && hybrid && windows.GameGpuPreferences is { Count: > 0 } prefs)
        {
            var saving = prefs.Where(p => p.Preference == 1).Select(p => p.Exe).Distinct().ToList();
            var high = prefs.Count(p => p.Preference == 2);
            checks.Add(saving.Count > 0
                ? new("Carte utilisée par les jeux (portable)", DiagStatus.Orange, $"{saving.Count} jeu(x) sur « Économie d'énergie » : {string.Join(", ", saving.Take(5))}",
                    "Ces jeux sont forcés sur la puce graphique intégrée, beaucoup moins puissante : Paramètres → Affichage → Graphiques → choisis le jeu → " +
                    "« Hautes performances ».", DiagFix.GraphicsSettings)
                : new("Carte utilisée par les jeux (portable)", DiagStatus.Green, $"{high} jeu(x) sur « Hautes performances »",
                    "Ces jeux utilisent la carte dédiée. Les autres suivent le choix de Windows, qui prend en général la carte dédiée pour un jeu ; " +
                    "si l'un d'eux semble lent, vérifie-le dans Paramètres → Affichage → Graphiques.", DiagFix.GraphicsSettings));
        }
        else if (windows?.IsLaptop == true && hybrid)
        {
            checks.Add(new("Carte utilisée par les jeux (portable)", DiagStatus.Orange,
                windows.AppsOnHighPerformanceGpu > 0 ? $"{windows.AppsOnHighPerformanceGpu} appli(s) réglée(s) sur « Hautes performances »" : "Aucune appli réglée",
                "Ton portable a deux cartes graphiques. Vérifie que chaque jeu utilise la carte dédiée : Paramètres → Affichage → Graphiques → " +
                "choisis le jeu → « Hautes performances ». Sinon le jeu peut tourner sur la puce intégrée, beaucoup moins puissante.", DiagFix.GraphicsSettings));
        }
        return checks;
    }

    private static IEnumerable<DiagCheck> Nvidia(string prefix, string name, NvidiaData nv)
    {
        if (nv.TemperatureC is { } t)
            yield return t >= 85
                ? new(prefix + "Température GPU", DiagStatus.Red, $"{t} °C", "Très chaud pendant le diagnostic : vérifie la ventilation et la poussière.")
                : t >= 75
                    ? new(prefix + "Température GPU", DiagStatus.Orange, $"{t} °C", "Chaud pour une carte peu sollicitée : vérifie la ventilation.")
                    : new(prefix + "Température GPU", DiagStatus.Green, $"{t} °C", "Température normale.");

        if (Pcie(prefix, name, nv) is { } pcie) yield return pcie;

        if (nv.Bar1TotalMiB is { } bar && DiagnosticParsers.SupportsResizableBar(name))
            yield return bar > 256
                ? new(prefix + "Resizable BAR", DiagStatus.Green, "Activé", "Le processeur accède à toute la mémoire vidéo : petit gain dans certains jeux.")
                : new(prefix + "Resizable BAR", DiagStatus.Orange, "Désactivé",
                    "Peut apporter quelques % dans certains jeux. À activer dans le BIOS : « Above 4G Decoding » puis « Resizable BAR » (et CSM désactivé).");
    }

    /// <summary>
    /// Liaison PCIe comparée au maximum que la carte supporte VRAIMENT (GpuPcie), pas à x16 ni au maximum annoncé par nvidia-smi :
    /// - largeur : avertissement seulement si elle est inférieure à celle de la carte (une RTX 5060 en x8 est normale) ;
    /// - génération : la vitesse actuelle baisse au repos (normal) ; on compare donc la génération que le PC permet
    ///   (carte + carte mère/processeur) à celle de la carte. Avertissement pour une carte x8 ou moins, où chaque génération
    ///   perdue divise la bande passante par deux ; simple information pour une carte x16 (impact faible).
    /// </summary>
    public static DiagCheck? Pcie(string prefix, string name, NvidiaData nv)
    {
        var spec = GpuPcie.For(name);
        var title = prefix + "Liaison PCIe";
        int? cardWidth = spec?.MaxWidth ?? nv.PcieWidthMax;
        int? cardGen = nv.PcieGenGpuMax ?? spec?.MaxGen ?? nv.PcieGenMax;
        int? systemGen = nv.PcieGenMax;
        if (nv.PcieWidthCurrent is null && nv.PcieGenCurrent is null) return null;

        var status = DiagStatus.Green;
        var notes = new List<string>();
        void Raise(DiagStatus s) { if (Rank(s) > Rank(status)) status = s; }

        // Largeur.
        if (nv.PcieWidthCurrent is { } w && cardWidth is { } cw)
        {
            if (w < cw && spec is not null)
            {
                Raise(DiagStatus.Orange);
                notes.Add($"La carte fonctionne en x{w} alors qu'elle supporte x{cw} : vérifie qu'elle est dans le port PCIe principal (le plus haut, relié au processeur) et bien enfoncée.");
            }
            else if (w < cw)
            {
                // Carte absente de la table (portable, modèle récent) : nvidia-smi peut annoncer x16 pour une carte x8.
                Raise(DiagStatus.Info);
                notes.Add($"Liaison en x{w} (nvidia-smi indique x{cw} possible). Beaucoup de cartes récentes n'ont que 8 lignes : si la tienne est une x16 (fiche technique du fabricant), vérifie qu'elle est dans le port PCIe principal et bien enfoncée.");
            }
            else if (cw < 16 && spec is not null)
            {
                notes.Add($"x{cw} : c'est le maximum de cette carte, tout est normal.");
            }
        }

        // Génération.
        if (systemGen is { } sg && cardGen is { } cg && sg < cg)
        {
            var narrow = (cardWidth ?? 16) <= 8;
            Raise(narrow ? DiagStatus.Orange : DiagStatus.Info);
            notes.Add($"La liaison est limitée à PCIe {sg}.0 alors que la carte supporte PCIe {cg}.0 (carte mère, processeur ou port utilisé). " +
                      (narrow
                          ? $"Pour une carte x{cardWidth}, c'est la moitié de la bande passante par génération perdue : perte réelle dans certains jeux, surtout quand la mémoire vidéo est pleine. Vérifie qu'elle est dans le port PCIe principal ; sinon, c'est une limite de la carte mère ou du processeur (rien à régler dans Windows)."
                          : "Avec une carte x16, l'impact est faible (quelques % au plus). Rien à régler dans Windows."));
        }
        else if (nv.PcieGenCurrent is { } gen && systemGen is { } max && gen < max)
        {
            Raise(DiagStatus.Info);
            notes.Add("Vitesse réduite au repos : normal, la carte baisse la vitesse PCIe pour économiser l'énergie, et remonte en jeu.");
        }

        if (notes.Count == 0 || (status == DiagStatus.Green && notes.All(n => n.Contains("tout est normal"))))
            notes.Add("Liaison PCIe à pleine capacité.");
        var current = $"PCIe {(nv.PcieGenCurrent is { } g ? $"{g}.0" : "?")}{(nv.PcieWidthCurrent is { } cwid ? $" x{cwid}" : "")}";
        var maximum = spec is not null || nv.PcieGenGpuMax is not null
            ? $" (maximum de la carte : PCIe {(cardGen is { } c ? $"{c}.0" : "?")}{(cardWidth is { } cwd ? $" x{cwd}" : "")})"
            : systemGen is { } sm ? $" (max {sm}.0)" : "";
        return new(title, status, current + maximum, string.Join(" ", notes));

        static int Rank(DiagStatus s) => s switch { DiagStatus.Red => 3, DiagStatus.Orange => 2, DiagStatus.Info => 1, _ => 0 };
    }

    // ---------- Stabilité ----------

    public static IReadOnlyList<DiagCheck> Stability(StabilityData? s) => StabilityRules.Checks(s);

    // ---------- Stockage ----------

    public static IReadOnlyList<DiagCheck> Storage(IReadOnlyList<DiskData> disks, IReadOnlyList<VolumeData> volumes, IReadOnlyList<GameFolder> games)
    {
        var checks = new List<DiagCheck>();
        foreach (var d in disks)
        {
            var value = $"{d.Media}{(d.DriveLetters.Count > 0 ? $" ({string.Join(", ", d.DriveLetters)})" : "")}";
            checks.Add(d.Health switch
            {
                "Unhealthy" => new($"Disque {d.Model}", DiagStatus.Red, value + " — en mauvais état", "Windows signale ce disque comme défaillant : sauvegarde tes fichiers importants dès maintenant."),
                "Warning" => new($"Disque {d.Model}", DiagStatus.Orange, value + " — avertissement", "Windows signale un problème sur ce disque : surveille-le et sauvegarde tes fichiers."),
                "Healthy" => new($"Disque {d.Model}", DiagStatus.Green, value + " — en bon état", "Aucun problème signalé par le disque."),
                _ => new($"Disque {d.Model}", DiagStatus.Info, value, "État de santé non disponible."),
            });
        }
        if (disks.Count > 0 && !disks.Any(d => d.Media.StartsWith("SSD", StringComparison.OrdinalIgnoreCase)) && disks.Any(d => d.Media.StartsWith("HDD", StringComparison.OrdinalIgnoreCase)))
            checks.Add(new("SSD", DiagStatus.Red, "Aucun SSD", "Pas de SSD : Windows et les jeux chargent lentement et peuvent saccader. Un SSD est l'amélioration la plus rentable."));

        foreach (var v in volumes)
        {
            var free = v.TotalBytes == 0 ? 1 : (double)v.FreeBytes / v.TotalBytes;
            var value = $"{Format.Bytes(v.FreeBytes)} libres sur {Format.Bytes(v.TotalBytes)}";
            checks.Add(free < 0.10
                ? new($"Espace libre {v.Letter}", DiagStatus.Red, value, "Moins de 10 % libres : Windows et les jeux ralentissent, les mises à jour peuvent échouer. Fais de la place.", DiagFix.Cleanup)
                : free < 0.20
                    ? new($"Espace libre {v.Letter}", DiagStatus.Orange, value, "Moins de 20 % libres : pense à faire de la place.", DiagFix.Cleanup)
                    : new($"Espace libre {v.Letter}", DiagStatus.Green, value, "Assez d'espace libre."));
        }

        var onHdd = games
            .Select(g => (Game: g, Disk: disks.FirstOrDefault(d => d.DriveLetters.Any(l => g.Path.StartsWith(l, StringComparison.OrdinalIgnoreCase)))))
            .Where(x => x.Disk is not null && x.Disk.Media.StartsWith("HDD", StringComparison.OrdinalIgnoreCase))
            .Select(x => $"{x.Game.Launcher} ({x.Game.Path})")
            .Distinct()
            .ToList();
        if (onHdd.Count > 0)
            checks.Add(new("Jeux sur disque dur", DiagStatus.Orange, string.Join(", ", onHdd),
                "Des jeux sont installés sur un disque dur : chargements longs et saccades quand le jeu charge des textures. Déplace-les sur le SSD (Steam : Paramètres → Stockage)."));
        else if (games.Count > 0)
            checks.Add(new("Emplacement des jeux", DiagStatus.Green, $"{games.Count} bibliothèque(s) de jeux", "Aucune bibliothèque de jeux sur un disque dur."));
        return checks;
    }

    /// <summary>
    /// Plan d'alimentation (v1.7.0) : vert pour Équilibré + « Meilleures performances » (le réglage que recommande Windows, celui d'Unpark) ;
    /// un plan personnalisé (Performances élevées, optimales, Bitsum, ancien plan Unpark) est une simple information : pas de gain prouvé en
    /// jeu, et le PC consomme plus au repos. Équilibré sans « Meilleures performances » : orange sur un PC fixe, information sur un portable.
    /// </summary>
    public static DiagCheck PowerPlan(WindowsData w)
    {
        const string title = "Plan d'alimentation";
        const string recommended = "Windows recommande le plan Équilibré avec le mode « Meilleures performances » (Paramètres → Système → Alimentation) : " +
                                   "le processeur monte à fond dès qu'un jeu le demande et se repose le reste du temps.";
        var plan = w.ActivePlan;
        var custom = plan.Contains("Unpark", StringComparison.OrdinalIgnoreCase) || plan.Contains("Bitsum", StringComparison.OrdinalIgnoreCase)
                     || plan.Contains("élevées", StringComparison.OrdinalIgnoreCase) || plan.Contains("optimales", StringComparison.OrdinalIgnoreCase)
                     || plan.Contains("High performance", StringComparison.OrdinalIgnoreCase) || plan.Contains("Ultimate", StringComparison.OrdinalIgnoreCase);
        var balanced = w.BalancedActive ?? (plan.Contains("Équilibré", StringComparison.OrdinalIgnoreCase) || plan.Contains("Utilisation normale", StringComparison.OrdinalIgnoreCase)
                                             || plan.Contains("Balanced", StringComparison.OrdinalIgnoreCase));
        if (balanced)
        {
            var best = w.AcPowerMode == Unpark.Core.Power.PowerModeSetting.BestPerformance;
            if (best) return new(title, DiagStatus.Green, $"{plan}, « Meilleures performances »", "Le réglage que recommande Windows pour jouer.");
            if (w.AcPowerMode is null)
                return new(title, DiagStatus.Info, plan,
                    "Mode d'alimentation sur secteur non lu (PC sur batterie ?). " + recommended, DiagFix.PowerPlan);
            return new(title, w.IsLaptop || w.ModernStandby == true ? DiagStatus.Info : DiagStatus.Orange,
                $"{plan}, mode {Unpark.Core.Power.PowerModeSetting.OverlayName(w.AcPowerMode.Value)}",
                "Le processeur peut mettre plus de temps à monter en fréquence. " + recommended + " Le mode Recommandé le règle.", DiagFix.PowerPlan);
        }
        if (custom)
            return new(title, DiagStatus.Info, plan,
                "Plan personnalisé : désactiver le parcage des cœurs n'a pas de gain prouvé en jeu, et le PC consomme plus au repos. " + recommended, DiagFix.PowerPlan);
        return new(title, w.IsLaptop || w.ModernStandby == true ? DiagStatus.Info : DiagStatus.Orange, plan,
            "Plan économe ou du constructeur : le processeur peut mettre plus de temps à monter en fréquence. " + recommended, DiagFix.PowerPlan);
    }

    // ---------- Windows ----------

    public static IReadOnlyList<DiagCheck> Windows(WindowsData? w, IReadOnlyList<GpuData> gpus)
    {
        if (w is null) return [];
        var checks = new List<DiagCheck>();
        checks.Add(PowerPlan(w));

        if (w.ModernStandby is { } ms)
            checks.Add(ms
                ? new("Veille moderne (S0 faible consommation)", DiagStatus.Info, "Oui",
                    "Ce PC utilise la veille moderne : Windows n'y accepte souvent que le plan d'alimentation Équilibré. C'est ce qu'Unpark utilise " +
                    "sur tous les PC, avec le mode d'alimentation de Windows « Meilleures performances » (Réglages manuels → Alimentation).", DiagFix.PowerPlan)
                : new("Veille moderne (S0 faible consommation)", DiagStatus.Info, "Non (veille classique)",
                    "Veille classique : rien de particulier à régler pour l'alimentation."));

        checks.Add(w.GameMode == false
            ? new("Mode Jeu", DiagStatus.Orange, "Désactivé", "Le Mode Jeu évite que Windows Update et les notifications dérangent pendant la partie.", DiagFix.Gaming)
            : new("Mode Jeu", DiagStatus.Green, "Activé", "Windows donne la priorité au jeu en cours."));

        var rtx = gpus.FirstOrDefault(g => DiagnosticParsers.IsRtx40Or50(g.Name));
        var hagsValue = w.Hags switch { true => "Activée", false => "Désactivée", _ => "Non configurée" };
        checks.Add(rtx is not null && w.Hags != true
            ? new("Planification GPU (HAGS)", DiagStatus.Orange, hagsValue, $"Recommandée sur ta {rtx.Name} : nécessaire pour DLSS Frame Generation.", DiagFix.Gaming)
            : new("Planification GPU (HAGS)", DiagStatus.Info, hagsValue,
                rtx is not null ? "Active : DLSS Frame Generation disponible." : "Effet quasi nul en FPS, utile seulement pour la génération d'images ; peut réserver de la mémoire vidéo sur les cartes de 6-8 Go."));

        if (w.MemoryIntegrity is { } hvci) checks.Add(MemoryIntegrity(hvci, w.RiotVanguard));

        checks.Add(w.StartupEnabled > 20
            ? new("Programmes au démarrage", DiagStatus.Red, $"{w.StartupEnabled} activés", "Beaucoup de programmes se lancent avec Windows et tournent en fond : désactive ceux dont tu n'as pas besoin.", DiagFix.Startup)
            : w.StartupEnabled > 10
                ? new("Programmes au démarrage", DiagStatus.Orange, $"{w.StartupEnabled} activés", "Pas mal de programmes au démarrage : regarde si certains sont inutiles.", DiagFix.Startup)
                : new("Programmes au démarrage", DiagStatus.Green, $"{w.StartupEnabled} activés", "Peu de programmes au démarrage."));

        if (w.IdleCpuPercent is { } cpu)
        {
            var top = w.TopProcesses.Where(p => p.Percent >= 1).Take(3).Select(p => $"{p.Name} {p.Percent:0} %").ToList();
            var value = $"{cpu:0} % en moyenne sur 30 s (hors Unpark)" + (top.Count > 0 ? $" — {string.Join(", ", top)}" : "");
            checks.Add(cpu > 25
                ? new("Processeur au repos", DiagStatus.Red, value, "Le processeur travaille beaucoup alors que rien ne tourne : un programme consomme en fond (voir la liste). Vérifie-le dans le Gestionnaire des tâches.")
                : cpu > 10
                    ? new("Processeur au repos", DiagStatus.Orange, value, "Un peu d'activité en fond : regarde les programmes listés.")
                    : new("Processeur au repos", DiagStatus.Green, value, "Le processeur est calme au repos."));
        }
        return checks;
    }

    // ---------- Fluidité en jeu (écran, cache de shaders, Windows) ----------

    /// <summary>Fréquence d'actualisation variable de Windows et conseil sur le limiteur de FPS, selon la fréquence de l'écran.</summary>
    public static IReadOnlyList<DiagCheck> DisplayGaming(IReadOnlyList<DisplayData> displays, WindowsData? w)
    {
        var checks = new List<DiagCheck>();
        if (w?.VariableRefreshRate is { } vrr)
            checks.Add(vrr
                ? new("Fréquence d'actualisation variable (Windows)", DiagStatus.Green, "Activée",
                    "Les jeux DirectX 11 en plein écran qui ne la gèrent pas eux-mêmes profitent aussi de G-Sync / FreeSync.")
                : new("Fréquence d'actualisation variable (Windows)", DiagStatus.Info, "Désactivée (ou écran non compatible)",
                    "Si ton écran est compatible G-Sync ou FreeSync, active « Fréquence d'actualisation variable » dans Paramètres → Affichage → Graphiques " +
                    "(le réglage n'apparaît qu'avec un écran compatible). Vérifie aussi que G-Sync / FreeSync est activé dans le pilote et dans le menu de l'écran.",
                    DiagFix.GraphicsSettings));
        var hz = displays.Count > 0 ? displays.Max(d => Math.Max(d.MaxHz, d.CurrentHz)) : 0;
        if (hz >= 60)
            checks.Add(new("Limiteur de FPS (conseil)", DiagStatus.Info, $"Au choix : illimité, ou {hz - 3} FPS avec G-Sync / FreeSync",
                "Deux options, selon ton cas. Illimité : la latence la plus basse. C'est le choix conseillé en compétitif quand ton PC dépasse largement " +
                $"les {hz} Hz de l'écran ; active NVIDIA Reflex s'il est proposé. Limité à {hz - 3} FPS (2 à 3 sous la fréquence de l'écran) : " +
                "seulement si tu utilises G-Sync / FreeSync (pour rester dans sa plage, sans déchirure ni latence de la synchronisation verticale), " +
                "ou si tu as des saccades. Dans ce cas, prends le limiteur du jeu en priorité, sinon « Nombre max d'images » du pilote NVIDIA ou RivaTuner."));
        return checks;
    }

    /// <summary>Cache de shaders du pilote : place occupée et conseil (le réglage de taille, lui, n'est pas lu).</summary>
    public static IReadOnlyList<DiagCheck> ShaderCache(ShaderCacheData? c)
    {
        if (c is null) return [];
        var free = c.FreeBytes is { } f ? $" ({Format.Bytes(f)} libres)" : "";
        var value = $"{Format.Bytes(c.Bytes)} utilisés sur {c.Drive}{free}";
        const string reset = " Le pilote vide ce cache à chaque mise à jour : la première partie qui suit peut saccader le temps de le reconstruire, c'est normal.";
        if (c.Vendor == "NVIDIA")
        {
            var room = c.FreeBytes is < 15L * 1024 * 1024 * 1024
                ? $" Le disque {c.Drive} a peu de place : garde plutôt la taille par défaut."
                : " Si tu as de la place, règle « Taille du cache du shader » sur 10 Go (Panneau de configuration NVIDIA → Gérer les paramètres 3D) : " +
                  "moins de shaders recompilés, donc moins de saccades au début des parties dans les jeux concernés.";
            return [new("Cache de shaders NVIDIA", DiagStatus.Info, value,
                "Le pilote garde les shaders déjà compilés pour ne pas les recompiler à chaque partie." + room + reset +
                " Unpark ne lit pas ce réglage, il donne seulement la place occupée.")];
        }
        return [new("Cache de shaders AMD", DiagStatus.Info, value,
            "Le pilote garde les shaders déjà compilés pour ne pas les recompiler à chaque partie. Vérifie que « Cache de shader » est activé dans " +
            "AMD Software → Jeux → Graphiques (« Optimisé AMD » ou « Activé »)." + reset)];
    }

    /// <summary>Réglages de Windows utiles en jeu : jeux en fenêtré, Game Bar, souris, Ne pas déranger, overlays, indexation.</summary>
    public static IReadOnlyList<DiagCheck> GamingWindows(WindowsData? w)
    {
        if (w is null) return [];
        var checks = new List<DiagCheck>();
        if (w.WindowedOptimizationsForcedOff)
            checks.Add(new DiagCheck("Optimisations pour les jeux en fenêtré", DiagStatus.Orange, "Désactivées (choix enregistré)",
                "Elles ont été coupées dans Paramètres ou par un autre outil : les jeux DirectX 10/11 en fenêtré sans bordure gardent l'ancienne " +
                "présentation, avec une latence plus haute. « Remettre par défaut » retire ce choix (Windows reprend sa valeur) ; « Tout annuler » le remet.")
                { Action = new RestoreDefaultAction(WindowsDefaults.WindowedGamesId) });
        else if (w.WindowedOptimizations is { } windowed)
            checks.Add(windowed
                ? new("Optimisations pour les jeux en fenêtré", DiagStatus.Green, "Activées",
                    "Jeux DirectX 10/11 en fenêtré sans bordure : présentation moderne (« flip »), latence plus basse, Auto HDR et VRR en fenêtré.")
                : new("Optimisations pour les jeux en fenêtré", DiagStatus.Orange, "Désactivées",
                    "Les jeux DirectX 10/11 en fenêtré sans bordure gardent l'ancienne présentation : latence plus haute. Réglage officiel de Windows 11, annulable.",
                    DiagFix.Gaming));

        if (w.GameBarCaptures is { } captures)
            checks.Add(w.GameBarBackgroundRecording == true
                ? new DiagCheck("Captures de la Xbox Game Bar", DiagStatus.Orange, "Enregistrement en arrière-plan actif",
                    "La Game Bar enregistre en continu les dernières minutes de jeu : quelques % de FPS et des écritures sur le disque en plus. " +
                    "Désactive-le si tu ne t'en sers pas (« Tout annuler » le réactive).", DiagFix.Gaming)
                    { Action = new RestoreDefaultAction(WindowsDefaults.GameBarId, "Couper l'enregistrement", "Enregistrement en arrière-plan coupé") }
                : captures
                    ? new("Captures de la Xbox Game Bar", DiagStatus.Info, "À la demande seulement",
                        "Pas d'enregistrement en arrière-plan : les captures ne se font que quand tu les demandes (Win+Alt+R). Tu peux aussi les couper complètement.",
                        DiagFix.Gaming)
                    : new("Captures de la Xbox Game Bar", DiagStatus.Green, "Désactivées", "La Game Bar n'enregistre rien."));

        if (w.MouseAcceleration is { } accel)
            checks.Add(accel
                ? new("Accélération de la souris", DiagStatus.Info, "Activée",
                    "« Améliorer la précision du pointeur » fait varier la distance parcourue selon la vitesse du geste : visée moins régulière. " +
                    "Optionnel, aucun effet sur les FPS.", DiagFix.Gaming)
                : new("Accélération de la souris", DiagStatus.Green, "Désactivée", "Le curseur parcourt toujours la même distance pour le même geste."));
        checks.Add(MousePollingPending());

        if (w.WindowsBuild >= 22000)
            checks.Add(new("Ne pas déranger pendant les jeux", DiagStatus.Info, "À vérifier dans Paramètres",
                "Windows 11 peut activer « Ne pas déranger » tout seul pendant les jeux : Paramètres → Système → Notifications → Activer automatiquement " +
                "Ne pas déranger → « Lors de l'exécution d'un jeu ». Windows ne documente pas ce choix : Unpark ne peut ni le lire ni le changer de façon sûre. " +
                "Le Mode Jeu bloque aussi les notifications pendant la partie.", DiagFix.NotificationSettings));

        if (w.BackgroundApps is { } apps)
            checks.Add(apps.Count > 0
                ? new("Overlays et programmes en fond", DiagStatus.Info, string.Join(", ", apps.Select(a => a.Label)),
                    "Leur effet dépend du jeu : souvent nul, parfois des saccades. Si tu en constates : " +
                    string.Join(" ; ", apps.Select(a => $"{a.Label} : {a.Advice}")) + ". Unpark ne modifie pas leurs réglages.")
                : new("Overlays et programmes en fond", DiagStatus.Green, "Aucun connu en cours", "Aucun overlay ni logiciel lourd connu ne tourne en ce moment."));

        if (w.IndexedGameFolders is { } indexed)
            checks.Add(indexed.Count > 0
                ? new("Indexation des dossiers de jeux", DiagStatus.Info, string.Join(", ", indexed),
                    "La Recherche Windows analyse ces dossiers de jeux. Effet faible ou nul : elle se met en retrait quand le PC est utilisé. " +
                    "Rien à faire.")
                : new("Indexation des dossiers de jeux", DiagStatus.Green, "Non indexés", "La Recherche Windows n'analyse pas les dossiers de jeux."));
        return checks;
    }

    /// <summary>Arrêt du PC : démarrage rapide et veille prolongée (information, aucun effet sur les FPS).</summary>
    public static IReadOnlyList<DiagCheck> Shutdown(WindowsData? w)
    {
        if (w?.FastStartup is not { } fast || w.Hibernation is not { } hibernation) return [];
        const string title = "Arrêt du PC";
        var file = w.HiberfilBytes is long bytes && bytes > 0 ? $" (hiberfil.sys : {Format.Bytes(bytes)})" : "";
        if (fast)
            return [new(title, DiagStatus.Info, "Démarrage rapide actif" + file,
                "« Arrêter » ne ferme pas complètement Windows : il met son cœur en veille prolongée et le reprend au démarrage suivant. " +
                "« Vrai arrêt du PC » (Réglages manuels → Alimentation) le rend complet : démarrage propre, utile après une mise à jour de pilote" +
                (w.IsLaptop ? "." : ", et sur un PC fixe hiberfil.sys est supprimé.") + " Aucun effet sur les FPS ; annulable.", DiagFix.Gaming)];
        return [new(title, DiagStatus.Green, hibernation ? "Arrêt complet (veille prolongée disponible)" + file : "Arrêt complet (veille prolongée désactivée)",
            "« Arrêter » éteint vraiment Windows : chaque démarrage repart de zéro.")];
    }

    /// <summary>Résumé de la confidentialité (vie privée, sans effet sur les FPS) : simple information, jamais orange.</summary>
    public static IReadOnlyList<DiagCheck> Privacy(WindowsData? w)
    {
        if (w?.PrivacyApplied is not { } applied || w.PrivacyTotal is not { } total) return [];
        var home = w.WindowsEdition?.StartsWith("Core", StringComparison.OrdinalIgnoreCase) == true
            ? " Windows Famille : les données de diagnostic obligatoires restent toujours envoyées, c'est le minimum de cette édition."
            : "";
        // v1.4.4 : réglages recommandés en place et optionnels disponibles (ancien format pour un diagnostic enregistré avant).
        var value = w.PrivacyRecommendedApplied is { } rec && w.PrivacyRecommendedTotal is { } recTotal && w.PrivacyOptionalAvailable is { } optional
            ? $"{rec} réglage(s) recommandé(s) en place, {optional} optionnel(s) disponible(s)" + (rec < recTotal ? $" ({recTotal - rec} recommandé(s) pas encore appliqué(s))" : "")
            : $"{applied} réglage(s) sur {total} en place";
        return [new("Confidentialité", DiagStatus.Info, value,
            "Réglages de vie privée de Paramètres → Confidentialité et sécurité (identifiant de publicité, données de diagnostic facultatives, " +
            "historique des activités, autorisations des applis…). Aucun effet sur les FPS. Page Réglages manuels → Confidentialité pour les voir et les changer, " +
            "chacun annulable." + home, DiagFix.Privacy)];
    }

    /// <summary>
    /// Modifications déconseillées faites par un autre optimiseur ou un Windows modifié (jamais par Unpark) : une ligne orange par
    /// modification, avec « Remettre par défaut ». Aucune : une ligne verte.
    /// </summary>
    public static IReadOnlyList<DiagCheck> ForeignChanges(WindowsData? w)
    {
        if (w?.ChangedDefaults is not { } changed) return [];
        // Réglages sans effet mesurable (Nagle…) : simple information grise, jamais comptée comme un problème.
        var lines = changed.Select(c => WindowsDefaults.Find(c.Id) is { } d
                ? new DiagCheck(d.Title, d.NoEffect ? DiagStatus.Info : DiagStatus.Orange, c.Value, d.Explanation) { Action = new RestoreDefaultAction(d.Id) }
                : null)
            .OfType<DiagCheck>().ToList();
        if (lines.All(l => l.Status == DiagStatus.Info))
            lines.Insert(0, new("Réglages système de Windows", DiagStatus.Green, "Valeurs de Windows",
                "Aucune modification déconseillée d'un autre outil : services de diagnostic, d'impression, de préchargement des applis, de gestion radio " +
                "et de recherche actifs, Prefetch et maintenance automatique actifs, priorités du planificateur multimédia et délais d'arrêt de Windows."));
        return lines;
    }

    // ---------- Réseau ----------

    public static IReadOnlyList<DiagCheck> Network(NetworkData? n, DateTime? now = null)
    {
        if (n is null) return [];
        if (n.Sent > 0 && n.Received == 0)
            return [new("Connexion", DiagStatus.Red, $"Aucune réponse de {n.Target}", "Pas de réponse : pas de connexion Internet, ou le ping est bloqué par un pare-feu.")];

        var checks = new List<DiagCheck>();
        if (ConnectionType(n) is { } type) checks.Add(type);
        var loss = n.Sent == 0 ? 0 : 100.0 * (n.Sent - n.Received) / n.Sent;
        if (n.Sent > 0) checks.Add(loss > 2
            ? new("Perte de paquets", DiagStatus.Red, $"{loss:0.#} %", "Des paquets se perdent : téléportations et coupures en jeu. Essaie en câble Ethernet ; si ça continue, contacte ton fournisseur.")
            : loss > 0
                ? new("Perte de paquets", DiagStatus.Orange, $"{loss:0.#} %", "Quelques pertes : surveille, surtout en Wi-Fi.")
                : new("Perte de paquets", DiagStatus.Green, "0 %", "Aucune perte."));

        if (n.AverageMs is { } ping)
            checks.Add(ping > 80
                ? new($"Ping ({n.Target})", DiagStatus.Red, $"{ping:0} ms", "Latence élevée vers Internet : en jeu, ça dépend surtout du serveur choisi. Vérifie qu'aucun téléchargement ne tourne.")
                : ping > 40
                    ? new($"Ping ({n.Target})", DiagStatus.Orange, $"{ping:0} ms", "Latence moyenne.")
                    : new($"Ping ({n.Target})", DiagStatus.Green, $"{ping:0} ms", "Bonne latence."));

        if (n.JitterMs is { } jitter)
            checks.Add(jitter > 15
                ? new("Gigue (stabilité du ping)", DiagStatus.Red, $"{jitter:0} ms", "Le ping varie beaucoup : sensation de lag irrégulier. Souvent le Wi-Fi ou un téléchargement en cours.")
                : jitter > 5
                    ? new("Gigue (stabilité du ping)", DiagStatus.Orange, $"{jitter:0} ms", "Ping un peu irrégulier.")
                    : new("Gigue (stabilité du ping)", DiagStatus.Green, $"{jitter:0} ms", "Ping stable."));

        if (GameServers(n.GameServers) is { } servers) checks.Add(servers);

        if (n.IsWifi)
        {
            checks.Add(n.GatewayAverageMs is > 10
                ? new("Wi-Fi", DiagStatus.Orange, $"{n.GatewayAverageMs:0} ms jusqu'à la box", "Le Wi-Fi ajoute de la latence avant même Internet. Un câble Ethernet donne un ping plus bas et plus stable.")
                : new("Wi-Fi", DiagStatus.Info, n.GatewayAverageMs is { } g ? $"{g:0} ms jusqu'à la box" : "Connecté en Wi-Fi", "En Wi-Fi : un câble Ethernet reste plus stable pour jouer."));
            if (n.Wifi is { } w) checks.AddRange(Wifi(w));
            if (n.WifiTuning is { Count: > 0 } tuning)
                checks.Add(new("Réglages Wi-Fi de la carte", DiagStatus.Info, string.Join(" · ", tuning),
                    "La carte peut chercher moins souvent une autre borne (moins de petites coupures) et préférer la bande 5 GHz. Utile si ton PC ne bouge pas " +
                    "et capte bien le 5 GHz. Réglage officiel de la carte, annulable.", DiagFix.Gaming));
        }

        if (n.Adapter is { Kind: NetKind.Ethernet, LinkSpeedBps: > 0 and < 1_000_000_000 } eth)
            checks.Add(new("Vitesse de la liaison Ethernet", DiagStatus.Orange, Format.BitRate(eth.LinkSpeedBps),
                "La carte s'est connectée en dessous de 1 Gb/s : souvent un câble abîmé, trop ancien (catégorie 5 ou moins) ou mal enfoncé, " +
                "ou un port limité sur la box ou le switch. Peu d'effet sur le ping, mais le débit est plafonné."));

        // v1.7.0 : plus de ligne « Économies d'énergie de la carte réseau » : les couper n'a aucun effet mesurable sur le ping
        // (réveil en microsecondes, ping en millisecondes). Le réglage est retiré, gardé seulement pour annuler.

        if (n.DeliveryOptimization is { } dop) checks.Add(DeliveryOptimization(dop));
        if (NetworkPrograms(n.TopProcesses) is { } programs) checks.Add(programs);
        checks.AddRange(Virtuals(n.VirtualAdapters));
        if (n.Adapter is { } adapter && NetworkDriver(adapter, now ?? DateTime.Now) is { } driver) checks.Add(driver);
        checks.Add(BufferbloatPending());
        return checks;
    }

    private static DiagCheck? ConnectionType(NetworkData n)
    {
        if (n.Adapter is not { } a) return null;
        var speed = a.LinkSpeedBps > 0 ? $" — {Format.BitRate(a.LinkSpeedBps)}" : "";
        return a.Kind switch
        {
            NetKind.Ethernet => new("Type de connexion", DiagStatus.Green, $"Ethernet (câble){speed}", $"Connexion filaire ({a.Description}) : le plus stable pour jouer."),
            NetKind.Wifi => new("Type de connexion", DiagStatus.Info,
                n.Wifi is { } w ? $"Wi-Fi {NetworkRules.BandText(w.Band)}{speed}" : $"Wi-Fi{speed}",
                $"Connexion sans fil ({a.Description}). Un câble Ethernet reste plus stable si c'est possible."),
            _ => new("Type de connexion", DiagStatus.Info, a.Description, "Connexion ni Ethernet ni Wi-Fi (partage de connexion USB, carte cellulaire…)."),
        };
    }

    public static IReadOnlyList<DiagCheck> Wifi(WifiLink w)
    {
        var checks = new List<DiagCheck>();
        var dbm = w.RssiDbm ?? NetworkRules.QualityToDbm(w.SignalPercent);
        var value = w.RssiDbm is { } r ? $"{w.SignalPercent} % ({r} dBm)" : $"{w.SignalPercent} %";
        checks.Add(dbm >= -60
            ? new("Signal Wi-Fi", DiagStatus.Green, value, "Bon signal.")
            : dbm >= -70
                ? new("Signal Wi-Fi", DiagStatus.Orange, value, "Signal moyen : le débit baisse et le ping peut varier. Rapproche le PC de la box, ou évite les murs et les meubles entre les deux.")
                : new("Signal Wi-Fi", DiagStatus.Red, value, "Signal faible : pertes et variations de ping probables. Rapproche le PC de la box, ajoute un répéteur ou un point d'accès, ou passe en câble Ethernet."));
        var channel = w.Channel > 0 ? $" (canal {w.Channel})" : "";
        checks.Add(w.Band switch
        {
            WifiBand.Ghz24 => new("Bande Wi-Fi", DiagStatus.Orange, "2,4 GHz" + channel,
                "Bande plus encombrée (voisins, Bluetooth, micro-ondes) : ping souvent moins stable. Le 5 GHz est préférable si tu le captes bien " +
                "(même nom de réseau ou réseau « 5G » de la box).", DiagFix.Gaming),
            WifiBand.Ghz5 => new("Bande Wi-Fi", DiagStatus.Green, "5 GHz" + channel, "Bande moins encombrée que le 2,4 GHz."),
            WifiBand.Ghz6 => new("Bande Wi-Fi", DiagStatus.Green, "6 GHz" + channel, "Bande la moins encombrée (Wi-Fi 6E ou 7)."),
            _ => new("Bande Wi-Fi", DiagStatus.Info, "Inconnue" + channel, "La bande n'a pas pu être lue."),
        });
        return checks;
    }

    public static DiagCheck? GameServers(IReadOnlyList<ServerPing>? servers)
    {
        if (servers is not { Count: > 0 }) return null;
        const string title = "Ping vers les serveurs de jeu (Europe)";
        const string what = "Temps d'ouverture d'une connexion vers des centres de données d'Amazon Web Services, utilisés par de nombreux jeux en ligne. " +
                            "En jeu, le ping dépend du serveur que le jeu choisit.";
        var reached = servers.Where(s => s.Ms is not null).ToList();
        if (reached.Count == 0) return new(title, DiagStatus.Info, "Injoignables", "Aucun centre de données n'a répondu (pare-feu ou réseau d'entreprise ?).");
        var value = string.Join(" · ", servers.Select(s => s.Ms is { } ms ? $"{s.Label} {ms:0} ms" : $"{s.Label} —"));
        var best = reached.Min(s => s.Ms!.Value);
        return best <= 35 ? new(title, DiagStatus.Green, value, what)
            : best <= 70 ? new(title, DiagStatus.Orange, value, what + " Le plus proche répond en plus de 35 ms : vérifie qu'aucun téléchargement ne tourne, ou essaie en câble.")
            : new(title, DiagStatus.Red, value, what + " Même le plus proche répond lentement : connexion chargée, Wi-Fi faible, VPN, ou souci chez le fournisseur.");
    }

    public static DiagCheck DeliveryOptimization(DeliveryOptimizationState d)
    {
        const string title = "Envoi des mises à jour à d'autres PC";
        var sent = d.UploadedThisMonthBytes is { } b ? $", {Format.Bytes(b)} envoyés ce mois-ci" : "";
        if (d.PolicyMode is { } policy && Unpark.Core.Network.DeliveryOptimizationSetting.IsNoPeering(policy))
            return new(title, DiagStatus.Green, "Désactivé" + sent, "Windows ne partage pas ses mises à jour avec d'autres PC.");
        if (d.PolicyMode is not null)
            return new(title, DiagStatus.Info, "Imposé par une stratégie" + sent, "Réglé par une stratégie de groupe (PC d'entreprise ou d'école) : Unpark n'y touche pas.");
        if (d.SettingsMode == 0)
            return new(title, DiagStatus.Green, "Désactivé dans Paramètres" + sent, "Windows ne partage pas ses mises à jour avec d'autres PC.");
        // v1.4.5 : « PC sur Internet » (Windows : « PC de mon réseau local »).
        if (d.SettingsMode == DeliveryOptimizationLanSetting.Internet)
            return new DiagCheck(title, DiagStatus.Orange, "Activé avec des PC sur Internet" + sent,
                "Windows envoie des morceaux de ses mises à jour à des inconnus sur Internet : ta connexion montante peut être occupée pendant une partie. " +
                "Par défaut, Windows ne partage qu'avec les PC de ton réseau local. Redémarrage nécessaire ; « Tout annuler » remet l'ancien choix.")
                { Action = new RestoreDefaultAction(WindowsDefaults.DeliveryInternetId, "Repasser sur réseau local", "PC de mon réseau local") };
        if (d.UploadedThisMonthBytes is > 100L * 1024 * 1024)
            return new(title, DiagStatus.Orange, "Activé" + sent,
                "Windows envoie des morceaux de ses mises à jour à d'autres PC (Optimisation de la distribution). Il limite cet envoi, mais il peut occuper " +
                "ta connexion montante pendant une partie. Désactivable sans perdre les mises à jour.", DiagFix.Gaming);
        return new(title, DiagStatus.Info, "Activé" + sent,
            "Windows peut envoyer des morceaux de ses mises à jour à d'autres PC (Optimisation de la distribution). Peu d'envois ce mois-ci ; " +
            "désactivable sans perdre les mises à jour.", DiagFix.Gaming);
    }

    /// <summary>Programmes qui utilisent le réseau pendant la mesure (au moins 50 Ko/s) ; orange à partir d'environ 4 Mb/s.</summary>
    public static DiagCheck? NetworkPrograms(IReadOnlyList<ProcessNetUsage>? top)
    {
        if (top is null) return null;
        const string title = "Programmes qui utilisent le réseau";
        var busy = top.Where(p => p.BytesPerSecond >= 50 * 1024).Take(3).ToList();
        if (busy.Count == 0) return new(title, DiagStatus.Green, "Rien de notable pendant la mesure", "Aucun programme ne charge la connexion pendant que tu ne fais rien.");
        var value = string.Join(", ", busy.Select(p => $"{p.Name} {Format.BitRate((long)(p.BytesPerSecond * 8))}"));
        return busy[0].BytesPerSecond >= 500 * 1024
            ? new(title, DiagStatus.Orange, value,
                "Un programme télécharge ou envoie beaucoup pendant que tu ne fais rien (Steam, OneDrive, navigateur, logiciel de partage…). " +
                "Ça fait grimper le ping en jeu : mets-le en pause pendant que tu joues.")
            : new(title, DiagStatus.Info, value, "Un peu d'activité réseau en fond, sans gravité.");
    }

    public static IEnumerable<DiagCheck> Virtuals(IReadOnlyList<VirtualAdapter>? virtuals)
    {
        if (virtuals is not { Count: > 0 }) yield break;
        var vpn = virtuals.FirstOrDefault(v => v.IsVpn && v.CarriesInternet);
        if (vpn is not null)
            yield return new("VPN actif", DiagStatus.Orange, vpn.Description.Length > 0 ? vpn.Description : vpn.Name,
                "Ton trafic Internet passe par un VPN : le ping dépend alors du serveur VPN, souvent plus haut. Coupe-le pour jouer si tu n'en as pas besoin.");
        var others = virtuals.Where(v => v != vpn).Select(v => v.Description.Length > 0 ? v.Description : v.Name).Distinct().ToList();
        if (others.Count > 0)
            yield return new("Cartes réseau virtuelles connectées", DiagStatus.Info, string.Join(", ", others),
                "VPN en veille, machines virtuelles (Hyper-V, WSL, VirtualBox…) ou réseaux privés (ZeroTier, Tailscale…). En général sans effet sur le jeu " +
                "tant que le trafic Internet ne passe pas par eux.");
    }

    public static DiagCheck? NetworkDriver(NetAdapterInfo a, DateTime now)
    {
        if (a.DriverDate is not { } date) return null;
        var value = $"{a.Description} — pilote {a.DriverVersion} du {date:dd/MM/yyyy}";
        var months = (now - date).TotalDays / 30.4;
        var intel = a.Description.Contains("Intel", StringComparison.OrdinalIgnoreCase);
        return months > 24
            ? new DiagCheck("Pilote réseau", DiagStatus.Orange, value,
                "Pilote de plus de 2 ans : une version récente (site du fabricant de la carte mère ou de la carte réseau : Intel, Realtek, Killer…) " +
                "corrige souvent des bugs de connexion." + (intel ? " « Mettre à jour » ouvre la page officielle Intel : Unpark n'installe rien." : ""))
            {
                Action = intel ? new DriverPageAction("Intel", DriverPages.Intel) : null,
            }
            : new DiagCheck("Pilote réseau", DiagStatus.Green, value, "Pilote de moins de 2 ans.");
    }

    // ---------- Pilote chipset AMD ----------

    /// <summary>
    /// Ryzen de bureau : pilote chipset d'AMD absent (orange), ou pilote 3D V-Cache absent sur un X3D à deux CCD (rouge). Rien sur Intel,
    /// rien sur un portable (pilotes fournis par le fabricant du PC).
    /// </summary>
    public static IReadOnlyList<DiagCheck> AmdChipsetCheck(BoardData? board, Unpark.Core.Hardware.AmdChipsetData? amd, bool isLaptop)
    {
        if (board is null || amd is null || isLaptop || !Unpark.Core.Hardware.AmdChipset.IsDesktopRyzen(board.CpuName)) return [];
        const string title = "Pilote chipset AMD";
        const string how = "Télécharge « AMD Chipset Software » sur amd.com (Pilotes et assistance → Chipsets → ton chipset), installe-le puis redémarre.";
        var dual = Unpark.Core.Hardware.AmdChipset.IsDualCcdX3D(board.CpuName);
        var version = amd.Version is { Length: > 0 } v ? $" (version {v})" : ""; // « version » : jamais pris pour une IP par ShareScrubber
        if (dual && !amd.VCacheDriver)
            return [new DiagCheck(title, DiagStatus.Red, amd.Installed ? "Pilote 3D V-Cache absent" + version : "Non installé",
                $"Ton {board.CpuName.Trim()} a deux groupes de cœurs, dont un seul a le cache 3D. Sans le pilote « AMD 3D V-Cache Performance Optimizer » " +
                "(installé avec le pilote chipset), Windows ne sait pas qu'il faut envoyer les jeux sur ce groupe : certains jeux perdent nettement des FPS. " +
                how + " Garde aussi le Mode Jeu activé et la Xbox Game Bar à jour : le pilote s'en sert pour reconnaître les jeux.")
            { Action = new DriverPageAction("AMD", AmdChipsetPage) }];
        if (!amd.Installed && !amd.VCacheDriver)
            return [new DiagCheck(title, DiagStatus.Orange, "Non installé",
                "Windows Update installe des pilotes de base, mais le paquet d'AMD apporte la gestion d'énergie prévue pour les Ryzen " +
                "(réveil des cœurs, réglages des Ryzen récents) et des correctifs. " + how)
            { Action = new DriverPageAction("AMD", AmdChipsetPage) }];
        return [new DiagCheck(title, DiagStatus.Green, "Installé" + version,
            dual ? "Pilote chipset et pilote 3D V-Cache présents : les jeux sont envoyés sur le groupe de cœurs qui a le cache 3D (Mode Jeu activé)."
                 : "Pilote chipset d'AMD présent.")];
    }

    /// <summary>Page officielle des pilotes chipset d'AMD.</summary>
    public const string AmdChipsetPage = "https://www.amd.com/fr/support/download/drivers.html";

    // ---------- Taux d'interrogation de la souris ----------

    public const string MousePollingTitle = "Taux d'interrogation de la souris";

    /// <summary>Ligne « pas encore testé », avec le bouton qui lance le test (3 s de mouvements).</summary>
    public static DiagCheck MousePollingPending() =>
        new(MousePollingTitle, DiagStatus.Info, "Pas encore testé",
            "Combien de fois par seconde la souris envoie sa position. Test de 3 secondes : bouge la souris vite, en cercles.")
        { Action = new MousePollingTestAction() };

    /// <summary>Résultat du test : vert à partir de 500 Hz, simple information en dessous.</summary>
    public static DiagCheck MousePolling(MousePollingResult r)
    {
        if (r.Hz is not { } hz)
            return new(MousePollingTitle, DiagStatus.Info, "Pas assez de mouvements",
                "Pas assez de positions reçues pour mesurer. Refais le test en bougeant la souris vite et sans t'arrêter pendant 3 secondes.")
            { Action = new MousePollingTestAction() };
        var value = $"{hz} Hz";
        return hz >= 500
            ? new DiagCheck(MousePollingTitle, DiagStatus.Green, value, $"La souris envoie sa position {hz} fois par seconde : assez pour jouer.")
                { Action = new MousePollingTestAction() }
            : new DiagCheck(MousePollingTitle, DiagStatus.Info, value,
                $"La souris envoie sa position {hz} fois par seconde, soit toutes les {1000.0 / hz:0.#} ms. Si elle le permet, choisis 1000 Hz dans son " +
                "logiciel (ou avec le bouton sous la souris) : le curseur suit le geste de plus près. Certaines souris ne montent pas plus haut.")
                { Action = new MousePollingTestAction() };
    }

    // ---------- Ping sous charge (bufferbloat) ----------

    public const string BufferbloatTitle = "Ping sous charge (bufferbloat)";

    /// <summary>Ligne « pas encore testé », avec le bouton qui lance le test.</summary>
    public static DiagCheck BufferbloatPending() =>
        new(BufferbloatTitle, DiagStatus.Info, "Pas encore testé",
            "Mesure combien ton ping monte quand la connexion est pleine (téléchargement, puis envoi). Environ 25 secondes ; " +
            "transfère beaucoup de données (jusqu'à 1 à 2 Go sur une fibre rapide).")
        { Action = new BufferbloatTestAction() };

    /// <summary>Conseil QoS pour les box françaises, quand le ping monte trop sous charge.</summary>
    public const string QosAdvice =
        "Active la QoS (ou la « priorité jeu ») de ta box si elle en a une : ouvre son interface (Freebox : mafreebox.freebox.fr ; Livebox et box SFR : 192.168.1.1 ; " +
        "Bbox : mabbox.bytel.fr) et cherche « QoS », « priorité » ou « mode jeu ». Toutes les box ne le proposent pas. Sinon, évite les gros téléchargements " +
        "et envois (mises à jour, vidéos, sauvegarde en ligne) pendant les parties.";

    public static DiagCheck Bufferbloat(BufferbloatResult r)
    {
        var parts = new List<string> { $"repos {r.IdleMs:0} ms" };
        if (r.DownloadMs is { } d) parts.Add($"téléchargement {d:0} ms");
        if (r.UploadMs is { } u) parts.Add($"envoi {u:0} ms");
        var rate = $"débit ≈ {r.DownloadMbps:0} / {r.UploadMbps:0} Mb/s";
        if (r.WorstIncreaseMs is not { } inc)
            return new(BufferbloatTitle, DiagStatus.Info, string.Join(", ", parts), "Pas de mesure sous charge : le serveur de test n'a pas répondu.");
        var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        var quality = new List<string>();
        if (r.LoadJitterMs is { } j) quality.Add($"gigue {j.ToString("0.#", fr)} ms");
        if (r.LoadLossPercent is { } l) quality.Add($"pertes {l.ToString("0.#", fr)} %");
        var value = $"+{inc:0} ms sous charge ({string.Join(", ", parts)})" + (quality.Count > 0 ? $" — {string.Join(", ", quality)}" : "") + $" — {rate}";
        return inc <= 30
            ? new(BufferbloatTitle, DiagStatus.Green, value, "Bon : le ping reste stable même quand la connexion est pleine.")
            : inc <= 100
                ? new(BufferbloatTitle, DiagStatus.Orange, value, "Le ping monte quand la connexion est chargée (quelqu'un qui télécharge ou regarde une vidéo). " + QosAdvice)
                : new(BufferbloatTitle, DiagStatus.Red, value, "Le ping grimpe fortement dès que la connexion est chargée : lag garanti si quelqu'un télécharge pendant ta partie. " + QosAdvice);
    }

    // ---------- Rapport ----------

    /// <summary>Texte du rapport (même format que « Copier le rapport »), anonymisé sans connaître le PC : pour les tests et les rapports enregistrés.</summary>
    public static string Report(DiagnosticData data, IReadOnlyList<DiagSection> sections) =>
        Sharing.ShareReportBuilder.ToText(Sharing.ShareReportBuilder.Build(data, sections, null, new Sharing.ShareScrubber(null, null), AppInfo.DisplayVersion));
}
