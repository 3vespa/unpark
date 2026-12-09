using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Unpark.Core.Logging;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Tests sous charge du diagnostic avancé sur Windows : processeur (1 cœur puis tous les cœurs, calculs vérifiés, fréquence relevée)
/// et RAM (débit, latence, mémoire libre). Aucun pilote : compteurs PDH et journal de Windows seulement. Rien n'est écrit sur le disque.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsLoadStages
{
    public static readonly TimeSpan SingleCore = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan AllCores = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan Bandwidth = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan Latency = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan FreeMemory = TimeSpan.FromSeconds(35);
    public static readonly TimeSpan GraphicsLoad = TimeSpan.FromSeconds(60);

    /// <summary>Premières secondes de chaque charge ignorées dans les relevés : le temps que le boost se stabilise.</summary>
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(3);

    private const long Mb = 1024L * 1024;
    private const long Gb = 1024 * Mb;

    /// <param name="exePath">Unpark.exe, relancé avec « --charge-gpu » pour la charge de la carte graphique.</param>
    public static IReadOnlyList<AdvancedStage> Create(IActionLog log, string? exePath) =>
    [
        new(AdvancedComponent.Processor, "processeur", (_, progress, stop) => Processor(log, progress, stop)),
        new(AdvancedComponent.Memory, "RAM", (quick, progress, stop) => Memory(log, quick, progress, stop)),
        new(AdvancedComponent.Graphics, "carte graphique", (quick, progress, stop) => Graphics(log, exePath, quick, progress, stop)),
        new(AdvancedComponent.Storage, "SSD", (quick, progress, stop) => Storage(log, quick, progress, stop)),
        new(AdvancedComponent.Latency, "latence des pilotes (30 s, ne touche à rien)", (_, progress, stop) => DriverLatency(log, progress, stop)),
    ];

    // ---------- Latence DPC/ISR ----------

    /// <summary>Session ETW du noyau pendant 30 s, PC au repos (aucun jeu ouvert : le diagnostic avancé le refuse).</summary>
    private static ComponentResult DriverLatency(IActionLog log, IProgress<string> progress, CancellationToken stop)
    {
        progress.Report("latence des pilotes : mesure de 30 secondes, ne touche à rien…");
        var m = EtwDpcTrace.Measure(DpcLatency.Duration, stop);
        log.Info(m.Busy
            ? "Diagnostic avancé : latence non mesurée (session du noyau déjà utilisée par une autre application)"
            : $"Diagnostic avancé : latence {m.Events} mesures, {m.Lost} perdues, DPC max {m.MaxDpcUs:0} µs, ISR max {m.MaxIsrUs:0} µs, " +
              $"pires : {string.Join(", ", m.Drivers.Take(5).Select(d => $"{d.Driver} {d.MaxUs:0} µs"))}");
        return AdvancedRules.Latency(m);
    }

    // ---------- SSD ----------

    /// <summary>
    /// Disque qui contient Windows, sur un fichier temporaire de 1 Go dans %LocalAppData%\Unpark (écrit, relu, supprimé).
    /// Pas fait s'il reste moins de 6 Go libres.
    /// </summary>
    private static ComponentResult Storage(IActionLog log, DiagnosticData quick, IProgress<string> progress, CancellationToken stop)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unpark");
        Directory.CreateDirectory(folder);
        var drive = new DriveInfo(Path.GetPathRoot(folder)!);
        var letter = drive.Name.TrimEnd('\\');
        if (drive.AvailableFreeSpace < AdvancedRules.StorageFileBytes + AdvancedRules.StorageSpareBytes)
        {
            log.Info($"Diagnostic avancé : SSD non testé, {drive.AvailableFreeSpace >> 20} Mo libres sur {letter}");
            return AdvancedRules.StorageNoSpace(letter, drive.AvailableFreeSpace);
        }
        var disk = quick.Disks.FirstOrDefault(d => d.DriveLetters.Contains(letter, StringComparer.OrdinalIgnoreCase));
        var free = drive.TotalSize > 0 ? 100.0 * drive.AvailableFreeSpace / drive.TotalSize : (double?)null;
        var tempBefore = SsdTemperature(log, letter);
        var run = StorageTest.Run(Path.Combine(folder, "test-ssd.tmp"), AdvancedRules.StorageFileBytes, unbuffered: true, progress, stop);
        // Lien PCIe lu juste après le test (SSD encore actif) ; facultatif.
        var tempAfter = SsdTemperature(log, letter);
        var cpu = CpuName();
        PcieLink? link = null;
        try
        {
            var (l, raw) = WindowsPcie.ForDrive(letter, CpuReference.PcieGen(cpu)?.Gen);
            link = l;
            log.Info($"Diagnostic avancé : lien PCIe du disque {letter}, {raw}{(l is null ? " (non utilisé)" : "")}");
        }
        catch (Exception e)
        {
            log.Warn($"Diagnostic avancé : lien PCIe du disque illisible ({e.Message})");
        }
        var m = new StorageMeasures(letter, disk?.Model, disk?.Media, run.FileBytes, run.SeqReadMBps, run.SeqWriteMBps,
            run.RandomReadIops, run.RandomLatencyUs, run.Errors, free, link, cpu, tempBefore, tempAfter, run.WriteStartMBps, run.WriteEndMBps);
        log.Info($"Diagnostic avancé : disque {letter} « {m.Model} » ({m.Media}), lecture {m.SeqReadMBps:0} Mo/s, écriture {m.SeqWriteMBps:0} Mo/s, " +
                 $"4 Ko {m.RandomReadIops:0}/s ({m.RandomLatencyUs:0} µs), erreurs {m.Errors}, libre {free:0} %, " +
                 $"modèle reconnu : {SsdReference.Find(m.Model)?.Name ?? "non"}, température {tempBefore?.ToString() ?? "?"} → {tempAfter?.ToString() ?? "?"} °C, " +
                 $"écriture début {run.WriteStartMBps:0} / fin {run.WriteEndMBps:0} Mo/s, processeur « {m.Cpu} » PCIe {CpuReference.PcieGen(m.Cpu)?.Gen.ToString() ?? "inconnu"}");
        return AdvancedRules.Storage(m);
    }

    /// <summary>Relève la température du processeur chaque seconde pendant les charges et garde la plus haute (source exacte prioritaire).</summary>
    private sealed class TemperatureSampler : IDisposable
    {
        private readonly CancellationTokenSource _done = new();
        private Task<CpuTemperature?>? _task;

        public static TemperatureSampler Start(IActionLog log)
        {
            var s = new TemperatureSampler();
            s._task = Task.Run(async () =>
            {
                CpuTemperature? max = null;
                while (!s._done.IsCancellationRequested)
                {
                    try
                    {
                        if (WindowsCpuTemperature.Read() is { } t && (max is null || (t.Exact && !max.Exact) || (t.Exact == max.Exact && t.Celsius > max.Celsius)))
                            max = t;
                    }
                    catch (Exception e) { log.Warn($"Diagnostic avancé : température du processeur illisible ({e.Message})"); break; }
                    try { await Task.Delay(1000, s._done.Token); }
                    catch (OperationCanceledException) { break; }
                }
                return max;
            });
            return s;
        }

        public CpuTemperature? Stop()
        {
            _done.Cancel();
            try { return _task?.GetAwaiter().GetResult(); }
            catch { return null; }
        }

        public void Dispose()
        {
            _done.Cancel();
            _done.Dispose();
        }
    }

    private static int? SsdTemperature(IActionLog log, string letter)
    {
        try { return WindowsStorageHealth.TemperatureC(letter); }
        catch (Exception e)
        {
            log.Warn($"Diagnostic avancé : température du SSD illisible ({e.Message})");
            return null;
        }
    }

    private static string? CpuName()
    {
        try { return WindowsDiagnostics.Wmi(@"root\cimv2", "SELECT Name FROM Win32_Processor").Select(o => (o["Name"] as string)?.Trim()).FirstOrDefault(); }
        catch { return null; }
    }

    private static Dictionary<int, (string Name, TimeSpan Cpu)> SafeSnapshot()
    {
        try { return WindowsDiagnostics.Snapshot(); }
        catch { return []; }
    }

    /// <summary>Processus autres qu'Unpark (et ses aides de diagnostic), en % de tout le processeur pendant <paramref name="elapsed"/>.</summary>
    private static IReadOnlyList<ProcessUsage> OtherProcesses(Dictionary<int, (string Name, TimeSpan Cpu)> before,
        Dictionary<int, (string Name, TimeSpan Cpu)> after, TimeSpan elapsed)
    {
        var capacity = elapsed.TotalMilliseconds * Environment.ProcessorCount;
        if (capacity <= 0) return [];
        var self = Environment.ProcessId;
        return after
            .Where(p => p.Key != 0 && p.Key != self && before.TryGetValue(p.Key, out var b) && b.Name == p.Value.Name)
            .Select(p => new ProcessUsage(p.Value.Name, 100.0 * (p.Value.Cpu - before[p.Key].Cpu).TotalMilliseconds / capacity))
            .Where(p => p.Percent > 0 && !DiagnosticParsers.DiagnosticHelpers.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProcessUsage(g.Key, g.Sum(p => p.Percent)))
            .ToList();
    }

    // ---------- Carte graphique ----------

    /// <summary>
    /// Charge DirectX dans un processus à part (« Unpark.exe --charge-gpu=60 ») : si le pilote graphique plante ou se réinitialise,
    /// seul ce processus s'arrête, pas Unpark. Pendant ce temps, capteurs NVIDIA relevés chaque seconde (après 5 s de montée en charge).
    /// « Arrêter » ou une sécurité (carte trop chaude…) tue le processus de charge tout de suite.
    /// </summary>
    private static ComponentResult Graphics(IActionLog log, string? exePath, DiagnosticData quick, IProgress<string> progress, CancellationToken stop)
    {
        if (exePath is null || !File.Exists(exePath)) throw new InvalidOperationException("Unpark.exe introuvable pour lancer la charge");
        var hint = quick.Gpus.FirstOrDefault(g => g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))?.Name;
        using var nvml = NvmlGpu.Open(hint);
        var state = new GpuLoadState(null, 0, 0, TimeSpan.Zero, false, null);
        var gate = new object();
        var samples = new List<GpuSample>();
        ulong reasons = 0;

        var info = new System.Diagnostics.ProcessStartInfo(exePath, $"{GpuLoadProtocol.Arg}={(int)GraphicsLoad.TotalSeconds}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        using var child = System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("processus de charge non lancé");
        child.OutputDataReceived += (_, e) =>
        {
            if (e.Data?.StartsWith("info ", StringComparison.Ordinal) == true) log.Info($"Diagnostic avancé : charge graphique, {e.Data[5..]}");
            lock (gate) state = GpuLoadProtocol.Apply(state, e.Data);
        };
        child.BeginOutputReadLine();
        progress.Report($"carte graphique ({GraphicsLoad.TotalSeconds:0} s)…");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var deadline = GraphicsLoad + TimeSpan.FromSeconds(45); // préparation (compilation du calcul, 128 Mo envoyés) comprise
        try
        {
            while (!child.WaitForExit(1000))
            {
                if (stop.IsCancellationRequested) break;
                if (watch.Elapsed > deadline) throw new InvalidOperationException("la charge ne s'est pas terminée à temps");
                GpuLoadState now;
                lock (gate) now = state;
                // Capteurs seulement si la carte chargée est bien celle que lit NVML, après 5 s de charge.
                if (nvml is not null && now.Dispatches > 0 && now.Elapsed >= TimeSpan.FromSeconds(5) && SameCard(now.Adapter, nvml.Name))
                {
                    var sample = nvml.Sample();
                    samples.Add(sample);
                    reasons |= sample.ThrottleReasons ?? 0;
                }
            }
        }
        finally
        {
            if (!child.HasExited)
            {
                try { child.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* déjà fini */ }
                child.WaitForExit(5000);
            }
        }
        stop.ThrowIfCancellationRequested();
        child.WaitForExit(); // fin de la lecture de la sortie
        GpuLoadState final;
        lock (gate) final = state;
        if (final.Error is { } error) throw new InvalidOperationException(error);
        if (!final.Done) throw new InvalidOperationException($"le processus de charge s'est arrêté (code {child.ExitCode}) : pilote graphique réinitialisé ?");

        var sensors = nvml is not null && SameCard(final.Adapter, nvml.Name) && samples.Count > 0;
        var name = final.Adapter ?? hint ?? "carte graphique";
        var m = new GpuMeasures(name, final.Dispatches, final.Errors, final.Elapsed, sensors,
            Average(samples.Select(x => (double?)x.ClockMhz)), nvml?.MaxClockMhz, GpuReference.BoostMhz(name),
            Average(samples.Select(x => (double?)x.UtilizationPercent)), samples.Max(x => x.TemperatureC), sensors ? reasons & ~NvmlGpuBits.GpuIdle : 0);
        // « file vide » : fois où la carte a pu rester un instant sans calcul ; proche de 0 = la charge est restée continue (score comparable).
        log.Info($"Diagnostic avancé : carte graphique « {name} » {final.Dispatches} lancements, {final.Errors} erreurs, {m.Score:0} pts, " +
                 $"file vide {final.Starved} fois, dernier lot {final.Batch} lancements, " +
                 $"{m.ClockMhz:0} MHz (prévu {m.RatedBoostMhz}), utilisation {m.UtilizationPercent:0} %, max {m.MaxTemperatureC} °C, bridage 0x{m.ThrottleReasons:X}");
        return AdvancedRules.Graphics(m);
    }

    /// <summary>La carte chargée par DirectX est-elle celle que lit NVML ? (« NVIDIA GeForce RTX 4070 » des deux côtés)</summary>
    private static bool SameCard(string? adapter, string nvmlName) =>
        adapter is not null && adapter.Contains(nvmlName.Replace("NVIDIA ", ""), StringComparison.OrdinalIgnoreCase);

    private static ComponentResult Processor(IActionLog log, IProgress<string> progress, CancellationToken stop)
    {
        var started = DateTime.UtcNow;
        CpuCounters? counters = null;
        try { counters = new CpuCounters(); }
        catch (Exception e) { log.Warn($"Diagnostic avancé : compteurs du processeur illisibles ({e.Message})"); }
        try
        {
            using var temperatures = TemperatureSampler.Start(log);
            progress.Report($"processeur, 1 cœur ({SingleCore.TotalSeconds:0} s)…");
            var (single, singleSamples) = WithSamples(counters, () => CpuStress.Run(1, SingleCore, stop));
            var threads = Environment.ProcessorCount;
            progress.Report($"processeur, tous les cœurs ({threads} fils, {AllCores.TotalSeconds:0} s)…");
            // Temps processeur des autres programmes pendant la charge : au-delà de 5 %, le score multi-cœur est faussé (Defender, Windows Update…).
            var before = SafeSnapshot();
            var loadWatch = System.Diagnostics.Stopwatch.StartNew();
            var (multi, multiSamples) = WithSamples(counters, () => CpuStress.Run(threads, AllCores, stop));
            var others = OtherProcesses(before, SafeSnapshot(), loadWatch.Elapsed);

            int? firmware;
            try { firmware = WindowsDiagnostics.FirmwareThrottlingSince(started); }
            catch { firmware = null; }
            var nominal = Average(multiSamples.Concat(singleSamples).Select(s => s.NominalMhz));
            var temperature = temperatures.Stop();
            var cpuName = CpuName();
            var m = new CpuMeasures(single, multi, nominal,
                nominal * Average(singleSamples.Select(s => s.MaxCorePerformance)) / 100,
                nominal * Average(multiSamples.Select(s => s.TotalPerformance)) / 100,
                Average(multiSamples.Select(s => s.PerformanceLimit)), firmware, temperature, cpuName);
            log.Info($"Diagnostic avancé : température du processeur {(temperature is null ? "non disponible" : $"{temperature.Celsius:0.#} °C max ({temperature.Source})")}");
            log.Info($"Diagnostic avancé : processeur 1 cœur {single.Score:0}/s, {threads} fils {multi.Score:0}/s, erreurs {single.Errors + multi.Errors}, " +
                     $"base {m.BaseMhz:0} MHz, 1 cœur {m.SingleMhz:0} MHz, tous {m.MultiMhz:0} MHz, limite {m.PerformanceLimit:0} %, bridage microprogramme {firmware}");
            var result = AdvancedRules.Processor(m);
            var top = string.Join(", ", others.OrderByDescending(p => p.Percent).Take(3).Select(p => $"{p.Name} {p.Percent:0.#} %"));
            log.Info($"Diagnostic avancé : autres programmes pendant la charge tous les cœurs {others.Sum(p => p.Percent):0.#} % ({top})");
            return AdvancedRules.Disturbance(others) is { } disturbance ? AdvancedRules.Disturbed(result, disturbance) : result;
        }
        finally
        {
            counters?.Dispose();
        }
    }

    /// <summary>Lance la charge et relève les compteurs chaque seconde pendant ce temps (sans les premières secondes).</summary>
    private static (StressResult Result, List<CpuSample> Samples) WithSamples(CpuCounters? counters, Func<StressResult> load)
    {
        var samples = new List<CpuSample>();
        if (counters is null) return (load(), samples);
        using var done = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            counters.Sample(); // premier relevé des compteurs « taux » : sans valeur
            while (!done.IsCancellationRequested)
            {
                try { await Task.Delay(1000, done.Token); }
                catch (OperationCanceledException) { break; }
                var s = counters.Sample();
                if (watch.Elapsed >= WarmUp) lock (samples) samples.Add(s);
            }
        });
        var result = load();
        done.Cancel();
        sampler.Wait();
        return (result, samples);
    }

    private static double? Average(IEnumerable<double?> values)
    {
        var list = values.Where(v => v is > 0).Select(v => v!.Value).ToList();
        return list.Count > 0 ? list.Average() : null;
    }

    private static ComponentResult Memory(IActionLog log, DiagnosticData quick, IProgress<string> progress, CancellationToken stop)
    {
        var threads = Environment.ProcessorCount;
        progress.Report($"RAM, débit ({Bandwidth.TotalSeconds:0} s)…");
        var read = MemoryTests.ReadBandwidthGBps(512 * Mb, threads, Bandwidth, stop);
        stop.ThrowIfCancellationRequested();
        progress.Report($"RAM, latence ({Latency.TotalSeconds:0} s)…");
        var latency = MemoryTests.LatencyNs(256 * Mb, Latency, stop);
        stop.ThrowIfCancellationRequested();

        // Mémoire libre : 70 % de ce qui est disponible, en laissant toujours 1,5 Go à Windows, 32 Go au plus.
        var available = AvailablePhysicalBytes();
        var target = Math.Min(Math.Min((long)(available * 0.7), available - 3 * Gb / 2), 32 * Gb);
        progress.Report($"RAM, test de {Math.Max(0, target) / (double)Gb:0.#} Go de mémoire libre ({FreeMemory.TotalSeconds:0} s)…");
        var (tested, errors, passes) = target >= 256 * Mb
            ? MemoryTests.PatternTest(target, 256 * Mb, threads, FreeMemory, stop)
            : (0L, 0L, 0);
        var m = new MemoryMeasures(read, latency, tested, errors, passes);
        log.Info($"Diagnostic avancé : RAM lecture {read:0.0} Go/s, latence {latency:0} ns, {tested / Gb} Go testés, {passes} passes, {errors} erreurs");
        return AdvancedRules.Memory(m, quick.Ram, quick.Board?.CpuManufacturer, quick.Board);
    }

    private static long AvailablePhysicalBytes()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.AvailPhys : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
