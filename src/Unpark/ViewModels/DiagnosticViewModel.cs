using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Diagnostics;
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
    public bool HasFix => Action is RefreshRateAction or DriverPageAction or MemoryIntegrityReenableAction or BufferbloatTestAction || (Action is null && _check.Fix != DiagFix.None);
    public bool IsAccentFix => Action is RefreshRateAction or MemoryIntegrityReenableAction;
    public string FixText => Action switch
    {
        RefreshRateAction r => $"Passer à {r.TargetHz} Hz",
        DriverPageAction => "Mettre à jour",
        MemoryIntegrityReenableAction => "Réactiver",
        BufferbloatTestAction => _tested ? "Refaire le test" : "Tester",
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

    [RelayCommand]
    private void Fix()
    {
        switch (Action)
        {
            case RefreshRateAction r: ChangeRefreshRate(r); return;
            case DriverPageAction d: OpenWebPage(d.Url); return;
            case MemoryIntegrityReenableAction: _ = ReenableMemoryIntegrityAsync(); return;
            case BufferbloatTestAction: _ = RunBufferbloatAsync(); return;
        }
        var s = AppServices.Current;
        switch (_check.Fix)
        {
            case DiagFix.PowerPlan: s.Navigate(typeof(PowerPlanViewModel)); break;
            case DiagFix.Gaming: s.Navigate(typeof(GamingViewModel)); break;
            case DiagFix.Privacy: s.Navigate(typeof(DebloatViewModel)); break;
            case DiagFix.Startup: s.Navigate(typeof(StartupViewModel)); break;
            case DiagFix.Cleanup: s.Navigate(typeof(CleanupViewModel)); break;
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
            Explanation = $"Réglé à {r.TargetHz} Hz par Unpark. Pour revenir à {trial.PreviousHz} Hz : Accueil → Tout annuler.";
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

/// <summary>Page « Diagnostic » : lecture seule, résultat vert / orange / rouge, rapport à copier pour Discord.</summary>
public sealed partial class DiagnosticViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;
    private DiagnosticData? _data;

    public DiagnosticViewModel() : base("Diagnostic", "")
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
    [ObservableProperty] private bool _hasResult;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private int _redCount;
    [ObservableProperty] private int _orangeCount;
    [ObservableProperty] private int _greenCount;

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

    [RelayCommand]
    private void CopyReport()
    {
        if (_data is null) return;
        // Rapport fait à partir des lignes affichées : il reprend les corrections et les tests faits depuis (fréquence, ping sous charge…).
        var report = DiagnosticAnalyzer.Report(_data, Sections.Select(x => new DiagSection(x.Title, x.Checks.Select(c => c.Current).ToList())).ToList());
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
