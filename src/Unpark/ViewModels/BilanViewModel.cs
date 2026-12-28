using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Bilan;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une ligne du Bilan : état, phrase claire, bouton « Corriger » ou « Comment faire » (explication dépliable).</summary>
public sealed partial class BilanRowViewModel : ObservableObject
{
    private readonly BilanViewModel _owner;

    public BilanRowViewModel(BilanViewModel owner, string title)
    {
        _owner = owner;
        _title = title;
    }

    public BilanRowViewModel(BilanViewModel owner, BilanCheck check) : this(owner, check.Title) => Show(check);

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _value = "Vérification…";
    [ObservableProperty] private string _explanation = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon), nameof(IsPending))]
    private BilanStatus? _status;

    public bool IsPending => Status is null;

    /// <summary>✅ coche, ⚠️ avertissement, ℹ️ info, ? non vérifiable (codes vérifiés de Segoe MDL2 Assets).</summary>
    public string Icon => Status switch
    {
        BilanStatus.Ok => "\uE73E",
        BilanStatus.Warn => "\uE7BA",
        BilanStatus.Info => "\uE946",
        BilanStatus.Unknown => "\uE9CE",
        _ => "",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFix))]
    private BilanFix? _fix;
    public bool HasFix => Fix is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHowTo), nameof(HowToSteps), nameof(HasHowToButton), nameof(HowToButtonText))]
    private BilanHowTo? _howTo;
    public bool HasHowTo => HowTo is not null;
    public string HowToSteps => HowTo?.Steps ?? "";
    public bool HasHowToButton => HowTo is { Target: not HowToTarget.None, ButtonText: not null };
    public string HowToButtonText => HowTo?.ButtonText ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HowToToggleText))]
    private bool _isHowToOpen;
    public string HowToToggleText => IsHowToOpen ? "Masquer" : "Comment faire";

    public void Show(BilanCheck c)
    {
        Title = c.Title;
        Status = c.Status;
        Value = c.Value;
        Explanation = c.Explanation;
        Fix = c.Fix;
        HowTo = c.HowTo;
        IsHowToOpen = false;
    }

    [RelayCommand]
    private void ToggleHowTo() => IsHowToOpen = !IsHowToOpen;

    [RelayCommand]
    private Task Correct() => _owner.CorrectAsync(this);

    /// <summary>Bouton sous « Comment faire » : rien n'est changé sans un autre clic (le BIOS demande encore confirmation).</summary>
    [RelayCommand]
    private void HowToAction()
    {
        if (HowTo is not { } h) return;
        var s = AppServices.Current;
        try
        {
            switch (h.Target)
            {
                case HowToTarget.Bios: BiosRestartFlow.Run(); break;
                case HowToTarget.WebPage when h.Uri is { } url && url.StartsWith("https://", StringComparison.Ordinal):
                    // Par l'Explorateur : le navigateur ne s'ouvre pas avec les droits administrateur d'Unpark.
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{url}\"") { UseShellExecute = false });
                    s.Log.Info($"Bilan : page officielle ouverte ({url})");
                    break;
                case HowToTarget.UnparkCleanup: s.OpenTweaks(TweaksViewModel.CleanupKey); break;
                case HowToTarget.UnparkStartup: s.OpenTweaks(TweaksViewModel.StartupKey); break;
                case HowToTarget.WindowsSettings when h.Uri is { } uri && uri.StartsWith("ms-settings:", StringComparison.Ordinal):
                    Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                    break;
            }
        }
        catch (Exception e)
        {
            s.Log.Error("Bilan : ouverture impossible", e);
            Dialogs.Error($"Ouverture impossible : {e.Message}");
        }
    }

    /// <summary>Après « Corriger » : la ligne relue montre le nouvel état.</summary>
    public void MarkFixed(string value, string explanation)
    {
        Status = BilanStatus.Ok;
        Value = value;
        Explanation = explanation;
        Fix = null;
        HowTo = null;
    }
}

/// <summary>
/// Page « Bilan » (écran d'accueil depuis la v1.6.3) : 9 vérifications en lecture seule, moins de 10 secondes.
/// Rien n'est modifié sans un clic sur « Corriger ».
/// </summary>
public sealed partial class BilanViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    /// <summary>Écran d'accueil : le bilan démarre dès l'ouverture d'Unpark (la première page n'est pas « naviguée »).</summary>
    public BilanViewModel() : base("Bilan", "\uE80F") => _ = RunAsync();

    /// <summary>Lignes toujours visibles : ⚠️, ℹ️, « Non vérifiable » (et « Vérification… » pendant le scan).</summary>
    public ObservableCollection<BilanRowViewModel> Rows { get; } = [];

    /// <summary>Lignes ✅, repliées dans « X points OK ». Une ligne corrigée reste visible jusqu'au prochain bilan.</summary>
    public ObservableCollection<BilanRowViewModel> OkRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OkToggleText), nameof(HasOk))]
    private int _okCount;
    public bool HasOk => OkCount > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OkToggleText))]
    private bool _isOkOpen;
    public string OkToggleText => BilanAnalyzer.OkSummary(OkCount) + (IsOkOpen ? " — masquer" : " — afficher");

    [RelayCommand]
    private void ToggleOk() => IsOkOpen = !IsOkOpen;

    public string FooterText => BilanAnalyzer.FooterText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    private bool _isScanning;

    [ObservableProperty] private string _summary = "Bilan en cours…";
    [ObservableProperty] private string? _unknownSummary;
    [ObservableProperty] private string _scanInfo = "Lecture seule : rien n'est modifié sans un clic sur « Corriger ».";
    [ObservableProperty] private int _warnCount;

    private bool CanRun() => !IsScanning;

    /// <summary>« Avant de jouer » : ce qui tourne et peut gêner la partie (lecture seule, rien n'est fermé sans un clic).</summary>
    [RelayCommand]
    private static void BeforeGaming()
    {
        S.Log.Info("Avant de jouer : ouverture");
        Dialogs.ShowOwned(new Views.BeforeGamingDialog(new BeforeGamingViewModel()));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        Summary = "Bilan en cours…";
        UnknownSummary = null;
        Rows.Clear();
        OkRows.Clear();
        OkCount = 0;
        IsOkOpen = false;
        foreach (var title in BilanAnalyzer.Titles) Rows.Add(new BilanRowViewModel(this, title));
        var watch = Stopwatch.StartNew();
        try
        {
            var s = S;
            S.Log.Info("Bilan : début (lecture seule)");
            // Type de PC : détection habituelle d'Unpark (boîtier, batterie, veille moderne) ; si elle tarde, la batterie seule.
            var source = new WindowsBilanSource(s.Registry, s.Startup, () =>
            {
                var device = s.DeviceFormAsync();
                return device.Wait(TimeSpan.FromSeconds(3)) ? device.Result.IsLaptop : s.Power.HasBattery();
            });
            var data = await BilanScanner.ScanAsync(source, s.Log);
            var checks = BilanAnalyzer.Analyze(data, DateTime.Now);
            Rows.Clear();
            foreach (var c in checks) (c.Status == BilanStatus.Ok ? OkRows : Rows).Add(new BilanRowViewModel(this, c));
            Recount();
            UnknownSummary = BilanAnalyzer.UnknownSummary(checks);
            ScanInfo = $"Bilan fait à {DateTime.Now:HH:mm} en {watch.Elapsed.TotalSeconds:0.0} s · lecture seule, rien n'a été modifié.";
            S.Log.Info($"Bilan : terminé en {watch.Elapsed.TotalSeconds:0.0} s — {Summary}" +
                       string.Concat(checks.Where(c => c.Status != BilanStatus.Ok).Select(c => $" | {c.Title} : {c.Status} ({c.Value})")));
        }
        catch (Exception e)
        {
            S.Log.Error("Bilan impossible", e);
            Rows.Clear();
            Summary = "Le bilan n'a pas pu se faire";
            ScanInfo = $"Erreur : {e.Message}. Relance le bilan, ou utilise le Diagnostic.";
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void Recount()
    {
        WarnCount = Rows.Count(r => r.Status == BilanStatus.Warn);
        OkCount = OkRows.Count;
        Summary = BilanAnalyzer.Summary(WarnCount);
    }

    /// <summary>« Corriger » : fréquence de l'écran (confirmation 15 s) ou réglage d'Unpark (sauvegardé, relu, annulable).</summary>
    internal async Task CorrectAsync(BilanRowViewModel row)
    {
        switch (row.Fix)
        {
            case RefreshRateFix { Rate: var r }:
                if (RefreshRateFlow.Run(r, out var previousHz))
                    row.MarkFixed($"{r.TargetHz} Hz (le maximum)", $"Réglé à {r.TargetHz} Hz par Unpark. Pour revenir à {previousHz} Hz : Réglages recommandés → Tout annuler.");
                break;
            case SettingFix f:
                if (S.Gaming.FirstOrDefault(x => x.Id == f.SettingId) is not { } setting)
                {
                    S.Log.Warn($"Bilan : réglage {f.SettingId} introuvable");
                    return;
                }
                await SafetyFlow.ApplyAsync(setting);
                if (!await Task.Run(setting.IsApplied)) return; // échec ou abandon : le récapitulatif l'a déjà expliqué
                row.MarkFixed("Corrigé" + (f.RequiresRestart ? " (après redémarrage)" : ""),
                    "Corrigé par Unpark" + (f.RequiresRestart ? " : redémarre le PC pour qu'il prenne effet" : "") + ". Pour revenir en arrière : Réglages recommandés → Tout annuler.");
                break;
        }
        Recount();
    }
}
