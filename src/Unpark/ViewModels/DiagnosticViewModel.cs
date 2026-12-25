using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;
using Unpark.Core.Display;
using Unpark.Services;

namespace Unpark.ViewModels;

public sealed partial class DiagCheckViewModel : ObservableObject
{
    private DiagCheck _check;
    private readonly Action _changed;

    public DiagCheckViewModel(DiagCheck check, Action changed)
    {
        _check = check;
        _changed = changed;
        _value = check.Value;
        _explanation = check.Explanation;
        _status = check.Status;
        _action = check.Action;
        Guide = (check.Action as BiosGuideAction)?.Guide;
    }

    public string Title => _check.Title;

    /// <summary>Remplace le contenu de la ligne par une version relue (après une application ou une annulation de réglage).</summary>
    public void Update(DiagCheck fresh)
    {
        _check = fresh;
        Status = fresh.Status;
        Value = fresh.Value;
        Explanation = fresh.Explanation;
        Action = fresh.Action;
        OnPropertyChanged(nameof(HasFix));
        OnPropertyChanged(nameof(FixText));
        OnPropertyChanged(nameof(IsAccentFix));
    }
    [ObservableProperty] private string _value;
    [ObservableProperty] private string _explanation;
    [ObservableProperty] private DiagStatus _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFix), nameof(FixText), nameof(IsAccentFix))]
    private DiagAction? _action;

    /// <summary>Bouton sur la ligne : correction directe (fréquence, pilote) ou page qui corrige.</summary>
    public bool HasFix => Action is RefreshRateAction or DriverPageAction or MemoryIntegrityReenableAction or BufferbloatTestAction or MousePollingTestAction or RestoreDefaultAction || (Action is null && _check.Fix != DiagFix.None);
    public bool IsAccentFix => Action is RefreshRateAction or MemoryIntegrityReenableAction or RestoreDefaultAction;
    public string FixText => Action switch
    {
        RefreshRateAction r => $"Passer à {r.TargetHz} Hz",
        DriverPageAction => "Mettre à jour",
        MemoryIntegrityReenableAction => "Réactiver",
        RestoreDefaultAction d => d.Label ?? "Remettre par défaut",
        BufferbloatTestAction => _tested ? "Refaire le test" : "Tester",
        MousePollingTestAction => _tested ? "Refaire le test" : "Tester (3 s)",
        _ => _check.Fix switch
        {
            DiagFix.DisplaySettings or DiagFix.GraphicsSettings or DiagFix.WindowsUpdate or DiagFix.NotificationSettings => "Ouvrir les paramètres",
            _ => "Corriger dans Unpark",
        },
    };

    // ---------- Guide XMP / EXPO (dépliable) ----------

    public BiosGuide? Guide { get; }
    public bool HasGuide => Guide is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GuideButtonText))]
    private bool _isGuideOpen;
    public string GuideButtonText => IsGuideOpen ? "Masquer le guide" : "Comment l'activer ?";

    [RelayCommand]
    private void ToggleGuide() => IsGuideOpen = !IsGuideOpen;

    /// <summary>À côté du guide XMP / EXPO : redémarrer directement dans le BIOS (confirmation demandée).</summary>
    public string BiosButtonText => Unpark.Core.Power.BiosRestart.ButtonText;

    [RelayCommand]
    private void RestartToBios() => BiosRestartFlow.Run();

    [RelayCommand]
    private void Fix()
    {
        switch (Action)
        {
            case RefreshRateAction r: ChangeRefreshRate(r); return;
            case DriverPageAction d: OpenWebPage(d.Url); return;
            case MemoryIntegrityReenableAction: _ = ReenableMemoryIntegrityAsync(); return;
            case BufferbloatTestAction: _ = RunBufferbloatAsync(); return;
            case MousePollingTestAction: _ = RunMousePollingAsync(); return;
            case RestoreDefaultAction d: _ = RestoreDefaultAsync(d); return;
        }
        var s = AppServices.Current;
        switch (_check.Fix)
        {
            // v1.5.0 : tout est sur la page Réglages, carte du thème concerné.
            case DiagFix.PowerPlan: s.OpenTweaks(nameof(Unpark.Core.Modes.SettingTheme.Power)); break;
            case DiagFix.Gaming: s.OpenTweaks(nameof(Unpark.Core.Modes.SettingTheme.Games)); break;
            case DiagFix.Privacy: s.OpenTweaks(nameof(Unpark.Core.Modes.SettingTheme.Privacy)); break;
            case DiagFix.Startup: s.OpenTweaks(TweaksViewModel.StartupKey); break;
            case DiagFix.Cleanup: s.OpenTweaks(TweaksViewModel.CleanupKey); break;
            case DiagFix.DisplaySettings: Open("ms-settings:display-advanced"); break;
            case DiagFix.GraphicsSettings: Open("ms-settings:display-advancedgraphics"); break;
            case DiagFix.WindowsUpdate: Open("ms-settings:windowsupdate"); break;
            case DiagFix.NotificationSettings: Open("ms-settings:notifications"); break;
        }
    }

    /// <summary>
    /// Change la fréquence, puis « Garder cette fréquence ? » pendant 15 s. Sans réponse (écran noir…), retour automatique.
    /// Tout se passe sur la ligne : on ne change pas de page.
    /// </summary>
    private void ChangeRefreshRate(RefreshRateAction r)
    {
        var s = AppServices.Current;
        RefreshRateTrial trial;
        try
        {
            trial = s.RefreshRate.Start(r.DeviceName, r.DisplayName, r.TargetHz);
        }
        catch (Exception e)
        {
            Dialogs.Error($"Impossible de passer {r.DisplayName} à {r.TargetHz} Hz : {e.Message}\n\nRien n'a été changé.");
            return;
        }

        if (Dialogs.KeepDisplayChange(r.DisplayName, r.TargetHz, trial.PreviousHz))
        {
            s.RefreshRate.Keep(trial);
            Status = DiagStatus.Green;
            Value = $"{r.TargetHz} Hz (max {r.TargetHz} Hz) en {r.Width}×{r.Height}";
            Explanation = $"Réglé à {r.TargetHz} Hz par Unpark. Pour revenir à {trial.PreviousHz} Hz : Optimiser → Tout annuler.";
            Action = null;
            s.NotifyChanged();
            _changed();
            return;
        }

        try
        {
            s.RefreshRate.Undo(trial, "pas gardée");
        }
        catch (Exception e)
        {
            s.Log.Error("Retour à l'ancienne fréquence impossible", e);
            Dialogs.Error($"Le retour à {trial.PreviousHz} Hz a échoué : {e.Message}\n\nChange-la à la main : Paramètres → Affichage → Affichage avancé. « Tout annuler » sait aussi la remettre.");
        }
        s.NotifyChanged();
    }

    /// <summary>
    /// Réactive l'Intégrité de la mémoire. Désactivée par Unpark : on annule son réglage (valeur d'origine remise,
    /// avec le récapitulatif habituel). Désactivée ailleurs : Unpark n'a rien à annuler et n'écrit pas à l'aveugle,
    /// il ouvre Sécurité Windows → Sécurité de l'appareil → Isolation du noyau.
    /// </summary>
    private async Task ReenableMemoryIntegrityAsync()
    {
        var s = AppServices.Current;
        var setting = s.Gaming.Single(x => x.Id == Unpark.Core.Gaming.GamingSettings.MemoryIntegrityId);
        if (s.Backup.Get(setting.Id) is null)
        {
            Dialogs.Info("L'Intégrité de la mémoire n'a pas été désactivée par Unpark : Sécurité Windows va s'ouvrir.\n\n" +
                         "Active « Intégrité de la mémoire » dans Isolation du noyau, puis redémarre le PC.");
            try { Open("windowsdefender://coreisolation"); }
            catch (Exception e)
            {
                s.Log.Error("Ouverture de Sécurité Windows impossible", e);
                Dialogs.Error("Sécurité Windows ne s'est pas ouverte. Ouvre-la à la main : Démarrer → Sécurité Windows → " +
                              "Sécurité de l'appareil → Détails de l'isolation du noyau.");
            }
            return;
        }

        await SafetyFlow.RevertAsync(setting);
        if (await Task.Run(setting.IsApplied)) return; // échec : le récapitulatif l'a déjà expliqué
        Status = DiagStatus.Info;
        Value = "Réactivée (après redémarrage)";
        Explanation = "Réactivée par Unpark. Redémarre le PC pour qu'elle prenne effet, puis relance le jeu.";
        Action = null;
        _changed();
    }

    /// <summary>
    /// Remet la valeur de Windows changée par un autre optimiseur : sauvegarde, écriture, relecture (récapitulatif habituel en cas d'échec).
    /// « Tout annuler » remet ensuite la valeur d'avant si besoin.
    /// </summary>
    private async Task RestoreDefaultAsync(RestoreDefaultAction action)
    {
        var s = AppServices.Current;
        var setting = s.Defaults.Single(x => x.Id == action.Id);
        await SafetyFlow.ApplyAsync(setting);
        if (!await Task.Run(setting.IsApplied)) return; // échec ou abandon : le récapitulatif l'a déjà expliqué
        Status = DiagStatus.Green;
        Value = action.Done ?? "Valeur de Windows remise";
        Explanation = "Remise par Unpark" + (setting.RequiresRestart ? " : redémarre le PC pour qu'elle prenne effet" : "") +
                      ". Pour revenir à l'ancienne valeur : Optimiser → Tout annuler.";
        Action = null;
        _changed();
    }

    private bool _tested;

    /// <summary>Ligne telle qu'affichée maintenant (après une correction ou un test), pour le rapport à copier.</summary>
    public DiagCheck Current => new(Title, Status, Value, Explanation);

    /// <summary>
    /// Test du ping sous charge, seulement à la demande : ping au repos, puis pendant un téléchargement et un envoi qui remplissent la connexion.
    /// Le résultat remplace la ligne (le test peut être refait).
    /// </summary>
    private async Task RunBufferbloatAsync()
    {
        var s = AppServices.Current;
        // Connexion limitée (forfait mobile) : test bloqué, avant même l'avertissement.
        bool? metered;
        try { metered = await Task.Run(s.Network.IsMetered); }
        catch { metered = null; }
        if (Unpark.Core.Network.NetworkLatency.MeteredBlockReason(metered) is { } blocked)
        {
            s.Log.Info("Diagnostic : ping sous charge refusé (connexion limitée)");
            Dialogs.Info(blocked);
            return;
        }
        if (!Dialogs.Confirm("Tester le ping sous charge ?\n\n" +
                             "Unpark mesure ton ping au repos, puis pendant un téléchargement et pendant un envoi qui remplissent ta connexion " +
                             "(serveur de test de débit de Cloudflare), pendant environ 25 secondes.\n\n" +
                             Unpark.Core.Network.NetworkLatency.DataWarning + "\n\n" +
                             "Pour un résultat juste, n'utilise pas Internet pendant le test.", danger: true))
            return;
        try
        {
            var result = await s.RunBusyAsync("Test du ping sous charge… (environ 25 secondes)",
                progress => Unpark.Core.Network.NetworkLatency.RunBufferbloatAsync(Unpark.Core.AppInfo.Version, metered, progress));
            var check = DiagnosticAnalyzer.Bufferbloat(result);
            s.Log.Info($"Diagnostic : ping sous charge : {check.Value}");
            _tested = true;
            Status = check.Status;
            Value = check.Value;
            Explanation = check.Explanation;
            OnPropertyChanged(nameof(FixText));
            _changed();
        }
        catch (Exception e)
        {
            s.Log.Error("Test du ping sous charge impossible", e);
            Dialogs.Error($"Le test du ping sous charge n'a pas pu se faire : {e.Message}");
        }
    }

    /// <summary>Test de la souris : 3 s de mouvements, lus par Raw Input sur la fenêtre d'Unpark. Le résultat remplace la ligne.</summary>
    private async Task RunMousePollingAsync()
    {
        var s = AppServices.Current;
        if (!Dialogs.Confirm("Tester la souris ?\n\nAprès « Oui », bouge la souris vite, en cercles, sans t'arrêter pendant 3 secondes " +
                             "(sans cliquer). Unpark compte seulement combien de positions elle envoie par seconde."))
            return;
        try
        {
            var window = System.Windows.Application.Current.MainWindow!;
            var result = await s.RunBusyAsync("Bouge la souris vite, en cercles… (3 secondes)",
                _ => Unpark.Services.RawMouseMeter.MeasureAsync(window, TimeSpan.FromSeconds(3)));
            var check = DiagnosticAnalyzer.MousePolling(result);
            s.Log.Info($"Diagnostic : souris {result.Reports} rapports, {result.MeasuredHz:0} Hz mesurés → {check.Value}");
            _tested = true;
            Status = check.Status;
            Value = check.Value;
            Explanation = check.Explanation;
            OnPropertyChanged(nameof(FixText));
            _changed();
        }
        catch (Exception e)
        {
            s.Log.Error("Test de la souris impossible", e);
            Dialogs.Error($"Le test de la souris n'a pas pu se faire : {e.Message}");
        }
    }

    private static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

    /// <summary>
    /// Ouvre une page web dans le navigateur habituel. Passer par l'Explorateur évite de lancer le navigateur
    /// avec les droits administrateur d'Unpark. Rien n'est téléchargé par Unpark.
    /// </summary>
    private static void OpenWebPage(string url)
    {
        if (!url.StartsWith("https://", StringComparison.Ordinal)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{url}\"") { UseShellExecute = false });
        }
        catch
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        AppServices.Current.Log.Info($"Diagnostic : page officielle des pilotes ouverte ({url})");
    }
}

public sealed record DiagSectionViewModel(string Title, ObservableCollection<DiagCheckViewModel> Checks);

/// <summary>Carte d'un composant du diagnostic avancé, avec la comparaison au test terminé précédent.</summary>
public sealed record AdvancedResultViewModel(string Title, DiagStatus Status, string Value, string Explanation, string? Comparison)
{
    public bool HasComparison => Comparison is not null;
}

/// <summary>Page « Diagnostic » : lecture seule, résultat vert / orange / rouge, rapport à copier pour Discord.</summary>
public sealed partial class DiagnosticViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;
    private DiagnosticData? _data;

    public DiagnosticViewModel() : base("Diagnostic", "\uE9D9")
    {
        _ = LoadSavedAsync();
        _ = LoadAdvancedHistoryAsync();
        S.StateChanged += () => _ = RefreshLiveAsync();
    }

    private int _liveVersion;

    /// <summary>
    /// Après une application ou une annulation : relit l'état des réglages (sans refaire les mesures) et met à jour les lignes concernées
    /// (DiagnosticAnalyzer.LiveTitles), en ajoutant ou retirant celles qui apparaissent ou disparaissent. Les autres lignes ne bougent pas
    /// (mesures, fréquence changée sur la ligne, ping sous charge déjà testé).
    /// </summary>
    private async Task RefreshLiveAsync()
    {
        if (_data is not { } current) return;
        var version = ++_liveVersion;
        DiagnosticData fresh;
        IReadOnlyList<DiagSection> sections;
        try
        {
            (fresh, sections) = await Task.Run(() =>
            {
                var d = S.Diagnostics.RefreshSettingsState(current);
                return (d, DiagnosticAnalyzer.Analyze(d));
            });
        }
        catch (Exception e)
        {
            S.Log.Warn($"Diagnostic : relecture des réglages impossible ({e.Message})");
            return;
        }
        if (version != _liveVersion || !ReferenceEquals(current, _data)) return; // un diagnostic plus récent a priorité
        _data = fresh;
        foreach (var section in sections)
        {
            if (Sections.FirstOrDefault(x => x.Title == section.Title) is not { } shown) continue;
            var live = section.Checks.Where(c => DiagnosticAnalyzer.LiveTitles.Contains(c.Title)).ToList();
            foreach (var row in shown.Checks.Where(c => DiagnosticAnalyzer.LiveTitles.Contains(c.Title)).ToList())
            {
                if (live.FirstOrDefault(c => c.Title == row.Title) is { } update) row.Update(update);
                else shown.Checks.Remove(row);
            }
            foreach (var added in live.Where(c => shown.Checks.All(r => r.Title != c.Title)))
                shown.Checks.Add(new DiagCheckViewModel(added, Recount));
        }
        Recount(); // pas d'enregistrement : la date du résultat reste celle des mesures
    }

    /// <summary>« Résultat du … : relance le diagnostic pour l'actualiser. » quand le résultat affiché vient d'un lancement précédent.</summary>
    [ObservableProperty] private string? _savedInfo;

    /// <summary>Réaffiche le dernier diagnostic (lu et analysé hors du fil de l'interface).</summary>
    private async Task LoadSavedAsync()
    {
        try
        {
            var r = await Task.Run(() => S.LastDiagnostic.Load() is { } saved
                ? new LoadedDiagnostic(saved.SavedUtc, saved.Data, DiagnosticAnalyzer.Analyze(saved.Data))
                : null);
            if (r is null || HasResult) return; // un diagnostic lancé entre-temps a priorité
            Show(r.Data, r.Sections);
            SavedInfo = DiagnosticStore.SavedText(r.SavedUtc);
        }
        catch (Exception e)
        {
            S.Log.Warn($"Dernier diagnostic non réaffiché : {e.Message}");
        }
    }

    private sealed record LoadedDiagnostic(DateTime SavedUtc, DiagnosticData Data, IReadOnlyList<DiagSection> Sections);

    private void Show(DiagnosticData data, IReadOnlyList<DiagSection> sections)
    {
        _data = data;
        Sections.Clear();
        foreach (var section in sections)
            Sections.Add(new DiagSectionViewModel(section.Title, new ObservableCollection<DiagCheckViewModel>(section.Checks.Select(c => new DiagCheckViewModel(c, Recount)))));
        Recount();
        HasResult = true;
    }

    public ObservableCollection<DiagSectionViewModel> Sections { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCopyReport))]
    private bool _hasResult;
    public bool CanCopyReport => HasResult || HasAdvanced;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private int _redCount;
    [ObservableProperty] private int _orangeCount;
    [ObservableProperty] private int _greenCount;

    // ---------- Diagnostic avancé ----------

    private AdvancedRun? _advanced;
    public ObservableCollection<AdvancedResultViewModel> AdvancedResults { get; } = [];
    /// <summary>Tests précédents, du plus récent au plus ancien.</summary>
    public ObservableCollection<string> AdvancedHistory { get; } = [];

    private InfoViewModel? _info;
    /// <summary>Infos système (ancienne page), en bas du Diagnostic depuis la v1.5.0.</summary>
    public InfoViewModel Info => _info ??= new InfoViewModel();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCopyReport))]
    private bool _hasAdvanced;
    [ObservableProperty] private string _advancedSummary = "";
    [ObservableProperty] private string _advancedInfo = "";
    public bool HasAdvancedHistory => AdvancedHistory.Count > 0;

    private async Task LoadAdvancedHistoryAsync()
    {
        try
        {
            var history = await Task.Run(S.AdvancedHistory.Load);
            if (history.Count == 0 || HasAdvanced) return; // un test lancé entre-temps a priorité
            ShowAdvanced(history[^1], history);
        }
        catch (Exception e)
        {
            S.Log.Warn($"Historique du diagnostic avancé non réaffiché : {e.Message}");
        }
    }

    private void ShowAdvanced(AdvancedRun run, IReadOnlyList<AdvancedRun> history)
    {
        _advanced = run;
        AdvancedResults.Clear();
        // Chaque composant est comparé au dernier test où il a été mesuré avec la même méthode et sans programme gênant.
        foreach (var r in run.Results)
            AdvancedResults.Add(new AdvancedResultViewModel(AdvancedRules.Title(r.Component), r.Status, r.Value, r.Explanation, AdvancedRules.Compare(history, run, r)));
        AdvancedSummary = AdvancedRules.Summary(run);
        var models = string.Join(" · ", new[] { run.Cpu, run.Gpu }.Where(x => x.Length > 0));
        AdvancedInfo = $"Test du {run.StartedUtc.ToLocalTime():dd/MM/yyyy à HH:mm}, durée {AdvancedRules.DurationText(run.Duration)}" +
                       (models.Length > 0 ? $" · {models}" : "");
        AdvancedHistory.Clear();
        foreach (var r in history.Where(h => h.StartedUtc != run.StartedUtc).OrderByDescending(h => h.StartedUtc))
            AdvancedHistory.Add(AdvancedRules.HistoryLine(r));
        OnPropertyChanged(nameof(HasAdvancedHistory));
        HasAdvanced = true;
    }

    /// <summary>
    /// Diagnostic avancé : vérifications (aucun jeu ouvert, portable sur secteur), message avant de lancer, puis test avec « Arrêter ».
    /// Le diagnostic rapide fait pendant le test remplace le résultat affiché, comme un lancement normal.
    /// </summary>
    [RelayCommand]
    private async Task RunAdvancedAsync()
    {
        try
        {
            var form = await S.DeviceFormAsync();
            // Jeux : noms des processus et des .exe des bibliothèques seulement (aucun processus ouvert, voir RunningGames).
            var (libraryExes, games, onAc) = await S.RunBusyAsync("Vérifications avant le diagnostic avancé…", () =>
            {
                var exes = RunningGames.ScanLibraries(S.Registry, TimeSpan.FromSeconds(3));
                return (exes, RunningGames.Match(RunningGames.ProcessNames(), exes), S.Power.IsOnAcPower());
            });
            if (AdvancedRules.RefusalReason(form.IsLaptop, onAc, games) is { } refusal)
            {
                S.Log.Info($"Diagnostic avancé refusé : {refusal.Split('\n')[0]}");
                Dialogs.Warn(refusal);
                return;
            }
            if (!Dialogs.Confirm(AdvancedRules.BeforeStartText + "\n\nLancer le diagnostic avancé ?")) return;

            // Sécurités vérifiées toutes les 2 s pendant le test : portable débranché, jeu lancé.
            var checks = new List<Func<string?>>();
            if (form.IsLaptop) checks.Add(() => S.Power.IsOnAcPower() ? null : AdvancedRules.StoppedUnplugged);
            checks.Add(() => RunningGames.Match(RunningGames.ProcessNames(), libraryExes) is { Count: > 0 } started ? AdvancedRules.StoppedGameStarted(started[0]) : null);
            // Carte NVIDIA trop chaude (5 °C sous son seuil de ralentissement, sinon 90 °C) : tout s'arrête. Autres cartes : elles se protègent seules.
            using var gpu = await Task.Run(() =>
            {
                try { return NvmlGpu.Open(S.LastDiagnostic.Load()?.Data.Gpus.FirstOrDefault(g => g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))?.Name); }
                catch (Exception e) { S.Log.Warn($"Capteurs NVIDIA illisibles ({e.Message})"); return null; }
            });
            if (gpu is not null)
            {
                var limit = AdvancedRules.GpuTemperatureLimit(gpu.SlowdownC);
                S.Log.Info($"Diagnostic avancé : arrêt automatique si « {gpu.Name} » atteint {limit} °C");
                checks.Add(() => AdvancedRules.GpuTooHot(gpu.Sample().TemperatureC, limit));
            }
            var cpu = await Task.Run(() =>
            {
                try { return new Unpark.Core.SystemInfo.WmiHardwareInfoApi().Cpu()?.Name.Trim() ?? ""; }
                catch { return ""; }
            });
            // Processeur au-dessus de sa limite (température exacte de HWiNFO seulement) : tout s'arrête.
            checks.Add(() => AdvancedRules.CpuTooHot(WindowsCpuTemperature.ReadHwinfo(), cpu));
            var runner = new AdvancedDiagnosticRunner((p, stop) => S.Diagnostics.RunAsync(p, stop), since => WindowsDiagnostics.WheaSince(since), checks, S.Log,
                stages: WindowsLoadStages.Create(S.Log, Environment.ProcessPath),
                stageChanged: c => SoftwareRendering(c == AdvancedComponent.Graphics));
            var outcome = await S.RunStoppableAsync("Diagnostic avancé…", (p, stop) => runner.RunAsync(cpu, p, stop));

            if (outcome.Quick is { } data)
            {
                var sections = await Task.Run(() => DiagnosticAnalyzer.Analyze(data));
                Show(data, sections);
                SavedInfo = null;
                _ = Task.Run(() => S.LastDiagnostic.Save(data));
            }
            var history = await Task.Run(() => S.AdvancedHistory.Add(outcome.Run));
            ShowAdvanced(outcome.Run, history);
            if (!outcome.Run.Completed) Dialogs.Info($"{outcome.Run.StopReason}\n\nLe résultat partiel est affiché et gardé dans l'historique.");
        }
        catch (Exception e)
        {
            S.Log.Error("Diagnostic avancé impossible", e);
            Dialogs.Error($"Le diagnostic avancé n'a pas pu se terminer : {e.Message}");
        }
    }

    /// <summary>
    /// Pendant la charge graphique seulement : la fenêtre d'Unpark est dessinée par le processeur (alors libre) au lieu de la carte graphique,
    /// pour que la barre de progression reste fluide malgré la charge. Remis comme avant à la fin de l'étape, même arrêtée ou en échec.
    /// </summary>
    private static void SoftwareRendering(bool on)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            if (System.Windows.Application.Current.MainWindow is not { } window) return;
            if (System.Windows.PresentationSource.FromVisual(window) is System.Windows.Interop.HwndSource { CompositionTarget: { } target })
            {
                target.RenderMode = on ? System.Windows.Interop.RenderMode.SoftwareOnly : System.Windows.Interop.RenderMode.Default;
                S.Log.Info($"Diagnostic avancé : rendu {(on ? "logiciel (charge graphique)" : "normal")} pour la fenêtre d'Unpark");
            }
        });
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        try
        {
            var data = await S.RunBusyAsync("Diagnostic en cours… (environ 40 secondes, rien n'est modifié)",
                progress => S.Diagnostics.RunAsync(progress));
            var sections = await Task.Run(() => DiagnosticAnalyzer.Analyze(data));
            Show(data, sections);
            SavedInfo = null;
            _ = Task.Run(() => S.LastDiagnostic.Save(data));
        }
        catch (Exception e)
        {
            S.Log.Error("Diagnostic impossible", e);
            Dialogs.Error($"Le diagnostic n'a pas pu se terminer : {e.Message}");
        }
    }

    /// <summary>Compteurs et résumé (recalculés après une correction faite sur une ligne).</summary>
    private void Recount()
    {
        var all = Sections.SelectMany(s => s.Checks).ToList();
        RedCount = all.Count(c => c.Status == DiagStatus.Red);
        OrangeCount = all.Count(c => c.Status == DiagStatus.Orange);
        GreenCount = all.Count(c => c.Status == DiagStatus.Green);
        Summary = RedCount > 0 ? "Des problèmes ont été trouvés : commence par les points en rouge."
            : OrangeCount > 0 ? "Rien de grave, mais quelques points peuvent être améliorés."
            : "Tout est bon !";
    }

    /// <summary>
    /// « Partager le rapport » : même contenu que « Copier le rapport » (lignes affichées), anonymisé, avec aperçu et trois cases.
    /// Rien n'est envoyé avant le clic sur « Envoyer » dans la fenêtre.
    /// </summary>
    [RelayCommand]
    private async Task ShareReportAsync()
    {
        if (_data is null && _advanced is null) return;
        var sections = _data is null ? null : Sections.Select(x => new DiagSection(x.Title, x.Checks.Select(c => c.Current).ToList())).ToList();
        var cpu = await Task.Run(() =>
        {
            try { return new Unpark.Core.SystemInfo.WmiHardwareInfoApi().Cpu(); }
            catch (Exception e) { S.Log.Warn($"Processeur non lu pour le partage : {e.Message}"); return null; }
        });
        var report = Unpark.Core.Sharing.ShareReportBuilder.Build(_data, sections, _advanced, cpu, Unpark.Core.Sharing.ShareScrubber.ForThisPc(), Unpark.Core.AppInfo.Version);
        var summary = string.Join(" · ", new[] { report.Config.Cpu, report.Config.Gpus.FirstOrDefault()?.Name }.Where(x => !string.IsNullOrEmpty(x)));
        Dialogs.ShowOwned(new Views.ShareDialog(report, summary.Length > 0 ? summary : "Rapport Unpark"));
    }

    [RelayCommand]
    private static void ShowSharedReports() => Dialogs.ShowOwned(new Views.SharedReportsDialog());

    [RelayCommand]
    private void CopyReport()
    {
        if (_data is null && _advanced is null) return;
        // Rapport fait à partir des lignes affichées : il reprend les corrections et les tests faits depuis (fréquence, ping sous charge…).
        var parts = new List<string>();
        if (_data is not null)
            parts.Add(DiagnosticAnalyzer.Report(_data, Sections.Select(x => new DiagSection(x.Title, x.Checks.Select(c => c.Current).ToList())).ToList()));
        if (_advanced is not null) parts.Add(AdvancedRules.Report(_advanced));
        var report = string.Join("\n\n", parts);
        try
        {
            Clipboard.SetText(report);
            Dialogs.Success("Rapport copié : colle-le sur Discord (Ctrl+V) pour demander de l'aide.");
        }
        catch (Exception e)
        {
            Dialogs.Warn($"Copie impossible pour l'instant ({e.Message}). Réessaie dans un instant.");
        }
    }
}
