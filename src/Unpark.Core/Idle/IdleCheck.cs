using System.Globalization;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;

namespace Unpark.Core.Idle;

// « Le PC est-il au repos ? » (v1.6.4) : avant le Test de latence du Diagnostic, et plus tard le bouton « Avant de jouer ».
// Fonctions pures, testées. Rien n'est fermé automatiquement : « Fermer » envoie seulement la demande de fermeture de la fenêtre,
// au clic de l'utilisateur, et n'apparaît jamais pour un jeu, un processus de Windows ou un logiciel de la liste protégée.

public enum IdleKind { Game, VirtualMachine, Browser, CpuHog, WindowsUpdate, Download, DefenderScan, SystemBusy, MemoryHog, DiskHeavy }

/// <summary>
/// Diagnostic : avant le Test de latence (un jeu ouvert bloque). Avant de jouer : bouton du Bilan (un jeu ouvert n'est qu'affiché,
/// seuils plus bas, mémoire et disque en plus).
/// </summary>
public enum IdleMode { Diagnostic, BeforeGaming }

/// <summary>Partie de la fenêtre « Avant de jouer ».</summary>
public enum IdleCategory { Game, Network, Memory, Processor, Disk }

/// <summary>
/// Un processus vu pendant la vérification. Les jeux et les anti-triche ne sont jamais ouverts : <see cref="CpuPercent"/> et
/// <see cref="Path"/> restent null pour eux (seul leur nom est connu).
/// </summary>
/// <param name="CpuPercent">Processeur utilisé pendant l'échantillon, en % d'UN cœur (100 = un cœur entier) ; null si non lu.</param>
/// <param name="HasWindow">Une fenêtre principale visible.</param>
/// <param name="Path">Chemin complet du .exe, ou null s'il n'a pas pu (ou pas dû) être lu.</param>
/// <param name="IsService">Processus de la session 0 (services Windows et de logiciels).</param>
/// <param name="Parent">Nom du processus qui l'a lancé (liste des processus de Windows, sans l'ouvrir), s'il tourne encore.</param>
/// <param name="MemoryBytes">Mémoire utilisée (liste des processus de Windows, sans ouvrir le processus) ; null pour les jeux et anti-triche.</param>
/// <param name="DiskMBps">Lectures et écritures pendant l'échantillon, en Mo/s (compteurs d'entrées-sorties de Windows) ; null si non lu.</param>
public sealed record IdleProcess(string Name, int Id, double? CpuPercent, bool HasWindow, string? Path, bool IsService, string? Parent = null,
    long? MemoryBytes = null, double? DiskMBps = null);

/// <param name="RunningGames">Jeux reconnus par leur nom (voir RunningGames).</param>
/// <param name="DownloadMbps">Débit reçu sur les cartes réseau pendant l'échantillon, en Mbit/s ; null si non lu.</param>
/// <param name="ReceivedBytes">Octets reçus par identifiant de processus pendant l'échantillon (traces réseau de Windows) ; null si non lus.</param>
/// <param name="ServiceNames">Nom lisible des services Windows qui téléchargent (Windows Update…), par identifiant de leur processus svchost.</param>
public sealed record IdleSample(IReadOnlyList<IdleProcess> Processes, IReadOnlyList<string> RunningGames, double? DownloadMbps, string WindowsDirectory,
    IReadOnlyDictionary<int, long>? ReceivedBytes = null, double SampleSeconds = 3, IReadOnlyDictionary<int, string>? ServiceNames = null,
    ulong? TotalMemory = null, ulong? AvailableMemory = null);

/// <summary>Programme qui télécharge, avec son débit.</summary>
public sealed record DownloadSource(string Name, double Mbps, bool IsLauncher, bool IsWindows, bool IsSync = false);

/// <summary>Ce qui fausserait une mesure (ou gênerait en jeu).</summary>
/// <param name="Blocking">Empêche de continuer (jeu ouvert : règle anti-triche d'Unpark).</param>
/// <param name="CloseProcessIds">Processus à qui demander la fermeture au clic sur « Fermer » ; vide = information seulement.</param>
/// <param name="CloseName">Nom des processus à fermer (revérifié au clic : un identifiant peut avoir été réutilisé).</param>
/// <param name="PauseUri">« Mettre en pause » : page officielle où l'utilisateur met en pause lui-même (Unpark ne suspend rien).</param>
public sealed record IdleBlocker(IdleKind Kind, string Label, string Advice, bool Blocking, IReadOnlyList<int> CloseProcessIds, string? CloseName = null,
    string? PauseUri = null)
{
    public bool CanClose => CloseProcessIds.Count > 0;
    public bool CanPause => PauseUri is not null;

    public IdleCategory Category => Kind switch
    {
        IdleKind.Game => IdleCategory.Game,
        IdleKind.Download => IdleCategory.Network,
        IdleKind.VirtualMachine or IdleKind.Browser or IdleKind.MemoryHog => IdleCategory.Memory,
        IdleKind.DiskHeavy => IdleCategory.Disk,
        _ => IdleCategory.Processor,
    };
}

public static class IdleCheck
{
    /// <summary>Durée de l'échantillon (processeur, réseau).</summary>
    public static readonly TimeSpan SampleDuration = TimeSpan.FromSeconds(3);

    /// <summary>Un programme qui dépasse ce seuil (en % d'un cœur) pendant l'échantillon travaille en continu.</summary>
    public const double CpuHogPercent = 20;

    /// <summary>Navigateur lourd : beaucoup de processus (onglets, extensions) ou beaucoup de processeur.</summary>
    public const int BrowserHeavyProcesses = 15;
    public const double BrowserHeavyCpuPercent = 10;

    /// <summary>Téléchargement en cours au-delà de ce débit (Mbit/s).</summary>
    public const double DownloadMbps = 2;

    public const double UpdateCpuPercent = 5, DefenderCpuPercent = 10;

    public static IReadOnlyList<string> VirtualMachines { get; } = ["vmmem", "vmmemWSL", "VirtualBoxVM", "VBoxHeadless", "vmware-vmx"];

    public static IReadOnlyList<(string Process, string Name)> Browsers { get; } =
    [
        ("chrome", "Google Chrome"), ("msedge", "Microsoft Edge"), ("firefox", "Firefox"), ("opera", "Opera"),
        ("brave", "Brave"), ("vivaldi", "Vivaldi"),
    ];

    /// <summary>Lanceurs qui téléchargent des jeux et des mises à jour (nom affiché s'ils sont ouverts pendant un téléchargement).</summary>
    public static IReadOnlyList<(string Process, string Name)> Launchers { get; } =
    [
        ("steam", "Steam"), ("EpicGamesLauncher", "Epic Games"), ("Battle.net", "Battle.net"), ("EADesktop", "EA app"),
        ("RiotClientServices", "Riot Client"), ("upc", "Ubisoft Connect"), ("GalaxyClient", "GOG Galaxy"), ("EABackgroundService", "EA app"),
    ];

    /// <summary>Synchronisation de fichiers et torrents : nom affiché quand ils téléchargent.</summary>
    public static IReadOnlyList<(string Process, string Name)> SyncApps { get; } =
    [
        ("OneDrive", "OneDrive"), ("GoogleDriveFS", "Google Drive"), ("Dropbox", "Dropbox"), ("iCloudDrive", "iCloud Drive"),
    ];
    public static IReadOnlyList<(string Process, string Name)> Torrents { get; } =
    [
        ("qbittorrent", "qBittorrent"), ("uTorrent", "µTorrent"), ("BitTorrent", "BitTorrent"), ("transmission-qt", "Transmission"), ("deluge", "Deluge"),
    ];

    /// <summary>Antivirus (en plus de Microsoft Defender) : jamais de « Fermer ».</summary>
    public static IReadOnlyList<string> Antivirus { get; } =
    [
        "AvastUI", "AvastSvc", "avgui", "AVGSvc", "avp", "avpui", "ksde", "ksdeui", "NortonSecurity", "NortonUI", "ns", "bdagent", "bdservicehost", "vsserv",
        "ekrn", "egui", "mbam", "MBAMService", "mbamtray", "mcshield", "McUICnt", "mfemms", "SophosUI", "WRSA", "MsMpEng", "SecurityHealthSystray",
    ];

    /// <summary>Logiciels des pilotes (carte graphique, audio) : jamais de « Fermer ».</summary>
    public static IReadOnlyList<string> DriverSoftware { get; } =
    [
        "nvcontainer", "NVDisplay.Container", "NVIDIA Share", "NVIDIA Web Helper", "NVIDIA Overlay", "NVIDIA app", "nvsphelper64", "NVIDIA App",
        "RadeonSoftware", "AMDRSServ", "AMDRSSrcExt", "amdow", "atieclxx", "atiesrxx", "cncmd", "RtkAudUService64", "RAVBg64", "RtkNGUI64",
        "igfxEM", "igfxCUIService", "IntelGraphicsSoftware", "OneApp.IGCC.WinService",
    ];

    public static IReadOnlyList<string> WindowsUpdateProcesses { get; } = ["TiWorker", "TrustedInstaller", "MoUsoCoreWorker", "wuauclt", "UsoClient", "WaaSMedicAgent"];
    public static IReadOnlyList<string> DefenderProcesses { get; } = ["MsMpEng", "MpCmdRun", "NisSrv", "MpDefenderCoreService"];

    /// <summary>Tolérés : Discord (les joueurs le gardent ouvert) ; s'y ajoutent les logiciels RGB et de périphériques (liste protégée).</summary>
    public static IReadOnlyList<string> Tolerated { get; } = ["Discord", "DiscordPTB", "DiscordCanary", "Unpark"];

    /// <summary>
    /// Processus de Windows : jamais de bouton « Fermer », même avec une fenêtre (fermer explorer ou dwm casserait la session).
    /// </summary>
    public static IReadOnlyList<string> SystemProcesses { get; } =
    [
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm", "explorer",
        "fontdrvhost", "sihost", "taskhostw", "ctfmon", "RuntimeBroker", "SearchHost", "SearchIndexer", "SearchApp", "StartMenuExperienceHost",
        "ShellExperienceHost", "ShellHost", "TextInputHost", "LockApp", "ApplicationFrameHost", "SystemSettings", "SecurityHealthService",
        "SecurityHealthSystray", "audiodg", "spoolsv", "WmiPrvSE", "conhost", "dllhost", "Memory Compression", "MemCompression", "smartscreen",
        "WUDFHost", "dasHost", "SgrmBroker", "Secure System", "LsaIso", "TabTip", "WidgetService", "Widgets", "PhoneExperienceHost", "CompPkgSrv",
        "backgroundTaskHost", "UserOOBEBroker", "SearchProtocolHost", "SearchFilterHost", "msdtc", "WerFault", "wermgr",
    ];

    /// <summary>« Mettre en pause » : seulement ces pages officielles (Steam : page Téléchargements ; Windows Update : Paramètres).</summary>
    public const string SteamDownloadsUri = "steam://open/downloads", WindowsUpdateUri = "ms-settings:windowsupdate";
    public static IReadOnlyList<string> PauseUris { get; } = [SteamDownloadsUri, WindowsUpdateUri];

    /// <summary>Avant de jouer : un programme lourd en mémoire (Go), ou l'un des 3 plus gros si la RAM libre est sous 25 %.</summary>
    public const double MemoryHogGb = 1.5, MemoryTopGb = 0.8, LowFreeMemoryShare = 0.25;
    public const int MemoryTopCount = 3;
    /// <summary>Avant de jouer : lectures et écritures au-delà de ce débit (Mo/s).</summary>
    public const double DiskHeavyMBps = 20;
    /// <summary>Avant de jouer : processeur en continu au-delà de ce seuil (% d'un cœur) ; Diagnostic : <see cref="CpuHogPercent"/>.</summary>
    public const double BeforeGamingCpuPercent = 10;

    private const string NoWindowAdvice = " Il n'a pas de fenêtre : ferme-le depuis son icône près de l'horloge.";

    public static IReadOnlyList<IdleBlocker> Find(IdleSample s, IdleMode mode = IdleMode.Diagnostic)
    {
        var bg = mode == IdleMode.BeforeGaming;
        var list = new List<IdleBlocker>();
        var used = new HashSet<int>();
        var byName = s.Processes.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        List<IdleProcess> Named(string name) => byName.TryGetValue(name, out var l) ? l : [];
        double Cpu(IEnumerable<IdleProcess> ps) => ps.Sum(p => p.CpuPercent ?? 0);
        long Mem(IEnumerable<IdleProcess> ps) => ps.Sum(p => p.MemoryBytes ?? 0);
        // Un jeu ouvert : ses lanceurs ne sont jamais proposés à la fermeture.
        var gameRunning = s.RunningGames.Count > 0;
        IReadOnlyList<int> Close(string name, IReadOnlyList<IdleProcess> ps) =>
            gameRunning && Launchers.Any(l => l.Process.Equals(name, StringComparison.OrdinalIgnoreCase)) ? [] : Closable(ps, s.WindowsDirectory);
        string WithNoWindow(string advice, IReadOnlyList<IdleProcess> ps, IReadOnlyList<int> close) =>
            close.Count == 0 && ps.Any(p => !p.HasWindow && p.Path is not null && !p.IsService && !IsSystem(p, s.WindowsDirectory)) ? advice + NoWindowAdvice : advice;

        // 1. Jeu ouvert. Diagnostic : bloquant, sans « Fermer » ni « Continuer quand même ». Avant de jouer : affiché seulement.
        foreach (var game in s.RunningGames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            list.Add(bg
                ? new(IdleKind.Game, $"Jeu ouvert : {game}", "Unpark ne touche jamais au jeu ni à son lanceur.", Blocking: false, [])
                : new(IdleKind.Game, $"Jeu ouvert : {game}", "Ferme le jeu, puis relance.", Blocking: true, []));
            foreach (var p in Named(game)) used.Add(p.Id);
        }

        // 2. Machine virtuelle (ou WSL) allumée.
        foreach (var vm in VirtualMachines.Where(v => Named(v).Count > 0))
        {
            var wsl = vm.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase);
            var mem = Mem(Named(vm));
            var size = bg && mem > 0 ? $" : {Size(mem)}" : "";
            list.Add(new(IdleKind.VirtualMachine, (wsl ? "Machine virtuelle ou WSL allumée" : $"Machine virtuelle allumée ({vm})") + size,
                wsl ? "Arrête ta machine virtuelle (WSL : « wsl --shutdown »)." : "Arrête ta machine virtuelle.", false, []));
            foreach (var p in Named(vm)) used.Add(p.Id);
        }

        // 3. Navigateurs lourds (nombre de processus, processeur et, avant de jouer, mémoire).
        foreach (var (process, name) in Browsers)
        {
            var ps = Named(process);
            if (ps.Count == 0) continue;
            foreach (var p in ps) used.Add(p.Id);
            var cpu = Cpu(ps);
            var mem = Mem(ps);
            var heavyMemory = bg && mem >= MemoryHogGb * Gb;
            if (ps.Count < BrowserHeavyProcesses && cpu < BrowserHeavyCpuPercent && !heavyMemory) continue;
            var why = bg && mem > 0 ? $"{Size(mem)}, {ps.Count} processus"
                : ps.Count >= BrowserHeavyProcesses ? $"{ps.Count} processus (onglets, extensions)" : $"{cpu:0} % d'un cœur";
            var close = Close(process, ps);
            list.Add(new(IdleKind.Browser, $"{name} ({why})", WithNoWindow("Ferme-le, ou au moins les onglets avec des vidéos.", ps, close), false, close, process));
        }

        // 4. Windows Update qui installe.
        var update = WindowsUpdateProcesses.SelectMany(Named).ToList();
        foreach (var p in update) used.Add(p.Id);
        if (Cpu(update) >= UpdateCpuPercent || Named("TiWorker").Count > 0)
            list.Add(bg
                ? new(IdleKind.WindowsUpdate, "Windows Update installe des mises à jour",
                    "Laisse-le finir avant de jouer, ou suspends les mises à jour pendant une semaine dans Paramètres → Windows Update.", false, [], null, WindowsUpdateUri)
                : new(IdleKind.WindowsUpdate, "Windows Update installe des mises à jour", "Attends la fin (Paramètres → Windows Update), puis relance.", false, []));

        // 5. Analyse Microsoft Defender : affichée seulement, jamais arrêtée.
        var defender = DefenderProcesses.SelectMany(Named).ToList();
        foreach (var p in defender) used.Add(p.Id);
        if (Named("MpCmdRun").Count > 0 || Cpu(defender) >= DefenderCpuPercent)
            list.Add(new(IdleKind.DefenderScan, "Microsoft Defender analyse le PC",
                bg ? "Laisse-le finir : Unpark ne l'arrête jamais." : "Attends la fin de l'analyse (Sécurité Windows), puis relance.", false, []));

        // 6. Téléchargement en cours : par programme (traces réseau de Windows), sinon « source inconnue ».
        var downloading = new HashSet<int>();
        if (s.DownloadMbps is { } mbps && mbps >= DownloadMbps)
        {
            var sources = DownloadSources(s);
            foreach (var id in DownloadPids(s)) downloading.Add(id);
            var label = sources.Count > 0 ? string.Join(", ", sources.Select(x => $"{x.Name} ({Rate(x.Mbps)})")) : "source inconnue";
            var steam = sources.Any(x => x.Name == "Steam");
            var advice = steam ? "Mets le téléchargement en pause dans Steam (page Téléchargements)."
                : sources.Any(x => x.IsLauncher) ? "Mets le téléchargement en pause dans le lanceur" + (bg ? "." : ", puis relance.")
                : sources.Any(x => x.IsWindows) ? (bg ? "Windows télécharge des mises à jour : laisse-le finir, ou suspends-les pendant une semaine dans Paramètres → Windows Update."
                    : "Windows télécharge des mises à jour (Windows Update ou Microsoft Store) : attends la fin, puis relance.")
                : sources.Any(x => x.IsSync) ? "Mets la synchronisation en pause : clic sur son icône près de l'horloge."
                : "Attends la fin du téléchargement, ou mets-le en pause.";
            var pause = !bg ? null : steam ? SteamDownloadsUri : sources.Any(x => x.IsWindows) && !sources.Any(x => x.IsLauncher) ? WindowsUpdateUri : null;
            list.Add(new(IdleKind.Download, $"Téléchargement en cours ({Rate(mbps)}) : {label}", advice, false, [], null, pause));
        }

        // 7. Programmes qui prennent du processeur en continu (hors tolérés et déjà comptés).
        var cpuLimit = bg ? BeforeGamingCpuPercent : CpuHogPercent;
        foreach (var g in s.Processes.Where(p => !used.Contains(p.Id)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var ps = g.ToList();
            var cpu = Cpu(ps);
            if (cpu < cpuLimit || IsTolerated(g.Key, ps)) continue;
            foreach (var p in ps) used.Add(p.Id);
            if (IsSystem(ps[0], s.WindowsDirectory))
                list.Add(new(IdleKind.SystemBusy, $"Windows travaille en fond ({g.Key}, {cpu:0} % d'un cœur{LaunchedBy(ps)})",
                    bg ? "Windows termine une tâche : attends quelques minutes si tu peux." : "Attends quelques minutes que Windows termine, puis relance.", false, []));
            else
            {
                var close = Close(g.Key, ps);
                var setup = IsInstaller(g.Key) ? "Installation ou mise à jour en cours : " : "";
                list.Add(new(IdleKind.CpuHog, $"{setup}{g.Key} ({cpu:0} % d'un cœur{LaunchedBy(ps)})",
                    WithNoWindow(setup.Length > 0 ? "Laisse-la finir avant de jouer." : "Ce programme travaille en continu : ferme-le s'il ne sert pas.", ps, close), false, close, g.Key));
            }
        }
        if (!bg) return list;

        // 8. Avant de jouer : mémoire (programmes lourds ; les 3 plus gros si la RAM libre est basse).
        var lowMemory = s.TotalMemory is > 0 && s.AvailableMemory is { } free && free < LowFreeMemoryShare * s.TotalMemory.Value;
        var heavy = s.Processes.Where(p => !used.Contains(p.Id) && p.MemoryBytes is > 0)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => !IsTolerated(g.Key, g.ToList()) && !IsSystem(g.First(), s.WindowsDirectory) && !g.All(p => p.IsService))
            .Select(g => (g.Key, Ps: g.ToList(), Mem: Mem(g)))
            .OrderByDescending(x => x.Mem).ToList();
        foreach (var (i, x) in heavy.Select((x, i) => (i, x)))
        {
            if (x.Mem < MemoryHogGb * Gb && !(lowMemory && i < MemoryTopCount && x.Mem >= MemoryTopGb * Gb)) continue;
            foreach (var p in x.Ps) used.Add(p.Id);
            var close = Close(x.Key, x.Ps);
            list.Add(new(IdleKind.MemoryHog, $"{x.Key} : {Size(x.Mem)}", WithNoWindow("Ferme-le s'il ne sert pas pendant la partie.", x.Ps, close), false, close, x.Key));
        }

        // 9. Avant de jouer : disque (lectures et écritures). Les programmes qui téléchargent sont déjà dans « Connexion ».
        foreach (var g in s.Processes.Where(p => !used.Contains(p.Id) && !downloading.Contains(p.Id) && p.DiskMBps is > 0)
                     .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var ps = g.ToList();
            var rate = ps.Sum(p => p.DiskMBps ?? 0);
            if (rate < DiskHeavyMBps || IsTolerated(g.Key, ps)) continue;
            if (IsSystem(ps[0], s.WindowsDirectory))
                list.Add(new(IdleKind.DiskHeavy, $"Windows lit ou écrit beaucoup ({g.Key}, {MBps(rate)})", "Indexation, mise à jour ou maintenance : attends quelques minutes si tu peux.", false, []));
            else
            {
                var close = Close(g.Key, ps);
                list.Add(new(IdleKind.DiskHeavy, $"{g.Key} lit ou écrit beaucoup ({MBps(rate)})", WithNoWindow("Mise à jour ou synchronisation en cours : mets-la en pause ou ferme-le s'il ne sert pas.", ps, close), false, close, g.Key));
            }
        }
        return list;
    }

    private const double Gb = 1024d * 1024 * 1024;
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Taille lisible : « 2,4 Go » ou « 850 Mo ».</summary>
    public static string Size(double bytes) => bytes >= Gb ? (bytes / Gb).ToString("0.0", Fr) + " Go" : Math.Round(bytes / (1024 * 1024)).ToString("0", Fr) + " Mo";

    private static string MBps(double v) => v.ToString("0", Fr) + " Mo/s";

    /// <summary>RAM libre : « 5,2 Go libres sur 16 Go » (et « avant … → maintenant … » après une fermeture).</summary>
    public static string? MemoryText(IdleSample s, ulong? before = null)
    {
        if (s.TotalMemory is not > 0 || s.AvailableMemory is not { } free) return null;
        var now = $"RAM libre : {Size(free)} sur {Math.Round(s.TotalMemory.Value / Gb):0} Go";
        return before is { } b && b != free ? $"RAM libre : avant {Size(b)} → maintenant {Size(free)} (sur {Math.Round(s.TotalMemory.Value / Gb):0} Go)" : now;
    }

    /// <summary>Installateur ou programme de mise à jour (d'après son nom).</summary>
    public static bool IsInstaller(string name) =>
        new[] { "setup", "install", "updater", "update" }.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>Résumé de la fenêtre « Avant de jouer » (le jeu ouvert ne compte pas comme une gêne).</summary>
    public static string BeforeGamingSummary(IReadOnlyList<IdleBlocker> blockers)
    {
        var n = blockers.Count(b => b.Kind != IdleKind.Game);
        return n == 0 ? "Prêt à jouer" : n == 1 ? "1 chose peut te gêner" : $"{n} choses peuvent te gêner";
    }

    /// <summary>Débit lisible : Mo/s à partir de 1 Mo/s, sinon Mbit/s.</summary>
    public static string Rate(double mbps) => mbps >= 8 ? $"{mbps / 8:0.#} Mo/s" : $"{mbps:0.#} Mbit/s";

    /// <summary>Seuils pour nommer un programme qui télécharge : au moins 0,5 Mbit/s et 20 % du débit mesuré par programme.</summary>
    public const double DownloadSourceMinMbps = 0.5, DownloadSourceShare = 0.2;

    /// <summary>Programmes qui reçoivent le plus de données pendant l'échantillon (les plus gros d'abord, 3 au plus).</summary>
    public static IReadOnlyList<DownloadSource> DownloadSources(IdleSample s)
    {
        if (s.ReceivedBytes is not { Count: > 0 } received || s.SampleSeconds <= 0) return [];
        var names = s.Processes.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var groups = received
            .Where(kv => kv.Key > 0)
            .Select(kv =>
            {
                var service = s.ServiceNames?.GetValueOrDefault(kv.Key);
                var name = service ?? names.GetValueOrDefault(kv.Key) ?? "programme déjà fermé";
                return (Name: name, Windows: service is not null || name.Equals("svchost", StringComparison.OrdinalIgnoreCase), kv.Value);
            })
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new DownloadSource(
                g.Key.Equals("svchost", StringComparison.OrdinalIgnoreCase) ? "service de Windows (svchost)"
                    : SyncApps.Concat(Torrents).FirstOrDefault(a => a.Process.Equals(g.Key, StringComparison.OrdinalIgnoreCase)).Name ?? g.Key,
                g.Sum(x => x.Value) * 8 / s.SampleSeconds / 1_000_000,
                Launchers.Any(l => l.Process.Equals(g.Key, StringComparison.OrdinalIgnoreCase)),
                g.Any(x => x.Windows),
                SyncApps.Any(a => a.Process.Equals(g.Key, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        var total = groups.Sum(x => x.Mbps);
        if (total <= 0) return [];
        return groups.Where(x => x.Mbps >= DownloadSourceMinMbps && x.Mbps >= DownloadSourceShare * total)
            .OrderByDescending(x => x.Mbps).Take(3)
            .Select(x => x.IsLauncher ? x with { Name = Launchers.First(l => l.Process.Equals(x.Name, StringComparison.OrdinalIgnoreCase)).Name } : x)
            .ToList();
    }

    /// <summary>Identifiants des processus qui reçoivent assez de données pour être nommés (ils ne sont pas recomptés en « Disque »).</summary>
    public static IReadOnlySet<int> DownloadPids(IdleSample s)
    {
        if (s.ReceivedBytes is not { Count: > 0 } received || s.SampleSeconds <= 0) return new HashSet<int>();
        double Mbps(long bytes) => bytes * 8 / s.SampleSeconds / 1_000_000;
        var total = received.Values.Sum(v => Mbps(v));
        return received.Where(kv => kv.Key > 0 && Mbps(kv.Value) >= DownloadSourceMinMbps && Mbps(kv.Value) >= DownloadSourceShare * total)
            .Select(kv => kv.Key).ToHashSet();
    }

    /// <summary>« , lancé par X » quand le parent est un programme (pas Windows : explorer, services…).</summary>
    private static string LaunchedBy(IReadOnlyList<IdleProcess> ps) =>
        ps.Select(p => p.Parent).FirstOrDefault(n => n is not null && !SystemProcesses.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase))) is { } parent
            ? $", lancé par {parent}" : "";

    /// <summary>
    /// Processus lancés (directement ou non) par <paramref name="root"/> : Unpark ne se compte jamais comme gêneur, ni ses commandes en cours.
    /// </summary>
    public static IReadOnlySet<int> Descendants(IReadOnlyDictionary<int, int> parentOf, int root)
    {
        var children = parentOf.Where(kv => kv.Key != kv.Value).ToLookup(kv => kv.Value, kv => kv.Key);
        var found = new HashSet<int>();
        var stack = new Stack<int>([root]);
        while (stack.Count > 0)
            foreach (var child in children[stack.Pop()])
                if (child != root && found.Add(child)) stack.Push(child);
        return found;
    }

    /// <summary>Discord, Unpark, antivirus, logiciels des pilotes et les logiciels RGB et de périphériques (liste protégée d'Unpark).</summary>
    public static bool IsTolerated(string name, IReadOnlyList<IdleProcess> ps) =>
        Tolerated.Any(t => name.Equals(t, StringComparison.OrdinalIgnoreCase)) ||
        Antivirus.Any(t => name.Equals(t, StringComparison.OrdinalIgnoreCase)) ||
        DriverSoftware.Any(t => name.Equals(t, StringComparison.OrdinalIgnoreCase)) ||
        ps.Any(p => PeripheralSoftware.Protection(null, p.Name, p.Path) is not null) ||
        AntiCheat.IsAntiCheatProcess(name);

    /// <summary>Processus de Windows ou système : nom connu, service, ou exe dans le dossier de Windows.</summary>
    public static bool IsSystem(IdleProcess p, string windowsDirectory) =>
        SystemProcesses.Any(n => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) || p.IsService ||
        (p.Path is { } path && windowsDirectory.Length > 0 && path.StartsWith(windowsDirectory.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Processus à qui « Fermer » peut demander la fermeture : seulement ceux avec une fenêtre, un chemin lu hors du dossier de Windows,
    /// pas un service, pas un processus de Windows, pas la liste protégée ni un anti-triche. Les autres ne sont qu'affichés.
    /// </summary>
    public static IReadOnlyList<int> Closable(IEnumerable<IdleProcess> ps, string windowsDirectory) =>
        ps.Where(p => p.HasWindow && p.Path is not null && !IsSystem(p, windowsDirectory) && !IsTolerated(p.Name, [p]))
          .Select(p => p.Id).ToList();

    /// <summary>Titre de la fenêtre de vérification.</summary>
    public static string Summary(IReadOnlyList<IdleBlocker> blockers) =>
        blockers.Any(b => b.Blocking) ? "Un jeu est ouvert : le test ne peut pas se faire"
        : blockers.Count == 0 ? "Ton PC est au repos" : "Ton PC n'est pas au repos";
}
