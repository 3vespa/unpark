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

    private void OnToastLoaded(object sender, RoutedEventArgs e) => Motion.FadeIn((UIElement)sender);

    private void OnToastClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ToastItem item }) Toasts.Dismiss(item);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Optimisation de lecteur en cours : prévenir avant de l'arrêter.
        if (DriveOptimizationViewModel.Running is { } running)
        {
            if (!Dialogs.Confirm("Une optimisation de lecteur est en cours.\n\nQuitter Unpark l'arrête (sans risque pour tes fichiers). Quitter quand même ?"))
            {
                e.Cancel = true;
                return;
            }
            AppServices.Current.Log.Info("Fermeture d'Unpark pendant une optimisation de lecteur : arrêt demandé");
            running.Stop();
        }
        base.OnClosing(e);
    }
}
