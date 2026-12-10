using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Gaming;
using Unpark.Core.Measurements;
using Unpark.Core.Modes;
using Unpark.Core.Settings;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une ligne de « Ce que fait le mode Sain » : thème, nom, état relu (déjà en place, sera appliqué, échoué).</summary>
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
/// Page « Optimiser » : le mode Sain (tout ce qu'Unpark recommande, en un clic, 100 % annulable), le mode Maximal annoncé pour la v1.6.0,
/// et la mesure avant / après (processus, RAM, processeur au repos).
/// </summary>
public sealed partial class OptimizeViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public OptimizeViewModel() : base("Optimiser", "")
    {
        S.StateChanged += () => _ = RefreshAsync();
        _init = InitAsync();
        RefreshMeasures();
    }

    private readonly Task _init;
    public string? BackupWarning { get; } = S.Backup.LoadWarning;
    public bool HasBackupWarning => BackupWarning is not null;
    private DebloatViewModel? _apps;
    /// <summary>Retrait d'applis (hors du mode Sain, pas annulable) : construit seulement si la page s'affiche.</summary>
    public DebloatViewModel Apps => _apps ??= new DebloatViewModel();
    public ObservableCollection<HealthyItemViewModel> Items { get; } = [];
    [ObservableProperty] private string _summaryText = "Lecture des réglages…";
    [ObservableProperty] private string _activeChangesText = "";
    [ObservableProperty] private bool _isLaptop;
    [ObservableProperty] private bool _showList;
    public string ListButtonText => ShowList ? "Masquer le détail" : "Voir ce que fait le mode Sain";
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
            // Réglages d'une fonction absente de ce PC (Edge, Recall, autre version de Windows) : écartés du mode Sain.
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
            : applied == Items.Count ? $"Mode Sain en place : {applied} réglage(s) sur {Items.Count}."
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
            Dialogs.Info("Le mode Sain est déjà en place : rien à appliquer.");
            return;
        }
        var lines = todo.Select(i => $"• {i.ThemeTitle} : {i.Name}" + (i.RequiresRestart ? " (redémarrage requis)" : "")).ToList();
        var laptop = IsLaptop ? "\n\nPortable : le plan Unpark chauffe davantage le PC sur secteur ; sur batterie, il garde des réglages économes." : "";
        if (!Dialogs.Confirm($"Le mode Sain va appliquer {todo.Count} réglage(s) :\n\n{string.Join("\n", lines)}{laptop}\n\n" +
                             "Rien n'est désinstallé ni supprimé : tout reste annulable avec « Tout annuler ». Continuer ?"))
            return;
        // Mesure de référence proposée avant la première application (même méthode que la mesure « après »).
        if (S.Measurements.Before is null
            && Dialogs.Confirm("Mesurer d'abord le PC (60 secondes, sans rien toucher) ?\n\nTu pourras comparer après : nombre de processus, RAM utilisée, processeur au repos."))
            await MeasureAsync(before: true);
        await SafetyFlow.ApplyManyAsync(todo.Select(i => i.Setting).ToList());
        await RefreshAsync();
        if (S.Measurements.Before is not null)
            Dialogs.Info("Pour mesurer le gain : redémarre le PC, attends 5 minutes sans rien ouvrir, puis clique sur « Mesurer après » sur cette page.");
    }

    [RelayCommand]
    private async Task RevertAllAsync()
    {
        await SafetyFlow.RevertAllAsync();
        await RefreshAsync();
    }

    // ---------- Mesure avant / après ----------

    public ObservableCollection<SnapshotDelta> Deltas { get; } = [];
    [ObservableProperty] private string _measureText = "";
    [ObservableProperty] private bool _hasBefore;
    [ObservableProperty] private bool _hasDeltas;

    private void RefreshMeasures()
    {
        var m = S.Measurements;
        var caveat = m.Before is { } b0 ? Snapshots.Caveat(b0) ?? (m.After is { } a0 ? Snapshots.Caveat(a0) : null) : null;
        HasBefore = m.Before is not null;
        Deltas.Clear();
        if (m.Before is { } b && m.After is { } a)
            foreach (var d in Snapshots.Compare(b, a)) Deltas.Add(d);
        HasDeltas = Deltas.Count > 0;
        MeasureText = m.Before is not { } before
            ? "Pas encore de mesure. Prends une mesure de référence avant d'appliquer le mode Sain, puis une autre après un redémarrage."
            : m.After is not { } after
                ? $"Référence : {before.Processes} processus, {before.RamUsedBytes >> 20} Mo de RAM, processeur {before.CpuPercent:0.0} % " +
                  $"({m.BeforeLabel}, le {before.TakenUtc.ToLocalTime():dd/MM à HH:mm}). Redémarre, attends 5 minutes, puis « Mesurer après »."
                : $"Avant : {m.BeforeLabel} (le {before.TakenUtc.ToLocalTime():dd/MM à HH:mm}). Après : {m.AfterLabel} (le {after.TakenUtc.ToLocalTime():dd/MM à HH:mm})."
                  + (caveat is null ? "" : " " + caveat);
    }

    [RelayCommand]
    private Task MeasureBeforeAsync() => MeasureAsync(before: true);

    [RelayCommand]
    private Task MeasureAfterAsync() => MeasureAsync(before: false);

    private async Task MeasureAsync(bool before)
    {
        var wait = Snapshots.WaitBeforeMeasure(await Task.Run(S.SnapshotSource.Uptime));
        if (wait > TimeSpan.Zero && !Dialogs.Confirm($"Windows a démarré il y a moins de 5 minutes : des programmes de démarrage tournent encore.\n\n" +
                                                     $"Pour une comparaison juste, attends encore {Math.Ceiling(wait.TotalMinutes)} minute(s). Mesurer quand même ?"))
            return;
        try
        {
            var snapshot = await S.RunBusyAsync("Mesure du PC au repos (60 secondes)… ne touche à rien.",
                () => Snapshots.Take(S.SnapshotSource, () => DateTime.UtcNow, CancellationToken.None));
            var label = Items.Count > 0 && Items.All(i => i.AlreadyApplied) ? "mode Sain en place" : "Windows sans le mode Sain complet";
            if (before) S.Measurements.SetBefore(snapshot, label);
            else S.Measurements.SetAfter(snapshot, label);
            RefreshMeasures();
        }
        catch (Exception e)
        {
            S.Log.Error("Mesure du PC impossible", e);
            Dialogs.Error($"La mesure n'a pas pu se faire : {e.Message}");
        }
    }
}
