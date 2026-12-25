using Unpark.Core.Diagnostics;
using Unpark.Core.Display;

namespace Unpark.Services;

/// <summary>
/// Change la fréquence de l'écran, puis « Garder cette fréquence ? » pendant 15 s. Sans réponse (écran noir…), retour automatique.
/// Utilisé par le Diagnostic et le Bilan du PC. « Tout annuler » sait remettre l'ancienne fréquence.
/// </summary>
public static class RefreshRateFlow
{
    /// <summary>true si la nouvelle fréquence est gardée ; previousHz = fréquence d'avant.</summary>
    public static bool Run(RefreshRateAction r, out int previousHz)
    {
        var s = AppServices.Current;
        previousHz = r.CurrentHz;
        RefreshRateTrial trial;
        try
        {
            trial = s.RefreshRate.Start(r.DeviceName, r.DisplayName, r.TargetHz);
        }
        catch (Exception e)
        {
            Dialogs.Error($"Impossible de passer {r.DisplayName} à {r.TargetHz} Hz : {e.Message}\n\nRien n'a été changé.");
            return false;
        }
        previousHz = trial.PreviousHz;

        if (Dialogs.KeepDisplayChange(r.DisplayName, r.TargetHz, trial.PreviousHz))
        {
            s.RefreshRate.Keep(trial);
            s.NotifyChanged();
            return true;
        }

        try
        {
            s.RefreshRate.Undo(trial, "pas gardée");
        }
        catch (Exception e)
        {
            s.Log.Error("Retour à l'ancienne fréquence impossible", e);
            Dialogs.Error($"Le retour à {trial.PreviousHz} Hz a échoué : {e.Message}\n\nChange-la à la main : Paramètres → Affichage → Affichage avancé. « Tout annuler » sait aussi la remettre.");
        }
        s.NotifyChanged();
        return false;
    }
}
