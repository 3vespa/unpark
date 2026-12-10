using System.Globalization;
using System.Text.Json;
using Unpark.Core.Logging;

namespace Unpark.Core.Measurements;

/// <summary>Mesure du PC au repos : nombre de processus, RAM utilisée, processeur moyen, depuis combien de temps Windows tourne.</summary>
public sealed record SystemSnapshot(DateTime TakenUtc, int Processes, long RamUsedBytes, long RamTotalBytes, double CpuPercent, TimeSpan Uptime);

/// <summary>Accès à Windows pour une mesure (remplacé par un faux dans les tests).</summary>
public interface ISnapshotSource
{
    int ProcessCount();
    (long Used, long Total) Memory();
    /// <summary>Utilisation moyenne du processeur sur <paramref name="duration"/> (en %).</summary>
    double CpuPercent(TimeSpan duration, CancellationToken stop);
    TimeSpan Uptime();
}

/// <summary>Une ligne de comparaison avant / après.</summary>
public sealed record SnapshotDelta(string Label, string Before, string After, string Change, bool Better);

/// <summary>
/// Mesure avant / après un mode. Pour comparer honnêtement, les deux mesures se prennent dans les mêmes conditions : Windows démarré
/// depuis au moins <see cref="MinUptime"/> (sinon les programmes de démarrage tournent encore), rien d'ouvert, 60 s sans toucher au PC.
/// </summary>
public static class Snapshots
{
    public static readonly TimeSpan MinUptime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan CpuDuration = TimeSpan.FromSeconds(60);
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Temps à attendre avant une mesure juste (zéro si Windows tourne depuis assez longtemps).</summary>
    public static TimeSpan WaitBeforeMeasure(TimeSpan uptime) => uptime >= MinUptime ? TimeSpan.Zero : MinUptime - uptime;

    public static SystemSnapshot Take(ISnapshotSource source, Func<DateTime> utcNow, CancellationToken stop)
    {
        var cpu = source.CpuPercent(CpuDuration, stop); // d'abord le processeur : la lecture des processus et de la RAM ne le fausse pas
        var (used, total) = source.Memory();
        return new SystemSnapshot(utcNow(), source.ProcessCount(), used, total, cpu, source.Uptime());
    }

    public static IReadOnlyList<SnapshotDelta> Compare(SystemSnapshot before, SystemSnapshot after)
    {
        static string Mb(long b) => (b / 1048576.0).ToString("N0", Fr) + " Mo";
        static string Pct(double p) => p.ToString("0.0", Fr) + " %";
        var dProc = after.Processes - before.Processes;
        var dRam = after.RamUsedBytes - before.RamUsedBytes;
        var dCpu = after.CpuPercent - before.CpuPercent;
        return
        [
            new("Processus", before.Processes.ToString(Fr), after.Processes.ToString(Fr), (dProc > 0 ? "+" : "") + dProc.ToString(Fr), dProc < 0),
            new("RAM utilisée", Mb(before.RamUsedBytes), Mb(after.RamUsedBytes), (dRam > 0 ? "+" : dRam < 0 ? "−" : "") + Mb(Math.Abs(dRam)), dRam < 0),
            new("Processeur au repos", Pct(before.CpuPercent), Pct(after.CpuPercent),
                (dCpu > 0 ? "+" : dCpu < 0 ? "−" : "") + Math.Abs(dCpu).ToString("0.0", Fr) + " pt", dCpu < 0),
        ];
    }

    /// <summary>Avertissement si une mesure a été prise trop tôt après le démarrage (comparaison moins fiable), sinon null.</summary>
    public static string? Caveat(SystemSnapshot s) =>
        s.Uptime < MinUptime ? $"Mesure prise {s.Uptime.TotalMinutes:0} min après le démarrage de Windows : refais-la après 5 minutes de repos pour comparer honnêtement." : null;
}

/// <summary>Mesures gardées dans %AppData%\Unpark\mesures.json : la référence (avant) et la dernière mesure après.</summary>
public sealed class MeasurementStore(string file, IActionLog log)
{
    private sealed class Data
    {
        public SystemSnapshot? Before { get; set; }
        public string? BeforeLabel { get; set; }
        public SystemSnapshot? After { get; set; }
        public string? AfterLabel { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly object _lock = new();
    private Data _data = Load(file, log);

    public SystemSnapshot? Before { get { lock (_lock) return _data.Before; } }
    public SystemSnapshot? After { get { lock (_lock) return _data.After; } }
    /// <summary>Ce qui était appliqué au moment de la mesure (« Windows avant le mode Sain », « Mode Sain »).</summary>
    public string? BeforeLabel { get { lock (_lock) return _data.BeforeLabel; } }
    public string? AfterLabel { get { lock (_lock) return _data.AfterLabel; } }

    /// <summary>Nouvelle référence : l'ancienne mesure « après » ne compte plus.</summary>
    public void SetBefore(SystemSnapshot s, string label)
    {
        lock (_lock) { _data = new Data { Before = s, BeforeLabel = label }; Save(); }
        log.Info($"Mesure de référence ({label}) : {s.Processes} processus, {s.RamUsedBytes >> 20} Mo, processeur {s.CpuPercent:0.0} %");
    }

    public void SetAfter(SystemSnapshot s, string label)
    {
        lock (_lock) { _data.After = s; _data.AfterLabel = label; Save(); }
        log.Info($"Mesure après ({label}) : {s.Processes} processus, {s.RamUsedBytes >> 20} Mo, processeur {s.CpuPercent:0.0} %");
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(_data, Json));
        }
        catch (Exception e) { log.Warn($"Mesures non enregistrées ({e.Message})"); }
    }

    private static Data Load(string file, IActionLog log)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(file)) ?? new() : new(); }
        catch (Exception e)
        {
            log.Warn($"Mesures illisibles, ignorées ({e.Message})");
            return new();
        }
    }
}
