using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Power;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une carte de la page Avancé : un thème de réglages facultatifs.</summary>
public sealed partial class TweakCardViewModel(string key, string title, string summary, string icon) : ObservableObject
{
    public string Key => key;
    public string Title => title;
    public string Summary => summary;
    public string Icon => icon;
    [ObservableProperty] private string _countText = "";
}

/// <summary>
/// Page « Avancé » (v1.8.0, ex-Réglages manuels) : réglages FACULTATIFS, un par un, regroupés par thème (cartes), avec recherche : Jeux (souris,
/// Fin de tâche, Wi-Fi…), Alimentation (Mode frais, vrai arrêt), Garder actif, Confidentialité, Applis Microsoft. L'alimentation recommandée,
/// les valeurs de Windows changées par un autre outil et les outils (Réparer Windows, BIOS) sont dans Mon PC et « J'ai un problème ».
/// Démarrage, Nettoyage et Entretien des lecteurs sont retirés : Windows le fait déjà. Rien n'y est désinstallé : chaque réglage passe par
/// le moteur (sauvegarde, relecture, « Tout annuler »).
/// </summary>
public sealed partial class TweaksViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    /// <summary>Thèmes de la page Avancé (les valeurs de Windows sont dans Mon PC).</summary>
    public static readonly IReadOnlyList<SettingTheme> Themes =
        [SettingTheme.Games, SettingTheme.Power, SettingTheme.KeepActive, SettingTheme.Privacy, SettingTheme.MicrosoftApps];

    public TweaksViewModel() : base("Avancé", "")
    {
        foreach (var theme in Themes)
            Cards.Add(new TweakCardViewModel(theme.ToString(), SettingCatalog.Title(theme), SettingCatalog.Summary(theme), SettingCatalog.Icon(theme)));
        S.StateChanged += () => _ = RefreshAsync();
        S.OpenTweaksRequested += key => Open(key);
        _init = InitAsync();
    }

    private readonly Task _init;
    public ObservableCollection<TweakCardViewModel> Cards { get; } = [];
    private readonly List<SettingItemViewModel> _all = [];
    /// <summary>Réglages affichés : ceux de la carte ouverte, ou tous ceux qui correspondent à la recherche.</summary>
    public ObservableCollection<SettingItemViewModel> Visible { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCards), nameof(ShowDetail), nameof(DetailTitle), nameof(DetailSummary), nameof(CanApplyRecommended))]
    private TweakCardViewModel? _openCard;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCards), nameof(ShowDetail), nameof(DetailTitle), nameof(DetailSummary), nameof(CanApplyRecommended))]
    private string _query = "";
    /// <summary>Filtre : 0 tous, 1 recommandés, 2 optionnels.</summary>
    [ObservableProperty] private int _filter;
    [ObservableProperty] private string _emptyText = "";

    private bool Searching => Query.Trim().Length > 0;
    public bool ShowCards => OpenCard is null && !Searching;
    public bool ShowDetail => !ShowCards;
    public string DetailTitle => Searching ? $"Résultats pour « {Query.Trim()} »" : OpenCard?.Title ?? "";
    public string DetailSummary => Searching ? "Tous les thèmes." : OpenCard?.Summary ?? "";
    public bool CanApplyRecommended => !Searching && OpenCard is not null && Visible.Any(i => i.Recommended);
    public bool FilterAll { get => Filter == 0; set { if (value) Filter = 0; } }
    public bool FilterRecommended { get => Filter == 1; set { if (value) Filter = 1; } }
    public bool FilterOptional { get => Filter == 2; set { if (value) Filter = 2; } }

    partial void OnQueryChanged(string value) => UpdateVisible();
    partial void OnOpenCardChanged(TweakCardViewModel? value) => UpdateVisible();
    partial void OnFilterChanged(int value)
    {
        OnPropertyChanged(nameof(FilterAll));
        OnPropertyChanged(nameof(FilterRecommended));
        OnPropertyChanged(nameof(FilterOptional));
        UpdateVisible();
    }

    [RelayCommand]
    private void OpenTheme(TweakCardViewModel card) => OpenCard = card;

    [RelayCommand]
    private void Back()
    {
        Query = "";
        OpenCard = null;
    }

    /// <summary>
    /// Clic sur « Réglages » dans le menu (même si la page est déjà affichée), ou retour sur la page : toujours la vue de toutes les catégories.
    /// Une carte demandée par une autre page (<see cref="Open"/>) est ouverte juste après.
    /// </summary>
    public override void OnNavigatedTo() => Back();

    /// <summary>Ouvre une carte depuis une autre page (bouton « Corriger » du Diagnostic…).</summary>
    public void Open(string key)
    {
        Query = "";
        OpenCard = Cards.FirstOrDefault(c => c.Key == key) ?? OpenCard;
    }

    private async Task InitAsync()
    {
        try
        {
            var power = await S.RecommendedPowerAsync();
            var hags = await S.HagsAdviceAsync();
            // Réglages d'une fonction absente (Edge, Recall, autre version de Windows) : écartés, comme avant sur l'ancienne page Debloat.
            var device = await S.DeviceFormAsync();
            var entries = await Task.Run(() => SettingCatalog.Build(S.Engine.Catalog, power.Id, hags.Recommended, device)
                .Where(e => Themes.Contains(e.Theme))
                .Where(e => e.Setting.Id != power.Id) // alimentation recommandée : ligne de Mon PC
                .Where(e => e.Setting is not IConditionalSetting c || c.UnavailableReason() is null || S.Backup.Get(e.Setting.Id) is not null)
                .ToList());
            foreach (var e in entries)
            {
                var item = new SettingItemViewModel(e);
                if (e.Setting.Id == GamingSettings.HagsId) item.Note = hags.Note;
                _all.Add(item);
            }
        }
        catch (Exception e)
        {
            S.Log.Error("Avancé : lecture du catalogue impossible", e);
        }
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await Task.WhenAll(_all.Select(i => i.RefreshAsync()));
        foreach (var card in Cards)
        {
            var items = _all.Where(i => i.Theme.ToString() == card.Key).ToList();
            card.CountText = items.Count == 0 ? "" : $"{items.Count(i => i.IsApplied)} sur {items.Count} en place";
        }
        UpdateVisible();
    }

    private void UpdateVisible()
    {
        var q = Query.Trim();
        var items = _all.Where(i => Searching ? i.Matches(q) : OpenCard is not null && i.Theme.ToString() == OpenCard.Key)
            .Where(i => Filter switch { 1 => i.Recommended, 2 => !i.Recommended, _ => true })
            .OrderBy(i => Searching ? (int)i.Theme : 0).ThenByDescending(i => i.Recommended)
            .ToList();
        Visible.Clear();
        foreach (var i in items) Visible.Add(i);
        EmptyText = items.Count > 0 ? "" : Searching ? "Aucun réglage ne correspond à cette recherche." : "Aucun réglage dans ce filtre.";
        OnPropertyChanged(nameof(CanApplyRecommended));
    }

    [RelayCommand]
    private async Task ApplyRecommendedAsync()
    {
        await _init;
        await Task.WhenAll(Visible.Select(i => i.RefreshAsync()));
        var todo = Visible.Where(i => i.Recommended && !i.IsApplied && i.IsAvailable).ToList();
        if (todo.Count == 0)
        {
            Dialogs.Info("Tous les réglages recommandés de ce thème sont déjà en place.");
            return;
        }
        if (!Dialogs.Confirm($"Appliquer les {todo.Count} réglage(s) recommandé(s) de « {OpenCard?.Title} » ?\n\n" +
                             string.Join("\n", todo.Select(i => "• " + i.Name)) + "\n\nTout reste annulable avec « Tout annuler »."))
            return;
        await SafetyFlow.ApplyManyAsync(todo.Select(i => i.Setting).ToList());
        await RefreshAsync();
    }
}
