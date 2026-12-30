using Unpark.Core.Backup;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using Unpark.Core;
using Unpark.Core.Install;
using Unpark.Services;

namespace Unpark;

public partial class App : Application
{
    /// <summary>« Unpark.exe --selftest » : charge tous les XAML et toutes les fenêtres, sans rien afficher ni modifier, puis se ferme.</summary>
    public static bool IsSelfTest { get; private set; }

    private static int _handlingError;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Une erreur inattendue ne doit jamais fermer l'appli sans explication : gestionnaires installés avant tout le reste.
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnFatalException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppServices.Current?.Log.Error("Erreur en arrière-plan non traitée", args.Exception);
            args.SetObserved();
        };

        // Interface en français (formats de nombres, dates…).
        var fr = new CultureInfo("fr-FR");
        CultureInfo.DefaultThreadCurrentCulture = fr;
        CultureInfo.DefaultThreadCurrentUICulture = fr;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(fr.IetfLanguageTag)));

        AppServices.Init();
        base.OnStartup(e);
        NoteExeLocation();

        if (e.Args.Contains(UninstallRevertArg, StringComparer.OrdinalIgnoreCase))
        {
            // Lancé par le désinstalleur : « Tout annuler », récapitulatif, puis fermeture (aucune mise à jour, aucune fenêtre principale).
            int code;
            try { code = SafetyFlow.RevertAllForUninstaller(); }
            catch (Exception ex)
            {
                AppServices.Current.Log.Error("Désinstallation : « Tout annuler » impossible", ex);
                ShowError($"« Tout annuler » n'a pas pu se faire :\n\n{Innermost(ex).Message}\n\nDétails dans le journal : %AppData%\\Unpark\\logs.");
                code = 1;
            }
            Shutdown(code);
            return;
        }

        if (e.Args.Contains(UninstallDeleteBackupArg, StringComparer.OrdinalIgnoreCase))
        {
            // Lancé par le désinstalleur quand on choisit de supprimer ses données : sauvegarde « Tout annuler » du compte connecté.
            Shutdown(DeleteBackupForUninstaller());
            return;
        }

        if (e.Args.Contains(Unpark.Core.Tray.TrayAutostart.RemoveArg, StringComparer.OrdinalIgnoreCase))
        {
            // v1.8.0, lancé par le désinstalleur : ferme l'icône en cours (si elle tourne) et supprime sa tâche planifiée.
            Shutdown(TrayControl.RemoveForUninstaller());
            return;
        }

        if (e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase))
        {
            // Lancement par la tâche du mode dynamique d'une ancienne version : ce mode n'existe plus, on se ferme sans rien afficher.
            AppServices.Current.Log.Info("Lancé avec --tray (mode dynamique d'une ancienne version, retiré en v0.9.1) : fermeture");
            Shutdown();
            return;
        }

        if (e.Args.FirstOrDefault(a => a.StartsWith("--selftest", StringComparison.OrdinalIgnoreCase)) is { } selfTest)
        {
            IsSelfTest = true;
            var report = selfTest.Contains('=') ? selfTest[(selfTest.IndexOf('=') + 1)..].Trim('"') : null;
            Shutdown(SelfTest.Run(report));
            return;
        }

        // v1.8.0 : relance en icône seule après la fermeture de la fenêtre : l'ancienne instance doit être fermée avant tout (mise à jour, place unique).
        var afterWindow = Unpark.Core.Tray.TrayAutostart.AfterWindowPid(e.Args);
        if (afterWindow is { } oldPid) WaitForOldInstance(oldPid);

        // Mise à jour téléchargée lors d'une session précédente : installée AVANT d'afficher la fenêtre.
        bool relaunched;
        try { relaunched = UpdateFlow.RunAtStartup(e.Args); }
        catch (Exception ex)
        {
            AppServices.Current.Log.Error("Mise à jour au lancement : erreur inattendue, version actuelle conservée", ex);
            relaunched = false;
        }
        if (relaunched)
        {
            Shutdown();
            return;
        }

        // v1.8.0 : une seule instance. Une autre déjà ouverte (souvent l'icône près de l'horloge) : elle affiche sa fenêtre, celle-ci se ferme.
        var trayOnly = e.Args.Contains(Unpark.Core.Tray.TrayAutostart.Arg, StringComparer.OrdinalIgnoreCase);
        if (!SingleInstance.TryAcquire(showOther: !trayOnly))
        {
            AppServices.Current.Log.Info(trayOnly ? "Icône : Unpark tourne déjà, rien à faire" : "Unpark tourne déjà : sa fenêtre est affichée");
            Shutdown();
            return;
        }
        SingleInstance.Listen(() => ShowPage(null), Quit);

        // v1.7.0 : ancien plan Unpark → plan Équilibré + « Meilleures performances » (une seule fois, noté dans le journal).
        AppServices.Current.MigratePowerPlans();

        // v1.8.0 : icône près de l'horloge, si l'utilisateur l'a choisie (lancement par la tâche : icône seule, sans fenêtre).
        if (AppServices.Current.Preferences.TrayIcon == true) TrayIcon.Start();
        if (trayOnly)
        {
            if (TrayIcon.Current is null)
            {
                AppServices.Current.Log.Info("Lancé avec --icone, mais l'icône est désactivée : fermeture");
                Shutdown();
            }
            else
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                if (afterWindow is not null) TrayIcon.Current.NoteHidden(); // bulle « reste près de l'horloge », une seule fois
                TrayIcon.LogMemoryLater("icône seule, 1 min après le démarrage");
            }
            return;
        }

        try
        {
            var window = new MainWindow();
            window.Show();
            if (AppServices.Current.Preferences.TrayIcon is null)
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, TrayControl.AskOnce);
        }
        catch (Exception ex)
        {
            AppServices.Current.Log.Error("Ouverture de la fenêtre impossible", ex);
            ShowError($"Unpark n'a pas pu s'ouvrir :\n\n{Innermost(ex).Message}\n\nLes détails sont dans le journal : %AppData%\\Unpark\\logs.");
            Shutdown(1);
        }
    }

    /// <summary>
    /// v1.8.0 : la fenêtre vient d'être fermée en mode icône. Unpark relance « Unpark.exe --icone » puis se ferme : la mémoire prise par
    /// la fenêtre (WPF, DirectX, WMI) n'est rendue qu'à la fin du processus. Si la relance échoue, on garde ce processus (<see cref="ReleaseUi"/>).
    /// </summary>
    public static void RelaunchTray(MainWindow window)
    {
        TrayIcon.LogMemory("fenêtre ouverte, juste avant sa fermeture");
        var exe = Environment.ProcessPath;
        if (exe is not null && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                SingleInstance.Release();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,
                    Unpark.Core.Tray.TrayAutostart.RelaunchArguments(Environment.ProcessId)) { UseShellExecute = false })?.Dispose();
                AppServices.Current.Log.Info("Fenêtre fermée : Unpark se relance en icône seule (moins de mémoire en fond)");
                IsQuitting = true;
                TrayIcon.Stop();
                Current?.Shutdown();
                return;
            }
            catch (Exception e)
            {
                AppServices.Current.Log.Error("Relance en icône seule impossible : Unpark reste ouvert près de l'horloge", e);
                SingleInstance.TryAcquire(showOther: false);
            }
        }
        ReleaseUi(window);
    }

    /// <summary>Relance après la fermeture de la fenêtre : on attend la fin de l'ancienne instance (10 s au plus), sans rien lui faire.</summary>
    private static void WaitForOldInstance(int pid)
    {
        try
        {
            using var old = System.Diagnostics.Process.GetProcessById(pid);
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            if (string.Equals(old.ProcessName, me.ProcessName, StringComparison.OrdinalIgnoreCase)) // seulement Unpark lui-même
                old.WaitForExit(10_000);
        }
        catch (ArgumentException) { } // déjà fermée
        catch (Exception e)
        {
            AppServices.Current.Log.Warn($"Relance : attente de l'ancienne instance impossible ({e.Message})");
        }
    }

    /// <summary>
    /// v1.8.0 : secours si la relance échoue. On lâche tout ce qui la retenait (pages, abonnements, notifications
    /// affichées) pour que le ramasse-miettes de .NET la libère vraiment. Pas de vidage forcé de la mémoire (EmptyWorkingSet…) :
    /// on libère des objets devenus inutiles, on ne pousse pas de la mémoire encore utilisée vers le disque.
    /// </summary>
    public static void ReleaseUi(MainWindow window)
    {
        try
        {
            (window.DataContext as IDisposable)?.Dispose();
            window.DataContext = null;
            if (Current?.MainWindow == window) Current.MainWindow = null;
            AppServices.Current.DetachUi();
            Toasts.Items.Clear();
            AppServices.Current.Log.Info("Fenêtre fermée : interface libérée, Unpark reste près de l'horloge");
            TrayIcon.Current?.NoteHidden();
            TrayIcon.Current?.AfterUiReleased();
        }
        catch (Exception e)
        {
            AppServices.Current.Log.Error("Libération de l'interface", e);
        }
    }

    /// <summary>Toute fermeture (Quitter, mise à jour, erreur) retire l'icône : sinon elle reste affichée jusqu'au passage de la souris.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        try { TrayIcon.Stop(); } catch { /* fermeture quand même */ }
        base.OnExit(e);
    }

    /// <summary>« Quitter Unpark » (menu de l'icône) : la fermeture de la fenêtre n'est plus détournée vers l'icône.</summary>
    public static bool IsQuitting { get; private set; }

    public static void Quit()
    {
        var app = Current;
        if (app is null) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(Quit);
            return;
        }
        if (ViewModels.RepairViewModel.Running is not null || AppServices.Current.IsBusy)
        {
            ShowPage(null);
            Dialogs.Info("Une opération est en cours (réglage ou réparation de Windows). Attends la fin avant de quitter Unpark.");
            return;
        }
        IsQuitting = true;
        TrayIcon.Stop();
        app.Shutdown();
    }

    /// <summary>
    /// Affiche la fenêtre d'Unpark (la crée si Unpark tournait seulement près de l'horloge), au premier plan, sur la page demandée.
    /// « Avant de jouer » lance sa vérification.
    /// </summary>
    public static void ShowPage(Type? page)
    {
        var app = Current;
        if (app is null) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => ShowPage(page));
            return;
        }
        try
        {
            if (app.MainWindow is not MainWindow { IsLoaded: true } window)
            {
                // Interface recréée au clic sur l'icône (elle a été détruite à la fermeture de la fenêtre).
                window = new MainWindow();
                app.MainWindow = window;
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            }
            if (!window.IsVisible) window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            if (page is not null) AppServices.Current.Navigate(page);
        }
        catch (Exception ex)
        {
            AppServices.Current.Log.Error("Affichage de la fenêtre impossible", ex);
        }
    }

    /// <summary>Argument passé par le désinstalleur (installer/unpark.nsi).</summary>
    public const string UninstallRevertArg = "--tout-annuler";
    /// <summary>Argument passé par le désinstalleur : supprimer la sauvegarde « Tout annuler » du compte connecté.</summary>
    public const string UninstallDeleteBackupArg = "--supprimer-sauvegarde";

    /// <summary>
    /// Supprime C:\ProgramData\Unpark\sauvegardes\SID du compte connecté (seulement ce dossier, jamais au-delà), puis les dossiers
    /// parents s'ils sont vides. 0 si c'est fait (ou s'il n'y avait rien), 1 en cas d'erreur.
    /// </summary>
    private static int DeleteBackupForUninstaller()
    {
        var s = AppServices.Current;
        try
        {
            var folder = SecureFolder.BackupFolder(s.Users.Target.Sid);
            if (!string.Equals(System.IO.Path.GetDirectoryName(s.BackupFile), folder, StringComparison.OrdinalIgnoreCase))
            {
                s.Log.Info($"Désinstallation : sauvegarde à l'ancien emplacement ({s.BackupFile}), supprimée avec %AppData%\\Unpark");
                return 0;
            }
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, recursive: true);
            foreach (var parent in new[] { System.IO.Path.GetDirectoryName(folder)!, System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(folder)!)! })
                if (System.IO.Directory.Exists(parent) && !System.IO.Directory.EnumerateFileSystemEntries(parent).Any()) System.IO.Directory.Delete(parent);
            s.Log.Info($"Désinstallation : sauvegarde « Tout annuler » supprimée ({folder})");
            return 0;
        }
        catch (Exception ex)
        {
            s.Log.Error("Désinstallation : sauvegarde « Tout annuler » non supprimée", ex);
            return 1;
        }
    }

    /// <summary>
    /// Note dans le journal d'où tourne l'exe (version installée ou portable : utile pour diagnostiquer l'épinglage),
    /// et corrige la version affichée dans « Applications installées » après une mise à jour automatique.
    /// </summary>
    private static void NoteExeLocation()
    {
        var s = AppServices.Current;
        try
        {
            var exe = Environment.ProcessPath;
            var installed = InstalledCopy.IsInstalled(s.Registry, exe);
            s.Log.Info($"Exe : {exe} ({(installed ? "version installée" : "version portable")})");
            if (installed) InstalledCopy.SyncDisplayVersion(s.Registry, exe, AppInfo.Version, s.Log);
        }
        catch (Exception ex)
        {
            s.Log.Warn($"Emplacement de l'exe non vérifié : {ex.Message}");
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        try
        {
            AppServices.Current?.Log.Error("Erreur inattendue", e.Exception);
            AppServices.Current?.Log.Info($"Détail de l'erreur : {e.Exception}");
        }
        catch { /* le journal ne doit pas empêcher le message */ }
        if (IsSelfTest)
        {
            Shutdown(2);
            return;
        }
        ShowError($"Une erreur inattendue est survenue :\n\n{e.Exception.Message}\n\nLes détails sont dans le journal (Paramètres → Ouvrir les journaux).");
        // Erreur avant l'ouverture de la fenêtre : rien à montrer, on se ferme proprement (sinon le processus resterait invisible).
        if (MainWindow is not { IsLoaded: true }) Shutdown(1);
    }

    /// <summary>Erreur hors du fil de l'interface : l'appli va s'arrêter, on note la cause et on prévient.</summary>
    private static void OnFatalException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        try
        {
            AppServices.Current?.Log.Error("Erreur fatale", ex);
            // Pile complète : sans elle, une erreur comme « Dll was not found » ne dit ni quelle DLL ni qui l'a demandée.
            AppServices.Current?.Log.Info($"Détail de l'erreur fatale : {ex}");
        }
        catch { }
        if (!IsSelfTest)
            NativeErrorMessage($"Unpark doit s'arrêter à cause d'une erreur inattendue :\n\n{ex?.Message}\n\nLes détails sont dans le journal : %AppData%\\Unpark\\logs.");
    }

    /// <summary>
    /// Message d'erreur : fenêtre d'Unpark si possible. Si elle échoue elle-même (thème, bibliothèque manquante…),
    /// repli sur le message natif de Windows, qui ne dépend d'aucun fichier XAML.
    /// </summary>
    private static void ShowError(string message)
    {
        if (Interlocked.Exchange(ref _handlingError, 1) == 1)
        {
            // Erreur pendant l'affichage d'une erreur : surtout pas de nouvelle fenêtre d'Unpark.
            NativeErrorMessage(message);
            return;
        }
        try
        {
            Dialogs.Error(message);
        }
        catch (Exception dialogError)
        {
            try { AppServices.Current?.Log.Error("Fenêtre d'erreur d'Unpark impossible, message natif de Windows à la place", dialogError); } catch { }
            NativeErrorMessage(message);
        }
        finally
        {
            Interlocked.Exchange(ref _handlingError, 0);
        }
    }

    /// <summary>
    /// SEULE exception à la règle « pas de boîte de dialogue Windows » : dernier recours quand l'interface d'Unpark ne peut plus
    /// s'afficher. Le message natif ne charge aucun XAML, il marche donc même si le thème ou une bibliothèque est en cause.
    /// </summary>
    private static void NativeErrorMessage(string message)
    {
        try { MessageBox.Show(message, "Unpark", MessageBoxButton.OK, MessageBoxImage.Error); }
        catch { /* rien d'autre à faire : l'erreur est dans le journal */ }
    }

    private static Exception Innermost(Exception e)
    {
        while (e.InnerException is not null) e = e.InnerException;
        return e;
    }
}
