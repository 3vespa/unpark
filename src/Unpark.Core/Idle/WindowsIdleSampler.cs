using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;

namespace Unpark.Core.Idle;

/// <summary>
/// Échantillon de 3 s pour <see cref="IdleCheck"/>, sur un vrai Windows. LECTURE SEULE.
/// Anti-triche : les jeux et les anti-triche ne sont JAMAIS ouverts (même en lecture) : seul leur nom, donné par la liste des processus
/// de Windows, est utilisé. Les autres processus sont ouverts en « information limitée » (temps processeur et chemin du .exe), sans lire
/// leur mémoire.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsIdleSampler
{
    /// <summary>Attente maximale de la fin des commandes lancées par Unpark (lecture du Diagnostic), puis temps de calme avant de mesurer.</summary>
    /// <summary>Mesure des processus du noyau sans traces réseau, juste avant l'échantillon.</summary>
    public static readonly TimeSpan KernelQuietWindow = TimeSpan.FromSeconds(1.5);

    public static readonly TimeSpan ChildrenTimeout = TimeSpan.FromSeconds(15), CalmDelay = TimeSpan.FromSeconds(3);

    /// <summary>Services de Windows qui téléchargent, avec leur nom lisible (le premier trouvé l'emporte si plusieurs partagent un svchost).</summary>
    private static readonly (string Service, string Label)[] DownloadServices =
    [
        ("wuauserv", "Windows Update"), ("DoSvc", "Optimisation de distribution (Windows Update, Store)"),
        ("InstallService", "Microsoft Store (installation)"), ("BITS", "Service de transfert intelligent (BITS)"),
    ];

    /// <param name="libraryExes">.exe des bibliothèques de jeux déjà lus (sinon lus ici).</param>
    /// <param name="log">Journal (commandes d'Unpark attendues ou ignorées).</param>
    /// <param name="calm">Diagnostic : attendre la fin des commandes d'Unpark puis 3 s de calme. Avant de jouer : non (Unpark ne fait rien d'autre).</param>
    public static IdleSample Sample(IRegistry registry, IReadOnlyCollection<string>? libraryExes = null, TimeSpan? duration = null,
        CancellationToken cancel = default, Action<string>? log = null, bool calm = true)
    {
        var exes = libraryExes ?? RunningGames.ScanLibraries(registry, TimeSpan.FromSeconds(3));
        var self = Environment.ProcessId;

        // 1. Les commandes lancées par Unpark (lecture du Diagnostic) doivent être terminées, puis quelques secondes de calme :
        //    sinon Unpark mesurerait son propre travail (et celui de Windows qui lui répond).
        var wait = Stopwatch.StartNew();
        while (calm && IdleCheck.Descendants(Snapshot().ToDictionary(e => e.Key, e => e.Value.Parent), self).Count > 0 && wait.Elapsed < ChildrenTimeout)
            cancel.WaitHandle.WaitOne(250);
        if (wait.Elapsed > TimeSpan.FromSeconds(1)) log?.Invoke($"Vérification du repos : fin des commandes d'Unpark attendue ({wait.Elapsed.TotalSeconds:0} s)");
        if (calm) cancel.WaitHandle.WaitOne(CalmDelay);
        cancel.ThrowIfCancellationRequested();

        var games = RunningGames.Match(RunningGames.ProcessNames(), exes);
        var skip = new HashSet<string>(games, StringComparer.OrdinalIgnoreCase);
        var sampleDuration = duration ?? IdleCheck.SampleDuration;

        // 2. Processus du noyau (System…) mesurés d'abord SANS traces réseau : on sait ainsi si c'est la mesure d'Unpark qui les occupe.
        var quiet = Times(skip, self);
        var quietWatch = Stopwatch.StartNew();
        cancel.WaitHandle.WaitOne(KernelQuietWindow);
        cancel.ThrowIfCancellationRequested();
        var quietAfter = Times(skip, self);
        var quietSeconds = quietWatch.Elapsed.TotalSeconds;

        // 3. Échantillon : processeur, débit total, octets reçus par processus (traces réseau, en parallèle).
        var network = Task.Factory.StartNew(() => EtwNetworkTrace.Measure(sampleDuration, cancel), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var before = Times(skip, self);
        var bytesBefore = ReceivedBytes();
        var watch = Stopwatch.StartNew();
        cancel.WaitHandle.WaitOne(sampleDuration);
        cancel.ThrowIfCancellationRequested();
        var after = Times(skip, self);
        var bytesAfter = ReceivedBytes();
        var seconds = watch.Elapsed.TotalSeconds;
        IReadOnlyDictionary<int, long>? received = null;
        try { if (network.Wait(TimeSpan.FromSeconds(8))) received = network.Result; }
        catch { received = null; }
        if (received is null) log?.Invoke("Vérification du repos : débit par programme non lu (traces réseau refusées par Windows)");

        // 4. Les processus d'Unpark et ceux qu'il a lancés ne comptent jamais.
        var tree = Snapshot();
        var ours = IdleCheck.Descendants(tree.ToDictionary(e => e.Key, e => e.Value.Parent), self);
        if (ours.Count > 0) log?.Invoke($"Vérification du repos : {ours.Count} commande(s) d'Unpark ignorée(s)");

        var processes = new List<IdleProcess>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == self || p.Id == 0 || ours.Contains(p.Id)) continue;
                string name;
                try { name = p.ProcessName; } catch { continue; }
                var closed = skip.Contains(name) || AntiCheat.IsAntiCheatProcess(name);
                double? cpu = null, disk = null;
                string? path = null;
                long? memory = null;
                if (!closed && before.TryGetValue(p.Id, out var b) && after.TryGetValue(p.Id, out var a))
                {
                    cpu = 100.0 * (a.Cpu - b.Cpu).TotalSeconds / seconds; // % d'un cœur
                    if (IdleCheck.IsKernel(name) && quiet.TryGetValue(p.Id, out var qb) && quietAfter.TryGetValue(p.Id, out var qa) && quietSeconds > 0)
                    {
                        // Gardé seulement ce qui existe sans les traces d'Unpark (le plus petit des deux).
                        var without = 100.0 * (qa.Cpu - qb.Cpu).TotalSeconds / quietSeconds;
                        log?.Invoke($"Vérification du repos : {name} : {without:0} % d'un cœur sans traces réseau, {cpu:0} % avec");
                        cpu = Math.Min(without, cpu.Value);
                    }
                    path = a.Path;
                    if (a.Io is { } ioA && b.Io is { } ioB) disk = Math.Max(0, (double)(ioA - ioB)) / seconds / 1_000_000;
                }
                // Mémoire : lue dans la liste des processus de Windows (aucun processus ouvert) ; jamais pour un jeu ni un anti-triche.
                if (!closed)
                {
                    try { memory = p.WorkingSet64; } catch { memory = null; }
                }
                bool hasWindow;
                try { hasWindow = p.MainWindowHandle != IntPtr.Zero; } catch { hasWindow = false; }
                int session;
                try { session = p.SessionId; } catch { session = -1; }
                var parent = tree.TryGetValue(p.Id, out var entry) && tree.TryGetValue(entry.Parent, out var pe) && entry.Parent != p.Id
                    ? Path.GetFileNameWithoutExtension(pe.Exe) : null;
                processes.Add(new IdleProcess(name, p.Id, cpu, hasWindow, path, session == 0, parent, memory, disk));
            }
        }
        double? mbps = bytesBefore is { } x && bytesAfter is { } y && seconds > 0 ? Math.Max(0, (y - x) * 8 / seconds / 1_000_000) : null;
        var mine = received?.Where(kv => !ours.Contains(kv.Key) && kv.Key != self).ToDictionary(kv => kv.Key, kv => kv.Value);
        var (total, available) = MemoryStatus();
        return new IdleSample(processes, games, mbps, Environment.GetFolderPath(Environment.SpecialFolder.Windows), mine, seconds, ServicePids(), total, available);
    }

    /// <summary>
    /// Liste des processus de Windows (identifiant, parent, nom du .exe) par un instantané « Toolhelp » : aucun processus n'est ouvert.
    /// </summary>
    private static Dictionary<int, (int Parent, string Exe)> Snapshot()
    {
        var map = new Dictionary<int, (int, string)>();
        var snap = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            for (var ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                map[(int)e.ProcessId] = ((int)e.ParentProcessId, e.ExeFile ?? "");
        }
        finally { CloseHandle(snap); }
        return map;
    }

    /// <summary>Identifiant du processus des services qui téléchargent (gestionnaire de services, lecture de l'état seulement).</summary>
    private static Dictionary<int, string> ServicePids()
    {
        var map = new Dictionary<int, string>();
        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero) return map;
        try
        {
            foreach (var (service, label) in DownloadServices)
            {
                var h = OpenServiceW(scm, service, ServiceQueryStatus);
                if (h == IntPtr.Zero) continue;
                try
                {
                    var status = new uint[9];
                    if (QueryServiceStatusEx(h, 0, status, 36, out _) && status[7] != 0) map.TryAdd((int)status[7], label);
                }
                finally { CloseServiceHandle(h); }
            }
        }
        finally { CloseServiceHandle(scm); }
        return map;
    }

    /// <summary>Temps processeur et chemin de chaque processus (sauf jeux, anti-triche et Unpark), en information limitée.</summary>
    private static Dictionary<int, (TimeSpan Cpu, string? Path, ulong? Io)> Times(HashSet<string> skip, int self)
    {
        var map = new Dictionary<int, (TimeSpan, string?, ulong?)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                string name;
                try { name = p.ProcessName; } catch { continue; }
                if (p.Id == self || p.Id == 0 || skip.Contains(name) || AntiCheat.IsAntiCheatProcess(name)) continue;
                var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)p.Id);
                if (handle == IntPtr.Zero) continue; // processus protégé : ni temps ni chemin
                try
                {
                    if (!GetProcessTimes(handle, out _, out _, out var kernel, out var user)) continue;
                    var cpu = TimeSpan.FromTicks(kernel + user);
                    var buffer = new StringBuilder(1024);
                    var size = buffer.Capacity;
                    var path = QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
                    // Lectures et écritures (disque, et une partie du réseau) : compteurs d'entrées-sorties de Windows.
                    ulong? io = GetProcessIoCounters(handle, out var counters) ? counters.ReadTransferCount + counters.WriteTransferCount : null;
                    map[p.Id] = (cpu, path, io);
                }
                finally { CloseHandle(handle); }
            }
        }
        return map;
    }

    /// <summary>Mémoire totale et disponible (GlobalMemoryStatusEx).</summary>
    private static (ulong? Total, ulong? Available) MemoryStatus()
    {
        var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) ? (m.TotalPhys, m.AvailPhys) : (null, null);
    }

    private static long? ReceivedBytes()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Sum(n => n.GetIPStatistics().BytesReceived);
        }
        catch { return null; }
    }

    /// <summary>
    /// « Fermer » : demande de fermeture de la fenêtre principale (comme un clic sur ✕). Jamais d'arrêt forcé. Refusé si le processus
    /// n'a plus le même nom (identifiant réutilisé) ou n'est pas fermable selon <see cref="IdleCheck.Closable"/>.
    /// </summary>
    public static bool RequestClose(int processId, string expectedName)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            if (!p.ProcessName.Equals(expectedName, StringComparison.OrdinalIgnoreCase)) return false;
            if (AntiCheat.IsAntiCheatProcess(p.ProcessName)) return false;
            return p.CloseMainWindow();
        }
        catch { return false; }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private const uint SnapProcess = 0x2, ScManagerConnect = 0x1, ServiceQueryStatus = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(IntPtr service, int infoLevel, [Out] uint[] buffer, int size, out int needed);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
