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

    /// <param name="omitted">Éléments cochés mais indisponibles (« Nom : raison ») : notés dans le journal et montrés avant de continuer.</param>
    public static async Task<IReadOnlyList<OperationResult>> ApplyAsync(IReadOnlyList<ISetting> healthy, IReadOnlyList<MaximalItem> chosen,
        IReadOnlyList<string>? omitted = null)
    {
        omitted ??= [];
        foreach (var o in omitted) S.Log.Warn($"Mode Maximal : coché mais écarté : {o}");
        var notDone = omitted.Count > 0 ? $"Cochés mais non appliqués (indisponibles sur ce PC) :\n{string.Join("\n", omitted.Select(o => "• " + o))}\n\n" : "";
        if (healthy.Count + chosen.Count == 0)
        {
            Dialogs.Info(notDone + "Rien à appliquer : le mode Recommandé est en place et aucun élément du mode Maximal n'est coché (ou tous sont déjà en place).");
            return [];
        }
        S.Log.Info($"Mode Maximal : {chosen.Count} élément(s) coché(s) : {string.Join(", ", chosen.Select(i => i.Setting.Id))}");
        var lines = chosen.Select(i => $"• {i.Setting.Name} ({i.RiskText}{(i.UserDiag == UserDiagStatus.Flagged ? ", " + MaximalMode.UserDiagFlaggedLabel : "")})").ToList();
        var intro = (healthy.Count > 0 ? $"Mode Recommandé : {healthy.Count} réglage(s) pas encore en place.\n" : "") +
                    (chosen.Count > 0 ? $"Mode Maximal : {chosen.Count} élément(s) coché(s) :\n{string.Join("\n", lines)}\n\n" : "\n") + notDone;
        if (!Dialogs.Confirm(intro + MaximalMode.Warning, danger: true)) return [];
        if (!await RestorePointAsync()) return [];
        SafetyFlow.RestorePointHandled();
        return await SafetyFlow.ApplyManyAsync([.. healthy, .. chosen.Select(i => i.Setting)]);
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
