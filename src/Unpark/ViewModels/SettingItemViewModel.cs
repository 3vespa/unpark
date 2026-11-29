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

    /// <summary>
    /// Avertissement propre à ce PC (ex. Riot Vanguard installé pour l'Intégrité de la mémoire), sinon null.
    /// Affiché en rouge sur la ligne ; le bouton « Appliquer » passe en rouge mais reste disponible.
    /// </summary>
    [ObservableProperty] private string? _riskWarning;
    public bool HasRisk => RiskWarning is not null;
    partial void OnRiskWarningChanged(string? value) => OnPropertyChanged(nameof(HasRisk));

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isApplied;
    [ObservableProperty] private bool _hasBackup;

    /// <summary>Première lecture de l'état en cours (petit texte « Lecture… » à la place de l'état).</summary>
    [ObservableProperty] private bool _isLoading = true;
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
                Risk: (Setting as IRiskWarningSetting)?.RiskWarning()));
            if (version != _refreshVersion) return; // une lecture plus récente est en cours
            IsApplied = state.Applied;
            HasBackup = state.Backup;
            StatusText = IsApplied && HasBackup ? "Appliqué par Unpark"
                : IsApplied ? "Déjà réglé ainsi sur ce PC"
                : HasBackup ? "Modifié depuis (ré-appliquer ou annuler)"
                : "Pas appliqué";
            UnavailableReason = state.Reason;
            RiskWarning = state.Risk;
            if (UnavailableReason is not null && !HasBackup) StatusText = "Indisponible sur ce PC";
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

    [RelayCommand]
    private Task ApplyAsync() => SafetyFlow.ApplyAsync(Setting);

    [RelayCommand]
    private Task RevertAsync() => SafetyFlow.RevertAsync(Setting);
}
