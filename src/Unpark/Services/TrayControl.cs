using Unpark.Core.Tray;
using Unpark.Core.Ui;

namespace Unpark.Services;

/// <summary>
/// v1.8.0 : activer ou retirer l'icône près de l'horloge (préférence + tâche planifiée « à l'ouverture de session »). Désactivée par défaut ;
/// question claire au premier lancement, « Non merci » par défaut. Rien n'est créé sans l'accord de l'utilisateur.
/// </summary>
public static class TrayControl
{
    private static AppServices S => AppServices.Current;

    public const string Question =
        "Garder Unpark près de l'horloge ?\n\n" +
        "• Un clic sur l'icône lance « Avant de jouer ».\n" +
        "• Une alerte si un vrai problème apparaît dans Mon PC (écran repassé en 60 Hz, EXPO désactivé, pilote très ancien…), une fois par jour au plus.\n\n" +
        "Unpark démarre alors avec Windows et reste ouvert en fond (moins de 50 Mo de mémoire : la fenêtre est fermée pour de bon). Il ne fait rien pendant tes parties et n'envoie rien. " +
        "Tu peux changer d'avis à tout moment dans Paramètres.";

    /// <summary>Au premier lancement (préférence encore vide) : la question, une seule fois.</summary>
    public static void AskOnce()
    {
        if (S.Preferences.TrayIcon is not null) return;
        var yes = Dialogs.Choose(Question, [
            new DialogButton("Non merci", DialogChoice.No, IsPrimary: true, IsCancel: true),
            new DialogButton("Oui, garder l'icône", DialogChoice.Yes, IsPrimary: false, IsCancel: false),
        ]) == DialogChoice.Yes;
        SetEnabled(yes);
    }

    /// <summary>Active (tâche créée, icône affichée) ou désactive (tâche supprimée, icône retirée). false si la tâche n'a pas pu être créée.</summary>
    public static bool SetEnabled(bool enabled)
    {
        var api = new WindowsTrayTaskApi();
        try
        {
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Emplacement d'Unpark inconnu.");
                api.Create(exe, S.Users.Target.Sid);
                S.Log.Info($"Icône près de l'horloge : tâche {TrayAutostart.TaskPath} créée (ouverture de session, {exe})");
                TrayIcon.Start();
            }
            else
            {
                api.Delete();
                S.Log.Info($"Icône près de l'horloge : tâche {TrayAutostart.TaskPath} supprimée");
                TrayIcon.Stop();
            }
            S.Preferences.TrayIcon = enabled;
            return true;
        }
        catch (Exception e)
        {
            S.Log.Error("Icône près de l'horloge : changement impossible", e);
            Dialogs.Error($"L'icône près de l'horloge n'a pas pu être {(enabled ? "activée" : "retirée")} : {e.Message}");
            if (!enabled) S.Preferences.TrayIcon = false;
            return false;
        }
    }

    /// <summary>Désinstallation : ferme l'icône en cours et supprime la tâche. 0 si c'est fait (ou s'il n'y avait rien).</summary>
    public static int RemoveForUninstaller()
    {
        try
        {
            if (SingleInstance.SignalQuit())
            {
                S.Log.Info("Désinstallation : icône près de l'horloge fermée");
                Thread.Sleep(1500); // laisser l'instance se fermer (l'exe doit être libéré)
            }
            new WindowsTrayTaskApi().Delete();
            S.Log.Info($"Désinstallation : tâche {TrayAutostart.TaskPath} supprimée (si elle existait)");
            return 0;
        }
        catch (Exception e)
        {
            S.Log.Error("Désinstallation : icône près de l'horloge non retirée", e);
            return 1;
        }
    }
}
