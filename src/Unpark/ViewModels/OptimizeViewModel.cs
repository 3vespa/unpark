using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Settings;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une ligne de « Ce que fait le mode Recommandé » : thème, nom, état relu (déjà en place, sera appliqué, échoué).</summary>
public sealed partial class HealthyItemViewModel(CatalogEntry entry) : ObservableObject
{
    private static AppServices S => AppServices.Current;
    public ISetting Setting => entry.Setting;
    public string Name => entry.Setting.Name;
    public string Description => entry.Setting.Description;
    public string ThemeTitle => SettingCatalog.Title(entry.Theme);
    public bool RequiresRestart => entry.Setting.RequiresRestart;
    [ObservableProperty] private bool _alreadyApplied;
    [ObservableProperty] private bool _isFailed;
    [ObservableProperty] private string _stateText = "Lecture…";
    [ObservableProperty] private bool _isAvailable = true;
    private int _version;

    public async Task RefreshAsync()
    {
        var v = ++_version;
        var state = await Task.Run(() =>
        {
            bool applied;
            try { applied = entry.Setting.IsApplied(); }
            catch { applied = false; }
            var reason = (entry.Setting as IConditionalSetting)?.UnavailableReason();
            return (applied, reason, failure: S.Engine.LastFailure(entry.Setting.Id));
        });
        if (v != _version) return;
        AlreadyApplied = state.applied;
        IsAvailable = state.reason is null;
        IsFailed = !state.applied && state.failure is not null;
        StateText = state.applied ? "En place"
            : IsFailed ? "Échoué : non appliqué"
            : state.reason is not null ? "Indisponible sur ce PC"
            : "Sera appliqué";
    }
}

/// <summary>
/// Page « Optimiser » : le mode Recommandé (tout ce qu'Unpark recommande, en un clic, 100 % annulable) et le mode Maximal annoncé pour la v1.6.0.
/// </summary>
public sealed partial class OptimizeViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public OptimizeViewModel() : base("Optimiser", "")
    {
        S.StateChanged += () => _ = RefreshAsync();
        _init = InitAsync();
    }

    private readonly Task _init;
    public string? BackupWarning { get; } = S.Backup.LoadWarning;
    public bool HasBackupWarning => BackupWarning is not null;
    private DebloatViewModel? _apps;
    /// <summary>Retrait d'applis (hors du mode Recommandé, pas annulable) : construit seulement si la page s'affiche.</summary>
    public DebloatViewModel Apps => _apps ??= new DebloatViewModel();
    public ObservableCollection<HealthyItemViewModel> Items { get; } = [];
    [ObservableProperty] private string _summaryText = "Lecture des réglages…";
    [ObservableProperty] private string _activeChangesText = "";
    [ObservableProperty] private bool _isLaptop;
    [ObservableProperty] private bool _showList;
    public string ListButtonText => ShowList ? "Masquer le détail" : "Voir ce que fait le mode Recommandé";
    partial void OnShowListChanged(bool value) => OnPropertyChanged(nameof(ListButtonText));

    [RelayCommand]
    private void ToggleList() => ShowList = !ShowList;

    private async Task InitAsync()
    {
        try
        {
            var power = await S.RecommendedPowerAsync();
            var hags = (await S.HagsAdviceAsync()).Recommended;
            IsLaptop = (await S.DeviceFormAsync()).IsLaptop;
            // Réglages d'une fonction absente de ce PC (Edge, Recall, autre version de Windows) : écartés du mode Recommandé.
            var entries = await Task.Run(() => HealthyMode.Select(SettingCatalog.Build(S.Engine.Catalog, power.Id, hags))
                .Where(e => e.Setting is not IConditionalSetting c || c.UnavailableReason() is null)
                .ToList());
            foreach (var entry in entries) Items.Add(new HealthyItemViewModel(entry));
        }
        catch (Exception e)
        {
            S.Log.Error("Optimiser : lecture des réglages impossible", e);
        }
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
        var applied = Items.Count(i => i.AlreadyApplied);
        SummaryText = Items.Count == 0 ? "Lecture des réglages…"
            : applied == Items.Count ? $"Mode Recommandé en place : {applied} réglage(s) sur {Items.Count}."
            : $"{applied} réglage(s) sur {Items.Count} déjà en place.";
        var count = S.Backup.Entries.Count;
        ActiveChangesText = count == 0
            ? "Aucun réglage modifié par Unpark : ton PC est dans son état d'origine."
            : $"{count} réglage(s) modifié(s) par Unpark. « Tout annuler » remet l'état d'origine exact.";
    }

    [RelayCommand]
    private async Task ApplyHealthyAsync()
    {
        await _init;
        await RefreshAsync();
        var todo = Items.Where(i => !i.AlreadyApplied && i.IsAvailable).ToList();
        if (todo.Count == 0)
        {
            Dialogs.Info("Le mode Recommandé est déjà en place : rien à appliquer.");
            return;
        }
        var lines = todo.Select(i => $"• {i.ThemeTitle} : {i.Name}" + (i.RequiresRestart ? " (redémarrage requis)" : "")).ToList();
        var laptop = IsLaptop ? "\n\nPortable : le plan Unpark chauffe davantage le PC sur secteur ; sur batterie, il garde des réglages économes." : "";
        if (!Dialogs.Confirm($"Le mode Recommandé va appliquer {todo.Count} réglage(s) :\n\n{string.Join("\n", lines)}{laptop}\n\n" +
                             "Rien n'est désinstallé ni supprimé : tout reste annulable avec « Tout annuler ». Continuer ?"))
            return;
        await SafetyFlow.ApplyManyAsync(todo.Select(i => i.Setting).ToList());
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RevertAllAsync()
    {
        await SafetyFlow.RevertAllAsync();
        await RefreshAsync();
    }
}
