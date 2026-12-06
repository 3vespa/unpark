using System.Text.Json;
using System.Text.Json.Serialization;
using Unpark.Core.Logging;
using Unpark.Core.Registry;

namespace Unpark.Core.Backup;

/// <summary>Valeur d'origine sauvegardée : une valeur de registre, un texte (ex. GUID du plan actif), ou « n'existait pas ».</summary>
public sealed record BackupValue
{
    public bool Exists { get; init; }
    public RegValue? Registry { get; init; }
    public string? Text { get; init; }

    public static BackupValue Absent { get; } = new() { Exists = false };
    public static BackupValue Of(RegValue? value) => value is null ? Absent : new() { Exists = true, Registry = value };
    public static BackupValue OfText(string? value) => value is null ? Absent : new() { Exists = true, Text = value };

    public override string ToString() => !Exists ? "(absente)" : Registry?.ToString() ?? $"\"{Text}\"";
}

/// <summary>Les valeurs d'origine d'un réglage, enregistrées avant sa première modification.</summary>
public sealed class BackupEntry
{
    public required string SettingId { get; init; }
    public required string SettingName { get; init; }
    public DateTime FirstAppliedUtc { get; init; }
    /// <summary>
    /// Profil Windows (SID) dont les valeurs HKCU de ce réglage ont été modifiées. Absent dans les sauvegardes d'avant la v1.4.1 :
    /// elles visaient le profil du compte d'Unpark.
    /// </summary>
    public string? UserSid { get; init; }
    public Dictionary<string, BackupValue> Originals { get; init; } = [];
}

public sealed class BackupFile
{
    public int FormatVersion { get; set; } = 1;
    /// <summary>Dans l'ordre d'application : « Tout annuler » les défait dans l'ordre inverse.</summary>
    public List<BackupEntry> Entries { get; set; } = [];
    /// <summary>Réglages qui attendent un redémarrage, avec l'heure de la modification (UTC).</summary>
    public Dictionary<string, DateTime> PendingRestarts { get; set; } = [];
    public DateTime? RestorePointOfferedUtc { get; set; }
}

/// <summary>
/// Sauvegarde des valeurs d'origine : C:\ProgramData\Unpark\sauvegardes\SID\backup.json (SID du compte connecté ; avant la v1.4.1 :
/// %AppData%\Unpark\backup.json du compte d'Unpark, repris automatiquement par <see cref="ImportLegacy"/>).
/// Règles : une valeur d'origine n'est JAMAIS écrasée (appliquer deux fois garde l'état d'avant Unpark) ;
/// le fichier est écrit d'un coup (fichier temporaire puis remplacement) ; un fichier abîmé est mis de côté, jamais écrasé.
/// </summary>
public sealed class BackupStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _file;
    private readonly IActionLog _log;
    private readonly Func<DateTime> _utcNow;
    private readonly object _lock = new();
    private BackupFile _data;

    public BackupStore(string file, IActionLog log, Func<DateTime>? utcNow = null)
    {
        _file = file;
        _log = log;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _data = Load();
    }

    /// <summary>Profil (SID) visé par les valeurs HKCU, noté dans chaque nouvelle entrée.</summary>
    public string? UserSid { get; set; }

    /// <summary>Message à montrer si le fichier de sauvegarde était illisible au démarrage.</summary>
    public string? LoadWarning { get; private set; }

    public IReadOnlyList<BackupEntry> Entries
    {
        get { lock (_lock) return _data.Entries.ToList(); }
    }

    public bool HasAnyEntry
    {
        get { lock (_lock) return _data.Entries.Count > 0; }
    }

    public BackupEntry? Get(string settingId)
    {
        lock (_lock) return _data.Entries.FirstOrDefault(e => e.SettingId == settingId);
    }

    /// <summary>Enregistre la valeur d'origine, seulement si elle n'est pas déjà sauvegardée.</summary>
    public void RecordOriginal(string settingId, string settingName, string key, BackupValue value)
    {
        lock (_lock)
        {
            var entry = _data.Entries.FirstOrDefault(e => e.SettingId == settingId);
            if (entry is null)
            {
                entry = new BackupEntry { SettingId = settingId, SettingName = settingName, FirstAppliedUtc = _utcNow(), UserSid = UserSid };
                _data.Entries.Add(entry);
            }
            if (entry.Originals.ContainsKey(key)) return;
            entry.Originals[key] = value;
            Save();
        }
    }

    public BackupValue? GetOriginal(string settingId, string key)
    {
        lock (_lock)
        {
            var entry = _data.Entries.FirstOrDefault(e => e.SettingId == settingId);
            return entry is not null && entry.Originals.TryGetValue(key, out var v) ? v : null;
        }
    }

    /// <summary>À appeler une fois le réglage annulé avec succès.</summary>
    public void RemoveEntry(string settingId)
    {
        lock (_lock)
        {
            if (_data.Entries.RemoveAll(e => e.SettingId == settingId) > 0) Save();
        }
    }

    public void MarkRestartNeeded(string settingId)
    {
        lock (_lock)
        {
            _data.PendingRestarts[settingId] = _utcNow();
            Save();
        }
    }

    /// <summary>Réglages modifiés depuis le dernier démarrage de Windows (les plus anciens sont oubliés).</summary>
    public IReadOnlyList<string> PendingRestarts(DateTime lastBootUtc)
    {
        lock (_lock)
        {
            var done = _data.PendingRestarts.Where(p => p.Value <= lastBootUtc).Select(p => p.Key).ToList();
            if (done.Count > 0)
            {
                foreach (var id in done) _data.PendingRestarts.Remove(id);
                Save();
            }
            return _data.PendingRestarts.Keys.ToList();
        }
    }

    public DateTime? RestorePointOfferedUtc
    {
        get { lock (_lock) return _data.RestorePointOfferedUtc; }
    }

    public void MarkRestorePointOffered()
    {
        lock (_lock)
        {
            _data.RestorePointOfferedUtc = _utcNow();
            Save();
        }
    }

    /// <summary>
    /// Reprend une sauvegarde de l'ancien emplacement (%AppData%\Unpark\backup.json du compte d'Unpark) dans <paramref name="newFile"/>.
    /// Les entrées sans profil noté reçoivent <paramref name="legacySid"/> : les anciennes versions écrivaient HKCU dans le profil du compte
    /// dont c'était le dossier %AppData%, c'est donc là que « Tout annuler » devra les remettre. Les entrées déjà présentes dans la
    /// nouvelle sauvegarde gardent leur version (jamais écrasées). L'ancien fichier n'est jamais supprimé : il est renommé
    /// « backup.repris-DATE.json » à côté, une fois la nouvelle sauvegarde écrite. Un ancien fichier illisible est laissé tel quel.
    /// </summary>
    /// <returns>Nombre d'entrées reprises (0 s'il n'y avait rien à reprendre).</returns>
    public static int ImportLegacy(string newFile, string oldFile, string legacySid, IActionLog log, Func<DateTime>? utcNow = null)
    {
        if (!File.Exists(oldFile) || string.Equals(Path.GetFullPath(newFile), Path.GetFullPath(oldFile), StringComparison.OrdinalIgnoreCase)) return 0;
        var now = (utcNow ?? (() => DateTime.UtcNow))();
        BackupFile old;
        try
        {
            old = JsonSerializer.Deserialize<BackupFile>(File.ReadAllText(oldFile), Json) ?? throw new JsonException("fichier vide");
        }
        catch (Exception e)
        {
            log.Error($"Ancienne sauvegarde illisible ({oldFile}) : laissée en place, non reprise", e);
            return 0;
        }

        BackupFile target;
        if (File.Exists(newFile))
        {
            // Nouvelle sauvegarde illisible : on ne la remplace jamais (BackupStore la mettra de côté avec un message), rien n'est repris.
            try { target = JsonSerializer.Deserialize<BackupFile>(File.ReadAllText(newFile), Json) ?? throw new JsonException("fichier vide"); }
            catch (Exception e)
            {
                log.Error($"Sauvegarde {newFile} illisible : ancienne sauvegarde non reprise (laissée dans {oldFile})", e);
                return 0;
            }
        }
        else target = new BackupFile();

        var imported = 0;
        var kept = new List<string>();
        foreach (var entry in old.Entries)
        {
            if (target.Entries.Any(e => e.SettingId == entry.SettingId))
            {
                kept.Add(entry.SettingName);
                continue;
            }
            target.Entries.Add(entry.UserSid is null
                ? new BackupEntry { SettingId = entry.SettingId, SettingName = entry.SettingName, FirstAppliedUtc = entry.FirstAppliedUtc, UserSid = legacySid, Originals = entry.Originals }
                : entry);
            imported++;
        }
        foreach (var (id, when) in old.PendingRestarts)
            if (!target.PendingRestarts.TryGetValue(id, out var t) || t < when) target.PendingRestarts[id] = when;
        if (old.RestorePointOfferedUtc is { } offered && (target.RestorePointOfferedUtc is not { } mine || mine < offered))
            target.RestorePointOfferedUtc = offered;

        // 1. Nouvelle sauvegarde écrite d'un coup ; 2. seulement ensuite, l'ancienne est renommée (gardée).
        Directory.CreateDirectory(Path.GetDirectoryName(newFile)!);
        var tmp = newFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(target, Json));
        File.Move(tmp, newFile, overwrite: true);
        var aside = Path.Combine(Path.GetDirectoryName(oldFile)!, $"backup.repris-{now:yyyyMMdd-HHmmss}.json");
        File.Move(oldFile, aside);

        log.Info($"Sauvegarde « Tout annuler » reprise de {oldFile} vers {newFile} : {imported} réglage(s) repris" +
                 (kept.Count > 0 ? $", {kept.Count} déjà présent(s) gardé(s) dans la nouvelle ({string.Join(", ", kept)})" : "") +
                 $" ; ancien fichier gardé : {aside}");
        return imported;
    }

    private BackupFile Load()
    {
        if (!File.Exists(_file)) return new BackupFile();
        try
        {
            return JsonSerializer.Deserialize<BackupFile>(File.ReadAllText(_file), Json) ?? throw new JsonException("fichier vide");
        }
        catch (Exception e)
        {
            // On ne repart JAMAIS de zéro en écrasant un fichier abîmé : on le met de côté pour pouvoir le récupérer.
            var aside = Path.Combine(Path.GetDirectoryName(_file)!, $"backup.illisible-{_utcNow():yyyyMMdd-HHmmss}.json");
            try { File.Move(_file, aside); } catch { /* laissé en place */ }
            LoadWarning = $"Le fichier de sauvegarde était illisible. Il a été mis de côté ({Path.GetFileName(aside)}) : les réglages faits avant ne peuvent plus être annulés automatiquement.";
            _log.Error($"Sauvegarde illisible, mise de côté dans {aside}", e);
            return new BackupFile();
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var tmp = _file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_data, Json));
        File.Move(tmp, _file, overwrite: true);
    }
}
