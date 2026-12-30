using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Unpark.Core.Ui;
using Unpark.Interop;
using Unpark.Services;
using Unpark.ViewModels;

namespace Unpark;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            // Barre de titre sombre (Windows 10 20H1+ et Windows 11), sans effet ailleurs.
            DarkTitleBar.Apply(this);
            // Mica derrière le menu de gauche et la barre de titre (Windows 11 22H2+) ; les pages gardent le fond sombre d'Unpark.
            if (WindowBackdrop.TryMica(this))
            {
                Sidebar.Background = (Brush)FindResource("SidebarMicaBrush");
                AppServices.Current.Log.Info("Interface : fond Mica actif");
            }
        };
        // Recherche de mise à jour une fois la fenêtre affichée, en arrière-plan.
        ContentRendered += (_, _) =>
        {
            if (!App.IsSelfTest) _ = ((MainViewModel)DataContext).Update.StartAsync(); // pas de connexion pendant l'auto-test
        };
    }

    /// <summary>
    /// Clic sur l'entrée de la page déjà affichée : la ListBox ne signale aucun changement de sélection, la page est donc prévenue ici
    /// (Réglages revient à toutes les catégories).
    /// </summary>
    private void OnNavClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.ListBox list || DataContext is not MainViewModel vm) return;
        var container = list.ContainerFromElement((DependencyObject)e.OriginalSource) as System.Windows.Controls.ListBoxItem;
        if (container?.DataContext is { } page && ReferenceEquals(page, vm.SelectedPage)) vm.ReselectCurrentPage();
    }

    private void OnToastLoaded(object sender, RoutedEventArgs e) => Motion.FadeIn((UIElement)sender);

    private void OnToastClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ToastItem item }) Toasts.Dismiss(item);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // v1.7.1 : Réparer Windows en cours (DISM, sfc, chkdsk) : on ne coupe pas une réparation au milieu.
        if (RepairViewModel.Running is not null)
        {
            AppServices.Current.Log.Info("Fermeture demandée pendant Réparer Windows : refusée");
            Dialogs.Info("Réparer Windows est en cours. Attends la fin avant de fermer Unpark : on ne coupe pas une réparation au milieu.\n\n" +
                         "Tu peux masquer la console et continuer à utiliser le PC.");
            e.Cancel = true;
            return;
        }
        // Opération en cours (application de réglages…) : ne pas couper le processus au milieu.
        if (AppServices.Current.IsBusy)
        {
            AppServices.Current.Log.Info("Fermeture demandée pendant une opération en cours : refusée, Unpark attend la fin");
            Dialogs.Info("Une opération est en cours. Attends qu'elle se termine (quelques secondes), puis ferme Unpark.");
            e.Cancel = true;
            return;
        }
        // v1.8.0 : icône près de l'horloge active : la fenêtre est vraiment fermée (pas cachée) et toutes les pages sont libérées ;
        // Unpark reste près de l'horloge, et l'interface est recréée au prochain clic (« Quitter » dans le menu de l'icône).
        if (TrayIcon.Current is not null && !App.IsQuitting)
        {
            _toTray = true;
            Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }
        base.OnClosing(e);
    }

    private bool _toTray;

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_toTray) App.RelaunchTray(this);
        // Fenêtre ouverte depuis l'icône, puis l'icône retirée : fermer la fenêtre ferme Unpark.
        else if (TrayIcon.Current is null && !App.IsQuitting) Application.Current.Shutdown();
    }
}
