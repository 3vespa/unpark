using Unpark.Core.Debloat;
using Unpark.Core.Modes;
using Unpark.Core.Settings;

namespace Unpark.Services;

/// <summary>
/// Parcours du mode Maximal : avertissement à accepter, point de restauration obligatoire (s'il est impossible ou s'il échoue, Unpark prévient
/// et demande confirmation, sans jamais activer la protection de force), puis le mode Recommandé et les éléments cochés, avec récapitulatif.
/// </summary>
public static class MaximalFlow
{
    private static AppServices S => AppServices.Current;

    /// <summary>Titre de la partie des applis dans le récapitulatif (v1.6.2) : bien à part, non annulable.</summary>
    public const string AppsHeading = "⚠ Applis Microsoft à retirer : NON ANNULABLE par « Tout annuler » (réinstallation possible depuis le Microsoft Store)";

    /// <param name="omitted">Éléments cochés mais indisponibles (« Nom : raison ») : notés dans le journal et montrés avant de continuer.</param>
    /// <param name="apps">Applis Microsoft cochées (v1.6.2) : retirées après les réglages, dans le même parcours (même confirmation, même
    /// point de restauration). Retrait identique à l'ancien bouton « Retirer la sélection » (DebloatService.Remove).</param>
    public static async Task<IReadOnlyList<OperationResult>> ApplyAsync(IReadOnlyList<ISetting> healthy, IReadOnlyList<MaximalItem> chosen,
        IReadOnlyList<string>? omitted = null, IReadOnlyList<DebloatCandidate>? apps = null)
    {
        omitted ??= [];
        apps ??= [];
        foreach (var o in omitted) S.Log.Warn($"Mode Maximal : coché mais écarté : {o}");
        var notDone = omitted.Count > 0 ? $"Cochés mais non appliqués (indisponibles sur ce PC) :\n{string.Join("\n", omitted.Select(o => "• " + o))}\n\n" : "";
        if (healthy.Count + chosen.Count + apps.Count == 0)
        {
            Dialogs.Info(notDone + "Rien à appliquer : le mode Recommandé est en place et aucun élément du mode Maximal n'est coché (ou tous sont déjà en place).");
            return [];
        }
        S.Log.Info($"Mode Maximal : {chosen.Count} élément(s) coché(s) : {string.Join(", ", chosen.Select(i => i.Setting.Id))}");
        if (apps.Count > 0) S.Log.Info($"Mode Maximal : {apps.Count} appli(s) à retirer : {string.Join(", ", apps.Select(a => a.Package.Name))}");
        var lines = chosen.Select(i => $"• {i.Setting.Name} ({i.RiskText}{(i.UserDiag == UserDiagStatus.Flagged ? ", " + MaximalMode.UserDiagFlaggedLabel : "")})").ToList();
        var intro = (healthy.Count > 0 ? $"Mode Recommandé : {healthy.Count} réglage(s) pas encore en place.\n" : "") +
                    (chosen.Count > 0 ? $"Mode Maximal : {chosen.Count} élément(s) coché(s) :\n{string.Join("\n", lines)}\n\n" : "\n") + notDone +
                    (apps.Count > 0 ? $"{AppsHeading} :\n{string.Join("\n", apps.Select(a => "• " + a.DisplayName))}\n\n" : "");
        if (!Dialogs.Confirm(intro + MaximalMode.Warning, danger: true)) return [];
        if (!await RestorePointAsync()) return [];
        SafetyFlow.RestorePointHandled();
        var settings = new List<ISetting>([.. healthy, .. chosen.Select(i => i.Setting)]);
        var results = settings.Count > 0 ? await SafetyFlow.ApplyManyAsync(settings) : [];
        if (apps.Count > 0) await RemoveAppsAsync(apps);
        return results;
    }

    /// <summary>Retrait des applis cochées : même appel et mêmes messages que l'ancien bouton « Retirer la sélection ».</summary>
    private static async Task RemoveAppsAsync(IReadOnlyList<DebloatCandidate> apps)
    {
        var results = await S.RunBusyAsync($"Retrait de {apps.Count} appli(s)…", () => S.Debloat.Remove(apps));
        var failed = results.Where(r => !r.Success).ToList();
        if (failed.Count == 0) Dialogs.Success($"{results.Count} appli(s) retirée(s).");
        else Dialogs.Warn($"{results.Count - failed.Count} appli(s) retirée(s), {failed.Count} en échec :\n\n" +
                          string.Join("\n", failed.Select(f => $"• {f.App.DisplayName} : {f.Error}")));
    }

    /// <summary>Point de restauration obligatoire avant le mode Maximal. false = abandon.</summary>
    private static async Task<bool> RestorePointAsync()
    {
        if (await Task.Run(S.RestorePoints.IsProtectionEnabled) == false)
        {
            S.Log.Info("Mode Maximal : protection du système désactivée, pas de point de restauration (Unpark ne l'active jamais)");
            return Dialogs.Confirm(MaximalMode.NoProtectionWarning, danger: true);
        }
        if (await SafetyFlow.CreateRestorePointAsync()) return true;
        S.Log.Info("Mode Maximal : point de restauration non créé, confirmation demandée");
        return Dialogs.Confirm(MaximalMode.RestorePointFailedWarning, danger: true);
    }
}
