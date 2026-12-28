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
/// <param name="Process">Nom du processus (null pour un service de Windows ou un programme déjà fermé).</param>
public sealed record DownloadSource(string Name, double Mbps, bool IsLauncher, bool IsWindows, bool IsSync = false, string? Process = null);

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

    /// <summary>Processus du noyau : signalés seulement s'ils prennent au moins un cœur entier pendant toute la mesure.</summary>
    public static IReadOnlyList<string> KernelProcesses { get; } = ["System", "Registry", "Memory Compression", "MemCompression", "Secure System", "Interrupts"];
    public const double KernelCpuPercent = 100;

    public static bool IsKernel(string name) => KernelProcesses.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<IdleBlocker> Find(IdleSample s, IdleMode mode = IdleMode.Diagnostic) =>
        mode == IdleMode.BeforeGaming ? FindBeforeGaming(s) : FindDiagnostic(s);

    private sealed class Ctx(IdleSample s)
    {
        public readonly IdleSample S = s;
        public readonly HashSet<int> Used = [];
        private readonly Dictionary<string, List<IdleProcess>> _byName =
            s.Processes.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        public List<IdleProcess> Named(string name) => _byName.TryGetValue(name, out var l) ? l : [];
        public bool GameRunning => S.RunningGames.Count > 0;

        /// <summary>Un jeu ouvert : ses lanceurs ne sont jamais proposés à la fermeture.</summary>
        public IReadOnlyList<int> Close(string name, IReadOnlyList<IdleProcess> ps) =>
            GameRunning && Launchers.Any(l => l.Process.Equals(name, StringComparison.OrdinalIgnoreCase)) ? [] : Closable(ps, S.WindowsDirectory);

        public string WithNoWindow(string advice, IReadOnlyList<IdleProcess> ps, IReadOnlyList<int> close) =>
            close.Count == 0 && ps.Any(p => !p.HasWindow && p.Path is not null && !p.IsService && !IsSystem(p, S.WindowsDirectory)) ? advice + NoWindowAdvice : advice;
    }

    private static double Cpu(IEnumerable<IdleProcess> ps) => ps.Sum(p => p.CpuPercent ?? 0);
    private static long Mem(IEnumerable<IdleProcess> ps) => ps.Sum(p => p.MemoryBytes ?? 0);
    private static double CpuLimit(string name, double limit) => IsKernel(name) ? KernelCpuPercent : limit;

    /// <summary>Vérification du repos avant le Test de latence : une ligne par gêneur.</summary>
    private static IReadOnlyList<IdleBlocker> FindDiagnostic(IdleSample s)
    {
        var c = new Ctx(s);
        var list = new List<IdleBlocker>();

        // 1. Jeu ouvert : bloquant, sans « Fermer » ni « Continuer quand même » (Unpark ne touche jamais au processus d'un jeu).
        foreach (var game in s.RunningGames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            list.Add(new(IdleKind.Game, $"Jeu ouvert : {game}", "Ferme le jeu, puis relance.", Blocking: true, []));
            foreach (var p in c.Named(game)) c.Used.Add(p.Id);
        }

        // 2. Machine virtuelle (ou WSL) allumée.
        foreach (var vm in VirtualMachines.Where(v => c.Named(v).Count > 0))
        {
            list.Add(VmBlocker(vm, null));
            foreach (var p in c.Named(vm)) c.Used.Add(p.Id);
        }

        // 3. Navigateurs lourds.
        foreach (var (process, name) in Browsers)
        {
            var ps = c.Named(process);
            if (ps.Count == 0) continue;
            foreach (var p in ps) c.Used.Add(p.Id);
            var cpu = Cpu(ps);
            if (ps.Count < BrowserHeavyProcesses && cpu < BrowserHeavyCpuPercent) continue;
            var why = ps.Count >= BrowserHeavyProcesses ? $"{ps.Count} processus (onglets, extensions)" : $"{cpu:0} % d'un cœur";
            var close = c.Close(process, ps);
            list.Add(new(IdleKind.Browser, $"{name} ({why})", c.WithNoWindow("Ferme-le, ou au moins les onglets avec des vidéos.", ps, close), false, close, process));
        }

        // 4. Windows Update qui installe ; 5. analyse Defender.
        if (UpdateRunning(c)) list.Add(new(IdleKind.WindowsUpdate, "Windows Update installe des mises à jour", "Attends la fin (Paramètres → Windows Update), puis relance.", false, []));
        if (DefenderRunning(c)) list.Add(new(IdleKind.DefenderScan, "Microsoft Defender analyse le PC", "Attends la fin de l'analyse (Sécurité Windows), puis relance.", false, []));

        // 6. Téléchargement en cours : par programme (traces réseau de Windows), sinon « source inconnue ».
        if (s.DownloadMbps is { } mbps && mbps >= DownloadMbps)
        {
            var sources = DownloadSources(s);
            var label = sources.Count > 0 ? string.Join(", ", sources.Select(x => $"{x.Name} ({Rate(x.Mbps)})")) : "source inconnue";
            var advice = sources.Any(x => x.Name == "Steam") ? "Mets le téléchargement en pause dans Steam (page Téléchargements), puis relance."
                : sources.Any(x => x.IsLauncher) ? "Mets le téléchargement en pause dans le lanceur, puis relance."
                : sources.Any(x => x.IsWindows) ? "Windows télécharge des mises à jour (Windows Update ou Microsoft Store) : attends la fin, puis relance."
                : sources.Any(x => x.IsSync) ? "Mets la synchronisation en pause : clic sur son icône près de l'horloge."
                : "Attends la fin du téléchargement, ou mets-le en pause.";
            list.Add(new(IdleKind.Download, $"Téléchargement en cours ({Rate(mbps)}) : {label}", advice, false, []));
        }

        // 7. Programmes qui prennent du processeur en continu (hors tolérés et déjà comptés).
        foreach (var g in s.Processes.Where(p => !c.Used.Contains(p.Id)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var ps = g.ToList();
            var cpu = Cpu(ps);
            if (cpu < CpuLimit(g.Key, CpuHogPercent) || IsTolerated(g.Key, ps)) continue;
            if (IsSystem(ps[0], s.WindowsDirectory))
                list.Add(new(IdleKind.SystemBusy, $"Windows travaille en fond ({g.Key}, {cpu:0} % d'un cœur{LaunchedBy(ps)})", "Attends quelques minutes que Windows termine, puis relance.", false, []));
            else
            {
                var close = c.Close(g.Key, ps);
                list.Add(new(IdleKind.CpuHog, $"{DisplayName(g.Key)} ({cpu:0} % d'un cœur{LaunchedBy(ps)})",
                    c.WithNoWindow("Ce programme travaille en continu : ferme-le s'il ne sert pas.", ps, close), false, close, g.Key));
            }
        }
        return list;
    }

    private static IdleBlocker VmBlocker(string vm, long? memory)
    {
        var wsl = vm.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase);
        var size = memory is > 0 ? $" : {Size(memory.Value)}" : "";
        return new(IdleKind.VirtualMachine, (wsl ? "Machine virtuelle ou WSL allumée" : $"Machine virtuelle allumée ({vm})") + size,
            wsl ? "Arrête ta machine virtuelle (WSL : « wsl --shutdown »)." : "Arrête ta machine virtuelle.", false, []);
    }

    private static bool UpdateRunning(Ctx c)
    {
        var update = WindowsUpdateProcesses.SelectMany(c.Named).ToList();
        foreach (var p in update) c.Used.Add(p.Id);
        return Cpu(update) >= UpdateCpuPercent || c.Named("TiWorker").Count > 0;
    }

    private static bool DefenderRunning(Ctx c)
    {
        var defender = DefenderProcesses.SelectMany(c.Named).ToList();
        foreach (var p in defender) c.Used.Add(p.Id);
        return c.Named("MpCmdRun").Count > 0 || Cpu(defender) >= DefenderCpuPercent;
    }

    /// <summary>
    /// Avant de jouer : une seule carte par programme, qui réunit tout ce qu'il fait (« Brave : 2,4 Go · télécharge à 3,8 Mo/s »),
    /// rangée dans la partie de sa gêne principale (connexion, puis mémoire, processeur, disque).
    /// </summary>
    private static IReadOnlyList<IdleBlocker> FindBeforeGaming(IdleSample s)
    {
        var c = new Ctx(s);
        var list = new List<IdleBlocker>();

        // Jeu ouvert : affiché seulement, jamais bloquant ni touché.
        foreach (var game in s.RunningGames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            list.Add(new(IdleKind.Game, $"Jeu ouvert : {game}", "Unpark ne touche jamais au jeu ni à son lanceur.", Blocking: false, []));
            foreach (var p in c.Named(game)) c.Used.Add(p.Id);
        }
        foreach (var vm in VirtualMachines.Where(v => c.Named(v).Count > 0))
        {
            list.Add(VmBlocker(vm, Mem(c.Named(vm))));
            foreach (var p in c.Named(vm)) c.Used.Add(p.Id);
        }
        if (UpdateRunning(c))
            list.Add(new(IdleKind.WindowsUpdate, "Windows Update installe des mises à jour",
                "Laisse-le finir avant de jouer, ou suspends les mises à jour pendant une semaine dans Paramètres → Windows Update.", false, [], null, WindowsUpdateUri));
        if (DefenderRunning(c))
            list.Add(new(IdleKind.DefenderScan, "Microsoft Defender analyse le PC", "Laisse-le finir : Unpark ne l'arrête jamais.", false, []));

        // Téléchargements : ceux des programmes vont dans leur carte ; Windows, programmes protégés ou inconnus : une carte à part.
        var downloadOn = s.DownloadMbps is { } total && total >= DownloadMbps;
        var sources = downloadOn ? DownloadSources(s) : [];
        var downloading = downloadOn ? DownloadPids(s) : new HashSet<int>();
        bool OwnCard(DownloadSource x) => x.Process is { } proc && !x.IsWindows && c.Named(proc) is { Count: > 0 } ps
                                          && !IsTolerated(proc, ps) && !IsSystem(ps[0], s.WindowsDirectory) && ps.Any(p => !c.Used.Contains(p.Id));
        var byProgram = sources.Where(OwnCard).ToDictionary(x => x.Process!, StringComparer.OrdinalIgnoreCase);
        var others = sources.Where(x => !OwnCard(x)).ToList();
        if (downloadOn && (others.Count > 0 || byProgram.Count == 0))
        {
            var windows = others.Any(x => x.IsWindows);
            list.Add(new(IdleKind.Download,
                others.Count > 0 ? "Téléchargement en cours : " + string.Join(", ", others.Select(x => $"{x.Name} ({Rate(x.Mbps)})"))
                    : $"Téléchargement en cours ({Rate(s.DownloadMbps!.Value)}) : source inconnue",
                windows ? "Windows télécharge des mises à jour : laisse-le finir, ou suspends-les pendant une semaine dans Paramètres → Windows Update."
                    : "Attends la fin du téléchargement, ou mets-le en pause.",
                false, [], null, windows ? WindowsUpdateUri : null));
        }

        // Programmes : une carte chacun.
        var lowMemory = s.TotalMemory is > 0 && s.AvailableMemory is { } free && free < LowFreeMemoryShare * s.TotalMemory.Value;
        var groups = s.Processes.Where(p => !c.Used.Contains(p.Id)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Ps: g.ToList())).ToList();
        var memoryRank = groups.Where(g => !IsTolerated(g.Name, g.Ps) && !IsSystem(g.Ps[0], s.WindowsDirectory) && Mem(g.Ps) > 0)
            .OrderByDescending(g => Mem(g.Ps)).Select((g, i) => (g.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, ps) in groups)
        {
            if (IsTolerated(name, ps)) continue;
            var cpu = Cpu(ps);
            var mem = Mem(ps);
            var disk = ps.Any(p => downloading.Contains(p.Id)) ? 0 : ps.Sum(p => p.DiskMBps ?? 0);
            if (IsSystem(ps[0], s.WindowsDirectory))
            {
                var cpuOn = cpu >= CpuLimit(name, CpuHogPercent);
                var diskOn = disk >= DiskHeavyMBps;
                if (!cpuOn && !diskOn) continue;
                var facts = new List<string>();
                if (cpuOn) facts.Add($"{cpu:0} % d'un cœur");
                if (diskOn) facts.Add($"lit ou écrit {MBps(disk)}");
                list.Add(new(cpuOn ? IdleKind.SystemBusy : IdleKind.DiskHeavy, $"Windows travaille en fond ({name} : {string.Join(" · ", facts)}{LaunchedBy(ps)})",
                    "Indexation, mise à jour ou maintenance : attends quelques minutes si tu peux.", false, []));
                continue;
            }

            var browser = Browsers.FirstOrDefault(b => b.Process.Equals(name, StringComparison.OrdinalIgnoreCase)).Name;
            var dl = byProgram.GetValueOrDefault(name);
            var memOn = browser is not null
                ? ps.Count >= BrowserHeavyProcesses || cpu >= BrowserHeavyCpuPercent || mem >= MemoryHogGb * Gb
                : mem >= MemoryHogGb * Gb || (lowMemory && memoryRank.GetValueOrDefault(name, int.MaxValue) < MemoryTopCount && mem >= MemoryTopGb * Gb);
            var cpuOnP = cpu >= BeforeGamingCpuPercent;
            var diskOnP = disk >= DiskHeavyMBps;
            if (dl is null && !memOn && !cpuOnP && !diskOnP) continue;

            var parts = new List<string>();
            var installer = cpuOnP && IsInstaller(name);
            if (installer) parts.Add("installation ou mise à jour en cours");
            if (dl is not null) parts.Add($"télécharge à {Rate(dl.Mbps)}");
            if (memOn && mem > 0) parts.Add(Size(mem) + (browser is not null ? $" ({ps.Count} processus)" : ""));
            else if (memOn) parts.Add($"{ps.Count} processus");
            if (cpuOnP) parts.Add($"{cpu:0} % d'un cœur");
            if (diskOnP) parts.Add($"lit ou écrit {MBps(disk)}");

            var kind = dl is not null ? IdleKind.Download : memOn ? (browser is not null ? IdleKind.Browser : IdleKind.MemoryHog)
                : cpuOnP ? IdleKind.CpuHog : IdleKind.DiskHeavy;
            var advice = kind switch
            {
                IdleKind.Download when dl!.Name == "Steam" => "Mets le téléchargement en pause dans Steam (page Téléchargements).",
                IdleKind.Download when dl!.IsLauncher => "Mets le téléchargement en pause dans le lanceur.",
                IdleKind.Download when dl!.IsSync => "Mets la synchronisation en pause : clic sur son icône près de l'horloge.",
                IdleKind.Download => "Attends la fin du téléchargement, mets-le en pause, ou ferme le programme s'il ne sert pas.",
                IdleKind.Browser => "Ferme-le, ou au moins les onglets avec des vidéos.",
                IdleKind.MemoryHog => "Ferme-le s'il ne sert pas pendant la partie.",
                IdleKind.CpuHog when installer => "Laisse-la finir avant de jouer.",
                IdleKind.CpuHog => "Ce programme travaille en continu : ferme-le s'il ne sert pas.",
                _ => "Mise à jour ou synchronisation en cours : mets-la en pause ou ferme-le s'il ne sert pas.",
            };
            var close = c.Close(name, ps);
            var launched = cpuOnP && dl is null && !memOn ? LaunchedBy(ps) : "";
            list.Add(new(kind, $"{browser ?? DisplayName(name)} : {string.Join(" · ", parts)}{launched}", c.WithNoWindow(advice, ps, close), false, close, name,
                dl?.Name == "Steam" ? SteamDownloadsUri : null));
        }
        return list;
    }

    /// <summary>Nom affiché : nom connu (« Google Chrome », « Steam »…), sinon le nom du processus avec sa majuscule (« Brave »).</summary>
    public static string DisplayName(string process)
    {
        var known = Browsers.Concat(Launchers).Concat(SyncApps).Concat(Torrents)
            .FirstOrDefault(x => x.Process.Equals(process, StringComparison.OrdinalIgnoreCase)).Name;
        if (known is not null) return known;
        return process.Length == 0 ? process : char.ToUpper(process[0], Fr) + process[1..];
    }

    private const double Gb = 1024d * 1024 * 1024;
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Taille lisible : « 2,4 Go » ou « 850 Mo ».</summary>
    public static string Size(double bytes) => bytes >= Gb ? (bytes / Gb).ToString("0.0", Fr) + " Go" : Math.Round(bytes / (1024 * 1024)).ToString("0", Fr) + " Mo";

    private static string MBps(double v) => v.ToString("0", Fr) + " Mo/s";

    /// <summary>
    /// RAM libre, pour information seulement : « RAM libre : 5,2 Go sur 16 Go ». Depuis la v1.7.0, plus de comparaison après une
    /// fermeture (avant, puis maintenant) : libérer de la RAM n'est pas un objectif (<see cref="RamCacheNote"/>).
    /// </summary>
    public static string? MemoryText(IdleSample s)
    {
        if (s.TotalMemory is not > 0 || s.AvailableMemory is not { } free) return null;
        return $"RAM libre : {Size(free)} sur {Math.Round(s.TotalMemory.Value / Gb):0} Go";
    }

    /// <summary>Affiché sous la RAM libre : peu de RAM libre n'est pas un problème en soi.</summary>
    public const string RamCacheNote =
        "Windows utilise la RAM libre comme cache, c'est normal : peu de RAM libre n'est pas un problème. Seul un programme lourd inutile pendant la partie vaut d'être fermé.";

    /// <summary>Installateur ou programme de mise à jour (d'après son nom).</summary>
    public static bool IsInstaller(string name) =>
        new[] { "setup", "install", "updater", "update" }.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>Résumé de la fenêtre « Avant de jouer » (le jeu ouvert ne compte pas comme une gêne).</summary>
    public static string BeforeGamingSummary(IReadOnlyList<IdleBlocker> blockers)
    {
        var n = blockers.Count(b => b.Kind != IdleKind.Game);
        return n == 0 ? "Prêt à jouer" : n == 1 ? "1 chose peut te gêner" : $"{n} choses peuvent te gêner";
    }

    /// <summary>Débit lisible, toujours en Mo/s (« 4,3 Mo/s », « 0,3 Mo/s »).</summary>
    public static string Rate(double mbps) => (mbps / 8).ToString(mbps / 8 >= 0.1 ? "0.#" : "0.##", Fr) + " Mo/s";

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
                    : g.Any(x => x.Windows) || g.Key == "programme déjà fermé" ? g.Key : DisplayName(g.Key),
                g.Sum(x => x.Value) * 8 / s.SampleSeconds / 1_000_000,
                Launchers.Any(l => l.Process.Equals(g.Key, StringComparison.OrdinalIgnoreCase)),
                g.Any(x => x.Windows),
                SyncApps.Any(a => a.Process.Equals(g.Key, StringComparison.OrdinalIgnoreCase)),
                g.Any(x => x.Windows) || g.Key == "programme déjà fermé" ? null : g.Key))
            .ToList();
        var total = groups.Sum(x => x.Mbps);
        if (total <= 0) return [];
        return groups.Where(x => x.Mbps >= DownloadSourceMinMbps && x.Mbps >= DownloadSourceShare * total)
            .OrderByDescending(x => x.Mbps).Take(3)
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
        ps.Select(p => p.Parent).FirstOrDefault(n => n is not null && !n.StartsWith('[') && !IsKernel(n)
                                                      && !SystemProcesses.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase))) is { } parent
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
