using System.Text.Json;
using Unpark.Core.Logging;

namespace Unpark.Core;

/// <summary>Préférences de l'appli (%AppData%\Unpark\preferences.json). Séparées de backup.json, qui ne contient que des valeurs d'origine.</summary>
public sealed class Preferences
{
    /// <summary>Rechercher, télécharger et installer les mises à jour automatiquement (activé par défaut).</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>v1.8.0 : icône près de l'horloge. null = pas encore demandé (question au premier lancement, « Non merci » par défaut).</summary>
    public bool? TrayIcon { get; set; }

    /// <summary>v1.8.0 : notification quand un vrai problème apparaît dans Mon PC (seulement avec l'icône, au plus une par jour).</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>v1.8.0 : bulle « Unpark reste près de l'horloge » déjà montrée (une seule fois, même si Unpark se relance).</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Mémoire des notifications : problèmes vus à la dernière vérification du jour.</summary>
    public List<string> NotifySeenKeys { get; set; } = [];
    public DateTime? LastNotifiedUtc { get; set; }
    public DateTime? LastCheckUtc { get; set; }
}

public sealed class PreferencesStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _file;
    private readonly IActionLog _log;
    private readonly object _lock = new();
    private Preferences _value;

    public PreferencesStore(string file, IActionLog log)
    {
        _file = file;
        _log = log;
        _value = Load();
    }

    public bool AutoUpdate
    {
        get { lock (_lock) return _value.AutoUpdate; }
        set
        {
            lock (_lock)
            {
                if (_value.AutoUpdate == value) return;
                _value.AutoUpdate = value;
                Save();
            }
            _log.Info($"Préférence : mises à jour automatiques {(value ? "activées" : "désactivées")}");
        }
    }

    public bool? TrayIcon
    {
        get { lock (_lock) return _value.TrayIcon; }
        set
        {
            lock (_lock)
            {
                if (_value.TrayIcon == value) return;
                _value.TrayIcon = value;
                Save();
            }
            _log.Info($"Préférence : icône près de l'horloge {(value == true ? "activée" : "désactivée")}");
        }
    }

    public bool Notifications
    {
        get { lock (_lock) return _value.Notifications; }
        set
        {
            lock (_lock)
            {
                if (_value.Notifications == value) return;
                _value.Notifications = value;
                Save();
            }
            _log.Info($"Préférence : notifications {(value ? "activées" : "désactivées")}");
        }
    }

    public bool TrayHintShown
    {
        get { lock (_lock) return _value.TrayHintShown; }
        set
        {
            lock (_lock)
            {
                if (_value.TrayHintShown == value) return;
                _value.TrayHintShown = value;
                Save();
            }
        }
    }

    public Bilan.NotifyState NotifyState
    {
        get { lock (_lock) return new Bilan.NotifyState(_value.NotifySeenKeys.ToList(), _value.LastNotifiedUtc, _value.LastCheckUtc); }
        set
        {
            lock (_lock)
            {
                _value.NotifySeenKeys = value.SeenKeys.ToList();
                _value.LastNotifiedUtc = value.LastNotifiedUtc;
                _value.LastCheckUtc = value.LastCheckUtc;
                Save();
            }
        }
    }

    private Preferences Load()
    {
        try
        {
            if (File.Exists(_file)) return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_file)) ?? new Preferences();
        }
        catch (Exception e)
        {
            _log.Warn($"Préférences illisibles, valeurs par défaut utilisées ({e.Message})");
        }
        return new Preferences();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_value, Json));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception e)
        {
            _log.Error("Préférences : enregistrement impossible", e);
        }
    }
}
