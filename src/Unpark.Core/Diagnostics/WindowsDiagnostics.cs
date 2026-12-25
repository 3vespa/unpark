using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Unpark.Core.Commands;
using Unpark.Core.Display;
using Unpark.Core.Logging;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.Startup;
using Unpark.Core.SystemInfo;

namespace Unpark.Core.Diagnostics;

/// <summary>
/// Lecture des infos du diagnostic sur un vrai Windows. LECTURE SEULE : rien n'est modifié.
/// Chaque partie est protégée : une lecture qui échoue donne « illisible » sans arrêter le diagnostic.
/// Aucun pilote noyau n'est utilisé (d'où la température du processeur « non disponible »).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDiagnostics(
    IRegistry registry, IPowerApi power, StartupService startup, ICommandRunner commands, IActionLog log, INetworkApi network,
    Unpark.Core.Gaming.ISearchIndexApi searchIndex, IServiceConfigApi services, Unpark.Core.Privacy.IScheduledTaskApi? tasks = null,
    Func<string, bool>? appliedByMaximal = null)
{
    private const string PingTarget = NetworkLatency.PingTarget;
    private static readonly TimeSpan CpuSample = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NetworkSample = TimeSpan.FromSeconds(20);

    /// <summary>Lance le diagnostic complet (≈ 35 s : mesures processeur et réseau en parallèle).</summary>
    public async Task<DiagnosticData> RunAsync(IProgress<string> progress, CancellationToken cancel = default)
    {
        log.Info("Diagnostic : début (lecture seule)");
        // Le réseau se mesure pendant les lectures ; le processeur est mesuré APRÈS, quand Unpark ne lit plus rien.
        // Les lectures réseau lourdes (WMI, PowerShell, ping des serveurs) sont faites avant la mesure du processeur.
        var netTask = Task.Run(() => MeasureNetwork(cancel), cancel);
        progress.Report("Lecture des cartes réseau et ping des serveurs de jeu…");
        var netContext = await Task.Run(() => Safe("cartes réseau", () => ReadNetworkContext(cancel)), cancel);

        progress.Report("Lecture de la mémoire, de l'écran et de la carte graphique…");
        var ram = await Task.Run(() => Safe("RAM", ReadRam), cancel);
        var displays = await Task.Run(() => Safe("écran", ReadDisplays) ?? [], cancel);
        var board = await Task.Run(() => Safe("carte mère", ReadBoard), cancel);
        var gpus = await Task.Run(() => Safe("carte graphique", ReadGpus) ?? [], cancel);
        progress.Report("Lecture du journal des erreurs (30 jours) et des disques…");
        var stability = await Task.Run(() => Safe("journal", ReadStability), cancel);
        var disks = await Task.Run(() => Safe("disques", ReadDisks) ?? [], cancel);
        var volumes = await Task.Run(() => Safe("lecteurs", ReadVolumes) ?? [], cancel);
        var games = await Task.Run(() => Safe("bibliothèques de jeux", () => Unpark.Core.Gaming.GameLibraries.Find(registry)) ?? [], cancel);
        var shaderCache = await Task.Run(() => Safe("cache de shaders", () => ReadShaderCache(gpus)), cancel);
        var amdChipset = board?.CpuName.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) == true
            ? Safe("pilote chipset AMD", () => Unpark.Core.Hardware.AmdChipset.Read(registry)) : null;
        var indexed = await Task.Run(() => Safe("indexation des jeux", () => games.Where(g => searchIndex.IsIndexed(g.Path) == true).Select(g => g.Path).ToList()), cancel);
        var version = Safe("version de Windows", () => WindowsVersionInfo.Read(registry).ToString()) ?? Environment.OSVersion.VersionString;

        progress.Report("Mesure du processeur au repos (30 s)… ne touche à rien pendant ce temps.");
        var (cpu, top) = await Task.Run(() => MeasureIdleCpu(cancel), cancel);
        var network = Complete(await netTask, netContext);
        var windows = Safe("Windows", () => ReadWindows(cpu, top, games, indexed));

        log.Info("Diagnostic : terminé");
        return new DiagnosticData(DateTime.Now, version, ram, displays, gpus, stability, disks, volumes, games, windows, network, board, shaderCache, amdChipset);
    }

    private T? Safe<T>(string what, Func<T> read) where T : class
    {
        try { return read(); }
        catch (Exception e)
        {
            log.Warn($"Diagnostic : lecture « {what} » impossible ({e.Message})");
            return null;
        }
    }

    // ---------- RAM ----------

    internal static RamData ReadRam()
    {
        var modules = Wmi(@"root\cimv2", "SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, DeviceLocator, BankLabel, PartNumber FROM Win32_PhysicalMemory")
            .Select(o => new RamModule(Long(o["Capacity"]), Int(o["Speed"]), Int(o["ConfiguredClockSpeed"]), Int(o["SMBIOSMemoryType"]),
                Str(o["DeviceLocator"]), Str(o["BankLabel"]), Str(o["PartNumber"]).Trim()))
            .ToList();
        var os = Wmi(@"root\cimv2", "SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem").FirstOrDefault();
        return new RamData(modules, Long(os?["TotalVisibleMemorySize"]) * 1024, Long(os?["FreePhysicalMemory"]) * 1024);
    }

    // ---------- Écran ----------

    internal static IReadOnlyList<DisplayData> ReadDisplays() => new WindowsDisplayModeApi().Displays();

    // ---------- Carte mère (guide XMP / EXPO) ----------

    internal static BoardData ReadBoard()
    {
        var board = Wmi(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var system = Wmi(@"root\cimv2", "SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        var cpu = Wmi(@"root\cimv2", "SELECT Manufacturer, Name FROM Win32_Processor").FirstOrDefault();
        return new BoardData(Str(board?["Manufacturer"]).Trim(), Str(board?["Product"]).Trim(),
            Str(system?["Manufacturer"]).Trim(), Str(system?["Model"]).Trim(), Str(cpu?["Manufacturer"]).Trim(), Str(cpu?["Name"]).Trim());
    }

    // ---------- Carte graphique ----------

    /// <summary>Cartes graphiques et pilotes par WMI seulement (rapide, sans nvidia-smi) : sert aussi au Bilan du PC.</summary>
    internal static IReadOnlyList<GpuData> ReadGpuDrivers() =>
        Wmi(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController")
            .Select(o => new GpuData(Str(o["Name"]), Str(o["DriverVersion"]),
                o["DriverDate"] is string d && d.Length >= 8 ? ManagementDateTimeConverter.ToDateTime(d) : null, null, false))
            .Where(g => !g.Name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase))
            .ToList();

    private IReadOnlyList<GpuData> ReadGpus()
    {
        var gpus = ReadGpuDrivers().Select(g => (g.Name, Driver: g.DriverVersion, Date: g.DriverDate)).ToList();

        NvidiaData? nvidia = null;
        var smi = new[]
        {
            Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
        }.FirstOrDefault(File.Exists);
        var hasNvidia = gpus.Any(g => g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
        if (hasNvidia && smi is not null)
        {
            var query = commands.Run(smi, "--query-gpu=temperature.gpu,pcie.link.gen.current,pcie.link.gen.max,pcie.link.width.current,pcie.link.width.max --format=csv,noheader,nounits");
            var memory = commands.Run(smi, "-q -d MEMORY");
            if (query.Ok) nvidia = DiagnosticParsers.ParseNvidiaQuery(query.Output, memory.Ok ? DiagnosticParsers.ParseBar1TotalMiB(memory.Output) : null);
            else log.Warn($"Diagnostic : nvidia-smi a échoué ({query.Text})");
            if (nvidia is { TemperatureC: null })
            {
                // Secours : certaines cartes renvoient « [N/A] » dans la requête courte.
                log.Info($"Diagnostic : température absente de la requête nvidia-smi (« {query.Output} »), seconde méthode");
                var temp = commands.Run(smi, "-q -d TEMPERATURE");
                if (temp.Ok) nvidia = nvidia with { TemperatureC = DiagnosticParsers.ParseNvidiaTemperature(temp.Output) };
            }
            if (nvidia is not null)
            {
                // Génération maximale de la carte seule : requête à part, car un pilote ancien qui ne connaît pas ce champ
                // ferait échouer toute la requête principale (température, PCIe).
                var gpuMax = commands.Run(smi, "--query-gpu=pcie.link.gen.gpumax --format=csv,noheader,nounits");
                if (gpuMax.Ok) nvidia = nvidia with { PcieGenGpuMax = DiagnosticParsers.ParseNvidiaInt(gpuMax.Output) };
            }
        }

        return gpus.Select(g =>
        {
            var isNvidia = g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);
            return new GpuData(g.Name, g.Driver, g.Date, isNvidia ? nvidia : null, isNvidia && smi is null);
        }).ToList();
    }

    // ---------- Stabilité ----------

    private static StabilityData ReadStability()
    {
        const string last30Days = "TimeCreated[timediff(@SystemTime) <= 2592000000]";
        var whea = Events($"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and {last30Days}]]");
        var kp41 = Events($"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and {last30Days}]]");
        var bsod = Events($"*[System[(Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] or Provider[@Name='BugCheck']) and EventID=1001 and {last30Days}]]");
        return new StabilityData(whea.Count, whea.Last, kp41.Count, kp41.Last, bsod.Count, bsod.Last);
    }

    /// <summary>Erreurs WHEA du journal Système depuis une heure UTC (diagnostic avancé : erreurs pendant le test).</summary>
    public static int WheaSince(DateTime startedUtc) => Events(Advanced.AdvancedRules.WheaXPathSince(startedUtc)).Count;

    /// <summary>
    /// Événements « la vitesse du processeur est limitée par le microprogramme » (Kernel-Processor-Power, ID 37) depuis une heure UTC :
    /// bridage par la chauffe ou la puissance, signalé par Windows sans pilote ni capteur de température.
    /// </summary>
    public static int FirmwareThrottlingSince(DateTime startedUtc) =>
        Events("*[System[Provider[@Name='Microsoft-Windows-Kernel-Processor-Power'] and EventID=37 and TimeCreated[@SystemTime>='" +
               startedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) + "']]]").Count;

    private static (int Count, DateTime? Last) Events(string xpath)
    {
        var query = new EventLogQuery("System", PathType.LogName, xpath) { ReverseDirection = true };
        using var reader = new EventLogReader(query);
        var count = 0;
        DateTime? last = null;
        for (var e = reader.ReadEvent(); e is not null && count < 1000; e = reader.ReadEvent())
        {
            using (e)
            {
                count++;
                last ??= e.TimeCreated;
            }
        }
        return (count, last);
    }

    // ---------- Stockage ----------

    internal static IReadOnlyList<DiskData> ReadDisks()
    {
        const string storage = @"root\Microsoft\Windows\Storage";
        var letters = Wmi(storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition")
            .Select(o => (Disk: Long(o["DiskNumber"]).ToString(), Letter: o["DriveLetter"] is char c && char.IsLetter(c) ? $"{c}:" : null))
            .Where(p => p.Letter is not null)
            .GroupBy(p => p.Disk)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(p => p.Letter!).OrderBy(l => l).ToList());

        return Wmi(storage, "SELECT DeviceId, FriendlyName, MediaType, BusType, HealthStatus FROM MSFT_PhysicalDisk")
            .Select(o =>
            {
                var media = Int(o["MediaType"]);
                var bus = Int(o["BusType"]);
                var type = media switch
                {
                    4 => bus == 17 ? "SSD NVMe" : "SSD",
                    3 => "HDD (disque dur)",
                    _ => bus == 17 ? "SSD NVMe" : bus == 7 ? "Disque USB" : "Type inconnu",
                };
                if (bus == 7 && media is 3 or 4) type += " externe (USB)";
                var health = Int(o["HealthStatus"]) switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => "Unknown" };
                return new DiskData(Str(o["FriendlyName"]), type, health, letters.GetValueOrDefault(Str(o["DeviceId"])) ?? []);
            })
            .ToList();
    }

    internal static IReadOnlyList<VolumeData> ReadVolumes() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new VolumeData(d.Name.TrimEnd('\\'), d.TotalSize, d.AvailableFreeSpace))
            .ToList();

    // ---------- Windows ----------

    private WindowsData ReadWindows(double? cpu, IReadOnlyList<ProcessUsage> top, IReadOnlyList<GameFolder> games, IReadOnlyList<string>? indexed)
    {
        var active = power.GetActiveScheme();
        var plan = power.GetSchemeName(active) ?? active.ToString();

        // Mode Jeu : activé par défaut quand la valeur n'existe pas.
        var gameMode = registry.Get(new RegPath(RegHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled")) is { } gm ? gm.Number != 0 : true;
        var hagsValue = registry.Get(new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"));
        bool? hags = hagsValue is null ? null : hagsValue.Number == 2;

        bool? hvci = null;
        try
        {
            var dg = Wmi(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard").FirstOrDefault();
            if (dg?["SecurityServicesRunning"] is uint[] running) hvci = running.Contains(2u);
        }
        catch { /* classe absente */ }
        hvci ??= registry.Get(new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled")) is { } e
            ? e.Number == 1 : null;

        const string prefs = @"Software\Microsoft\DirectX\UserGpuPreferences";
        var highPerf = registry.ValueNames(RegHive.CurrentUser, prefs)
            .Count(n => n != "DirectXUserGlobalSettings" &&
                        (registry.Get(new RegPath(RegHive.CurrentUser, prefs, n))?.Text ?? "").Contains("GpuPreference=2", StringComparison.OrdinalIgnoreCase));

        var startupEnabled = startup.List().Count(x => x.Enabled);
        var vanguard = Unpark.Core.Gaming.RiotVanguard.IsInstalled(registry);
        bool? modernStandby;
        try { modernStandby = power.IsModernStandby(); }
        catch { modernStandby = null; }
        var build = Safe("version de Windows", () => (object)WindowsVersionInfo.Read(registry).Build) is int b ? b : 0;
        var folders = games.Select(g => g.Path).ToList();
        // Overlays et programmes lourds : noms de la liste des processus, sans ouvrir aucun processus.
        var names = new List<string>();
        foreach (var p in Process.GetProcesses()) using (p) names.Add(p.ProcessName);
        return new WindowsData(plan, gameMode, hags, hvci, startupEnabled, cpu, top, power.HasBattery(), highPerf, vanguard, modernStandby,
            WindowsBuild: build,
            WindowedOptimizations: Unpark.Core.Gaming.GamingState.WindowedOptimizations(registry, build),
            WindowedOptimizationsForcedOff: Unpark.Core.Gaming.GamingState.WindowedOptimizationsForcedOff(registry, build),
            GameBarCaptures: Unpark.Core.Gaming.GamingState.GameBarCaptures(registry),
            GameBarBackgroundRecording: Unpark.Core.Gaming.GamingState.GameBarBackgroundRecording(registry),
            MouseAcceleration: Unpark.Core.Gaming.GamingState.MouseAcceleration(registry),
            VariableRefreshRate: Unpark.Core.Gaming.GamingState.VariableRefreshRate(registry),
            BackgroundApps: Unpark.Core.Gaming.BackgroundApps.Identify(names),
            IndexedGameFolders: indexed,
            GameGpuPreferences: Unpark.Core.Gaming.GamingState.GameGpuPreferences(registry, folders),
            // Confidentialité : réglages en place (lecture seule), Optimisation de la distribution comprise.
            // Seulement la section Confidentialité, et les réglages qui ont un effet sur ce PC (Edge, Recall, Windows 10 ou 11).
            PrivacyApplied: PrivacyDefinitions(registry, build).Count(d => Unpark.Core.Privacy.PrivacySettings.IsApplied(registry, d))
                + (registry.Get(Unpark.Core.Network.DeliveryOptimizationSetting.PolicyPath) is { } dop && Unpark.Core.Network.DeliveryOptimizationSetting.IsNoPeering(dop.Number) ? 1 : 0),
            PrivacyTotal: PrivacyDefinitions(registry, build).Count + 1,
            PrivacyRecommendedApplied: PrivacyDefinitions(registry, build).Count(d => d.DefaultChecked && Unpark.Core.Privacy.PrivacySettings.IsApplied(registry, d))
                + TaskGroups().Count(t => t.Def.DefaultChecked && t.Applied),
            PrivacyRecommendedTotal: PrivacyDefinitions(registry, build).Count(d => d.DefaultChecked) + TaskGroups().Count(t => t.Def.DefaultChecked),
            // Optionnels (décochés par défaut) pas encore appliqués, envoi P2P des mises à jour compris.
            PrivacyOptionalAvailable: PrivacyDefinitions(registry, build).Count(d => !d.DefaultChecked && !Unpark.Core.Privacy.PrivacySettings.IsApplied(registry, d))
                + TaskGroups().Count(t => !t.Def.DefaultChecked && !t.Applied)
                + (registry.Get(Unpark.Core.Network.DeliveryOptimizationSetting.PolicyPath) is { } dop2 && Unpark.Core.Network.DeliveryOptimizationSetting.IsNoPeering(dop2.Number) ? 0 : 1),
            WindowsEdition: registry.Get(new RegPath(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID"))?.Text,
            Hibernation: registry.Get(TrueShutdownSetting.HibernateEnabled) is not { Number: 0 },
            FastStartup: registry.Get(TrueShutdownSetting.HibernateEnabled) is not { Number: 0 } && registry.Get(TrueShutdownSetting.FastStartup) is not { Number: 0 },
            HiberfilBytes: HiberfilSize(),
            // Modifications déconseillées d'autres optimiseurs (services, maintenance, MMCSS, délais d'arrêt) : lecture seule.
            ChangedDefaults: Safe("valeurs de Windows", () =>
            {
                var withServices = new ServiceStartRegistry(registry, services); // services lus par QueryServiceConfig
                return (IReadOnlyList<ChangedDefault>)WindowsDefaults.Changed(withServices)
                    .Select(id => new ChangedDefault(id, WindowsDefaults.Find(id)!.Describe(withServices), appliedByMaximal?.Invoke(id) == true)).ToList();
            }));
    }

    /// <summary>Taille de hiberfil.sys à la racine du disque système (lue dans la liste du dossier, sans ouvrir le fichier).</summary>
    private static long? HiberfilSize()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var file = new DirectoryInfo(root).EnumerateFiles("hiberfil.sys", new System.IO.EnumerationOptions { AttributesToSkip = 0 }).FirstOrDefault();
            return file?.Length;
        }
        catch { return null; }
    }

    // ---------- Cache de shaders ----------

    /// <summary>
    /// Place occupée par le cache de shaders du pilote (NVIDIA : DXCache, GLCache ; AMD : DxCache, DxcCache, VkCache, GLCache),
    /// et place libre sur son disque. Le réglage de taille lui-même (panneau NVIDIA) n'est pas lu.
    /// </summary>
    private static ShaderCacheData? ReadShaderCache(IReadOnlyList<GpuData> gpus)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string vendor;
        string[] dirs;
        if (gpus.Any(g => g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)))
        {
            vendor = "NVIDIA";
            dirs = [Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache")];
        }
        else if (gpus.Any(g => g.Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || g.Name.StartsWith("AMD", StringComparison.OrdinalIgnoreCase)))
        {
            vendor = "AMD";
            dirs = [Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "DxcCache"), Path.Combine(local, "AMD", "VkCache"), Path.Combine(local, "AMD", "GLCache")];
        }
        else return null;

        long total = 0;
        foreach (var dir in dirs.Where(Directory.Exists))
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                total += file.Length;
        var root = Path.GetPathRoot(local) ?? "C:\\";
        long? free = null;
        try { free = new DriveInfo(root).AvailableFreeSpace; } catch { }
        return new ShaderCacheData(vendor, total, root.TrimEnd('\\'), free);
    }

    /// <summary>Utilisation moyenne du processeur sur 30 s (GetSystemTimes) et les programmes qui consomment le plus.</summary>
    private (double? Cpu, IReadOnlyList<ProcessUsage> Top) MeasureIdleCpu(CancellationToken cancel)
    {
        try
        {
            var before = Snapshot();
            if (!GetSystemTimes(out var idle1, out var kernel1, out var user1)) return (null, []);
            var watch = Stopwatch.StartNew();
            Task.Delay(CpuSample, cancel).Wait(cancel);
            if (!GetSystemTimes(out var idle2, out var kernel2, out var user2)) return (null, []);
            var after = Snapshot();

            var total = (kernel2 - kernel1) + (user2 - user1); // le temps « kernel » inclut le temps d'inactivité
            var cpu = total <= 0 ? 0 : 100.0 * (total - (idle2 - idle1)) / total;
            var capacity = watch.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
            var self = Environment.ProcessId;
            double Percent(int id) => after.TryGetValue(id, out var a) && before.TryGetValue(id, out var b)
                ? 100.0 * (a.Cpu - b.Cpu).TotalMilliseconds / capacity : 0;
            var processes = after
                .Where(p => p.Key != 0 && p.Key != self && before.ContainsKey(p.Key))
                .Select(p => new ProcessUsage(p.Value.Name, Percent(p.Key)))
                .GroupBy(p => p.Name)
                .Select(g => new ProcessUsage(g.Key, g.Sum(p => p.Percent)))
                .ToList();
            var corrected = DiagnosticParsers.CorrectIdleCpu(cpu, Percent(self), processes);
            log.Info($"Diagnostic : processeur {cpu:0.#} % mesuré, {corrected.Cpu:0.#} % hors Unpark et outils du diagnostic");
            return (corrected.Cpu, corrected.Top);
        }
        catch (Exception e)
        {
            log.Warn($"Diagnostic : mesure du processeur impossible ({e.Message})");
            return (null, []);
        }
    }

    internal static Dictionary<int, (string Name, TimeSpan Cpu)> Snapshot()
    {
        var map = new Dictionary<int, (string, TimeSpan)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                // Anti-triche : jamais ouverts, même en lecture (le nom vient de la liste des processus, sans les ouvrir).
                if (Unpark.Core.Gaming.AntiCheat.IsAntiCheatProcess(p.ProcessName)) continue;
                try { map[p.Id] = (p.ProcessName, p.TotalProcessorTime); }
                catch { /* processus protégé ou terminé */ }
            }
        }
        return map;
    }

    // ---------- Relecture rapide après un réglage ----------

    /// <summary>
    /// Relit seulement l'état des réglages (registre, cartes réseau, indexation), sans refaire les mesures (processeur, ping, disques…),
    /// pour mettre à jour les lignes du Diagnostic juste après une application ou une annulation. Quelques dixièmes de seconde.
    /// </summary>
    public DiagnosticData RefreshSettingsState(DiagnosticData d)
    {
        var windows = d.Windows;
        if (windows is not null)
        {
            var indexed = Safe("indexation des jeux", () => d.GameFolders.Where(g => searchIndex.IsIndexed(g.Path) == true).Select(g => g.Path).ToList());
            windows = Safe("Windows", () => ReadWindows(windows.IdleCpuPercent, windows.TopProcesses, d.GameFolders, indexed)) ?? windows;
        }
        var net = d.Network;
        if (net is not null)
        {
            if (Safe("réglages des cartes réseau", ReadAdapterTuning) is { } tuning)
                net = net with { PowerSaving = tuning.PowerSaving, WifiTuning = tuning.WifiTuning };
            if (net.DeliveryOptimization is { } dop)
                net = net with
                {
                    DeliveryOptimization = dop with
                    {
                        PolicyMode = registry.Get(Unpark.Core.Network.DeliveryOptimizationSetting.PolicyPath) is { Kind: RegKind.DWord } p ? (int)p.Number : null,
                    },
                };
        }
        return d with { Windows = windows, Network = net };
    }

    private sealed record AdapterTuning(IReadOnlyList<string> PowerSaving, IReadOnlyList<string> WifiTuning);

    private AdapterTuning ReadAdapterTuning()
    {
        var connected = network.Adapters().Where(a => a.Up && a.Physical).ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);
        var properties = network.AdvancedProperties().Where(p => connected.ContainsKey(p.AdapterGuid)).ToList();
        WifiLink? wifi = null;
        if (connected.Values.Any(a => a.Kind == NetKind.Wifi))
        {
            try { wifi = network.Wifi(); } catch { }
        }
        var band = wifi?.Band ?? WifiBand.Unknown;
        return new AdapterTuning(
            properties.Where(p => NetworkRules.PowerSavingFix(p) is not null).Select(p => $"{p.AdapterName} : {p.DisplayName} ({p.DisplayValue})").ToList(),
            properties.Where(p => connected[p.AdapterGuid].Kind == NetKind.Wifi && NetworkRules.WifiFix(p, band) is not null)
                .Select(p => $"{p.DisplayName} : {p.DisplayValue}").ToList());
    }

    // ---------- Réseau ----------

    /// <summary>Cartes réseau, Wi-Fi, économies d'énergie, Optimisation de la distribution, VPN et ping des serveurs de jeu.</summary>
    private sealed record NetworkContext(
        NetAdapterInfo? Main, WifiLink? Wifi, IReadOnlyList<string> PowerSaving, IReadOnlyList<string> WifiTuning,
        DeliveryOptimizationState? DeliveryOptimization, IReadOnlyList<VirtualAdapter> Virtuals, IReadOnlyList<ServerPing> Servers);

    private NetworkContext ReadNetworkContext(CancellationToken cancel)
    {
        var adapters = Safe("cartes réseau (WMI)", () => network.Adapters().ToList()) ?? [];
        var interfaces = NetworkInterface.GetAllNetworkInterfaces();
        var routeIndex = BestInterfaceIndex(PingTarget);

        // Carte de la connexion Internet : celle de la route vers Internet si c'est une vraie carte ; sinon (VPN) la vraie carte connectée qui a une passerelle.
        var withGateway = interfaces
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
            .Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var main = adapters.FirstOrDefault(a => a.Physical && a.Up && a.InterfaceIndex == routeIndex)
                   ?? adapters.FirstOrDefault(a => a.Physical && a.Up && withGateway.Contains(a.Guid))
                   ?? adapters.FirstOrDefault(a => a.Physical && a.Up);

        WifiLink? wifi = null;
        if (adapters.Any(a => a.Up && a.Kind == NetKind.Wifi))
        {
            try { wifi = network.Wifi(); }
            catch (Exception e) { log.Warn($"Diagnostic : lecture du Wi-Fi impossible ({e.Message})"); }
        }

        var connected = adapters.Where(a => a.Up && a.Physical).ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);
        var properties = Safe("propriétés des cartes réseau", () => network.AdvancedProperties().Where(p => connected.ContainsKey(p.AdapterGuid)).ToList()) ?? [];
        var powerSaving = properties.Where(p => NetworkRules.PowerSavingFix(p) is not null)
            .Select(p => $"{p.AdapterName} : {p.DisplayName} ({p.DisplayValue})").ToList();
        var band = wifi?.Band ?? WifiBand.Unknown;
        var wifiTuning = properties.Where(p => connected[p.AdapterGuid].Kind == NetKind.Wifi && NetworkRules.WifiFix(p, band) is not null)
            .Select(p => $"{p.DisplayName} : {p.DisplayValue}").ToList();

        // VPN et cartes virtuelles connectés (liste des interfaces de Windows, sans les pseudo-interfaces).
        var virtuals = interfaces
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Where(n => !connected.ContainsKey(n.Id) || !connected[n.Id].Physical)
            .Where(n => NetworkRules.IsVirtual(n.Name, n.Description) || n.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel)
            .Where(n => !n.Description.Contains("Teredo", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("ISATAP", StringComparison.OrdinalIgnoreCase))
            .Select(n => new VirtualAdapter(n.Name, n.Description,
                NetworkRules.IsVpn(n.Name, n.Description) || n.NetworkInterfaceType == NetworkInterfaceType.Ppp,
                Index(n) is { } i && i == routeIndex))
            .ToList();

        var servers = Safe("ping des serveurs de jeu", () => NetworkLatency.PingGameRegions(cancel).ToList()) ?? [];
        return new NetworkContext(main, wifi, powerSaving, wifiTuning, Safe("Optimisation de la distribution", ReadDeliveryOptimization), virtuals, servers);
    }

    private static int? Index(NetworkInterface n)
    {
        try { return n.GetIPProperties().GetIPv4Properties()?.Index; }
        catch { return null; }
    }

    /// <summary>Optimisation de la distribution : stratégie, choix de Paramètres (lecture seule) et octets envoyés à d'autres PC ce mois-ci.</summary>
    private DeliveryOptimizationState ReadDeliveryOptimization()
    {
        var policy = registry.Get(Unpark.Core.Network.DeliveryOptimizationSetting.PolicyPath) is { Kind: RegKind.DWord } p ? (int)p.Number : (int?)null;
        int? settings = null;
        try
        {
            // Choix fait dans Paramètres : rangé dans le profil du service réseau (lecture seule, jamais modifié par Unpark).
            using var users = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.Users, Microsoft.Win32.RegistryView.Registry64);
            using var key = users.OpenSubKey(@"S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings");
            if (key?.GetValue("DownloadMode") is int mode) settings = mode;
        }
        catch { /* profil non chargé */ }
        long? uploaded = null;
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var result = commands.Run(powershell, "-NoProfile -NonInteractive -Command \"Get-DeliveryOptimizationPerfSnapThisMonth | ConvertTo-Json -Compress\"");
        if (result.Ok) uploaded = DiagnosticParsers.ParseDeliveryOptimizationUpload(result.Output);
        else log.Info($"Diagnostic : statistiques de l'Optimisation de la distribution illisibles ({result.Text})");
        return new DeliveryOptimizationState(policy, settings, uploaded);
    }

    /// <summary>Ping de 1.1.1.1 toutes les 0,5 s pendant 20 s (moyenne, gigue, pertes), de la box en parallèle, et programmes qui utilisent le réseau.</summary>
    private NetworkData? MeasureNetwork(CancellationToken cancel)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .FirstOrDefault(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork));
            var gateway = nic?.GetIPProperties().GatewayAddresses
                .Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            var isWifi = nic?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;

            var usageTask = Task.Run(() => NetworkUsageMonitor.Measure(NetworkSample, log, cancel), cancel);
            var gatewayTask = gateway is null ? Task.FromResult<List<long>>([]) : Task.Run(() => PingSeries(gateway, 20, cancel), cancel);
            var count = (int)(NetworkSample.TotalMilliseconds / 500);
            var rtts = PingSeries(IPAddress.Parse(PingTarget), count, cancel);
            var gw = gatewayTask.Result;
            IReadOnlyList<ProcessNetUsage> top;
            try { top = usageTask.Result; }
            catch { top = []; }

            double? jitter = rtts.Count > 1 ? rtts.Zip(rtts.Skip(1), (a, b) => (double)Math.Abs(a - b)).Average() : null;
            return new NetworkData(PingTarget, count, rtts.Count, rtts.Count > 0 ? rtts.Average() : null, jitter,
                gw.Count > 0 ? gw.Average() : null, isWifi, TopProcesses: top.Take(5).ToList());
        }
        catch (Exception e)
        {
            log.Warn($"Diagnostic : mesure réseau impossible ({e.Message})");
            return null;
        }
    }

    /// <summary>Ajoute aux mesures de ping ce qui a été lu sur les cartes réseau.</summary>
    private static NetworkData? Complete(NetworkData? measured, NetworkContext? context)
    {
        if (measured is null || context is null) return measured;
        return measured with
        {
            IsWifi = context.Main is { } m ? m.Kind == NetKind.Wifi : measured.IsWifi,
            Adapter = context.Main,
            Wifi = context.Wifi,
            PowerSaving = context.PowerSaving,
            WifiTuning = context.WifiTuning,
            DeliveryOptimization = context.DeliveryOptimization,
            VirtualAdapters = context.Virtuals,
            GameServers = context.Servers,
        };
    }

    /// <summary>Carte que Windows utilise pour joindre une adresse (GetBestInterface), ou null.</summary>
    private static int? BestInterfaceIndex(string address)
    {
        try
        {
            var bytes = IPAddress.Parse(address).GetAddressBytes();
            return GetBestInterface(BitConverter.ToUInt32(bytes, 0), out var index) == 0 ? (int)index : null;
        }
        catch { return null; }
    }

    private static List<long> PingSeries(IPAddress target, int count, CancellationToken cancel)
    {
        using var ping = new Ping();
        var results = new List<long>();
        for (var i = 0; i < count && !cancel.IsCancellationRequested; i++)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var reply = ping.Send(target, 1000);
                if (reply.Status == IPStatus.Success) results.Add(reply.RoundtripTime);
            }
            catch (PingException) { }
            var wait = 500 - (int)watch.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep(wait);
        }
        return results;
    }

    // ---------- Outils ----------

    internal static List<ManagementBaseObject> Wmi(string scope, string query)
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        return searcher.Get().Cast<ManagementBaseObject>().ToList();
    }

    private static string Str(object? v) => v?.ToString() ?? "";
    private static int Int(object? v) => v is null ? 0 : (int)Convert.ToInt64(v);
    private static long Long(object? v) => v is null ? 0 : Convert.ToInt64(v);

    // ---------- API Windows (documentées) ----------

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    /// <summary>Tâches de télémétrie présentes sur ce PC (lecture seule) : groupe, et toutes ses tâches présentes désactivées.</summary>
    private IReadOnlyList<(Unpark.Core.Privacy.TaskGroupDef Def, bool Applied)> TaskGroups()
    {
        if (tasks is null) return [];
        try
        {
            return Unpark.Core.Privacy.TelemetryTasks.Definitions
                .Select(d => (Def: d, States: d.Tasks.Select(t => tasks.IsEnabled(t)).OfType<bool>().ToList()))
                .Where(x => x.States.Count > 0)
                .Select(x => (x.Def, x.States.All(e => !e)))
                .ToList();
        }
        catch (Exception e)
        {
            log.Warn($"Diagnostic : tâches planifiées illisibles ({e.Message})");
            return [];
        }
    }

    /// <summary>Réglages de la section Confidentialité proposés sur ce PC.</summary>
    internal static IReadOnlyList<Unpark.Core.Privacy.PrivacyDef> PrivacyDefinitions(IRegistry registry, int build)
    {
        var env = Unpark.Core.Privacy.PrivacyEnvironment.Detect(registry, build, Directory.Exists);
        return Unpark.Core.Privacy.PrivacySettings.Definitions
            .Where(d => d.Section == Unpark.Core.Privacy.PrivacySection.Privacy && Unpark.Core.Privacy.PrivacySettings.IsRelevant(d, env))
            .ToList();
    }
}
