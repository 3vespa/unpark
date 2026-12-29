using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Power;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une carte de la page Réglages : un thème de réglages, ou un outil (Démarrage, Nettoyage).</summary>
public sealed partial class TweakCardViewModel(string key, string title, string summary, string icon, Func<PageViewModel>? tool = null) : ObservableObject
{
    public string Key => key;
    public string Title => title;
    public string Summary => summary;
    public string Icon => icon;
    private PageViewModel? _tool;
    /// <summary>Page outil affichée dans la carte ouverte (construite à la première ouverture), ou null.</summary>
    public PageViewModel? Tool => tool is null ? null : _tool ??= tool();
    /// <summary>Carte d'un outil (Démarrage, Nettoyage, BIOS) : « Outil » à la place du compteur de réglages.</summary>
    public bool IsTool => tool is not null;
    [ObservableProperty] private string _countText = tool is not null ? ToolLabel : "";
    public const string ToolLabel = "Outil";
}

/// <summary>
/// Page « Réglages » : tous les réglages un par un, regroupés par thème (cartes), avec recherche et filtre recommandés / optionnels.
/// Remplace les pages Gaming, Gaming en 1 clic, Plan d'alimentation, Démarrage, Nettoyage et la Confidentialité de l'ancienne page Debloat.
/// Rien n'y est désinstallé : chaque réglage passe par le moteur (sauvegarde, relecture, « Tout annuler »).
/// </summary>
public sealed partial class TweaksViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;
    public const string StartupKey = "startup", CleanupKey = "cleanup", BiosKey = "bios", RepairKey = "repair";

    public TweaksViewModel() : base("Réglages manuels", "")
    {
        foreach (var theme in Enum.GetValues<SettingTheme>())
            Cards.Add(new TweakCardViewModel(theme.ToString(), SettingCatalog.Title(theme), SettingCatalog.Summary(theme), SettingCatalog.Icon(theme),
                theme == SettingTheme.Power ? () => new PowerPlanViewModel() : null));
        Cards.Add(new TweakCardViewModel(StartupKey, "Démarrage", "Programmes lancés avec Windows : à désactiver un par un, réactivables.", "\uE7E8", () => new StartupViewModel()));
        Cards.Add(new TweakCardViewModel(CleanupKey, "Nettoyage", "Fichiers temporaires et caches : espace libéré, rien de personnel touché.", "\uE74D", () => new CleanupViewModel()));
        Cards.Add(new TweakCardViewModel(RepairKey, "Réparer Windows", "Vérifie et répare les fichiers de Windows et le disque, avec les outils de Windows (DISM, sfc, chkdsk).",
            "\uE90F", () => new RepairViewModel()));
        Cards.Add(new TweakCardViewModel(BiosKey, "BIOS", "Redémarrer directement dans le BIOS, par exemple pour activer XMP / EXPO.", "\uE950", () => new BiosToolViewModel()));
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
    [NotifyPropertyChangedFor(nameof(ShowCards), nameof(ShowDetail), nameof(DetailTitle), nameof(DetailSummary), nameof(Tool), nameof(CanApplyRecommended),
        nameof(IsServicesPage), nameof(ShowFilters))]
    private TweakCardViewModel? _openCard;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCards), nameof(ShowDetail), nameof(DetailTitle), nameof(DetailSummary), nameof(CanApplyRecommended),
        nameof(IsServicesPage), nameof(ShowFilters))]
    private string _query = "";
    /// <summary>Filtre : 0 tous, 1 recommandés, 2 optionnels.</summary>
    [ObservableProperty] private int _filter;
    [ObservableProperty] private string _emptyText = "";

    private bool Searching => Query.Trim().Length > 0;
    public bool ShowCards => OpenCard is null && !Searching;
    public bool ShowDetail => !ShowCards;
    public string DetailTitle => Searching ? $"Résultats pour « {Query.Trim()} »" : OpenCard?.Title ?? "";
    public string DetailSummary => Searching ? "Tous les thèmes." : IsServicesPage ? Unpark.Core.Diagnostics.WindowsDefaults.PageIntro : OpenCard?.Summary ?? "";

    /// <summary>
    /// v1.7.1 : page Services Windows (et autres « Valeurs de Windows » : Prefetch, maintenance…). Seuls les éléments qui ne sont pas à la
    /// valeur de Windows sont listés (plus ceux remis par Unpark, avec une mention) ; sinon une seule ligne « Tout est à la valeur de Windows ».
    /// </summary>
    public bool IsServicesPage => !Searching && OpenCard?.Key == nameof(SettingTheme.WindowsServices);
    public const string AllDefaultText = "✅ Tout est à la valeur de Windows";
    /// <summary>Filtre Recommandés / Optionnels : sans objet sur la page Services Windows.</summary>
    public bool ShowFilters => !IsServicesPage;
    [ObservableProperty] private bool _canRestoreAll;
    public PageViewModel? Tool => Searching ? null : OpenCard?.Tool;
    public bool CanApplyRecommended => !Searching && OpenCard is not null && Visible.Any(i => i.Recommended);
    public bool FilterAll { get => Filter == 0; set { if (value) Filter = 0; } }
    public bool FilterRecommended { get => Filter == 1; set { if (value) Filter = 1; } }
    public bool FilterOptional { get => Filter == 2; set { if (value) Filter = 2; } }

    partial void OnQueryChanged(string value) => UpdateVisible();
    partial void OnOpenCardChanged(TweakCardViewModel? value)
    {
        UpdateVisible();
        RepairViewModel.NotifyChanged(); // bandeau « Réparation en cours » : caché quand l'outil est à l'écran
    }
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
                .Where(e => e.Theme != SettingTheme.Power || e.Setting.Id == TrueShutdownSetting.SettingId) // plans : carte Alimentation (outil)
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
            S.Log.Error("Réglages manuels : lecture du catalogue impossible", e);
        }
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await Task.WhenAll(_all.Select(i => i.RefreshAsync()));
        foreach (var card in Cards)
        {
            var items = _all.Where(i => i.Theme.ToString() == card.Key).ToList();
            card.CountText = card.IsTool ? TweakCardViewModel.ToolLabel
                : items.Count == 0 ? ""
                : card.Key == nameof(SettingTheme.WindowsServices)
                    ? items.Count(i => !i.IsApplied) is var n and > 0 ? $"{n} à remettre par défaut" : "Tout est à la valeur de Windows"
                : $"{items.Count(i => i.IsApplied)} sur {items.Count} en place";
        }
        UpdateVisible(); // la page Services Windows dépend de l'état relu
    }

    private void UpdateVisible()
    {
        var q = Query.Trim();
        var items = _all.Where(i => Searching ? i.Matches(q) : OpenCard is not null && i.Theme.ToString() == OpenCard.Key)
            .Where(i => IsServicesPage || Filter switch { 1 => i.Recommended, 2 => !i.Recommended, _ => true })
            // Valeurs de Windows : seulement ce qui n'est pas à la valeur de Windows, et ce qu'Unpark a remis (mention, sans bouton).
            .Where(i => !i.IsWindowsDefault || (!i.IsLoading && (!i.IsApplied || i.HasBackup)))
            .OrderBy(i => Searching ? (int)i.Theme : 0).ThenBy(i => i.IsRestoredByUnpark).ThenByDescending(i => i.Recommended)
            .OrderBy(i => Searching ? (int)i.Theme : 0).ThenByDescending(i => i.Recommended)
            .ToList();
        Visible.Clear();
        foreach (var i in items) Visible.Add(i);
        CanRestoreAll = IsServicesPage && items.Any(i => i.NeedsDefault && i.IsAvailable);
        EmptyText = IsServicesPage
            ? (_all.Any(i => i.IsWindowsDefault && i.IsLoading) ? "Lecture…" : items.Any(i => i.NeedsDefault) ? "" : AllDefaultText)
            : items.Count > 0 || Tool is not null ? "" : Searching ? "Aucun réglage ne correspond à cette recherche." : "Aucun réglage dans ce filtre.";
        OnPropertyChanged(nameof(CanApplyRecommended));
    }

    /// <summary>« Tout remettre par défaut » (page Services Windows) : chaque élément encore changé par un autre outil, en un seul lot.</summary>
    [RelayCommand]
    private async Task RestoreAllAsync()
    {
        await _init;
        await Task.WhenAll(Visible.Select(i => i.RefreshAsync()));
        var todo = Visible.Where(i => i.NeedsDefault && i.IsAvailable).ToList();
        if (todo.Count == 0)
        {
            Dialogs.Info(AllDefaultText + ".");
            UpdateVisible();
            return;
        }
        if (!Dialogs.Confirm($"Remettre la valeur de Windows pour {todo.Count} élément(s) ?\n\n" + string.Join("\n", todo.Select(i => "• " + i.DisplayName)) +
                             "\n\nL'ancienne valeur est sauvegardée avant. « Tout annuler » garde ensuite la valeur de Windows."))
            return;
        await SafetyFlow.ApplyManyAsync(todo.Select(i => i.Setting).ToList());
        await RefreshAsync();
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
