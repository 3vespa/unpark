using System.Threading;

namespace Unpark.Services;

/// <summary>
/// v1.8.0 : une seule instance d'Unpark par session (l'icône près de l'horloge peut tourner en fond). Une deuxième instance demande à la
/// première d'afficher sa fenêtre, puis se ferme. Le désinstalleur demande à l'icône de se fermer (<see cref="SignalQuit"/>).
/// </summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\Unpark.Instance";
    private const string ShowEventName = @"Local\Unpark.Instance.Show";
    private const string QuitEventName = @"Local\Unpark.Instance.Quit";
    private static Mutex? _mutex;

    /// <summary>true si cette instance est la seule (attente de 5 s au plus : après une mise à jour, l'ancienne se ferme).</summary>
    public static bool TryAcquire(bool showOther)
    {
        _mutex = new Mutex(false, MutexName);
        try
        {
            if (_mutex.WaitOne(TimeSpan.FromSeconds(showOther ? 5 : 1))) return true;
        }
        catch (AbandonedMutexException) { return true; } // l'autre instance s'est arrêtée brutalement : on prend la place
        if (showOther && EventWaitHandle.TryOpenExisting(ShowEventName, out var show))
            using (show) show.Set();
        _mutex.Dispose();
        _mutex = null;
        return false;
    }

    /// <summary>Libère la place (relance en « --icone » après la fermeture de la fenêtre) : même fil que <see cref="TryAcquire"/>.</summary>
    public static void Release()
    {
        try { _mutex?.ReleaseMutex(); } catch (ApplicationException) { }
        _mutex?.Dispose();
        _mutex = null;
    }

    /// <summary>Écoute les demandes des autres instances : afficher la fenêtre, ou quitter (désinstallation).</summary>
    public static void Listen(Action show, Action quit)
    {
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        var thread = new Thread(() =>
        {
            while (true)
            {
                var which = WaitHandle.WaitAny([showEvent, quitEvent]);
                if (which == 0) show();
                else quit();
            }
        }) { IsBackground = true, Name = "Unpark.Instance" };
        thread.Start();
    }

    /// <summary>Demande à l'instance en cours de se fermer. true si une instance tournait.</summary>
    public static bool SignalQuit()
    {
        if (!EventWaitHandle.TryOpenExisting(QuitEventName, out var quit)) return false;
        using (quit) quit.Set();
        return true;
    }
}
