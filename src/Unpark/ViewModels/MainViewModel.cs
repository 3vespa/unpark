using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core;
using Unpark.Core.Ui;
using Unpark.Services;

namespace Unpark.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel()
    {
        // Titre et icône tout de suite ; chaque page n'est construite qu'à sa première ouverture (démarrage plus rapide).
        Pages =
        [
            // v1.5.0 : cinq entrées. Plan d'alimentation, Gaming, Démarrage, Nettoyage et la vie privée sont des cartes de « Réglages » ;
            // Infos système est dans le Diagnostic ; l'ancien Accueil devient « Paramètres ».
            // v1.6.3 : le Bilan du PC est l'écran d'accueil (lecture seule, moins de 10 secondes).
            Page<BilanViewModel>("Bilan", "\uE80F"),
            Page<OptimizeViewModel>("Réglages recommandés", "\uE768"),
            Page<TweaksViewModel>("Réglages manuels", "\uE9E9"),
            Page<DiagnosticViewModel>("Diagnostic", "\uE9D9"),
            Page<ReportsViewModel>("Rapports", "\uE8A5"),
            Page<HomeViewModel>("Paramètres", "\uE713"),
        ];
        _selectedPage = Pages[0];
        _currentPage = Pages[0].Value;

        var s = AppServices.Current;
        s.StateChanged += RefreshRestart;
        s.NavigateRequested += type => SelectedPage = Pages.FirstOrDefault(p => p.Key == type) ?? SelectedPage;
        s.BusyChanged += text => System.Windows.Application.Current.Dispatcher.Invoke(() => BusyText = text);
        s.BusyStopChanged += stop => System.Windows.Application.Current.Dispatcher.Invoke(() => BusyStop = stop);
        RefreshRestart();
        RepairViewModel.RunningChanged += RefreshRepairBanner;
    }

    /// <summary>Bandeau « Réparation de Windows en cours » (v1.7.1) : quand la console est masquée ou qu'une autre page est affichée.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRepairBanner))]
    private string? _repairBanner;
    public bool ShowRepairBanner => RepairBanner is not null;

    private void RefreshRepairBanner()
    {
        var repair = RepairViewModel.Running;
        var onScreen = repair is { ConsoleHidden: false } && CurrentPage is TweaksViewModel { OpenCard.Key: TweaksViewModel.RepairKey };
        RepairBanner = repair is null || onScreen ? null : repair.BannerText;
    }

    [RelayCommand]
    private void ShowRepair()
    {
        RepairViewModel.Running?.ShowCommand.Execute(null);
        AppServices.Current.OpenTweaks(TweaksViewModel.RepairKey);
        RefreshRepairBanner();
    }

    /// <summary>Bandeau des mises à jour (en haut, comme celui du redémarrage).</summary>
    public UpdateBannerViewModel Update { get; } = new();

    /// <summary>Texte de l'opération longue en cours (affiché par-dessus l'appli), null sinon.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private string? _busyText;
    public bool IsBusy => BusyText is not null;

    /// <summary>Arrêt de l'opération en cours (bouton « Arrêter » sur le cache), null si elle ne s'arrête pas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStopBusy))]
    private Action? _busyStop;
    public bool CanStopBusy => BusyStop is not null;

    [RelayCommand]
    private void StopBusy()
    {
        if (BusyStop is not { } stop) return;
        BusyStop = null; // un seul clic : le bouton disparaît, le test se termine et affiche son résultat partiel
        BusyText = "Arrêt en cours…";
        stop();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestartNeeded))]
    private string _restartText = "";
    public bool RestartNeeded => RestartText.Length > 0;

    private void RefreshRestart()
    {
        var names = AppServices.Current.Engine.PendingRestartNames();
        RestartText = names.Count == 0 ? "" : $"Redémarrage nécessaire pour : {string.Join(", ", names)}";
    }

    [RelayCommand]
    private void RestartNow()
    {
        if (!Dialogs.Confirm("Redémarrer le PC maintenant ?\n\nEnregistre ton travail et ferme tes jeux avant. Le redémarrage commence dans 10 secondes.", danger: true)) return;
        AppServices.Current.Log.Info("Redémarrage demandé par l'utilisateur");
        Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 10 /c \"Redémarrage demandé par Unpark\"") { UseShellExecute = false, CreateNoWindow = true });
    }

    public string AppName => AppInfo.Name;
    public string Subtitle => AppInfo.Subtitle;
    public string Version => $"Version {AppInfo.Version}";
    public string WindowTitle => $"{AppInfo.Name} {AppInfo.DisplayVersion} — {AppInfo.Subtitle}";

    public ObservableCollection<LazyPage<PageViewModel>> Pages { get; }

    private static LazyPage<PageViewModel> Page<T>(string title, string icon) where T : PageViewModel, new() =>
        new(title, icon, typeof(T), () => new T());

    /// <summary>Entrée choisie dans le menu.</summary>
    [ObservableProperty]
    private LazyPage<PageViewModel> _selectedPage;

    /// <summary>Page affichée (construite à la première ouverture, puis gardée).</summary>
    [ObservableProperty]
    private PageViewModel _currentPage;

    partial void OnSelectedPageChanged(LazyPage<PageViewModel> value)
    {
        CurrentPage = value.Value;
        CurrentPage.OnNavigatedTo();
        RefreshRepairBanner();
    }

    /// <summary>Clic sur l'entrée du menu de la page déjà affichée (la sélection ne change pas) : même effet qu'y revenir.</summary>
    public void ReselectCurrentPage() => CurrentPage.OnNavigatedTo();
}
