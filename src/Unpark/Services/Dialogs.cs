using System.Windows;
using Unpark.Core.Ui;
using Unpark.Views;

namespace Unpark.Services;

/// <summary>Fenêtres de confirmation (toutes en français), dans le style d'Unpark.</summary>
public static class Dialogs
{
    public static void Info(string message) => Show(message, DialogKind.Info, DialogButtons.Ok);
    public static void Warn(string message) => Show(message, DialogKind.Warning, DialogButtons.Ok);
    public static void Error(string message) => Show(message, DialogKind.Error, DialogButtons.Ok);

    /// <summary>
    /// Succès simple (« Rapport copié… ») : petite notification en bas de la fenêtre, qui disparaît seule.
    /// Même texte qu'avant. Sans fenêtre principale visible (démarrage), fenêtre habituelle.
    /// Réservé aux succès sans suite à donner : erreurs, avertissements et redémarrage nécessaire restent des fenêtres.
    /// </summary>
    public static void Success(string message)
    {
        if (Application.Current?.MainWindow is MainWindow { IsLoaded: true, IsVisible: true }) Toasts.Show(message);
        else Info(message);
    }

    /// <summary>Oui / Non. <paramref name="danger"/> : action risquée ou définitive, bouton « Oui » en rouge.</summary>
    public static bool Confirm(string message, bool danger = false) =>
        Show(message, danger ? DialogKind.Warning : DialogKind.Question, DialogButtons.YesNo, danger) == DialogChoice.Yes;

    /// <summary>Boutons choisis par l'appelant (ex. « Non merci » par défaut, puis « Oui »).</summary>
    public static DialogChoice Choose(string message, IReadOnlyList<Unpark.Core.Ui.DialogButton> buttons)
    {
        var app = Application.Current;
        if (app is null) return DialogChoice.Cancel;
        if (!app.Dispatcher.CheckAccess()) return app.Dispatcher.Invoke(() => Choose(message, buttons));
        return ShowWindow(new UnparkDialog(message, DialogKind.Question, buttons, danger: false));
    }

    /// <summary>Oui / Non / Annuler.</summary>
    public static DialogChoice Ask(string message) => Show(message, DialogKind.Question, DialogButtons.YesNoCancel);

    /// <summary>
    /// « Garder cette fréquence ? » avec un compte à rebours de 15 secondes, comme Windows.
    /// true seulement si l'utilisateur clique sur « Garder » ; Entrée, Échap, la fermeture et la fin du délai reviennent en arrière.
    /// </summary>
    public static bool KeepDisplayChange(string displayName, int newHz, int oldHz)
    {
        var app = Application.Current;
        if (app is null) return false;
        if (!app.Dispatcher.CheckAccess()) return app.Dispatcher.Invoke(() => KeepDisplayChange(displayName, newHz, oldHz));
        var seconds = DialogLayout.KeepDisplaySeconds;
        var dialog = new UnparkDialog(DialogLayout.KeepDisplayMessage(displayName, newHz, oldHz, seconds), DialogKind.Question,
            DialogLayout.KeepOrRevert(oldHz), danger: false);
        dialog.StartCountdown(seconds, left => DialogLayout.KeepDisplayMessage(displayName, newHz, oldHz, left));
        dialog.Topmost = true; // visible même si la fenêtre d'Unpark a bougé avec le changement d'écran
        return ShowWindow(dialog) == DialogChoice.Yes;
    }

    private static DialogChoice Show(string message, DialogKind kind, DialogButtons buttons, bool danger = false)
    {
        var app = Application.Current;
        if (app is null) return DialogLayout.EscapeChoice(buttons);
        if (!app.Dispatcher.CheckAccess())
            return app.Dispatcher.Invoke(() => Show(message, kind, buttons, danger));
        return ShowWindow(new UnparkDialog(message, kind, buttons, danger));
    }

    /// <summary>Fenêtre propre à une fonction (partage du rapport…), centrée sur Unpark comme les autres.</summary>
    public static void ShowOwned(Window window)
    {
        if (Application.Current?.MainWindow is { IsLoaded: true, IsVisible: true } owner && !ReferenceEquals(owner, window))
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.ShowDialog();
    }

    /// <summary>« Ton PC n'est pas au repos » : Revérifier, Continuer quand même ou Annuler (Échap, fermeture : Annuler).</summary>
    public static ViewModels.IdleChoice ChooseIdle(ViewModels.IdleCheckViewModel viewModel)
    {
        var window = new IdleCheckDialog(viewModel);
        ShowOwned(window);
        return window.DialogResult == true ? viewModel.Choice : ViewModels.IdleChoice.Cancel;
    }

    private static DialogChoice ShowWindow(UnparkDialog dialog)
    {
        var app = Application.Current;
        if (app.MainWindow is { IsLoaded: true, IsVisible: true } owner && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            // Pas encore de fenêtre principale (erreur au démarrage) : fenêtre autonome, visible dans la barre des tâches.
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;
        }
        dialog.ShowDialog();
        return dialog.Choice;
    }
}
