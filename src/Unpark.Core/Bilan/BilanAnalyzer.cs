using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Power;

namespace Unpark.Core.Bilan;

/// <summary>
/// Analyse du Bilan du PC : fonctions pures, testées. Lecture seule ; « Corriger » n'est proposé que pour ce qu'Unpark sait faire
/// sans risque et annuler (fréquence de l'écran, Mode Jeu, planification GPU). Tout le reste : « Comment faire ».
/// </summary>
public static class BilanAnalyzer
{
    public const string RefreshTitle = "Taux de rafraîchissement";
    public const string RamTitle = "Vitesse de la RAM";
    public const string DriverTitle = "Pilote graphique";
    public const string GamesTitle = "Emplacement des jeux";
    public const string SpaceTitle = "Espace libre";
    public const string StartupTitle = "Applis au démarrage";
    public const string GameModeTitle = "Mode Jeu";
    public const string HagsTitle = "Planification GPU";
    public const string VrrTitle = "Fréquence variable (VRR)";

    /// <summary>Lignes affichées « Vérification… » pendant le scan, dans l'ordre de l'écran.</summary>
    public static IReadOnlyList<string> Titles { get; } =
        [RefreshTitle, RamTitle, DriverTitle, GamesTitle, SpaceTitle, StartupTitle, GameModeTitle, HagsTitle, VrrTitle];

    public const string NotVerifiable = "Non vérifiable";

    /// <summary>Seuil d'espace libre du disque système.</summary>
    public const double MinFreeShare = 0.15;

    /// <summary>Âge (en mois) au-delà duquel le pilote graphique est signalé.</summary>
    public const double DriverMaxMonths = 6;

    public const string LaptopDriverAdvice = "Sur portable, prends de préférence le pilote du site du fabricant du PC.";

    public static IReadOnlyList<BilanCheck> Analyze(BilanData d, DateTime now)
    {
        var checks = new List<BilanCheck>();
        checks.AddRange(RefreshRate(d.Displays));
        checks.Add(RamSpeed(d.Ram, d.Board, d.IsLaptop));
        checks.AddRange(Drivers(d.Gpus, d.IsLaptop, now));
        checks.Add(GamesOnHdd(d.Games, d.Disks));
        checks.Add(FreeSpace(d.Volumes, d.SystemDrive));
        checks.Add(Startup(d.Startup));
        checks.Add(GameMode(d.GameMode));
        checks.Add(Hags(d.Hags, d.Gpus));
        checks.Add(Vrr(d.VariableRefreshRate));
        return checks;
    }

    /// <summary>« 3 points à regarder », « 1 point à regarder », « Ton PC est bien réglé ».</summary>
    public static string Summary(IReadOnlyList<BilanCheck> checks) => Summary(checks.Count(c => c.Status == BilanStatus.Warn));

    public static string Summary(int warn) =>
        warn switch
        {
            0 => "Ton PC est bien réglé",
            1 => "1 point à regarder",
            _ => $"{warn} points à regarder",
        };

    /// <summary>Ligne repliable qui regroupe les ✅ : « 1 point OK », « 6 points OK ».</summary>
    public static string OkSummary(int ok) => ok == 1 ? "1 point OK" : $"{ok} points OK";

    public const string FooterText = "Le Bilan ne modifie rien. Pour aller plus loin : Diagnostic.";

    /// <summary>« 2 vérifications impossibles sur ce PC », ou null.</summary>
    public static string? UnknownSummary(IReadOnlyList<BilanCheck> checks)
    {
        var unknown = checks.Count(c => c.Status == BilanStatus.Unknown);
        return unknown switch
        {
            0 => null,
            1 => "1 vérification impossible sur ce PC",
            _ => $"{unknown} vérifications impossibles sur ce PC",
        };
    }

    private static BilanCheck Unknown(string title, string why) => new(title, BilanStatus.Unknown, NotVerifiable, why);

    // ---------- 1. Taux de rafraîchissement ----------

    public static IReadOnlyList<BilanCheck> RefreshRate(IReadOnlyList<DisplayData>? displays)
    {
        if (displays is null || displays.Count == 0)
            return [Unknown(RefreshTitle, "Windows n'a pas donné la fréquence de l'écran.")];
        return displays.Select(s =>
        {
            var title = displays.Count > 1 ? $"{RefreshTitle} ({s.Name})" : RefreshTitle;
            if (s.CurrentHz <= 0 || s.MaxHz <= 0) return Unknown(title, "Windows n'a pas donné la fréquence de cet écran.");
            if (s.MaxHz <= s.CurrentHz + 1)
                return new BilanCheck(title, BilanStatus.Ok, $"{s.CurrentHz} Hz (le maximum)", "L'écran est réglé à sa fréquence maximale.");
            var value = $"{s.CurrentHz} Hz, ton écran va jusqu'à {s.MaxHz} Hz";
            if (s.DeviceName.Length == 0)
                return new BilanCheck(title, BilanStatus.Warn, value,
                    $"Ton écran peut afficher {s.MaxHz} images par seconde, mais Windows est réglé à {s.CurrentHz} Hz.")
                {
                    HowTo = new BilanHowTo(
                        "Paramètres → Système → Affichage → Affichage avancé → « Choisir une fréquence d'actualisation » → prends la plus haute.",
                        HowToTarget.WindowsSettings, "Ouvrir les paramètres d'affichage", "ms-settings:display-advanced"),
                };
            return new BilanCheck(title, BilanStatus.Warn, value,
                $"Ton écran peut afficher {s.MaxHz} images par seconde, mais Windows est réglé à {s.CurrentHz} Hz. « Corriger » le passe à {s.MaxHz} Hz : " +
                $"tu devras confirmer, sinon il revient tout seul à {s.CurrentHz} Hz après 15 secondes (par exemple si l'écran devient noir).")
            {
                Fix = new RefreshRateFix(new RefreshRateAction(s.DeviceName, s.Name, s.Width, s.Height, s.CurrentHz, s.MaxHz)),
            };
        }).ToList();
    }

    // ---------- 2. Vitesse de la RAM ----------

    public static BilanCheck RamSpeed(RamData? ram, BoardData? board, bool? isLaptop)
    {
        var modules = ram?.Modules.Where(m => m.CapacityBytes > 0).ToList() ?? [];
        if (modules.Count == 0) return Unknown(RamTitle, "Windows ne donne pas la vitesse de la mémoire.");
        var configured = modules.Where(m => m.ConfiguredMts > 0).Select(m => m.ConfiguredMts).DefaultIfEmpty(0).Min();
        if (configured == 0) return Unknown(RamTitle, "Windows ne donne pas la vitesse actuelle de la mémoire.");
        var rated = Math.Max(modules.Select(m => m.RatedMts).DefaultIfEmpty(0).Max(),
            modules.Select(m => DiagnosticParsers.RatedSpeedFromPartNumber(m.PartNumber) ?? 0).DefaultIfEmpty(0).Max());
        var ddr = modules[0].SmbiosType switch { 26 => "DDR4", 34 => "DDR5", _ => "" };
        var value = $"{ddr} {configured} MT/s".Trim() + (rated > configured + 100 ? $" (prévue pour {rated})" : "");

        switch (DiagnosticAnalyzer.Xmp(modules, board))
        {
            case XmpState.Unknown:
                return Unknown(RamTitle, "Windows ne donne pas assez d'informations pour savoir si XMP / EXPO est actif.") with { Value = value };
            case XmpState.Active:
                return new(RamTitle, BilanStatus.Ok, value, "La mémoire tourne à sa vitesse prévue (XMP / EXPO actif).");
            case XmpState.PlatformLimited:
                return new(RamTitle, BilanStatus.Ok, value, "La mémoire tourne au maximum permis par ton processeur et ta carte mère : rien à changer.");
        }

        if (isLaptop == true)
            return new(RamTitle, BilanStatus.Info, value,
                "Sur un portable, le BIOS ne propose en général pas XMP / EXPO : la mémoire reste à cette vitesse, c'est normal.");

        var why = rated > configured + 100
            ? $"Tes barrettes sont prévues pour {rated} MT/s mais tournent à {configured} : le profil XMP (Intel) ou EXPO (AMD) est sans doute désactivé dans le BIOS."
            : $"{configured} MT/s est la vitesse de base de la {ddr} : le profil XMP (Intel) ou EXPO (AMD) est sans doute désactivé. Si tes barrettes sont prévues plus rapides (regarde leur étiquette), active-le dans le BIOS.";
        var guide = BiosGuides.For(board, ddr, isLaptop == true);
        var steps = "Windows ne peut pas l'activer à ta place : ça se fait dans le BIOS, l'écran de réglages qui s'affiche avant Windows.\n" +
                    string.Join("\n", guide.Steps.Select((s, i) => $"{i + 1}. {s}")) +
                    (guide.Note.Length > 0 ? "\n" + guide.Note : "") + "\n" + BiosGuides.StabilityWarning;
        return new BilanCheck(RamTitle, BilanStatus.Warn, value, why)
        {
            HowTo = new BilanHowTo(steps, HowToTarget.Bios, BiosRestart.ButtonText),
        };
    }

    // ---------- 3. Pilote graphique ----------

    public static IReadOnlyList<BilanCheck> Drivers(IReadOnlyList<GpuData>? gpus, bool? isLaptop, DateTime now)
    {
        if (gpus is null || gpus.Count == 0) return [Unknown(DriverTitle, "Windows n'a pas donné la carte graphique.")];
        var real = gpus.Where(g => !IsBasic(g.Name)).ToList();
        if (real.Count == 0)
            return [new BilanCheck(DriverTitle, BilanStatus.Warn, "Pilote de base de Windows",
                "Windows utilise son pilote de base : les jeux tournent très mal. Installe le pilote du fabricant de ta carte graphique.")
            {
                HowTo = new BilanHowTo("Télécharge le pilote sur le site officiel du fabricant de ta carte graphique (NVIDIA, AMD ou Intel), ou du fabricant du PC pour un portable."),
            }];

        return real.Select(g =>
        {
            var title = real.Count > 1 ? $"{DriverTitle} ({g.Name})" : DriverTitle;
            if (g.DriverDate is not { } date) return Unknown(title, "Date du pilote illisible.") with { Value = $"{g.Name} — {g.DriverVersion}" };
            var value = $"{g.Name} — {g.DriverVersion} du {date:dd/MM/yyyy}";
            var months = (now - date).TotalDays / 30.44;
            if (months <= DriverMaxMonths) return new BilanCheck(title, BilanStatus.Ok, value, "Pilote récent (moins de 6 mois).");
            if (isLaptop == true)
                return new BilanCheck(title, BilanStatus.Info, value, $"Pilote de plus de 6 mois. {LaptopDriverAdvice}");
            var page = DriverPages.For(g.Name);
            return new BilanCheck(title, BilanStatus.Warn, value, "Pilote de plus de 6 mois : une mise à jour corrige des bugs et améliore souvent les jeux récents.")
            {
                HowTo = page is { } p
                    ? new BilanHowTo($"Ouvre la page officielle {p.Vendor}, télécharge le dernier pilote pour ta carte et installe-le. Unpark ne télécharge et n'installe rien.",
                        HowToTarget.WebPage, $"Ouvrir la page {p.Vendor}", p.Url)
                    : new BilanHowTo("Télécharge le dernier pilote sur le site officiel du fabricant de ta carte graphique."),
            };
        }).ToList();
    }

    private static bool IsBasic(string name) =>
        name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase) || name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase);

    // ---------- 4. Emplacement des jeux ----------

    public static BilanCheck GamesOnHdd(IReadOnlyList<GameFolder>? games, IReadOnlyList<DiskData>? disks)
    {
        if (games is null) return Unknown(GamesTitle, "Les bibliothèques de jeux n'ont pas pu être lues.");
        if (games.Count == 0)
            return new(GamesTitle, BilanStatus.Info, "Aucune bibliothèque trouvée",
                "Unpark n'a trouvé aucune bibliothèque Steam, Riot, Epic, Battle.net, EA, Ubisoft ou Xbox sur ce PC.");
        if (disks is null || disks.Count == 0) return Unknown(GamesTitle, "Windows n'a pas donné le type des disques.");

        var located = games
            .DistinctBy(g => (g.Launcher, g.Path.TrimEnd('\\').ToUpperInvariant()))
            .Select(g => (Game: g, Media: disks.FirstOrDefault(d => d.DriveLetters.Any(l => g.Path.StartsWith(l, StringComparison.OrdinalIgnoreCase)))?.Media ?? ""))
            .ToList();
        var onHdd = located.Where(x => x.Media.StartsWith("HDD", StringComparison.OrdinalIgnoreCase)).Select(x => $"{x.Game.Launcher} ({x.Game.Path})").ToList();
        if (onHdd.Count > 0)
        {
            var value = string.Join(", ", onHdd.Take(4)) + (onHdd.Count > 4 ? $" et {onHdd.Count - 4} autre(s)" : "");
            var hasSsd = disks.Any(d => d.Media.StartsWith("SSD", StringComparison.OrdinalIgnoreCase));
            return new BilanCheck(GamesTitle, BilanStatus.Warn, value,
                "Sur un disque dur, les jeux chargent plus lentement et peuvent saccader quand ils chargent des textures.")
            {
                HowTo = new BilanHowTo(hasSsd
                    ? "Déplace ces jeux sur ton SSD. Steam : Paramètres → Stockage → choisis le jeu → Déplacer. " +
                      "Autres lanceurs : désinstalle le jeu, puis réinstalle-le en choisissant un dossier sur le SSD."
                    : "Ce PC n'a pas de SSD. Un SSD (même petit, pour Windows et tes jeux principaux) est l'amélioration la plus rentable pour un PC de jeu."),
            };
        }
        if (located.Any(x => !x.Media.StartsWith("SSD", StringComparison.OrdinalIgnoreCase)))
            return Unknown(GamesTitle, "Windows ne dit pas si certains disques de jeux sont des SSD ou des disques durs.");
        return new(GamesTitle, BilanStatus.Ok, $"{located.Count} bibliothèque(s), toutes sur SSD", "Aucun jeu sur un disque dur.");
    }

    // ---------- 5. Espace libre ----------

    public static BilanCheck FreeSpace(IReadOnlyList<VolumeData>? volumes, string? systemDrive)
    {
        if (volumes is null || string.IsNullOrEmpty(systemDrive)) return Unknown(SpaceTitle, "Windows n'a pas donné l'espace libre du disque système.");
        var letter = systemDrive.TrimEnd('\\');
        var v = volumes.FirstOrDefault(x => string.Equals(x.Letter.TrimEnd('\\'), letter, StringComparison.OrdinalIgnoreCase));
        var title = $"{SpaceTitle} ({letter})";
        if (v is null || v.TotalBytes <= 0) return Unknown(title, "Windows n'a pas donné l'espace libre du disque système.");
        var share = (double)v.FreeBytes / v.TotalBytes;
        var value = $"{Format.Bytes(v.FreeBytes)} libres sur {Format.Bytes(v.TotalBytes)} ({Math.Floor(share * 100):0} %)";
        if (share >= MinFreeShare) return new(title, BilanStatus.Ok, value, "Assez d'espace libre sur le disque de Windows.");
        return new BilanCheck(title, BilanStatus.Warn, value,
            "Moins de 15 % libres sur le disque de Windows : Windows et les jeux ralentissent, et les mises à jour peuvent échouer.")
        {
            HowTo = new BilanHowTo("La page Nettoyage d'Unpark supprime les fichiers temporaires sans risque. Tu peux aussi désinstaller les jeux auxquels tu ne joues plus.",
                HowToTarget.UnparkCleanup, "Ouvrir Nettoyage"),
        };
    }

    // ---------- 6. Applis au démarrage ----------

    public static BilanCheck Startup(IReadOnlyList<BilanStartupApp>? apps)
    {
        if (apps is null) return Unknown(StartupTitle, "La liste des applis au démarrage n'a pas pu être lue.");
        var heavy = HeavyStartupApps.Find(apps);
        if (heavy.Count == 0)
            return new(StartupTitle, BilanStatus.Ok, $"{apps.Count} activée(s), aucune lourde connue", "Aucune appli connue pour être lourde ne se lance avec Windows.");
        return new BilanCheck(StartupTitle, BilanStatus.Warn, string.Join(", ", heavy),
            "Ces applis se lancent avec Windows et tournent en fond sans servir en jeu. Tu peux les désactiver au démarrage : " +
            "elles restent installées et tu peux toujours les ouvrir toi-même. Les lanceurs de jeux et Discord ne sont jamais signalés.")
        {
            HowTo = new BilanHowTo("Dans la page Démarrage d'Unpark, désactive les applis dont tu n'as pas besoin dès l'allumage. « Tout annuler » sait les remettre.",
                HowToTarget.UnparkStartup, "Ouvrir Démarrage"),
        };
    }

    // ---------- 7. Mode Jeu, planification GPU, VRR ----------

    public static BilanCheck GameMode(bool? on) => on switch
    {
        null => Unknown(GameModeTitle, "L'état du Mode Jeu n'a pas pu être lu."),
        true => new(GameModeTitle, BilanStatus.Ok, "Activé", "Windows donne la priorité au jeu en cours."),
        false => new BilanCheck(GameModeTitle, BilanStatus.Warn, "Désactivé",
            "Le Mode Jeu évite que Windows Update installe des mises à jour ou affiche des notifications pendant une partie. « Corriger » le réactive (annulable).")
        {
            Fix = new SettingFix(GamingSettings.GameModeId, RequiresRestart: false),
        },
    };

    public static BilanCheck Hags(HagsState? state, IReadOnlyList<GpuData>? gpus)
    {
        if (state is null) return Unknown(HagsTitle, "L'état de la planification GPU n'a pas pu être lu.");
        if (state == HagsState.On) return new(HagsTitle, BilanStatus.Ok, "Activée", "Planification GPU à accélération matérielle active.");
        var rtx = gpus?.FirstOrDefault(g => DiagnosticParsers.IsRtx40Or50(g.Name));
        var value = state == HagsState.Off ? "Désactivée" : "Choix de Windows";
        var fix = new SettingFix(GamingSettings.HagsId, RequiresRestart: true);
        if (rtx is not null && state == HagsState.Off)
            return new BilanCheck(HagsTitle, BilanStatus.Warn, value,
                $"Ta {rtx.Name} en a besoin pour DLSS Frame Generation. « Corriger » l'active (annulable) ; il faut redémarrer le PC ensuite.") { Fix = fix };
        if (rtx is not null)
            return new BilanCheck(HagsTitle, BilanStatus.Info, value,
                $"Windows décide selon ta carte et son pilote, et l'active en général. Ta {rtx.Name} en a besoin pour DLSS Frame Generation : " +
                "« Corriger » l'active à coup sûr (annulable) ; il faut redémarrer le PC ensuite.") { Fix = fix };
        return new(HagsTitle, BilanStatus.Info, value,
            "Effet quasi nul en FPS sur ta carte : elle sert surtout à la génération d'images (DLSS Frame Generation des RTX 40/50). Rien à faire.");
    }

    public static BilanCheck Vrr(bool? on) => on switch
    {
        null => Unknown(VrrTitle, "Le réglage de fréquence variable n'a pas pu être lu."),
        true => new(VrrTitle, BilanStatus.Ok, "Activée", "Les jeux profitent de G-Sync / FreeSync, même ceux qui ne le gèrent pas eux-mêmes."),
        false => new BilanCheck(VrrTitle, BilanStatus.Info, "Désactivée (ou écran non compatible)",
            "Utile seulement avec un écran G-Sync ou FreeSync. Unpark ne peut pas savoir si ton écran est compatible.")
        {
            HowTo = new BilanHowTo(
                "Si ton écran est compatible G-Sync ou FreeSync : Paramètres → Système → Affichage → Graphiques → active « Fréquence d'actualisation variable ». " +
                "Le réglage n'apparaît qu'avec un écran compatible. Vérifie aussi que G-Sync / FreeSync est activé dans le pilote et dans le menu de l'écran.",
                HowToTarget.WindowsSettings, "Ouvrir les paramètres graphiques", "ms-settings:display-advancedgraphics"),
        },
    };
}
