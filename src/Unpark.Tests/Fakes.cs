using Unpark.Core.Logging;
using Unpark.Core.Registry;
using Unpark.Core.RestorePoints;

namespace Unpark.Tests;

/// <summary>Faux registre en mémoire.</summary>
public sealed class FakeRegistry : IRegistry
{
    public Dictionary<RegPath, RegValue> Values { get; } = [];
    /// <summary>Si défini, Set() lève une erreur pour ce chemin (simule un accès refusé).</summary>
    public RegPath? FailOn { get; set; }
    /// <summary>Écritures acceptées sans erreur mais sans effet (simule une écriture partie dans un autre profil).</summary>
    public HashSet<RegPath> IgnoreWritesOn { get; } = [];
    /// <summary>Profils (SID) chargés dans HKEY_USERS ; null = tous.</summary>
    public HashSet<string>? LoadedHives { get; set; }
    public bool IsUserHiveLoaded(string sid) => LoadedHives is null || LoadedHives.Contains(sid);

    public RegValue? Get(RegPath path) => Values.TryGetValue(path, out var v) ? v : null;

    public void Set(RegPath path, RegValue value)
    {
        if (path == FailOn) throw new UnauthorizedAccessException("Accès refusé (simulé)");
        if (IgnoreWritesOn.Contains(path)) return;
        Values[path] = value;
    }

    public void Delete(RegPath path) => Values.Remove(path);

    public IReadOnlyList<string> ValueNames(RegHive hive, string key) =>
        Values.Keys.Where(p => p.Hive == hive && string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name).ToList();

    public IReadOnlyList<string> SubKeyNames(RegHive hive, string key) =>
        Values.Keys.Where(p => p.Hive == hive && p.Key.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Key[(key.Length + 1)..].Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed class MemoryLog : IActionLog
{
    public List<string> Lines { get; } = [];
    public void Info(string message) => Lines.Add("INFO " + message);
    public void Warn(string message) => Lines.Add("WARN " + message);
    public void Error(string message, Exception? exception = null) => Lines.Add("ERROR " + message);
}

public sealed class FakeRestoreApi : IRestorePointApi
{
    public DateTime? Latest { get; set; }
    /// <summary>Ce que fait Windows quand on demande une création : par défaut, en crée un « maintenant ».</summary>
    public Func<DateTime?>? OnCreate { get; set; }
    public int Calls { get; private set; }
    public int FallbackCalls { get; private set; }
    public Action? DuringCreate { get; set; }
    /// <summary>Simule une méthode WMI en échec.</summary>
    public Exception? WmiThrows { get; set; }
    public uint FallbackCode { get; set; }

    public DateTime? GetLatestUtc() => Latest;

    public uint Create(string description)
    {
        Calls++;
        DuringCreate?.Invoke();
        if (WmiThrows is not null) throw WmiThrows;
        Latest = OnCreate is null ? DateTime.UtcNow : OnCreate();
        return 0;
    }

    public uint CreateFallback(string description)
    {
        FallbackCalls++;
        if (FallbackCode != 0) return FallbackCode;
        Latest = OnCreate is null ? DateTime.UtcNow : OnCreate();
        return 0;
    }
}

/// <summary>Dossier temporaire supprimé à la fin du test.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "unpark-tests-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { }
    }
}

public static class EngineTestExtensions
{
    /// <summary>
    /// « Annuler » sur chaque ligne, du plus récent au plus ancien. Depuis le 10/12/2026, « Tout annuler » garde les valeurs de Windows
    /// remises par le Diagnostic ; le bouton de la ligne, lui, remet encore exactement l'état d'avant : c'est ce que vérifient ces tests.
    /// </summary>
    public static IReadOnlyList<Unpark.Core.Settings.OperationResult> RevertEachLine(this Unpark.Core.Settings.SettingsEngine engine, Unpark.Core.Backup.BackupStore backup) =>
        backup.Entries.Reverse().Select(e => engine.Revert(engine.Catalog.Single(s => s.Id == e.SettingId))).ToList();
}
