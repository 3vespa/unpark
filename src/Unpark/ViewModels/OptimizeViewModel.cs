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
        // Un élément dont la dernière application a échoué n'est jamais « En place », même si l'état relu semble bon : il sera retenté.
        IsFailed = state.failure is not null;
        AlreadyApplied = state.applied && !IsFailed;
        IsAvailable = state.reason is null;
        StateText = IsFailed ? "Échoué : non appliqué — " + state.failure
            : state.applied ? "En place"
            : state.reason is not null ? "Indisponible sur ce PC"
            : "Sera appliqué";
    }
}

/// <summary>v1.7.0 : un ancien réglage d'Unpark encore en place (retiré ou d'un autre type de PC), avec « Remettre comme avant ».</summary>
public sealed partial class LegacyItemViewModel(Unpark.Core.Diagnostics.LegacySettingData data, Func<Task> changed) : ObservableObject
{
    private static AppServices S => AppServices.Current;
    public string Name => data.Name;
    public string Reason => data.Reason ?? "";

    [RelayCommand]
    private async Task RevertAsync()
    {
        if (S.Engine.Catalog.FirstOrDefault(x => x.Id == data.Id) is not { } setting) return;
        await SafetyFlow.RevertAsync(setting);
        await changed();
    }
}

/// <summary>Une appli retirée par une ancienne version d'Unpark : « Ouvrir dans le Store » ouvre seulement sa page (rien n'est installé).</summary>
public sealed partial class RemovedAppViewModel(Unpark.Core.Debloat.RemovedApp app) : ObservableObject
{
    public string Name => app.DisplayName.Length > 0 ? app.DisplayName : app.Name;
    public string RemovedText => $"Retirée le {app.RemovedUtc.ToLocalTime():dd/MM/yyyy}";

    [RelayCommand]
    private void OpenStore()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app.StoreUrl) { UseShellExecute = true }); }
        catch (Exception e)
        {
            AppServices.Current.Log.Warn($"Microsoft Store non ouvert pour {app.FamilyName} : {e.Message}");
            Dialogs.Info("Le Microsoft Store ne s'est pas ouvert. Cherche « " + Name + " » dans le Store.");
        }
    }
}

/// <summary>
/// Page « Optimiser » (v1.7.0) : le mode Recommandé seul (tout ce qu'Unpark recommande, en un clic, 100 % annulable), puis, s'il y en a,
/// les anciens réglages d'Unpark encore en place et les applis retirées par une ancienne version, et « Tout annuler ».
/// Le mode Maximal est retiré (nouvelle ligne « Ton PC bien réglé, rien d'autre »).
/// </summary>
public sealed partial class OptimizeViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public OptimizeViewModel() : base("Réglages recommandés", "")
    {
        S.StateChanged += () => _ = RefreshAsync();
        foreach (var app in S.RemovedApps.History().OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            RemovedApps.Add(new RemovedAppViewModel(app));
        _init = InitAsync();
    }

    private readonly Task _init;
    public string? BackupWarning { get; } = S.Backup.LoadWarning;
    public bool HasBackupWarning => BackupWarning is not null;
    public ObservableCollection<HealthyItemViewModel> Items { get; } = [];
    /// <summary>Anciens réglages d'Unpark encore en place : carte affichée seulement s'il y en a.</summary>
    public ObservableCollection<LegacyItemViewModel> LegacyItems { get; } = [];
    [ObservableProperty] private bool _hasLegacy;
    /// <summary>Applis retirées par une ancienne version (historique) : carte affichée seulement s'il y en a.</summary>
    public ObservableCollection<RemovedAppViewModel> RemovedApps { get; } = [];
    public bool HasRemovedApps => RemovedApps.Count > 0;
    public string RemovedAppsExplanation => RetiredSettings.RemovedAppsExplanation;
    [ObservableProperty] private string _summaryText = "Lecture des réglages…";
    [ObservableProperty] private string _activeChangesText = "";
    [ObservableProperty] private bool _isLaptop;
    [ObservableProperty] private bool _showList;
    public string ListButtonText => ShowList ? "Masquer le détail du mode Recommandé" : "Voir ce que fait le mode Recommandé";
    partial void OnShowListChanged(bool value) => OnPropertyChanged(nameof(ListButtonText));

    [RelayCommand]
    private void ToggleList() => ShowList = !ShowList;

    private async Task InitAsync()
    {
        try
        {
            var power = await S.RecommendedPowerAsync();
            var hags = (await S.HagsAdviceAsync()).Recommended;
            var device = await S.DeviceFormAsync();
            IsLaptop = device.IsLaptop;
            // Réglages d'une fonction absente de ce PC (Edge, Recall, autre version de Windows) : écartés du mode Recommandé.
            var entries = await Task.Run(() => HealthyMode.Select(SettingCatalog.Build(S.Engine.Catalog, power.Id, hags, device))
                .Where(e => e.Setting is not IConditionalSetting c || c.UnavailableReason() is null)
                .ToList());
            foreach (var entry in entries) Items.Add(new HealthyItemViewModel(entry));
        }
        catch (Exception e)
        {
            S.Log.Error("Réglages recommandés : lecture des réglages impossible", e);
        }
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
        IReadOnlyList<Unpark.Core.Diagnostics.LegacySettingData> legacy;
        try { legacy = await Task.Run(S.LegacySettings); }
        catch (Exception e)
        {
            S.Log.Warn($"Réglages recommandés : anciens réglages illisibles ({e.Message})");
            legacy = [];
        }
        LegacyItems.Clear();
        foreach (var l in legacy) LegacyItems.Add(new LegacyItemViewModel(l, RefreshAsync));
        HasLegacy = LegacyItems.Count > 0;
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
        var laptop = IsLaptop ? "\n\nPortable : « Meilleures performances » seulement sur secteur ; sur batterie, Windows garde son mode." : "";
        if (!Dialogs.Confirm($"Le mode Recommandé va appliquer {todo.Count} réglage(s) :\n\n{string.Join("\n", lines)}{laptop}\n\n" +
                             "Rien n'est désinstallé, aucun service n'est coupé : tout reste annulable avec « Tout annuler ». Continuer ?"))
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
