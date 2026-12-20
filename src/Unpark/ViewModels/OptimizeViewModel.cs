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

/// <summary>
/// Une ligne de la liste du mode Maximal : case à cocher (choix explicite), niveau de risque, étiquettes « Définitif » et « Signalé par
/// UserDiag », ce que l'élément fait et ce qui peut casser, état relu, bouton « Annuler » quand Unpark l'a appliqué.
/// </summary>
public sealed partial class MaximalItemViewModel(MaximalItem item, bool firstInGroup) : ObservableObject
{
    private static AppServices S => AppServices.Current;
    public ISetting Setting => item.Setting;
    public string Name => item.Setting.Name;
    public string Effect => item.Effect;
    public string Breaks => "Ce qui peut casser : " + item.Breaks;
    public string RiskText => item.RiskText;
    /// <summary>« Safe », « Breaks » ou « Risky » : couleur de la pastille.</summary>
    public string RiskKey => item.Risk.ToString();
    public bool Definitive => item.Definitive;
    public string DefinitiveLabel => MaximalMode.DefinitiveLabel;
    public bool HasUserDiag => item.UserDiag != UserDiagStatus.None;
    public string UserDiagText => item.UserDiag == UserDiagStatus.Flagged ? MaximalMode.UserDiagFlaggedLabel : MaximalMode.UserDiagProbableLabel;
    public bool FirstInGroup => firstInGroup;
    public string GroupTitle => MaximalMode.GroupTitle(item.Group);
    [ObservableProperty] private bool _isChosen = item.DefaultChecked && item.NotConcerned is null;
    /// <summary>Réglage qui ne concerne pas ce PC (affiché en gris, seulement pour l'annuler).</summary>
    public bool IsNotConcerned => item.NotConcerned is not null;
    [ObservableProperty] private bool _alreadyApplied;
    [ObservableProperty] private bool _appliedByUnpark;
    [ObservableProperty] private bool _isFailed;
    [ObservableProperty] private bool _isAvailable = true;
    [ObservableProperty] private string _stateText = "Lecture…";
    /// <summary>Pourquoi l'élément est indisponible (null : disponible), pour le journal.</summary>
    public string? UnavailableText { get; private set; }
    public MaximalItem Item => item;
    private int _version;

    public async Task RefreshAsync()
    {
        var v = ++_version;
        var state = await Task.Run(() =>
        {
            bool applied;
            try { applied = item.Setting.IsApplied(); }
            catch { applied = false; }
            string? reason;
            try { reason = (item.Setting as IConditionalSetting)?.UnavailableReason(); }
            catch (Exception e) { reason = e.Message; }
            return (applied, reason, failure: S.Engine.LastFailure(item.Setting.Id), byUnpark: S.Backup.Get(item.Setting.Id) is not null);
        });
        if (v != _version) return;
        AlreadyApplied = state.applied;
        AppliedByUnpark = state.byUnpark;
        if (item.NotConcerned is { } notConcerned)
        {
            IsAvailable = false;
            IsChosen = false;
            StateText = notConcerned + (state.byUnpark ? " — appliqué par Unpark : clique sur « Annuler »" : "");
            return;
        }
        IsAvailable = state.reason is null;
        UnavailableText = state.reason;
        // Échec de la dernière application : jamais « En place », même si l'état relu semble bon (il sera retenté).
        IsFailed = state.failure is not null;
        AlreadyApplied = state.applied && !IsFailed;
        StateText = IsFailed ? "Échoué : non appliqué — " + state.failure
            : state.applied ? (state.byUnpark ? "En place (Unpark)" : "Déjà en place")
            : state.reason is not null ? "Indisponible : " + state.reason
            : IsChosen ? "Sera appliqué" : "Non coché";
    }

    partial void OnIsChosenChanged(bool value)
    {
        if (!AlreadyApplied && !IsFailed && IsAvailable) StateText = value ? "Sera appliqué" : "Non coché";
    }

    [RelayCommand]
    private async Task RevertAsync()
    {
        await SafetyFlow.RevertAsync(item.Setting);
        await RefreshAsync();
    }
}

/// <summary>
/// Page « Optimiser » : le mode Recommandé (tout ce qu'Unpark recommande, en un clic, 100 % annulable) et le mode Maximal (v1.6.0, partie
/// annulable : options, services, éléments repris de WinUtil, alimentation du PC fixe), chaque élément coché explicitement.
/// <para>
/// Organisation de la page (v1.6.2) : la zone des modes (<c>OptimizeModesView</c> : cartes Recommandé et Maximal) est séparée du reste
/// (sauvegarde illisible, détail du Recommandé, « Revenir en arrière »). Plus tard, sur un PC Park OS (marqueur HKLM\SOFTWARE\ParkOS,
/// PLAN Park OS §20), seule cette zone sera remplacée par un bouton « Optimiser » unique ; « Tout annuler » et les commandes d'application
/// (ApplyHealthy, ApplyMaximal) ne changent pas.
/// </para>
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
    /// <summary>
    /// Applis Microsoft à retirer (dans la fenêtre de choix du Maximal, pas annulable) : construit à la première ouverture de la fenêtre.
    /// Les applis cochées comptent dans « Appliquer la sélection (N) » et sont retirées par le même parcours (MaximalFlow).
    /// </summary>
    public DebloatViewModel Apps
    {
        get
        {
            if (_apps is null)
            {
                _apps = new DebloatViewModel();
                _apps.SelectionChanged += NotifySelection;
            }
            return _apps;
        }
    }
    public ObservableCollection<HealthyItemViewModel> Items { get; } = [];
    public ObservableCollection<MaximalItemViewModel> MaximalItems { get; } = [];
    [ObservableProperty] private string _maximalSummaryText = "Lecture des éléments…";

    /// <summary>Éléments cochés qui seront appliqués (disponibles, pas déjà en place) et applis cochées : « Appliquer la sélection (N) ».</summary>
    public int MaximalSelectionCount => MaximalItems.Count(i => i.IsChosen && i.IsAvailable && !i.AlreadyApplied) + (_apps?.SelectedApps.Count ?? 0);
    public bool HasMaximalSelection => MaximalSelectionCount > 0;
    public string ApplySelectionText => $"Appliquer la sélection ({MaximalSelectionCount})";

    private void OnMaximalItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MaximalItemViewModel.IsChosen) or nameof(MaximalItemViewModel.IsAvailable) or nameof(MaximalItemViewModel.AlreadyApplied))
            NotifySelection();
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(MaximalSelectionCount));
        OnPropertyChanged(nameof(HasMaximalSelection));
        OnPropertyChanged(nameof(ApplySelectionText));
    }

    /// <summary>
    /// « Choisir et appliquer… » : ouvre la fenêtre de choix. Rien n'est appliqué tant que l'utilisateur n'a pas cliqué sur
    /// « Appliquer la sélection » ; ensuite, même parcours qu'avant (ApplyMaximal : confirmation, point de restauration).
    /// </summary>
    [RelayCommand]
    private async Task ChooseMaximalAsync()
    {
        // « Annuler », Échap ou fermeture : les cases redeviennent comme à l'ouverture de la fenêtre (choix de l'utilisateur, v1.6.2).
        var chosen = MaximalItems.ToDictionary(i => i, i => i.IsChosen);
        var apps = Apps.SaveChecks();
        if (Dialogs.ChooseMaximal(this))
        {
            await ApplyMaximalAsync();
            return;
        }
        foreach (var (item, was) in chosen) item.IsChosen = was;
        Apps.RestoreChecks(apps);
    }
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
            // Mode Maximal : options d'Unpark hors du mode Recommandé, puis éléments propres au Maximal, groupés.
            // Applis au démarrage en dernier (liste à cocher, rien de coché d'office).
            var maximal = await Task.Run(() => MaximalMode.Build(SettingCatalog.Build(S.Engine.Catalog, power.Id, hags, device),
                    [.. S.Maximal, .. S.MaximalStartupItems()])
                .Concat(MaximalMode.NotConcernedApplied(S.Engine.Catalog, device, id => S.Backup.Get(id) is not null))
                .OrderBy(i => i.Group).ToList());
            for (var i = 0; i < maximal.Count; i++)
            {
                var item = new MaximalItemViewModel(maximal[i], i == 0 || maximal[i].Group != maximal[i - 1].Group);
                item.PropertyChanged += OnMaximalItemChanged;
                MaximalItems.Add(item);
            }
        }
        catch (Exception e)
        {
            S.Log.Error("Optimiser : lecture des réglages impossible", e);
        }
        await RefreshAsync();
        // Éléments du Maximal indisponibles sur ce PC, avec leur raison : une ligne chacun dans le journal (sinon rien ne dit pourquoi).
        foreach (var i in MaximalItems.Where(i => !i.IsAvailable && !i.IsNotConcerned && !i.AlreadyApplied))
            S.Log.Info($"Mode Maximal : indisponible sur ce PC : {i.Item.Setting.Name} ({i.Item.Setting.Id}) — {i.UnavailableText}");
    }

    private async Task RefreshAsync()
    {
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()).Concat(MaximalItems.Select(i => i.RefreshAsync())));
        // Les réglages qui ne concernent pas ce PC ne comptent ni comme possibles ni comme appliqués : ils sont signalés à part.
        var concerned = MaximalItems.Where(i => !i.IsNotConcerned).ToList();
        var byUnpark = concerned.Count(i => i.AppliedByUnpark);
        var available = concerned.Count(i => i.IsAvailable || i.AppliedByUnpark);
        var wrong = MaximalItems.Count(i => i.IsNotConcerned && i.AppliedByUnpark);
        MaximalSummaryText = MaximalItems.Count == 0 ? "Lecture des éléments…"
            : $"{available} élément(s) possibles sur ce PC, {byUnpark} appliqué(s) par Unpark." +
              (wrong > 0 ? $" {wrong} réglage(s) qui ne concernent pas ce PC sont à annuler (en gris dans la liste)." : "");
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
    private async Task ApplyMaximalAsync()
    {
        await _init;
        await RefreshAsync();
        var healthy = Items.Where(i => !i.AlreadyApplied && i.IsAvailable).Select(i => i.Setting).ToList();
        var chosen = MaximalItems.Where(i => i.IsChosen && i.IsAvailable && !i.AlreadyApplied).Select(i => i.Item).ToList();
        // Cochés mais écartés (indisponibles) : jamais en silence, notés dans le journal et listés avant l'application.
        var omitted = MaximalItems.Where(i => i.IsChosen && !i.IsAvailable && !i.AlreadyApplied)
            .Select(i => $"{i.Item.Setting.Name} : indisponible : {i.UnavailableText}").ToList();
        var apps = _apps?.SelectedApps ?? [];
        await MaximalFlow.ApplyAsync(healthy, chosen, omitted, apps);
        if (apps.Count > 0) await Apps.AfterRemovalAsync();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RevertAllAsync()
    {
        await SafetyFlow.RevertAllAsync();
        await RefreshAsync();
    }
}
