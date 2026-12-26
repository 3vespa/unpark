using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Unpark.Core.Logging;
using Unpark.Core.Network;

namespace Unpark.Core.Diagnostics.Latency;

/// <summary>
/// Test de latence sur un vrai Windows (30 s, trois mesures en même temps). LECTURE SEULE : session ETW « NT Kernel Logger » de Windows
/// (aucun pilote noyau), minuteur d'Unpark lui-même (la résolution du minuteur de Windows est seulement lue), ouvertures de connexion
/// vers des serveurs publics d'Amazon (Paris, Francfort, Londres). Aucune donnée envoyée.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsLatencyTest
{
    public static LatencyTestResult Run(IActionLog log, IReadOnlyList<string>? background, Action<int>? secondsLeft = null, CancellationToken cancel = default)
    {
        var duration = LatencyRules.Duration;
        log.Info("Test de latence : début (30 s, lecture seule)" + (background is { Count: > 0 } ? $" avec en fond : {string.Join(", ", background)}" : ""));
        var drivers = Task.Factory.StartNew(() => Safe(log, "pilotes", () => EtwDpcTrace.Measure(duration, cancel)), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var timer = Task.Factory.StartNew(() => Safe(log, "minuteur", () => MeasureTimer(duration, cancel)), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var hosts = NetworkLatency.GameRegions.Where(r => LatencyRules.Regions.Contains(r.Label)).ToList();
        var regions = hosts.Select(r => Task.Factory.StartNew(() => NetworkLatency.Series(r.Label, r.Host, duration, cancel), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration && !cancel.IsCancellationRequested)
        {
            secondsLeft?.Invoke((int)Math.Ceiling((duration - clock.Elapsed).TotalSeconds));
            cancel.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(250));
        }
        secondsLeft?.Invoke(0);
        Task.WaitAll([drivers, timer, .. regions], TimeSpan.FromSeconds(15));

        var series = regions.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result).ToList();
        var result = new LatencyTestResult(drivers.IsCompletedSuccessfully ? drivers.Result : null, timer.IsCompletedSuccessfully ? timer.Result : null,
            series, background);
        log.Info($"Test de latence : pilotes {result.Drivers?.MaxDpcUs:0}/{result.Drivers?.MaxIsrUs:0} µs ({result.Drivers?.Worst?.Driver}), " +
                 $"minuteur {result.Timer?.P99Ms:0.###} ms (99 %), " + string.Join(", ", series.Select(r => $"{r.Label} {r.AverageMs:0} ms ({r.Received}/{r.Sent})")));
        return result;
    }

    private static T? Safe<T>(IActionLog log, string what, Func<T?> run) where T : class
    {
        try { return run(); }
        catch (Exception e)
        {
            log.Warn($"Test de latence : mesure « {what} » impossible ({e.Message})");
            return null;
        }
    }

    /// <summary>
    /// Minuteur haute précision de 1 ms armé en boucle (CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Windows 10 1803+) : retard de chaque réveil.
    /// Sans minuteur haute précision, rien n'est mesuré (le résultat serait faux).
    /// </summary>
    private static TimerLatency? MeasureTimer(TimeSpan duration, CancellationToken cancel)
    {
        var handle = CreateWaitableTimerExW(IntPtr.Zero, null, CreateWaitableTimerHighResolution, TimerAllAccess);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var late = new List<double>(40_000);
            var clock = Stopwatch.StartNew();
            var tick = Stopwatch.Frequency / 1000.0;
            while (clock.Elapsed < duration && !cancel.IsCancellationRequested)
            {
                long due = -10_000; // 1 ms, relatif, en unités de 100 ns
                var start = Stopwatch.GetTimestamp();
                if (!SetWaitableTimer(handle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) return null;
                if (WaitForSingleObject(handle, 1000) != 0) continue;
                var elapsedMs = (Stopwatch.GetTimestamp() - start) / tick;
                late.Add(Math.Max(0, elapsedMs - 1));
            }
            var (p99, max) = LatencyRules.Percentiles(late);
            double? current = null, coarsest = null;
            if (NtQueryTimerResolution(out var min, out _, out var cur) == 0)
            {
                current = cur / 10_000.0;
                coarsest = min / 10_000.0;
            }
            return new TimerLatency(late.Count, p99, max, current, coarsest);
        }
        finally { CloseHandle(handle); }
    }

    private const uint CreateWaitableTimerHighResolution = 0x2, TimerAllAccess = 0x1F0003;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completion, IntPtr arg, bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Lecture seule de la résolution du minuteur (en 100 ns) : minimum = la plus grossière, maximum = la plus fine.</summary>
    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(out uint minimum, out uint maximum, out uint current);
}
