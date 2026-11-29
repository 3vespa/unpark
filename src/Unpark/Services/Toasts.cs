using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using Unpark.Core.Ui;

namespace Unpark.Services;

/// <summary>
/// Petites notifications en bas de la fenêtre pour les succès simples (« Rapport copié… »).
/// Elles disparaissent seules au bout de quelques secondes, ou d'un clic. Les confirmations importantes restent des fenêtres.
/// </summary>
public static class Toasts
{
    private static readonly ToastQueue Queue = new();

    /// <summary>Notifications affichées (liées à la zone de notifications de la fenêtre principale).</summary>
    public static ObservableCollection<ToastItem> Items { get; } = [];

    public static void Show(string message)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => Show(message)); return; }

        var (added, evicted) = Queue.Push(message);
        foreach (var old in evicted) Items.Remove(old);
        Items.Add(added);
        AppServices.Current?.Log.Info($"Notification : {message.Replace('\n', ' ')}");

        var timer = new DispatcherTimer { Interval = added.Duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Dismiss(added);
        };
        timer.Start();
    }

    public static void Dismiss(ToastItem item)
    {
        Queue.Remove(item);
        Items.Remove(item);
    }
}
