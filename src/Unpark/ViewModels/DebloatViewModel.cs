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
    [ObservableProperty] private bool _isChecked = app.DefaultChecked;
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

    public DebloatViewModel() : base("Debloat", "")
    {
        LoadHistory();
        _privacyInit = InitPrivacyAsync();
        S.StateChanged += RefreshPrivacy;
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
            foreach (var c in candidates) Rows.Add(new DebloatRowViewModel(c));
            Loaded = true;
            Summary = $"{Rows.Count} appli(s) proposée(s), dont {Rows.Count(r => r.Recommended)} recommandée(s) (cochées). " +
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

    // ---------- Confidentialité ----------

    public ObservableCollection<OneClickItemViewModel> PrivacyItems { get; } = [];
    private readonly Task _privacyInit;
    [ObservableProperty] private string _privacySummary = "";

    /// <summary>Réglages disponibles sur ce PC (ceux imposés par une stratégie d'organisation sont écartés), plus l'envoi P2P des mises à jour.</summary>
    private async Task InitPrivacyAsync()
    {
        try
        {
            var delivery = S.Gaming.Single(x => x.Id == Unpark.Core.Network.NetworkSettings.DeliveryOptimizationId);
            var available = await Task.Run(() => S.Privacy.Append(delivery)
                .Where(x => x is not Unpark.Core.Gaming.IConditionalSetting c || c.UnavailableReason() is null)
                .ToList());
            foreach (var setting in available)
            {
                var def = (setting as Unpark.Core.Privacy.PrivacySetting)?.Definition ?? (setting as Unpark.Core.Privacy.WarnedPrivacySetting)?.Definition;
                PrivacyItems.Add(def is not null
                    ? new OneClickItemViewModel(setting, def.DefaultChecked, def.Note) { Group = def.Group }
                    : new OneClickItemViewModel(setting, false, Unpark.Core.Network.DeliveryOptimizationSetting.ManagedNote) { Group = "Optimisation de la distribution" });
            }
        }
        catch (Exception e)
        {
            S.Log.Error("Confidentialité : lecture des réglages impossible", e);
        }
        RefreshPrivacy();
    }

    private void RefreshPrivacy()
    {
        foreach (var item in PrivacyItems) item.Refresh();
        var changed = PrivacyItems.Count(i => S.Backup.Get(i.Setting.Id) is not null);
        PrivacySummary = changed == 0 ? "Aucun réglage de confidentialité modifié par Unpark."
            : $"{changed} réglage(s) de confidentialité modifié(s) par Unpark : « Annuler la confidentialité » ou « Tout annuler » remet l'état d'origine.";
    }

    [RelayCommand]
    private async Task ApplyPrivacyAsync()
    {
        await _privacyInit;
        foreach (var item in PrivacyItems) await item.RefreshAsync();
        var todo = PrivacyItems.Where(i => i.IsChecked && !i.AlreadyApplied).Select(i => i.Setting).ToList();
        if (todo.Count == 0)
        {
            Dialogs.Info("Tout ce qui est coché est déjà en place.");
            return;
        }
        if (!Dialogs.Confirm($"Unpark va appliquer {todo.Count} réglage(s) de confidentialité :\n\n{string.Join("\n", todo.Select(t => "• " + t.Name))}\n\n" +
                             "C'est de la vie privée : aucun effet sur les FPS. Tout reste annulable. Continuer ?"))
            return;
        await SafetyFlow.ApplyManyAsync(todo);
        await RefreshPrivacyNowAsync();
    }

    /// <summary>Relecture de l'état de chaque ligne juste après une application ou une annulation.</summary>
    private async Task RefreshPrivacyNowAsync()
    {
        await Task.WhenAll(PrivacyItems.Select(i => i.RefreshAsync()));
        RefreshPrivacy();
    }

    /// <summary>Annule seulement les réglages de cette section (« Tout annuler » sur l'Accueil annule tout).</summary>
    [RelayCommand]
    private async Task RevertPrivacyAsync()
    {
        await _privacyInit;
        var done = PrivacyItems.Select(i => i.Setting).Where(x => S.Backup.Get(x.Id) is not null).ToList();
        if (done.Count == 0)
        {
            Dialogs.Info("Aucun réglage de confidentialité à annuler.");
            return;
        }
        if (!Dialogs.Confirm($"Remettre ces {done.Count} réglage(s) de confidentialité comme avant ?")) return;
        var results = await S.RunBusyAsync("Annulation de la confidentialité…", () => done.Select(x => S.Engine.Revert(x)).ToList());
        S.NotifyChanged();
        await RefreshPrivacyNowAsync();
        var failed = results.Where(r => !r.Success).ToList();
        if (failed.Count == 0) Dialogs.Info($"{results.Count} réglage(s) de confidentialité remis comme avant.");
        else Dialogs.Warn($"{results.Count - failed.Count} réglage(s) remis, {failed.Count} en échec :\n\n{string.Join("\n", failed.Select(f => "• " + f.Message))}");
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        var selected = Rows.Where(r => r.IsChecked).ToList();
        if (selected.Count == 0)
        {
            Dialogs.Info("Coche au moins une appli à retirer.");
            return;
        }
        var list = string.Join("\n", selected.Select(r => "• " + r.Name));
        if (!Dialogs.Confirm($"Retirer ces applis pour ton compte Windows ?\n\n{list}\n\n" +
                             "Pas d'« Annuler » automatique : une appli retirée se réinstalle depuis le Microsoft Store (liens gardés plus bas dans cette page).", danger: true))
            return;
        if (!await SafetyFlow.BeforeFirstChangeAsync()) return;

        var results = await S.RunBusyAsync($"Retrait de {selected.Count} appli(s)…", () => S.Debloat.Remove(selected.Select(r => r.App)));
        var failed = results.Where(r => !r.Success).ToList();
        if (failed.Count == 0) Dialogs.Success($"{results.Count} appli(s) retirée(s).");
        else Dialogs.Warn($"{results.Count - failed.Count} appli(s) retirée(s), {failed.Count} en échec :\n\n" +
                          string.Join("\n", failed.Select(f => $"• {f.App.DisplayName} : {f.Error}")));
        LoadHistory();
        await LoadAsync();
    }
}
