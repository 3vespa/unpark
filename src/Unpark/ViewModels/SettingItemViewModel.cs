using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Gaming;
using Unpark.Core.Settings;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Carte d'un réglage réversible : état, badges, boutons Appliquer / Annuler.</summary>
public sealed partial class SettingItemViewModel : ObservableObject
{
    private static AppServices S => AppServices.Current;

    public SettingItemViewModel(ISetting setting, string? note = null)
    {
        Setting = setting;
        _note = note;
        Refresh();
    }

    /// <summary>Ligne de la page Réglages, classée par le catalogue commun (thème, recommandé ou optionnel).</summary>
    public SettingItemViewModel(Unpark.Core.Modes.CatalogEntry entry) : this(entry.Setting, entry.Note)
    {
        Theme = entry.Theme;
        Recommended = entry.Recommended;
        Group = (entry.Setting as Unpark.Core.Privacy.IPrivacyItem)?.Group;
        HasBadge = true;
    }

    /// <summary>Pastille « Recommandé » / « Optionnel » : seulement sur la page Réglages (lignes classées par le catalogue).</summary>
    public bool HasBadge { get; }

    public Unpark.Core.Modes.SettingTheme Theme { get; }
    public bool Recommended { get; }
    public string BadgeText => Recommended ? "Recommandé" : "Optionnel";

    // ---------- v1.7.1 : page Services Windows (valeurs de Windows changées par un autre outil) ----------

    /// <summary>Élément « Valeur de Windows » : titre court, une phrase, un seul bouton « Remettre par défaut », pas d'« Annuler ».</summary>
    public bool IsWindowsDefault => HasBadge && Theme == Unpark.Core.Modes.SettingTheme.WindowsServices;
    private Unpark.Core.Diagnostics.WindowsDefaults.ShortLabel? Label =>
        IsWindowsDefault ? Unpark.Core.Diagnostics.WindowsDefaults.Label(Setting.Id) : null;
    public string DisplayName => Label?.Title ?? Name;
    public string DisplayDescription => Label?.Effect ?? Description;
    public bool ShowBadge => HasBadge && !IsWindowsDefault;
    public bool ShowApplyRevert => !IsWindowsDefault;
    /// <summary>Encore changé par un autre outil (ou échec) : bouton « Remettre par défaut ».</summary>
    public bool NeedsDefault => IsWindowsDefault && !IsLoading && !IsApplied;
    /// <summary>Remis à la valeur de Windows par Unpark (sauvegarde présente) : petite mention, sans bouton.</summary>
    public bool IsRestoredByUnpark => IsWindowsDefault && IsApplied && HasBackup;
    public string ThemeTitle => Unpark.Core.Modes.SettingCatalog.Title(Theme);
    /// <summary>Sous-groupe (Confidentialité : « Général », « Autorisations des applis »…), ou null.</summary>
    public string? Group { get; }

    /// <summary>Le texte cherché apparaît-il dans le nom, la description ou le thème ?</summary>
    public bool Matches(string query) =>
        query.Length == 0
        || Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || ThemeTitle.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || (Group?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false);

    public ISetting Setting { get; }
    public string Name => Setting.Name;
    public string Description => Setting.Description;
    public bool RequiresRestart => Setting.RequiresRestart;
    /// <summary>Remarque affichée en orange (ex. conseil HAGS selon la carte graphique).</summary>
    [ObservableProperty] private string? _note;

    /// <summary>Raison si le réglage n'existe pas sur ce PC (version de Windows, verrou…), sinon null.</summary>
    [ObservableProperty] private string? _unavailableReason;
    public bool IsAvailable => UnavailableReason is null;
    partial void OnUnavailableReasonChanged(string? value) => OnPropertyChanged(nameof(IsAvailable));

    [ObservableProperty] private string _statusText = "";
    /// <summary>Dernier essai en échec (Windows a refusé, ou la relecture n'a pas trouvé la valeur) : affiché en rouge, jamais « Appliqué ».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    private string? _failure;
    public bool IsFailed => Failure is not null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDefault), nameof(IsRestoredByUnpark))]
    private bool _isApplied;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRestoredByUnpark))]
    private bool _hasBackup;

    /// <summary>Première lecture de l'état en cours (petit texte « Lecture… » à la place de l'état).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDefault))]
    private bool _isLoading = true;
    private int _refreshVersion;

    /// <summary>Relit l'état du réglage hors du fil de l'interface (registre, plan d'alimentation, WMI…), puis l'affiche.</summary>
    public void Refresh() => _ = RefreshAsync();

    public async Task RefreshAsync()
    {
        var version = ++_refreshVersion;
        if (IsLoading) StatusText = "Lecture…";
        try
        {
            var state = await Task.Run(() => (
                Applied: Setting.IsApplied(),
                Backup: S.Backup.Get(Setting.Id) is not null,
                Reason: (Setting as IConditionalSetting)?.UnavailableReason(),
                Failure: S.Engine.LastFailure(Setting.Id)));
            if (version != _refreshVersion) return; // une lecture plus récente est en cours
            // Dernier essai en échec : jamais « Appliqué », même si l'état relu semble bon.
            IsApplied = state.Applied && state.Failure is null;
            HasBackup = state.Backup;
            StatusText = IsApplied && HasBackup ? "Appliqué par Unpark"
                : IsApplied ? "Déjà réglé ainsi sur ce PC"
                : HasBackup ? "Modifié depuis (ré-appliquer ou annuler)"
                : "Pas appliqué";
            if (IsWindowsDefault)
                StatusText = IsApplied && HasBackup ? "Remis par Unpark" : IsApplied ? "Valeur de Windows" : "Changé par un autre outil";
            UnavailableReason = state.Reason;
            if (UnavailableReason is not null && !HasBackup) StatusText = "Indisponible sur ce PC";
            Failure = state.Failure;
            if (Failure is not null) StatusText = "Échoué : non appliqué — " + Failure;
        }
        catch (Exception e)
        {
            if (version != _refreshVersion) return;
            S.Log.Error($"Lecture de l'état de « {Setting.Name} » impossible", e);
            StatusText = "État illisible";
        }
        finally
        {
            if (version == _refreshVersion) IsLoading = false;
        }
    }

    // Après chaque opération, la carte relit son état elle-même (en plus de la notification commune à toutes les pages).
    [RelayCommand]
    private async Task ApplyAsync()
    {
        await SafetyFlow.ApplyAsync(Setting);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RevertAsync()
    {
        await SafetyFlow.RevertAsync(Setting);
        await RefreshAsync();
    }
}
