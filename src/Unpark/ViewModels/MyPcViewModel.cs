using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Bilan;
using Unpark.Core.Settings;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Un bouton d'une ligne de Mon PC : page officielle, page du Store, Paramètres de Windows ou BIOS. Rien n'est changé par ce bouton.</summary>
public sealed partial class MyPcLinkViewModel(BilanLink link) : ObservableObject
{
    public string Text => link.Text;

    [RelayCommand]
    private void Open() => MyPcRowViewModel.OpenLink(link);
}

/// <summary>Une ligne de Mon PC : état, phrase claire, bouton « Corriger » (ou « Remettre par défaut »), « Comment faire », boutons de pages.</summary>
public sealed partial class MyPcRowViewModel : ObservableObject
{
    private readonly MyPcViewModel _owner;

    public MyPcRowViewModel(MyPcViewModel owner, string title)
    {
        _owner = owner;
        _title = title;
    }

    public MyPcRowViewModel(MyPcViewModel owner, BilanCheck check) : this(owner, check.Title) => Show(check);

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _value = "Vérification…";
    [ObservableProperty] private string _explanation = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon), nameof(IsPending), nameof(NeedsAttention))]
    private BilanStatus? _status;

    public bool IsPending => Status is null;
    public bool NeedsAttention => Status is BilanStatus.Warn or BilanStatus.Bad;

    /// <summary>✅ coche, ⚠️ avertissement, ❌ absent, ℹ️ info, ? non vérifiable (codes vérifiés de Segoe MDL2 Assets).</summary>
    public string Icon => Status switch
    {
        BilanStatus.Ok => "\uE73E",
        BilanStatus.Warn => "\uE7BA",
        BilanStatus.Bad => "\uEA39",
        BilanStatus.Info => "\uE946",
        BilanStatus.Unknown => "\uE9CE",
        _ => "",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFix), nameof(FixText))]
    private BilanFix? _fix;
    public bool HasFix => Fix is not null;
    public string FixText => Fix switch
    {
        DefaultFix => "Remettre par défaut",
        LegacyFix => "Remettre comme avant",
        _ => "Corriger",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHowTo), nameof(HowToSteps), nameof(HasHowToButton), nameof(HowToButtonText))]
    private BilanHowTo? _howTo;
    public bool HasHowTo => HowTo is not null;
    public string HowToSteps => HowTo?.Steps ?? "";
    public bool HasHowToButton => HowTo is { Target: not HowToTarget.None, ButtonText: not null };
    public string HowToButtonText => HowTo?.ButtonText ?? "";

    public ObservableCollection<MyPcLinkViewModel> Links { get; } = [];
    [ObservableProperty] private bool _hasLinks;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HowToToggleText))]
    private bool _isHowToOpen;
    public string HowToToggleText => IsHowToOpen ? "Masquer" : "Comment faire";

    public BilanCheck? Check { get; private set; }

    public void Show(BilanCheck c)
    {
        Check = c;
        Title = c.Title;
        Status = c.Status;
        Value = c.Value;
        Explanation = c.Explanation;
        Fix = c.Fix;
        HowTo = c.HowTo;
        IsHowToOpen = false;
        Links.Clear();
        foreach (var l in c.Links) Links.Add(new MyPcLinkViewModel(l));
        HasLinks = Links.Count > 0;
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
        switch (h.Target)
        {
            case HowToTarget.Bios: OpenLink(new BilanLink(h.ButtonText ?? "", BilanLinkKind.Bios)); break;
            case HowToTarget.WebPage: OpenLink(new BilanLink(h.ButtonText ?? "", BilanLinkKind.WebPage, h.Uri)); break;
            case HowToTarget.WindowsSettings: OpenLink(new BilanLink(h.ButtonText ?? "", BilanLinkKind.WindowsSettings, h.Uri)); break;
        }
    }

    /// <summary>
    /// Ouvre un lien de Mon PC, seulement s'il est sûr : page officielle de la liste fermée (<see cref="OfficialPages.IsOfficial"/>), page du
    /// Microsoft Store (ms-windows-store://), page de Paramètres (ms-settings:), ou le redémarrage dans le BIOS (avec sa confirmation).
    /// </summary>
    internal static void OpenLink(BilanLink link)
    {
        var s = AppServices.Current;
        try
        {
            switch (link.Kind)
            {
                case BilanLinkKind.Bios:
                    BiosRestartFlow.Run();
                    break;
                case BilanLinkKind.WebPage when OfficialPages.IsOfficial(link.Uri):
                    // Par l'Explorateur : le navigateur ne s'ouvre pas avec les droits administrateur d'Unpark.
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{link.Uri}\"") { UseShellExecute = false });
                    s.Log.Info($"Mon PC : page officielle ouverte ({link.Uri})");
                    break;
                case BilanLinkKind.Store when link.Uri is { } store && store.StartsWith("ms-windows-store://", StringComparison.Ordinal):
                case BilanLinkKind.WindowsSettings when link.Uri is { } settings && settings.StartsWith("ms-settings:", StringComparison.Ordinal):
                    Process.Start(new ProcessStartInfo(link.Uri!) { UseShellExecute = true });
                    break;
                default:
                    s.Log.Warn($"Mon PC : lien refusé ({link.Kind}, {link.Uri})");
                    break;
            }
        }
        catch (Exception e)
        {
            s.Log.Error("Mon PC : ouverture impossible", e);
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
/// Page « Mon PC » (v1.8.0, écran d'accueil ; remplace le Bilan et les Réglages recommandés) : tout ce qui compte vraiment, en lecture seule.
/// Rien n'est modifié sans un clic sur « Corriger » ou « Tout corriger » ; tout reste annulable avec « Tout annuler » (Paramètres).
/// </summary>
public sealed partial class MyPcViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    /// <summary>Écran d'accueil : la lecture démarre dès l'ouverture d'Unpark (la première page n'est pas « naviguée »).</summary>
    public MyPcViewModel() : base("Mon PC", "\uE80F")
    {
        // Un changement ailleurs (Avancé, « Tout annuler », Diagnostic) : Mon PC relit tout au prochain affichage.
        S.StateChanged += () => _stale = true;
        _ = RunAsync();
    }

    private volatile bool _stale;

    /// <summary>Lignes toujours visibles : ❌, ⚠️, ℹ️, « Non vérifiable » (et « Vérification… » pendant la lecture).</summary>
    public ObservableCollection<MyPcRowViewModel> Rows { get; } = [];

    /// <summary>Lignes ✅, repliées dans « X points OK ». Une ligne corrigée reste visible jusqu'à la prochaine lecture.</summary>
    public ObservableCollection<MyPcRowViewModel> OkRows { get; } = [];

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
    public string DefaultsIntro => MyPcRules.DefaultsIntro;
    [ObservableProperty] private bool _hasDefaults;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(FixAllCommand))]
    private bool _isScanning;

    [ObservableProperty] private string _summary = "Lecture en cours…";
    [ObservableProperty] private string? _unknownSummary;
    [ObservableProperty] private string _scanInfo = "Lecture seule : rien n'est modifié sans ton clic.";
    [ObservableProperty] private int _warnCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FixAllText), nameof(CanFixAll))]
    private int _fixableCount;
    public bool CanFixAll => FixableCount > 0;
    public string FixAllText => $"Tout corriger ({FixableCount})";

    private bool CanRun() => !IsScanning;

    public override void OnNavigatedTo()
    {
        if (!IsScanning && _lastScan is { } last && (_stale || DateTime.Now - last > TimeSpan.FromMinutes(5))) _ = RunAsync();
    }

    private DateTime? _lastScan;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        Summary = "Lecture en cours…";
        UnknownSummary = null;
        Rows.Clear();
        OkRows.Clear();
        OkCount = 0;
        IsOkOpen = false;
        foreach (var title in BilanAnalyzer.Titles) Rows.Add(new MyPcRowViewModel(this, title));
        var watch = Stopwatch.StartNew();
        try
        {
            S.Log.Info("Mon PC : début (lecture seule)");
            var checks = await MyPcScan.RunAsync(S);
            Rows.Clear();
            // ❌ d'abord, puis ⚠️, puis le reste ; les ✅ et les ℹ️ « rien à faire » sont repliés dans les points OK.
            foreach (var c in checks.Where(c => !MyPcRules.IsOkRow(c))
                         .OrderBy(c => c.Status switch { BilanStatus.Bad => 0, BilanStatus.Warn => 1, BilanStatus.Info => 2, _ => 3 }))
                Rows.Add(new MyPcRowViewModel(this, c));
            foreach (var c in checks.Where(MyPcRules.IsOkRow).OrderBy(c => c.Status == BilanStatus.Ok ? 0 : 1)) OkRows.Add(new MyPcRowViewModel(this, c));
            HasDefaults = checks.Any(c => c.Fix is DefaultFix);
            Recount();
            UnknownSummary = BilanAnalyzer.UnknownSummary(checks);
            ScanInfo = $"Lu à {DateTime.Now:HH:mm} en {watch.Elapsed.TotalSeconds:0.0} s · lecture seule, rien n'a été modifié.";
            _lastScan = DateTime.Now;
            _stale = false;
            S.Log.Info($"Mon PC : terminé en {watch.Elapsed.TotalSeconds:0.0} s — {Summary}" +
                       string.Concat(checks.Where(c => c.Status != BilanStatus.Ok).Select(c => $" | {c.Title} : {c.Status} ({c.Value})")));
        }
        catch (Exception e)
        {
            S.Log.Error("Mon PC : lecture impossible", e);
            Rows.Clear();
            Summary = "La lecture n'a pas pu se faire";
            ScanInfo = $"Erreur : {e.Message}. Relance la lecture, ou utilise « J'ai un problème ».";
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>Nombre de points à regarder à la dernière lecture (rappel d'« Avant de jouer »), null si Mon PC n'a pas encore été lu.</summary>
    public static int? LastAttention { get; private set; }

    private void Recount()
    {
        WarnCount = Rows.Count(r => r.NeedsAttention);
        LastAttention = WarnCount;
        OkCount = OkRows.Count;
        Summary = BilanAnalyzer.Summary(WarnCount);
        FixableCount = Rows.Count(r => MyPcRules.IsSafeForFixAll(r.Fix));
    }

    private static ISetting? Setting(string id) => S.Engine.Catalog.FirstOrDefault(x => x.Id == id);

    /// <summary>« Corriger » d'une ligne : fréquence de l'écran (confirmation 15 s) ou réglage d'Unpark (sauvegardé, relu, annulable).</summary>
    internal async Task CorrectAsync(MyPcRowViewModel row)
    {
        switch (row.Fix)
        {
            case RefreshRateFix { Rate: var r }:
                if (RefreshRateFlow.Run(r, out var previousHz))
                    row.MarkFixed($"{r.TargetHz} Hz (le maximum)", $"Réglé à {r.TargetHz} Hz par Unpark. Pour revenir à {previousHz} Hz : Paramètres → Tout annuler.");
                break;
            case { } fix when MyPcRules.IsSafeForFixAll(fix):
                await ApplyAsync([row]);
                break;
        }
        Recount();
    }

    /// <summary>« Tout corriger » : liste à cocher (valeurs de Windows décochées), puis un seul lot sauvegardé et annulable.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task FixAllAsync()
    {
        var rows = Rows.Where(r => MyPcRules.IsSafeForFixAll(r.Fix)).ToList();
        if (rows.Count == 0)
        {
            Dialogs.Info("Rien à corriger : ton PC est bien réglé.");
            return;
        }
        var items = rows.Select(r => new FixAllItem(r, MyPcRules.CheckedByDefault(r.Fix!))).ToList();
        var dialog = new Views.FixAllDialog(items);
        Dialogs.ShowOwned(dialog);
        if (dialog.DialogResult != true) return;
        var chosen = items.Where(i => i.IsChecked).Select(i => i.Row).ToList();
        if (chosen.Count == 0) return;
        await ApplyAsync(chosen);
        await RunAsync();
    }

    /// <summary>Applique les corrections choisies : réglages et valeurs de Windows en un lot, anciens réglages remis comme avant.</summary>
    private async Task ApplyAsync(IReadOnlyList<MyPcRowViewModel> rows)
    {
        var apply = new List<ISetting>();
        var revert = new List<ISetting>();
        foreach (var r in rows)
        {
            switch (r.Fix)
            {
                case SettingFix f when Setting(f.SettingId) is { } x: apply.Add(x); break;
                case SettingsFix f: apply.AddRange(f.SettingIds.Select(Setting).OfType<ISetting>()); break;
                case DefaultFix f when Setting(f.SettingId) is { } x: apply.Add(x); break;
                case LegacyFix f when Setting(f.SettingId) is { } x: revert.Add(x); break;
                default: S.Log.Warn($"Mon PC : correction introuvable pour « {r.Title} »"); break;
            }
        }
        if (apply.Count > 0) await SafetyFlow.ApplyManyAsync(apply.DistinctBy(x => x.Id).ToList());
        foreach (var x in revert) await SafetyFlow.RevertAsync(x);

        foreach (var r in rows)
        {
            var ok = await Task.Run(() =>
            {
                try
                {
                    return r.Fix switch
                    {
                        SettingFix f => Setting(f.SettingId)?.IsApplied() == true,
                        SettingsFix f => f.SettingIds.All(id => Setting(id)?.IsApplied() == true),
                        DefaultFix f => Setting(f.SettingId)?.IsApplied() == true,
                        LegacyFix f => S.Backup.Get(f.SettingId) is null,
                        _ => false,
                    };
                }
                catch { return false; }
            });
            if (!ok) continue; // échec ou abandon : le récapitulatif l'a déjà expliqué
            var restart = r.Fix is SettingFix { RequiresRestart: true } or SettingsFix { RequiresRestart: true };
            r.MarkFixed(r.Fix is LegacyFix ? "Remis comme avant" : r.Fix is DefaultFix ? "Remis par Unpark" : "Corrigé" + (restart ? " (après redémarrage)" : ""),
                (r.Fix is DefaultFix ? "Valeur de Windows remise. « Tout annuler » la garde." : "Pour revenir en arrière : Paramètres → Tout annuler.") +
                (restart ? " Redémarre le PC pour que ce soit pris en compte." : ""));
        }
        Recount();
    }
}

/// <summary>Une case de la fenêtre « Tout corriger ».</summary>
public sealed partial class FixAllItem(MyPcRowViewModel row, bool isChecked) : ObservableObject
{
    public MyPcRowViewModel Row => row;
    public string Label => row.Title + (row.Fix is DefaultFix ? " : remettre la valeur de Windows" : row.Fix is LegacyFix ? " : remettre comme avant Unpark" : "");
    public string Note => row.Fix is DefaultFix ? "Décoché : tu l'as peut-être changé exprès." : row.Value;
    [ObservableProperty] private bool _isChecked = isChecked;
}
