using Unpark.Core.Gaming;
using Unpark.Core.RestorePoints;
using Unpark.Core.Settings;
using Unpark.Core.Ui;

namespace Unpark.Services;

/// <summary>
/// Parcours de sécurité commun à tous les écrans :
/// point de restauration proposé avant la première modification, puis application / annulation avec messages clairs.
/// </summary>
public static class SafetyFlow
{
    private static bool _offeredThisSession;
    private static AppServices S => AppServices.Current;

    /// <summary>Point de restauration déjà traité par un autre parcours (mode Maximal) : ne pas le proposer une seconde fois.</summary>
    public static void RestorePointHandled()
    {
        _offeredThisSession = true;
        S.Backup.MarkRestorePointOffered();
    }

    /// <summary>Avant une modification : propose le point de restauration si aucun réglage Unpark n'est actif. false = abandon.</summary>
    public static async Task<bool> BeforeFirstChangeAsync()
    {
        if (S.Backup.HasAnyEntry || _offeredThisSession) return true;
        _offeredThisSession = true;

        // Protection du système désactivée : rien à proposer. Unpark ne l'active jamais de force (choix de l'utilisateur ou du PC).
        if (await Task.Run(S.RestorePoints.IsProtectionEnabled) == false)
        {
            S.Log.Info("Point de restauration non proposé : la protection du système est désactivée (Unpark ne l'active jamais)");
            return true;
        }

        var answer = Dialogs.Ask(
            "Première modification avec Unpark.\n\n" +
            "Créer un point de restauration Windows avant ? C'est recommandé : en cas de souci, il remet le PC dans l'état d'avant. " +
            "La création prend de 30 secondes à 1 minute.\n\n" +
            "Oui : créer le point, puis continuer\nNon : continuer sans\nAnnuler : ne rien modifier");
        if (answer == DialogChoice.Cancel) return false;
        S.Backup.MarkRestorePointOffered();
        if (answer == DialogChoice.No)
        {
            S.Log.Info("Point de restauration proposé : refusé par l'utilisateur");
            return true;
        }

        // Échec de la création : jamais bloquant. Le message de Windows a déjà été affiché, chaque réglage reste annulable avec Unpark.
        if (!await CreateRestorePointAsync()) S.Log.Info("Pas de nouveau point de restauration : modification poursuivie (chaque réglage reste annulable)");
        return true;
    }

    /// <summary>Crée un point de restauration en gérant la limite de 24 h. true si un point récent est disponible.</summary>
    public static async Task<bool> CreateRestorePointAsync()
    {
        const string busy = "Création du point de restauration… (30 s à 1 min)";
        var result = await S.RunBusyAsync(busy, () => S.RestorePoints.Create("Avant modifications Unpark", forceIfRecent: false));

        if (result.Outcome == RestorePointOutcome.RecentExists)
        {
            if (!Dialogs.Confirm(result.Message + "\n\nEn créer un nouveau quand même ?\n\nNon : garder ce point récent (suffisant si tu n'as rien installé depuis)."))
            {
                S.Log.Info("Point de restauration récent conservé");
                S.NotifyChanged();
                return true;
            }
            result = await S.RunBusyAsync(busy, () => S.RestorePoints.Create("Avant modifications Unpark", forceIfRecent: true));
        }

        S.NotifyChanged();
        switch (result.Outcome)
        {
            case RestorePointOutcome.Created:
                Dialogs.Success(result.Message);
                return true;
            case RestorePointOutcome.NotCreated:
                Dialogs.Warn(result.Message);
                return false;
            default:
                Dialogs.Error(result.Message);
                return false;
        }
    }

    /// <summary>Réglage indisponible sur ce PC, ou avertissement refusé : false = ne rien faire.</summary>
    /// <summary>null : le réglage peut être appliqué ; sinon, pourquoi il est écarté (noté dans le journal et le récapitulatif).</summary>
    private static async Task<string?> SkipReasonAsync(ISetting setting, bool showReason)
    {
        // Disponibilité lue hors du fil de l'interface ; les fenêtres, elles, restent sur le fil de l'interface.
        string? reason;
        try { reason = setting is IConditionalSetting c ? await Task.Run(c.UnavailableReason) : null; }
        catch (Exception e) { reason = "état illisible : " + e.Message; }
        if (reason is not null)
        {
            S.Log.Warn($"Écarté : {setting.Name} ({setting.Id}) — indisponible : {reason}");
            if (showReason) Dialogs.Info($"« {setting.Name} » : {reason}");
            return "indisponible : " + reason;
        }
        if (setting is IWarnedSetting w && !Dialogs.Confirm(w.Warning, danger: true))
        {
            S.Log.Info($"Écarté : {setting.Name} ({setting.Id}) — avertissement refusé");
            return "avertissement refusé";
        }
        return null;
    }

    public static async Task ApplyAsync(ISetting setting)
    {
        if (await SkipReasonAsync(setting, showReason: true) is not null) return;
        if (!await BeforeFirstChangeAsync()) return;
        var result = await S.RunBusyAsync($"Application : {setting.Name}…", () => S.Engine.Apply(setting));
        S.NotifyChanged();
        Report(result);
    }

    /// <summary>Applique plusieurs réglages à la suite (point de restauration proposé une seule fois), puis affiche un récapitulatif.</summary>
    public static async Task<IReadOnlyList<OperationResult>> ApplyManyAsync(IReadOnlyList<ISetting> settings, bool showSummary = true)
    {
        var allowed = new List<ISetting>();
        var skipped = new List<string>();
        foreach (var s in settings)
        {
            // Un par un, dans le même ordre ; la raison va dans le récapitulatif (pas une fenêtre par élément).
            if (await SkipReasonAsync(s, showReason: false) is { } why) skipped.Add($"{s.Name} : {why}");
            else allowed.Add(s);
        }
        settings = allowed;
        if (settings.Count == 0)
        {
            if (skipped.Count > 0 && showSummary) Dialogs.Warn(ApplySummary.Of([], skipped));
            return [];
        }
        if (!await BeforeFirstChangeAsync()) return [];
        var results = await S.RunBusyAsync($"Application de {settings.Count} réglage(s)…",
            () => settings.Select(s => S.Engine.Apply(s)).ToList());
        S.NotifyChanged();
        if (showSummary)
        {
            var failed = results.Where(r => !r.Success).ToList();
            var restart = results.Any(r => r.Success && r.RestartRequired) ? "\n\nRedémarre le PC pour terminer." : "";
            var summaryText = ApplySummary.Of(results, skipped, restart);
            if (failed.Count == 0 && restart.Length == 0 && skipped.Count == 0) Dialogs.Success(summaryText);
            else if (failed.Count == 0 && skipped.Count == 0) Dialogs.Info(summaryText);
            else Dialogs.Warn(summaryText);
        }
        return results;
    }

    public static async Task RevertAsync(ISetting setting)
    {
        var result = await S.RunBusyAsync($"Annulation : {setting.Name}…", () => S.Engine.Revert(setting));
        S.NotifyChanged();
        Report(result);
    }

    public static async Task RevertAllAsync()
    {
        var entries = S.Backup.Entries;
        if (entries.Count == 0)
        {
            Dialogs.Info("Rien à annuler : aucun réglage n'a été modifié par Unpark.");
            return;
        }
        if (!Dialogs.Confirm(RevertAllText.Confirm(entries))) return;

        var results = await S.RunBusyAsync("Annulation de tous les réglages…", () => S.Engine.RevertAll());
        S.NotifyChanged();
        var failed = results.Where(r => !r.Success).ToList();
        var restart = results.Any(r => r.RestartRequired) ? "\n\nRedémarre le PC pour terminer." : "";
        restart = KeptText(entries) + restart;
        if (failed.Count == 0 && restart.Length == 0) Dialogs.Success($"Tout est annulé : état d'origine remis ({results.Count} réglage(s)).");
        else if (failed.Count == 0) Dialogs.Info($"Tout est annulé : état d'origine remis ({results.Count} réglage(s)).{restart}");
        else Dialogs.Warn($"{results.Count - failed.Count} réglage(s) annulé(s), {failed.Count} en échec :\n\n{string.Join("\n", failed.Select(f => "• " + f.Message))}\n\nDétails dans le journal.{restart}");
    }

    /// <summary>
    /// « Unpark.exe --tout-annuler », lancé par le désinstalleur après sa propre question (pas de seconde confirmation),
    /// sans fenêtre principale. Code de sortie : 0 = tout est remis (ou rien à remettre), 1 = au moins un échec.
    /// </summary>
    /// <summary>Valeurs de Windows remises par le Diagnostic : gardées par « Tout annuler » (choix de l'utilisateur, 10/12/2026).</summary>
    private static string KeptText(IReadOnlyList<Unpark.Core.Backup.BackupEntry> entries) =>
        entries.Count(RevertAllText.IsDefaultRepair) is var n and > 0
            ? $"\n\n{n} valeur(s) de Windows remise(s) par le Diagnostic gardée(s) : elles ne reviennent pas comme un autre outil les avait laissées."
            : "";

    public static int RevertAllForUninstaller()
    {
        var entries = S.Backup.Entries;
        S.Log.Info($"Désinstallation : « Tout annuler » demandé ({entries.Count} réglage(s) à remettre)");
        if (entries.Count == 0)
        {
            Dialogs.Info("Aucun réglage n'a été modifié par Unpark : rien à remettre.");
            return 0;
        }
        var results = S.Engine.RevertAll();
        var failed = results.Where(r => !r.Success).ToList();
        var restart = results.Any(r => r.RestartRequired) ? "\n\nRedémarre le PC pour terminer." : "";
        if (failed.Count == 0)
        {
            Dialogs.Info($"Réglages Windows remis comme avant Unpark ({results.Count} réglage(s)).{KeptText(entries)}{restart}");
            return 0;
        }
        Dialogs.Warn($"{results.Count - failed.Count} réglage(s) remis, {failed.Count} en échec :\n\n{string.Join("\n", failed.Select(f => "• " + f.Message))}\n\n" +
                     $"Détails dans le journal (%AppData%\\Unpark\\logs).{restart}");
        return 1;
    }

    private static void Report(OperationResult result)
    {
        if (!result.Success) Dialogs.Error(result.Message);
        else if (result.RestartRequired) Dialogs.Info(result.Message + "\n\nRedémarre le PC pour que ce réglage prenne effet.");
    }
}
