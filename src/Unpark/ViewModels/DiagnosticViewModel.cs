using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Idle;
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
    public bool HasFix => Action is RefreshRateAction or DriverPageAction or MemoryIntegrityReenableAction or BufferbloatTestAction or MousePollingTestAction or RestoreDefaultAction or RevertLegacyAction or OpenBilanAction or OpenRepairAction or OpenWebPageAction || (Action is null && _check.Fix != DiagFix.None);
    public bool IsAccentFix => Action is RefreshRateAction or MemoryIntegrityReenableAction or RestoreDefaultAction or RevertLegacyAction;
    public string FixText => Action switch
    {
        RefreshRateAction r => $"Passer à {r.TargetHz} Hz",
        DriverPageAction => "Mettre à jour",
        MemoryIntegrityReenableAction => "Réactiver",
        RestoreDefaultAction d => d.Label ?? "Remettre par défaut",
        RevertLegacyAction => "Remettre comme avant",
        OpenBilanAction => "Voir Mon PC",
        OpenRepairAction => "Réparer Windows",
        OpenWebPageAction w => w.Label,
        BufferbloatTestAction => _tested ? "Refaire le test" : "Tester",
        MousePollingTestAction => _tested ? "Refaire le test" : "Tester (3 s)",
        _ => _check.Fix switch
        {
            DiagFix.DisplaySettings or DiagFix.GraphicsSettings or DiagFix.WindowsUpdate or DiagFix.NotificationSettings
                or DiagFix.Startup or DiagFix.Cleanup => "Ouvrir les paramètres",
            DiagFix.PowerPlan or DiagFix.Gaming => "Voir Mon PC",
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
            case RevertLegacyAction l: _ = RevertLegacyAsync(l); return;
            case OpenBilanAction: AppServices.Current.Navigate(typeof(MyPcViewModel)); return;
            case OpenRepairAction: AppServices.Current.OpenProblem(ProblemViewModel.RepairKey); return;
            case OpenWebPageAction w: OpenWebPage(w.Url); return;
        }
        var s = AppServices.Current;
        switch (_check.Fix)
        {
            // v1.8.0 : alimentation et réglages de jeu dans Mon PC (« Corriger »), confidentialité dans Avancé ; démarrage et espace disque
            // dans Paramètres de Windows (plus de pages Démarrage ni Nettoyage dans Unpark).
            case DiagFix.PowerPlan or DiagFix.Gaming: s.Navigate(typeof(MyPcViewModel)); break;
            case DiagFix.Privacy: s.OpenTweaks(nameof(Unpark.Core.Modes.SettingTheme.Privacy)); break;
            case DiagFix.Startup: Open("ms-settings:startupapps"); break;
            case DiagFix.Cleanup: Open("ms-settings:storagesense"); break;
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
        if (!RefreshRateFlow.Run(r, out var previousHz)) return;
        Status = DiagStatus.Green;
        Value = $"{r.TargetHz} Hz (max {r.TargetHz} Hz) en {r.Width}×{r.Height}";
        Explanation = $"Réglé à {r.TargetHz} Hz par Unpark. Pour revenir à {previousHz} Hz : Paramètres → Tout annuler.";
        Action = null;
        _changed();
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
    /// « Tout annuler » garde ensuite la valeur de Windows (choix du 10/12/2026).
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
                      ". L'ancienne valeur est sauvegardée ; « Tout annuler » garde la valeur de Windows.";
        Action = null;
        _changed();
    }

    /// <summary>
    /// v1.7.0 : remet un ancien réglage d'Unpark comme avant (sa sauvegarde), avec les messages habituels. La ligne passe au vert
    /// quand la sauvegarde a disparu (annulation réussie).
    /// </summary>
    private async Task RevertLegacyAsync(RevertLegacyAction action)
    {
        var s = AppServices.Current;
        if (s.Engine.Catalog.FirstOrDefault(x => x.Id == action.Id) is not { } setting) return;
        await SafetyFlow.RevertAsync(setting);
        if (s.Backup.Get(action.Id) is not null) return; // échec : le récapitulatif l'a déjà expliqué
        Status = DiagStatus.Green;
        Value = "Remis comme avant";
        Explanation = "Valeur d'avant Unpark remise" + (setting.RequiresRestart ? " : redémarre le PC pour qu'elle prenne effet." : ".");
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
        AppServices.Current.Log.Info($"Diagnostic : page ouverte ({url})");
    }
}

public sealed record DiagSectionViewModel(string Title, ObservableCollection<DiagCheckViewModel> Checks);

/// <summary>Page « Diagnostic » : lecture seule, résultat vert / orange / rouge, rapport à copier pour Discord.</summary>
public sealed partial class DiagnosticViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;
    private DiagnosticData? _data;

    public DiagnosticViewModel() : base("Diagnostic", "\uE9D9")
    {
        _ = LoadSavedAsync();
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
    public bool CanCopyReport => HasResult;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private int _redCount;
    [ObservableProperty] private int _orangeCount;
    [ObservableProperty] private int _greenCount;

    private InfoViewModel? _info;
    /// <summary>Infos système (ancienne page), en bas du Diagnostic depuis la v1.5.0.</summary>
    public InfoViewModel Info => _info ??= new InfoViewModel();

    /// <summary>
    /// Diagnostic (1 minute au plus) : lecture (≈ 10 s), vérification que le PC est au repos (≈ 3 s), puis Test de latence (30 s) avec compte à rebours.
    /// Rien n'est modifié. Un jeu ouvert bloque le test (aucun processus de jeu n'est ouvert, seulement les noms).
    /// Test annulé ou arrêté : le résultat est affiché sans le Test de latence.
    /// </summary>
    [RelayCommand]
    private async Task RunAsync()
    {
        try
        {
            var data = await S.RunBusyAsync("Diagnostic : lecture… (environ 10 secondes, rien n'est modifié)",
                progress => S.Diagnostics.RunAsync(progress));
            var latency = await RunLatencyAsync();
            if (latency is not null) data = data with { Latency = latency };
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

    /// <summary>
    /// Vérification du repos (réutilisable par un futur « Avant de jouer ») puis Test de latence. Null si annulé, arrêté ou impossible.
    /// « Fermer » n'est proposé que par IdleCheck (jamais un jeu, Windows, un service, un processus sans fenêtre ni la liste protégée).
    /// </summary>
    private async Task<LatencyTestResult?> RunLatencyAsync()
    {
        IReadOnlyList<string>? background = null;
        IReadOnlyCollection<string> libraryExes = [];
        while (true)
        {
            var (exes, blockers) = await S.RunBusyAsync("Vérification que le PC est au repos… (environ 10 secondes)", () =>
            {
                var exes = RunningGames.ScanLibraries(S.Registry, TimeSpan.FromSeconds(3));
                return (exes, IdleCheck.Find(WindowsIdleSampler.Sample(S.Registry, exes, log: S.Log.Info)));
            });
            libraryExes = exes;
            if (blockers.Count == 0) break;
            S.Log.Info("Test de latence : PC pas au repos : " + string.Join(" ; ", blockers.Select(b => b.Label)));
            switch (Dialogs.ChooseIdle(new IdleCheckViewModel(blockers)))
            {
                case IdleChoice.Recheck: continue;
                case IdleChoice.Continue when !blockers.Any(b => b.Blocking):
                    background = blockers.Select(b => b.Label).ToList();
                    S.Log.Info("Test de latence : lancé quand même (résultat moins fiable)");
                    break;
                default:
                    S.Log.Info("Test de latence : annulé avant la mesure");
                    return null;
            }
            break;
        }

        var stopped = false;
        var result = await S.RunStoppableAsync($"{LatencyRules.DontTouch} — {(int)LatencyRules.Duration.TotalSeconds} s", async (progress, stop) =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
            // Un jeu lancé pendant la mesure : tout s'arrête (noms des processus seulement, jamais ouverts).
            var watch = Task.Run(async () =>
            {
                while (!linked.IsCancellationRequested)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(2), linked.Token); } catch (OperationCanceledException) { return; }
                    if (RunningGames.Match(RunningGames.ProcessNames(), libraryExes) is { Count: > 0 } started)
                    {
                        S.Log.Info($"Test de latence : arrêté, jeu lancé ({started[0]})");
                        linked.Cancel();
                    }
                }
            });
            var r = WindowsLatencyTest.Run(S.Log, background, left => progress.Report($"{LatencyRules.DontTouch} — {left} s"), linked.Token);
            stopped = linked.IsCancellationRequested;
            linked.Cancel();
            await watch;
            return r;
        });
        if (stopped)
        {
            Dialogs.Info("Test de latence arrêté : le résultat est affiché sans lui. Relance le diagnostic, PC au repos, pour le refaire.");
            return null;
        }
        return result;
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
    /// Rapport commun à « Copier le rapport » et « Partager le rapport » : lignes affichées (avec les tests faits depuis), config,
    /// et tout passé par le filtre « [masqué] ». Les numéros de série et le nom du Wi-Fi sont lus seulement pour être masqués.
    /// </summary>
    private async Task<Unpark.Core.Sharing.ShareReport?> BuildReportAsync()
    {
        if (_data is null) return null;
        var sections = Sections.Select(x => new DiagSection(x.Title, x.Checks.Select(c => c.Current).ToList())).ToList();
        var (cpu, secrets) = await Task.Run(() =>
        {
            Unpark.Core.SystemInfo.CpuInfo? c = null;
            try { c = new Unpark.Core.SystemInfo.WmiHardwareInfoApi().Cpu(); }
            catch (Exception e) { S.Log.Warn($"Processeur non lu pour le rapport : {e.Message}"); }
            var hidden = new List<string>();
            try { hidden.AddRange(Unpark.Core.SystemInfo.WmiHardwareInfoApi.Identifiers()); } catch { /* rien à masquer en plus */ }
            try { hidden.AddRange(Unpark.Core.Network.WindowsNetworkApi.ConnectedWifiNames()); } catch { /* pas de Wi-Fi */ }
            return (c, hidden);
        });
        S.Log.Info($"Rapport : {secrets.Count} identifiant(s) du PC à masquer"); // jamais les valeurs elles-mêmes
        return Unpark.Core.Sharing.ShareReportBuilder.Build(_data, sections, cpu, Unpark.Core.Sharing.ShareScrubber.ForThisPc(secrets), Unpark.Core.AppInfo.Version);
    }

    /// <summary>« Partager le rapport » : même rapport que « Copier », avec aperçu et trois cases. Rien n'est envoyé avant « Envoyer ».</summary>
    [RelayCommand]
    private async Task ShareReportAsync()
    {
        if (await BuildReportAsync() is not { } report) return;
        var summary = string.Join(" · ", new[] { report.Config.Cpu, report.Config.Gpus.FirstOrDefault()?.Name }.Where(x => !string.IsNullOrEmpty(x)));
        Dialogs.ShowOwned(new Views.ShareDialog(report, summary.Length > 0 ? summary : "Rapport Unpark"));
    }

    [RelayCommand]
    private static void ShowSharedReports() => Dialogs.ShowOwned(new Views.SharedReportsDialog());

    [RelayCommand]
    private async Task CopyReportAsync()
    {
        if (await BuildReportAsync() is not { } built) return;
        // Même rapport que « Partager », anonymisé : config, toutes les lignes, explications des points orange et rouges.
        var report = Unpark.Core.Sharing.ShareReportBuilder.ToText(built);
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
