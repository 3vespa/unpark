using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Debloat;
using Unpark.Services;

namespace Unpark.ViewModels;

public sealed partial class DebloatRowViewModel(DebloatCandidate app) : ObservableObject
{
    public DebloatCandidate App { get; } = app;
    public string Name => App.DisplayName;
    public string PackageName => App.Package.Name;
    public string PolicyText => App.Policy == AppPolicy.Recommended ? "Recommandé" : "Optionnel";
    public bool Recommended => App.Policy == AppPolicy.Recommended;
    /// <summary>Toujours décochée au départ, même « Recommandé » (v1.6.2) : un retrait non annulable doit être un choix volontaire.</summary>
    [ObservableProperty] private bool _isChecked;
}

public sealed partial class RemovedAppRowViewModel(RemovedApp app) : ObservableObject
{
    public string Name => app.DisplayName;
    public string When => $"Retirée le {app.RemovedUtc.ToLocalTime():dd/MM/yyyy}";

    [RelayCommand]
    private void OpenStore() => Process.Start(new ProcessStartInfo(app.StoreUrl) { UseShellExecute = true });
}

/// <summary>
/// Page « Debloat » : applis préinstallées à retirer (liste sûre cochée par défaut), et section « Confidentialité » : réglages de
/// Paramètres → Confidentialité et sécurité, présentés comme de la vie privée (aucun gain de FPS), chacun annulable.
/// </summary>
public sealed partial class DebloatViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public DebloatViewModel() : base("Debloat", "\uE71D")
    {
        LoadHistory();
    }

    public ObservableCollection<DebloatRowViewModel> Rows { get; } = [];
    public ObservableCollection<RemovedAppRowViewModel> History { get; } = [];
    [ObservableProperty] private bool _loaded;
    /// <summary>Lecture de la liste en cours : indicateur dans la page (l'appli reste utilisable).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isLoading;
    public bool IsIdle => !IsLoading;
    [ObservableProperty] private bool _hasHistory;
    [ObservableProperty] private string _summary = "Clique sur « Lister les applis » pour voir les applis préinstallées.";

    private void LoadHistory()
    {
        History.Clear();
        foreach (var app in S.Debloat.History().OrderByDescending(a => a.RemovedUtc)) History.Add(new RemovedAppRowViewModel(app));
        HasHistory = History.Count > 0;
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            IsLoading = true;
            var candidates = await Task.Run(S.Debloat.Candidates);
            Rows.Clear();
            foreach (var c in candidates) Track(new DebloatRowViewModel(c));
            Loaded = true;
            Summary = $"{Rows.Count} appli(s) proposée(s), dont {Rows.Count(r => r.Recommended)} recommandée(s). Rien n'est coché d'office : coche celles à retirer. " +
                      "Le Store, la Calculatrice, Photos, le Terminal, les applis Xbox et les composants système ne sont jamais proposés.";
        }
        catch (Exception e)
        {
            S.Log.Error("Lecture des applis impossible", e);
            Dialogs.Error($"Lecture des applis impossible : {e.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    // ---- v1.6.2 : les applis cochées passent par « Appliquer la sélection » du mode Maximal (MaximalFlow) ----

    /// <summary>Applis cochées (liste lue), à retirer avec le reste de la sélection du Maximal.</summary>
    public IReadOnlyList<DebloatCandidate> SelectedApps => Loaded ? [.. Rows.Where(r => r.IsChecked).Select(r => r.App)] : [];
    /// <summary>Une case cochée ou décochée, ou la liste relue : le compteur « Appliquer la sélection (N) » se met à jour.</summary>
    public event Action? SelectionChanged;

    partial void OnLoadedChanged(bool value) => SelectionChanged?.Invoke();

    private void Track(DebloatRowViewModel row)
    {
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DebloatRowViewModel.IsChecked)) SelectionChanged?.Invoke(); };
        Rows.Add(row);
    }

    /// <summary>État des cases à l'ouverture de la fenêtre de choix (liste lue ou non, cases cochées).</summary>
    public sealed record ChecksAtOpening(bool Loaded, string Summary, IReadOnlyDictionary<DebloatRowViewModel, bool> Checks);

    public ChecksAtOpening SaveChecks() => new(Loaded, Summary, Rows.ToDictionary(r => r, r => r.IsChecked));

    /// <summary>« Annuler » : remet la liste comme à l'ouverture (non lue si elle ne l'était pas, sinon les mêmes cases).</summary>
    public void RestoreChecks(ChecksAtOpening snap)
    {
        if (!snap.Loaded)
        {
            Rows.Clear();
            Loaded = false;
            Summary = snap.Summary;
        }
        else
            foreach (var row in Rows)
                if (snap.Checks.TryGetValue(row, out var was)) row.IsChecked = was;
        SelectionChanged?.Invoke();
    }

    /// <summary>Après un retrait : historique (« Réinstaller (Store) ») et liste relus. Rien de retiré (confirmation refusée) : cases gardées.</summary>
    public async Task AfterRemovalAsync()
    {
        if (S.Debloat.History().Count == History.Count) return;
        LoadHistory();
        await LoadAsync();
    }
}
