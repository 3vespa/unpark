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

    /// <summary>Premières secondes de chaque charge ignorées dans les relevés : le temps que le boost se stabilise.</summary>
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(3);

    private const long Mb = 1024L * 1024;
    private const long Gb = 1024 * Mb;

    public static IReadOnlyList<AdvancedStage> Create(IActionLog log) =>
    [
        new(AdvancedComponent.Processor, "processeur", (_, progress, stop) => Processor(log, progress, stop)),
        new(AdvancedComponent.Memory, "RAM", (quick, progress, stop) => Memory(log, quick, progress, stop)),
    ];

    private static ComponentResult Processor(IActionLog log, IProgress<string> progress, CancellationToken stop)
    {
        var started = DateTime.UtcNow;
        CpuCounters? counters = null;
        try { counters = new CpuCounters(); }
        catch (Exception e) { log.Warn($"Diagnostic avancé : compteurs du processeur illisibles ({e.Message})"); }
        try
        {
            progress.Report($"processeur, 1 cœur ({SingleCore.TotalSeconds:0} s)…");
            var (single, singleSamples) = WithSamples(counters, () => CpuStress.Run(1, SingleCore, stop));
            var threads = Environment.ProcessorCount;
            progress.Report($"processeur, tous les cœurs ({threads} fils, {AllCores.TotalSeconds:0} s)…");
            var (multi, multiSamples) = WithSamples(counters, () => CpuStress.Run(threads, AllCores, stop));

            int? firmware;
            try { firmware = WindowsDiagnostics.FirmwareThrottlingSince(started); }
            catch { firmware = null; }
            var nominal = Average(multiSamples.Concat(singleSamples).Select(s => s.NominalMhz));
            var m = new CpuMeasures(single, multi, nominal,
                nominal * Average(singleSamples.Select(s => s.MaxCorePerformance)) / 100,
                nominal * Average(multiSamples.Select(s => s.TotalPerformance)) / 100,
                Average(multiSamples.Select(s => s.PerformanceLimit)), firmware);
            log.Info($"Diagnostic avancé : processeur 1 cœur {single.Score:0}/s, {threads} fils {multi.Score:0}/s, erreurs {single.Errors + multi.Errors}, " +
                     $"base {m.BaseMhz:0} MHz, 1 cœur {m.SingleMhz:0} MHz, tous {m.MultiMhz:0} MHz, limite {m.PerformanceLimit:0} %, bridage microprogramme {firmware}");
            return AdvancedRules.Processor(m);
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
        return AdvancedRules.Memory(m, quick.Ram, quick.Board?.CpuManufacturer);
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
