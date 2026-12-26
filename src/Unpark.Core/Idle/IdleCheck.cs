using Unpark.Core.Gaming;
using Unpark.Core.Modes;

namespace Unpark.Core.Idle;

// « Le PC est-il au repos ? » (v1.6.4) : avant le Test de latence du Diagnostic, et plus tard le bouton « Avant de jouer ».
// Fonctions pures, testées. Rien n'est fermé automatiquement : « Fermer » envoie seulement la demande de fermeture de la fenêtre,
// au clic de l'utilisateur, et n'apparaît jamais pour un jeu, un processus de Windows ou un logiciel de la liste protégée.

public enum IdleKind { Game, VirtualMachine, Browser, CpuHog, WindowsUpdate, Download, DefenderScan, SystemBusy }

/// <summary>
/// Un processus vu pendant la vérification. Les jeux et les anti-triche ne sont jamais ouverts : <see cref="CpuPercent"/> et
/// <see cref="Path"/> restent null pour eux (seul leur nom est connu).
/// </summary>
/// <param name="CpuPercent">Processeur utilisé pendant l'échantillon, en % d'UN cœur (100 = un cœur entier) ; null si non lu.</param>
/// <param name="HasWindow">Une fenêtre principale visible.</param>
/// <param name="Path">Chemin complet du .exe, ou null s'il n'a pas pu (ou pas dû) être lu.</param>
/// <param name="IsService">Processus de la session 0 (services Windows et de logiciels).</param>
/// <param name="Parent">Nom du processus qui l'a lancé (liste des processus de Windows, sans l'ouvrir), s'il tourne encore.</param>
public sealed record IdleProcess(string Name, int Id, double? CpuPercent, bool HasWindow, string? Path, bool IsService, string? Parent = null);

/// <param name="RunningGames">Jeux reconnus par leur nom (voir RunningGames).</param>
/// <param name="DownloadMbps">Débit reçu sur les cartes réseau pendant l'échantillon, en Mbit/s ; null si non lu.</param>
/// <param name="ReceivedBytes">Octets reçus par identifiant de processus pendant l'échantillon (traces réseau de Windows) ; null si non lus.</param>
/// <param name="ServiceNames">Nom lisible des services Windows qui téléchargent (Windows Update…), par identifiant de leur processus svchost.</param>
public sealed record IdleSample(IReadOnlyList<IdleProcess> Processes, IReadOnlyList<string> RunningGames, double? DownloadMbps, string WindowsDirectory,
    IReadOnlyDictionary<int, long>? ReceivedBytes = null, double SampleSeconds = 3, IReadOnlyDictionary<int, string>? ServiceNames = null);

/// <summary>Programme qui télécharge, avec son débit.</summary>
public sealed record DownloadSource(string Name, double Mbps, bool IsLauncher, bool IsWindows);

/// <summary>Ce qui fausserait une mesure (ou gênerait en jeu).</summary>
/// <param name="Blocking">Empêche de continuer (jeu ouvert : règle anti-triche d'Unpark).</param>
/// <param name="CloseProcessIds">Processus à qui demander la fermeture au clic sur « Fermer » ; vide = information seulement.</param>
/// <param name="CloseName">Nom des processus à fermer (revérifié au clic : un identifiant peut avoir été réutilisé).</param>
public sealed record IdleBlocker(IdleKind Kind, string Label, string Advice, bool Blocking, IReadOnlyList<int> CloseProcessIds, string? CloseName = null)
{
    public bool CanClose => CloseProcessIds.Count > 0;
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
        ("RiotClientServices", "Riot Client"), ("upc", "Ubisoft Connect"), ("GalaxyClient", "GOG Galaxy"),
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

    public static IReadOnlyList<IdleBlocker> Find(IdleSample s)
    {
        var list = new List<IdleBlocker>();
        var used = new HashSet<int>();
        var byName = s.Processes.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        List<IdleProcess> Named(string name) => byName.TryGetValue(name, out var l) ? l : [];
        double Cpu(IEnumerable<IdleProcess> ps) => ps.Sum(p => p.CpuPercent ?? 0);

        // 1. Jeu ouvert : bloquant, sans « Fermer » ni « Continuer quand même » (Unpark ne touche jamais au processus d'un jeu).
        foreach (var game in s.RunningGames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            list.Add(new(IdleKind.Game, $"Jeu ouvert : {game}", "Ferme le jeu, puis relance.", Blocking: true, []));
            foreach (var p in Named(game)) used.Add(p.Id);
        }

        // 2. Machine virtuelle (ou WSL) allumée.
        foreach (var vm in VirtualMachines.Where(v => Named(v).Count > 0))
        {
            list.Add(new(IdleKind.VirtualMachine, vm.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase) ? "Machine virtuelle ou WSL allumée" : $"Machine virtuelle allumée ({vm})",
                vm.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase) ? "Arrête ta machine virtuelle (WSL : « wsl --shutdown »)." : "Arrête ta machine virtuelle.", false, []));
            foreach (var p in Named(vm)) used.Add(p.Id);
        }

        // 3. Navigateurs lourds.
        foreach (var (process, name) in Browsers)
        {
            var ps = Named(process);
            if (ps.Count == 0) continue;
            foreach (var p in ps) used.Add(p.Id);
            var cpu = Cpu(ps);
            if (ps.Count < BrowserHeavyProcesses && cpu < BrowserHeavyCpuPercent) continue;
            var why = ps.Count >= BrowserHeavyProcesses ? $"{ps.Count} processus (onglets, extensions)" : $"{cpu:0} % d'un cœur";
            list.Add(new(IdleKind.Browser, $"{name} ({why})", "Ferme-le, ou au moins les onglets avec des vidéos.", false, Closable(ps, s.WindowsDirectory), process));
        }

        // 4. Windows Update qui installe.
        var update = WindowsUpdateProcesses.SelectMany(Named).ToList();
        foreach (var p in update) used.Add(p.Id);
        if (Cpu(update) >= UpdateCpuPercent || Named("TiWorker").Count > 0)
            list.Add(new(IdleKind.WindowsUpdate, "Windows Update installe des mises à jour", "Attends la fin (Paramètres → Windows Update), puis relance.", false, []));

        // 5. Analyse Microsoft Defender.
        var defender = DefenderProcesses.SelectMany(Named).ToList();
        foreach (var p in defender) used.Add(p.Id);
        if (Named("MpCmdRun").Count > 0 || Cpu(defender) >= DefenderCpuPercent)
            list.Add(new(IdleKind.DefenderScan, "Microsoft Defender analyse le PC", "Attends la fin de l'analyse (Sécurité Windows), puis relance.", false, []));

        // 6. Téléchargement en cours : par programme (traces réseau de Windows), sinon « source inconnue ».
        if (s.DownloadMbps is { } mbps && mbps >= DownloadMbps)
        {
            var sources = DownloadSources(s);
            var label = sources.Count > 0 ? string.Join(", ", sources.Select(x => $"{x.Name} ({Rate(x.Mbps)})")) : "source inconnue";
            var advice = sources.Any(x => x.IsLauncher) ? "Mets le téléchargement en pause dans le lanceur, puis relance."
                : sources.Any(x => x.IsWindows) ? "Windows télécharge des mises à jour (Windows Update ou Microsoft Store) : attends la fin, puis relance."
                : "Attends la fin du téléchargement, ou mets-le en pause.";
            list.Add(new(IdleKind.Download, $"Téléchargement en cours ({Rate(mbps)}) : {label}", advice, false, []));
        }

        // 7. Programmes qui prennent du processeur en continu (hors tolérés et déjà comptés).
        foreach (var g in s.Processes.Where(p => !used.Contains(p.Id)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var ps = g.ToList();
            var cpu = Cpu(ps);
            if (cpu < CpuHogPercent || IsTolerated(g.Key, ps)) continue;
            if (IsSystem(ps[0], s.WindowsDirectory))
                list.Add(new(IdleKind.SystemBusy, $"Windows travaille en fond ({g.Key}, {cpu:0} % d'un cœur{LaunchedBy(ps)})", "Attends quelques minutes que Windows termine, puis relance.", false, []));
            else
                list.Add(new(IdleKind.CpuHog, $"{g.Key} ({cpu:0} % d'un cœur{LaunchedBy(ps)})", "Ce programme travaille en continu : ferme-le s'il ne sert pas.", false, Closable(ps, s.WindowsDirectory), g.Key));
        }
        return list;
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
                g.Key.Equals("svchost", StringComparison.OrdinalIgnoreCase) ? "service de Windows (svchost)" : g.Key,
                g.Sum(x => x.Value) * 8 / s.SampleSeconds / 1_000_000,
                Launchers.Any(l => l.Process.Equals(g.Key, StringComparison.OrdinalIgnoreCase)),
                g.Any(x => x.Windows)))
            .ToList();
        var total = groups.Sum(x => x.Mbps);
        if (total <= 0) return [];
        return groups.Where(x => x.Mbps >= DownloadSourceMinMbps && x.Mbps >= DownloadSourceShare * total)
            .OrderByDescending(x => x.Mbps).Take(3)
            .Select(x => x.IsLauncher ? x with { Name = Launchers.First(l => l.Process.Equals(x.Name, StringComparison.OrdinalIgnoreCase)).Name } : x)
            .ToList();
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

    /// <summary>Discord, Unpark et les logiciels RGB et de périphériques (liste protégée d'Unpark).</summary>
    public static bool IsTolerated(string name, IReadOnlyList<IdleProcess> ps) =>
        Tolerated.Any(t => name.Equals(t, StringComparison.OrdinalIgnoreCase)) ||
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
