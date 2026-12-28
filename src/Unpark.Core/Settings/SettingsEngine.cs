using Unpark.Core.Logging;

namespace Unpark.Core.Settings;

/// <param name="SettingId">Réglage concerné (null : résultat sans réglage précis).</param>
public sealed record OperationResult(bool Success, string Message, bool RestartRequired = false, string? SettingId = null);

/// <summary>
/// Applique / annule les réglages avec journal, gestion d'erreur et suivi des redémarrages.
/// Si Apply() échoue en cours de route, ce qui a déjà été modifié est remis à l'état d'origine.
/// Après chaque application, l'état est relu à la source que lit Windows (IsApplied) : si rien n'a changé, c'est une erreur
/// (jamais un faux succès), et ce qui a été écrit est annulé.
/// </summary>
/// <param name="resolver">Retrouve un réglage créé à la volée (ex. un programme au démarrage) à partir de son identifiant.</param>
/// <param name="failuresFile">Fichier où garder les échecs entre deux lancements (null : en mémoire seulement, comme dans les tests).</param>
public sealed class SettingsEngine(
    SettingContext ctx, IEnumerable<ISetting> catalog, Func<DateTime> lastBootUtc, Func<string, ISetting?>? resolver = null,
    string? failuresFile = null)
{
    private readonly Dictionary<string, ISetting> _catalog = catalog.ToDictionary(s => s.Id);
    private IActionLog Log => ctx.Log;

    public IReadOnlyCollection<ISetting> Catalog => _catalog.Values;

    // Dernier échec de chaque réglage (v1.5.0) : la ligne du réglage affiche « Échoué », jamais « Appliqué », jusqu'au prochain succès.
    // Gardé dans failuresFile (v1.6.0) : après un redémarrage, la ligne dit encore pourquoi le réglage n'a pas été appliqué.
    private readonly Dictionary<string, string> _failures = LoadFailures(failuresFile, ctx.Log);
    private readonly object _failuresLock = new();

    private static Dictionary<string, string> LoadFailures(string? file, IActionLog log)
    {
        if (file is null || !File.Exists(file)) return [];
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? []; }
        catch (Exception e)
        {
            log.Warn($"Liste des échecs illisible ({file}) : ignorée — {e.Message}");
            return [];
        }
    }

    /// <summary>Appelé sous _failuresLock.</summary>
    private void SaveFailures()
    {
        if (failuresFile is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(failuresFile)!);
            if (_failures.Count == 0) { File.Delete(failuresFile); return; }
            var tmp = failuresFile + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(_failures));
            File.Move(tmp, failuresFile, overwrite: true);
        }
        catch (Exception e) { Log.Warn($"Liste des échecs non enregistrée ({failuresFile}) : {e.Message}"); }
    }

    /// <summary>Raison du dernier échec d'application de ce réglage, ou null (jamais essayé, ou réussi depuis).</summary>
    public string? LastFailure(string settingId)
    {
        lock (_failuresLock) return _failures.GetValueOrDefault(settingId);
    }

    private OperationResult Track(ISetting setting, OperationResult result)
    {
        lock (_failuresLock)
        {
            var changed = result.Success ? _failures.Remove(setting.Id) : _failures.GetValueOrDefault(setting.Id) != result.Message;
            if (!result.Success) _failures[setting.Id] = result.Message;
            if (changed) SaveFailures();
        }
        return result with { SettingId = setting.Id };
    }

    public OperationResult Apply(ISetting setting) => Track(setting, ApplyCore(setting));

    private OperationResult ApplyCore(ISetting setting)
    {
        // v1.7.0 : un réglage retiré (ancien mode Maximal, services, Intégrité de la mémoire, carte réseau, indexation, tâches de télémétrie,
        // effets visuels) n'est jamais appliqué : il ne peut plus qu'être remis comme avant.
        if (Modes.SettingCatalog.IsRetired(setting.Id))
        {
            Log.Warn($"Refusé : {setting.Name} ({setting.Id}) — réglage retiré, seulement annulable");
            return new(false, $"« {setting.Name} » n'est plus proposé par Unpark : il peut seulement être remis comme avant.");
        }
        Log.Info($"Appliquer : {setting.Name} ({setting.Id})");
        try
        {
            setting.Apply();
        }
        catch (Exception e)
        {
            Log.Error($"Échec de « {setting.Name} », retour à l'état d'origine", e);
            return RollBack(setting, e.Message,
                $"« {setting.Name} » n'a pas pu être appliqué ({e.Message}). Rien n'a été modifié.");
        }

        // Vérification : l'état relu doit être celui voulu.
        string? problem;
        try
        {
            problem = setting.IsApplied() ? null
                : (setting as IExplainsState)?.NotAppliedDetail() ?? "l'état relu juste après est toujours l'ancien";
        }
        catch (Exception e)
        {
            problem = $"relecture impossible ({e.Message})";
        }
        if (problem is not null)
        {
            Log.Error($"Vérification : « {setting.Name} » n'est pas en place après l'application : {problem}. Retour à l'état d'origine");
            return RollBack(setting, problem,
                $"« {setting.Name} » : Windows n'a pas pris en compte la modification ({problem}). Rien n'a été modifié. Détails dans le journal.");
        }
        if (setting.RequiresRestart) ctx.Backup.MarkRestartNeeded(setting.Id);
        Log.Info($"OK : {setting.Name}{(setting.RequiresRestart ? " (redémarrage nécessaire)" : "")}");
        return new(true, $"« {setting.Name} » appliqué.", setting.RequiresRestart);
    }

    /// <summary>Remet l'état d'origine après un échec ; message <paramref name="failure"/> si ça marche, sinon invitation à « Tout annuler ».</summary>
    private OperationResult RollBack(ISetting setting, string reason, string failure)
    {
        try
        {
            setting.Revert();
        }
        catch (Exception e2)
        {
            Log.Error($"Le retour à l'état d'origine de « {setting.Name} » a aussi échoué", e2);
            return new(false, $"« {setting.Name} » a échoué et n'a pas pu être complètement annulé : {reason}. Utilise « Tout annuler » ou le point de restauration.");
        }
        return new(false, failure);
    }

    public OperationResult Revert(ISetting setting)
    {
        var result = RevertCore(setting);
        if (result.Success) lock (_failuresLock) if (_failures.Remove(setting.Id)) SaveFailures();
        return result with { SettingId = setting.Id };
    }

    private OperationResult RevertCore(ISetting setting)
    {
        Log.Info($"Annuler : {setting.Name} ({setting.Id})");
        try
        {
            setting.Revert();
        }
        catch (Exception e)
        {
            Log.Error($"Échec de l'annulation de « {setting.Name} »", e);
            return new(false, $"« {setting.Name} » n'a pas pu être annulé : {e.Message}. La sauvegarde est conservée, tu peux réessayer.");
        }
        if (setting.RequiresRestart) ctx.Backup.MarkRestartNeeded(setting.Id);
        Log.Info($"OK : annulation de {setting.Name}");
        return new(true, $"« {setting.Name} » annulé : état d'origine remis.", setting.RequiresRestart);
    }

    /// <summary>Annule tout ce qui est sauvegardé, du plus récent au plus ancien.</summary>
    public IReadOnlyList<OperationResult> RevertAll()
    {
        Log.Info("Tout annuler");
        var results = new List<OperationResult>();
        foreach (var entry in ctx.Backup.Entries.Reverse())
        {
            // Exception à « l'état exact d'avant » (choix de l'utilisateur, 10/12/2026) : une valeur de Windows remise par le Diagnostic
            // (« Remettre par défaut », après un autre optimiseur) est gardée. « Tout annuler » ne remet jamais l'état laissé par l'autre
            // outil ; seule la sauvegarde est oubliée. Le bouton « Annuler » de sa ligne, lui, le remet encore.
            if (RevertAllText.IsDefaultRepair(entry))
            {
                ctx.Backup.RemoveEntry(entry.SettingId);
                lock (_failuresLock) if (_failures.Remove(entry.SettingId)) SaveFailures();
                Log.Info($"Gardé : {entry.SettingName} ({entry.SettingId}) — valeur de Windows conservée, sauvegarde oubliée");
                results.Add(new(true, $"« {entry.SettingName} » : valeur de Windows gardée.", SettingId: entry.SettingId));
                continue;
            }
            if (_catalog.TryGetValue(entry.SettingId, out var setting) || (setting = Resolve(entry.SettingId)) is not null)
            {
                results.Add(Revert(setting));
                continue;
            }
            // Réglage inconnu de cette version : on remet quand même les valeurs de registre sauvegardées.
            try
            {
                RegistrySetting.RevertFromBackup(ctx, entry.SettingId, entry.SettingName);
                results.Add(new(true, $"« {entry.SettingName} » annulé."));
            }
            catch (Exception e)
            {
                Log.Error($"Échec de l'annulation de « {entry.SettingName} »", e);
                results.Add(new(false, $"« {entry.SettingName} » n'a pas pu être annulé : {e.Message}."));
            }
        }
        return results;
    }

    private ISetting? Resolve(string id)
    {
        try { return resolver?.Invoke(id); }
        catch (Exception e)
        {
            Log.Warn($"Réglage « {id} » introuvable : {e.Message}");
            return null;
        }
    }

    /// <summary>Noms des réglages qui attendent un redémarrage de Windows.</summary>
    public IReadOnlyList<string> PendingRestartNames() =>
        ctx.Backup.PendingRestarts(lastBootUtc())
            .Select(id => _catalog.TryGetValue(id, out var s) ? s.Name : id)
            .ToList();

    /// <summary>Heure du dernier démarrage de Windows (un « Arrêter » avec le démarrage rapide ne compte pas, un « Redémarrer » oui).</summary>
    public static DateTime SystemLastBootUtc() => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
}
