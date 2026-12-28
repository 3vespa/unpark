using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Privacy;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>v1.2.0 : section Confidentialité (Paramètres → Confidentialité et sécurité), chaque réglage annulable.</summary>
public class PrivacyTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public PrivacyTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);

    private static PrivacyDef Def(string id) => PrivacySettings.Definitions.Single(d => d.Id == id);

    [Fact]
    public void Liste_complete_identifiants_stables()
    {
        Assert.Equal(
        [
            "privacy.advertisingid", "privacy.settingssuggestions", "privacy.sponsoredapps", "privacy.applaunchtracking", "privacy.languagelist", "privacy.inking",
            "privacy.optionaldiagnostics", "privacy.tailoredexperiences", "privacy.feedbackfrequency", "privacy.ceip", "privacy.improveinking", "privacy.activityhistory",
            "privacy.searchweb", "privacy.searchhighlights", "privacy.cloudsearch", "privacy.startrecommendations", "privacy.startsuggestions", "privacy.startrecentfiles",
            "privacy.lockscreentips", "privacy.tips", "privacy.recall", "privacy.onlinespeech", "privacy.edgetelemetry",
            "privacy.app.accountinfo", "privacy.app.contacts", "privacy.app.calendar", "privacy.app.callhistory", "privacy.app.tasks", "privacy.app.appdiagnostics",
            "debloat.widgets", "debloat.newsinterests", "debloat.edgebackground", "debloat.edgestartupboost", "debloat.edgesidebar",
            "debloat.backgroundapps", "debloat.clicktodo",
        ], PrivacySettings.Definitions.Select(d => d.Id));
        Assert.Equal(["Général", "Entrée manuscrite et saisie", "Diagnostics et commentaires", "Historique des activités", "Recherche",
                "Menu Démarrer et écran de verrouillage", "Recall", "Voix", "Microsoft Edge", "Autorisations des applis"],
            PrivacySettings.Definitions.Where(d => d.Section == PrivacySection.Privacy).Select(d => d.Group).Distinct());
        Assert.All(PrivacySettings.Definitions.Where(d => d.Section == PrivacySection.DisableWithoutUninstall), d => Assert.StartsWith("debloat.", d.Id));
    }

    [Fact]
    public void Contacts_calendrier_et_taches_decoches_avec_avertissement()
    {
        var unchecked_ = PrivacySettings.Definitions.Where(d => d.Section == PrivacySection.Privacy && !d.DefaultChecked).Select(d => d.Id).ToList();
        Assert.Equal(["privacy.startrecentfiles", "privacy.onlinespeech", "privacy.edgetelemetry", "privacy.app.contacts", "privacy.app.calendar", "privacy.app.tasks"], unchecked_);
        var settings = PrivacySettings.Create(Ctx);
        foreach (var id in new[] { "privacy.app.contacts", "privacy.app.calendar", "privacy.app.tasks" })
        {
            var warned = Assert.IsAssignableFrom<IWarnedSetting>(settings.Single(s => s.Id == id));
            Assert.Contains("Teams", warned.Warning);
        }
        Assert.Contains("Explorateur", Assert.IsAssignableFrom<IWarnedSetting>(settings.Single(s => s.Id == "privacy.startrecentfiles")).Warning);
        Assert.Contains("Windows + H", Assert.IsAssignableFrom<IWarnedSetting>(settings.Single(s => s.Id == "privacy.onlinespeech")).Warning);
        Assert.Contains("WhatsApp", Assert.IsAssignableFrom<IWarnedSetting>(settings.Single(s => s.Id == "debloat.backgroundapps")).Warning);
        string[] warned_ = ["privacy.app.contacts", "privacy.app.calendar", "privacy.app.tasks", "privacy.startrecentfiles", "privacy.onlinespeech", "debloat.backgroundapps"];
        Assert.All(settings.Where(s => !warned_.Contains(s.Id)), s => Assert.IsNotAssignableFrom<IWarnedSetting>(s));
    }

    [Fact]
    public void Tout_appliquer_puis_Tout_annuler_remet_exactement_l_etat_d_origine()
    {
        var adPath = new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
        _reg.Set(adPath, RegValue.DWord(1)); // valeur d'origine présente
        var before = _reg.Values.ToDictionary(kv => kv.Key, kv => kv.Value);

        // Windows 11 : tout sauf le réglage de Windows 10 (Actualités et centres d'intérêt), refusé.
        var all = PrivacySettings.Create(Ctx, PrivacyEnvironment.All);
        var settings = all.Where(s => s.Id != "debloat.newsinterests").ToList();
        Assert.NotNull(((IConditionalSetting)all.Single(s => s.Id == "debloat.newsinterests")).UnavailableReason());
        var engine = new SettingsEngine(Ctx, all, () => DateTime.UtcNow);
        Assert.All(settings, s => Assert.True(engine.Apply(s).Success));
        Assert.All(settings, s => Assert.True(s.IsApplied()));
        Assert.Equal(0, _reg.Get(adPath)!.Number);
        Assert.Equal("Deny", _reg.Get(new RegPath(RegHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\contacts", "Value"))!.Text);

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success));
        Assert.Equal(before.OrderBy(k => k.Key.ToString()), _reg.Values.OrderBy(k => k.Key.ToString()));
        Assert.Empty(_backup.Entries);
    }

    [Fact]
    public void Donnees_de_diagnostic_jamais_sous_le_minimum_de_Windows_Famille()
    {
        var change = Assert.Single(Def("privacy.optionaldiagnostics").Changes);
        Assert.Equal("AllowTelemetry", change.Path.Name);
        Assert.Equal(1, change.Desired.Number); // « obligatoires seulement » : jamais 0 (réservé à Entreprise / Éducation)
        Assert.Contains("Famille", Def("privacy.optionaldiagnostics").Note);
        Assert.DoesNotContain(PrivacySettings.Definitions.SelectMany(d => d.Changes), c => c.Path.Name == "AllowTelemetry" && c.Desired.Number == 0);
    }

    [Fact]
    public void Strategie_d_organisation_respectee()
    {
        var setting = (PrivacySetting)PrivacySettings.Create(Ctx).Single(s => s.Id == "privacy.optionaldiagnostics");
        Assert.Null(setting.UnavailableReason());
        _reg.Set(Def("privacy.optionaldiagnostics").ManagedPolicy!, RegValue.DWord(3));
        Assert.NotNull(setting.UnavailableReason());
        Assert.Throws<InvalidOperationException>(setting.Apply);
        Assert.DoesNotContain(_reg.Values.Keys, k => k.Name == "AllowTelemetry" && k.Hive == RegHive.LocalMachine && !k.Key.Contains("Policies\\Microsoft"));

        var contacts = PrivacySettings.Create(Ctx).Single(s => s.Id == "privacy.app.contacts");
        _reg.Set(new RegPath(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessContacts"), RegValue.DWord(2));
        Assert.NotNull(((IConditionalSetting)contacts).UnavailableReason());
    }

    [Fact]
    public void Acces_deja_coupe_pour_tout_le_PC_compte_comme_en_place()
    {
        var setting = PrivacySettings.Create(Ctx).Single(s => s.Id == "privacy.app.appdiagnostics");
        Assert.False(setting.IsApplied());
        _reg.Set(new RegPath(RegHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\appDiagnostics", "Value"), RegValue.String("Deny"));
        Assert.True(setting.IsApplied());
        Assert.True(PrivacySettings.IsApplied(_reg, Def("privacy.app.appdiagnostics")));
    }

    [Fact]
    public void Presentee_comme_de_la_vie_privee_pas_comme_un_gain_de_FPS()
    {
        foreach (var d in PrivacySettings.Definitions)
            Assert.DoesNotMatch(@"(?i)\bFPS\b|performances?|plus rapide|latence", d.Name + " " + d.Description + " " + d.Note);
        Assert.Contains("C'est de la vie privée : aucun effet sur les FPS.", Unpark.Core.Modes.SettingCatalog.Summary(Unpark.Core.Modes.SettingTheme.Privacy));
    }

    [Fact]
    public void Diagnostic_resume_l_etat_sans_jamais_etre_orange()
    {
        var w = new WindowsData("Équilibré", true, null, null, 3, 2, [], false, 0, PrivacyApplied: 4, PrivacyTotal: 16, WindowsEdition: "Core");
        var line = Assert.Single(DiagnosticAnalyzer.Privacy(w));
        Assert.Equal((DiagStatus.Info, DiagFix.Privacy), (line.Status, line.Fix));
        Assert.Equal("4 réglage(s) sur 16 en place", line.Value);
        Assert.Contains("Windows Famille", line.Explanation);
        Assert.DoesNotContain("Windows Famille", DiagnosticAnalyzer.Privacy(w with { WindowsEdition = "Professional" }).Single().Explanation);
        Assert.Empty(DiagnosticAnalyzer.Privacy(w with { PrivacyTotal = null }));

        // v1.4.4 : recommandés en place et optionnels disponibles.
        var v144 = w with { PrivacyRecommendedApplied = 18, PrivacyRecommendedTotal = 18, PrivacyOptionalAvailable = 7 };
        Assert.Equal("18 réglage(s) recommandé(s) en place, 7 optionnel(s) disponible(s)", DiagnosticAnalyzer.Privacy(v144).Single().Value);
        Assert.Equal(DiagStatus.Info, DiagnosticAnalyzer.Privacy(v144).Single().Status);
        Assert.Equal("15 réglage(s) recommandé(s) en place, 7 optionnel(s) disponible(s) (3 recommandé(s) pas encore appliqué(s))",
            DiagnosticAnalyzer.Privacy(v144 with { PrivacyRecommendedApplied = 15 }).Single().Value);
    }

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    [Fact]
    public void Section_dans_la_page_Debloat_et_dans_Tout_annuler()
    {
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains(".. Privacy,", services); // catalogue du moteur : « Tout annuler »
        // Page Réglages : carte « Confidentialité », recommandé = coché par défaut avant ; envoi P2P optionnel.
        var tweaks = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "TweaksViewModel.cs"));
        Assert.Contains("SettingCatalog.Build(S.Engine.Catalog", tweaks);
        var main = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "MainViewModel.cs"));
        Assert.DoesNotContain("Confidentialité", main); // aucun nouveau menu
    }

    // ---------- v1.4.4 : recherche, menu Démarrer, Recall, voix, Edge, « Désactiver sans désinstaller » ----------

    private static readonly PrivacyEnvironment Win10NoEdge = new(IsWindows11: false, EdgeInstalled: false, RecallPresent: false);

    private IConditionalSetting Setting(string id, PrivacyEnvironment env) =>
        (IConditionalSetting)PrivacySettings.Create(Ctx, env).Single(s => s.Id == id);

    [Fact]
    public void Proposes_seulement_si_la_fonction_existe()
    {
        Assert.NotNull(Setting("privacy.edgetelemetry", Win10NoEdge).UnavailableReason());
        Assert.NotNull(Setting("debloat.edgebackground", Win10NoEdge).UnavailableReason());
        Assert.NotNull(Setting("debloat.edgesidebar", Win10NoEdge).UnavailableReason());
        Assert.NotNull(Setting("privacy.recall", Win10NoEdge).UnavailableReason());
        Assert.NotNull(Setting("debloat.widgets", Win10NoEdge).UnavailableReason());
        Assert.NotNull(Setting("privacy.startrecommendations", Win10NoEdge).UnavailableReason());
        Assert.Null(Setting("debloat.newsinterests", Win10NoEdge).UnavailableReason());
        Assert.Null(Setting("privacy.searchweb", Win10NoEdge).UnavailableReason());

        var win11 = new PrivacyEnvironment(IsWindows11: true, EdgeInstalled: true, RecallPresent: true);
        Assert.Null(Setting("debloat.widgets", win11).UnavailableReason());
        Assert.Null(Setting("privacy.recall", win11).UnavailableReason());
        Assert.NotNull(Setting("debloat.newsinterests", win11).UnavailableReason());
        Assert.Throws<InvalidOperationException>(((ISetting)Setting("debloat.newsinterests", win11)).Apply);
    }

    [Fact]
    public void Applique_puis_fonction_disparue_reste_annulable()
    {
        var env = new PrivacyEnvironment(true, true, false);
        var edge = (ISetting)Setting("debloat.edgestartupboost", env);
        edge.Apply();
        // Edge désinstallé ensuite : le réglage reste proposé à l'annulation et « Tout annuler » le défait.
        var later = PrivacySettings.Create(Ctx, Win10NoEdge);
        Assert.Null(((IConditionalSetting)later.Single(s => s.Id == "debloat.edgestartupboost")).UnavailableReason());
        Assert.All(new SettingsEngine(Ctx, later, () => DateTime.UtcNow).RevertAll(), r => Assert.True(r.Success));
        Assert.Empty(_reg.Values);
    }

    [Fact]
    public void Strategie_deja_en_place_avec_une_autre_valeur_jamais_ecrasee()
    {
        var path = new RegPath(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled");
        _reg.Set(path, RegValue.DWord(1)); // stratégie de l'organisation
        var setting = Setting("debloat.edgestartupboost", PrivacyEnvironment.All);
        Assert.NotNull(setting.UnavailableReason());
        Assert.Throws<InvalidOperationException>(((ISetting)setting).Apply);
        Assert.Equal(1, _reg.Get(path)!.Number);

        _reg.Set(path, RegValue.DWord(0)); // même valeur : déjà en place, rien à écrire
        Assert.Null(setting.UnavailableReason());
        Assert.True(((ISetting)setting).IsApplied());

        var search = new RegPath(RegHive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
        _reg.Set(search, RegValue.DWord(0));
        Assert.NotNull(Setting("privacy.searchweb", PrivacyEnvironment.All).UnavailableReason());
    }

    [Fact]
    public void Edge_et_Desactiver_sans_desinstaller_decoches_avec_explication_de_la_mention_geree()
    {
        var edge = PrivacySettings.Definitions.Where(d => d.Requires == PrivacyRequirement.Edge).ToList();
        Assert.Equal(["privacy.edgetelemetry", "debloat.edgebackground", "debloat.edgestartupboost", "debloat.edgesidebar"], edge.Select(d => d.Id));
        Assert.All(edge, d => Assert.Contains("géré par votre organisation", d.Note));
        Assert.All(edge.SelectMany(d => d.Changes), c => Assert.Equal(@"SOFTWARE\Policies\Microsoft\Edge", c.Path.Key));
        Assert.All(PrivacySettings.Definitions.Where(d => d.Section == PrivacySection.DisableWithoutUninstall), d => Assert.False(d.DefaultChecked));
        Assert.Equal(["HubsSidebarEnabled"], PrivacySettings.Definitions.Single(d => d.Id == "debloat.edgesidebar").Changes.Select(c => c.Path.Name));
        // Pas de stratégie Copilot obsolète ; applis en arrière-plan (v1.4.5) seulement décochées, avec avertissement.
        Assert.DoesNotContain(PrivacySettings.Definitions.SelectMany(d => d.Changes), c => c.Path.Name == "TurnOffWindowsCopilot");
        var background = PrivacySettings.Definitions.Single(d => d.Changes.Any(c => c.Path.Name == "LetAppsRunInBackground"));
        Assert.Equal(("debloat.backgroundapps", false, 2L), (background.Id, background.DefaultChecked, background.Changes.Single().Desired.Number));
        Assert.NotNull(background.Warning);
    }

    [Fact]
    public void Seulement_des_valeurs_de_Parametres_ou_des_strategies_jamais_de_service_ni_de_fichier_hosts()
    {
        foreach (var c in PrivacySettings.Definitions.SelectMany(d => d.Changes))
        {
            Assert.DoesNotContain(@"CurrentControlSet\Services", c.Path.Key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("hosts", c.Path.Key + c.Path.Name, StringComparison.OrdinalIgnoreCase);
            if (!c.Path.Key.Contains("ConsentStore")) Assert.Equal(RegKind.DWord, c.Desired.Kind);
        }
        var code = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Privacy", "PrivacySettings.cs"));
        Assert.DoesNotContain(@"drivers\etc", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Remove-Appx", code, StringComparison.OrdinalIgnoreCase);
        // Recall : seulement la stratégie des captures, jamais celle qui retire la fonction.
        Assert.DoesNotContain(PrivacySettings.Definitions.SelectMany(d => d.Changes), c => c.Path.Name == "AllowRecallEnablement");
    }

    [Fact]
    public void Detection_Windows_11_Edge_et_Recall()
    {
        var env = PrivacyEnvironment.Detect(_reg, 19045, _ => false);
        Assert.Equal(new PrivacyEnvironment(false, false, false, 19045), env);
        _reg.Set(new RegPath(RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge", "DisplayVersion"), RegValue.String("131.0"));
        string? asked = null;
        env = PrivacyEnvironment.Detect(_reg, 26100, dir => { asked = dir; return true; });
        Assert.Equal(new PrivacyEnvironment(true, true, true, 26100), env);
        Assert.EndsWith(PrivacyEnvironment.RecallPackageFolder, asked);
        Assert.True(PrivacyEnvironment.Detect(_reg, 26100, _ => throw new IOException()).EdgeInstalled); // lecture du dossier en échec : Recall absent
        Assert.False(PrivacyEnvironment.Detect(_reg, 26100, _ => throw new IOException()).RecallPresent);
    }

    [Fact]
    public void Section_Desactiver_sans_desinstaller_dans_la_page_Debloat()
    {
        // v1.5.0 : carte « Applis Microsoft » de la page Réglages.
        Assert.Contains("Désactiver sans désinstaller", Unpark.Core.Modes.SettingCatalog.Summary(Unpark.Core.Modes.SettingTheme.MicrosoftApps));
        var widgets = PrivacySettings.Create(Ctx, PrivacyEnvironment.All).Single(s => s.Id == "debloat.widgets");
        Assert.Equal(Unpark.Core.Modes.SettingTheme.MicrosoftApps, Unpark.Core.Modes.SettingCatalog.Describe(widgets, null, false)!.Theme);
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains("var privacyEnv = PrivacyEnvironment.Detect(", services);
        Assert.Contains("PrivacySettings.Create(Context, privacyEnv, tasks)", services);
    }

    // ---------- v1.4.5 : réglages complémentaires, valeurs d'un Windows neuf, tâches de télémétrie ----------

    private static readonly string[] V145 =
    [
        "privacy.sponsoredapps", "privacy.improveinking", "privacy.cloudsearch", "privacy.startsuggestions",
        "debloat.backgroundapps", "debloat.clicktodo",
    ];

    [Fact]
    public void Nouveaux_reglages_connaissent_la_valeur_d_un_Windows_neuf_et_Tout_annuler_y_revient()
    {
        var defs = PrivacySettings.Definitions.Where(d => V145.Contains(d.Id)).ToList();
        Assert.Equal(V145.Length, defs.Count);
        // Windows neuf : chaque valeur à sa valeur d'origine (absente si null).
        foreach (var d in defs)
        {
            Assert.NotNull(d.WindowsDefaults);
            Assert.Equal(d.Changes.Count, d.WindowsDefaults!.Count);
            foreach (var (change, value) in d.Changes.Zip(d.WindowsDefaults))
                if (value is not null) _reg.Values[change.Path] = value;
        }
        var fresh = _reg.Values.ToDictionary(kv => kv.Key, kv => kv.Value);

        var settings = PrivacySettings.Create(Ctx, PrivacyEnvironment.All).Where(s => V145.Contains(s.Id)).ToList();
        var engine = new SettingsEngine(Ctx, settings, () => DateTime.UtcNow);
        Assert.All(settings, s => Assert.True(engine.Apply(s).Success, s.Id));
        Assert.All(settings, s => Assert.True(s.IsApplied(), s.Id));
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success));
        Assert.Equal(fresh.OrderBy(k => k.Key.ToString()), _reg.Values.OrderBy(k => k.Key.ToString()));
    }

    [Fact]
    public void Valeurs_v145_verifiees_et_coches_par_defaut()
    {
        PrivacyDef D(string id) => PrivacySettings.Definitions.Single(d => d.Id == id);
        Assert.Equal(["SilentInstalledAppsEnabled", "OemPreInstalledAppsEnabled", "PreInstalledAppsEnabled"], D("privacy.sponsoredapps").Changes.Select(c => c.Path.Name));
        Assert.Equal(@"Software\Microsoft\Input\TIPC", D("privacy.improveinking").Changes.Single().Path.Key);
        Assert.Equal(["IsMSACloudSearchEnabled", "IsAADCloudSearchEnabled"], D("privacy.cloudsearch").Changes.Select(c => c.Path.Name));
        Assert.Equal("SystemPaneSuggestionsEnabled", D("privacy.startsuggestions").Changes.Single().Path.Name);
        Assert.All(D("debloat.clicktodo").Changes, c => Assert.Equal(("DisableClickToDo", 1L), (c.Path.Name, c.Desired.Number)));
        Assert.Equal(PrivacyRequirement.CopilotPlus, D("debloat.clicktodo").Requires);
        Assert.True(new[] { "privacy.sponsoredapps", "privacy.improveinking", "privacy.cloudsearch", "privacy.startsuggestions" }.All(id => D(id).DefaultChecked));
        Assert.False(D("debloat.clicktodo").DefaultChecked);
        // Sans source Microsoft fiable : jamais écrits.
        Assert.DoesNotContain(PrivacySettings.Definitions.SelectMany(d => d.Changes), c => c.Path.Name is "EnablePromotionalAppsForShare" or "ShowCopilotNudges");
        Assert.NotNull(Setting("debloat.clicktodo", Win10NoEdge).UnavailableReason());
    }

    [Fact]
    public void Taches_de_telemetrie_desactivees_jamais_supprimees_et_remises_comme_avant()
    {
        var tasks = new FakeTaskApi();
        var telemetry = TelemetryTasks.Definitions.Single(d => d.Id == "privacy.tasks.telemetry");
        foreach (var t in telemetry.Tasks.Where(t => !t.EndsWith("ProgramDataUpdater"))) tasks.State[t] = true; // ProgramDataUpdater absente (Windows récent)
        tasks.State[@"\Microsoft\Windows\Autochk\Proxy"] = false; // déjà désactivée avant Unpark
        tasks.State[TelemetryTasks.Appraiser] = true;
        var before = new Dictionary<string, bool>(tasks.State);

        var settings = PrivacySettings.Create(Ctx, PrivacyEnvironment.All, tasks).OfType<ScheduledTasksSetting>().ToList();
        Assert.Equal(["privacy.tasks.telemetry", "privacy.tasks.appraiser"], settings.Select(s => s.Id));
        Assert.True(settings[0].DefaultChecked);
        Assert.False(settings[1].DefaultChecked);
        Assert.Contains("CompatTelRunner", settings[1].Description);

        var engine = new SettingsEngine(Ctx, settings, () => DateTime.UtcNow);
        // v1.7.0 : les tâches de télémétrie sont retirées (seulement annulables) ; appliquées ici comme par une ancienne version.
        Assert.False(engine.Apply(settings[0]).Success);
        settings[0].Apply();
        Assert.True(engine.Apply(settings[1]).Success);
        Assert.All(tasks.State.Values, enabled => Assert.False(enabled));
        Assert.DoesNotContain(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater", tasks.State.Keys); // jamais créée

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success));
        Assert.Equal(before, tasks.State); // Proxy reste désactivée, comme avant
        Assert.Empty(tasks.Deleted);
    }

    [Fact]
    public void Taches_absentes_reglage_non_propose()
    {
        var settings = PrivacySettings.Create(Ctx, PrivacyEnvironment.All, new FakeTaskApi()).OfType<ScheduledTasksSetting>().ToList();
        Assert.All(settings, s => Assert.NotNull(s.UnavailableReason()));
        Assert.All(settings, s => Assert.False(s.IsApplied()));
    }

    private sealed class FakeTaskApi : IScheduledTaskApi
    {
        public Dictionary<string, bool> State { get; } = [];
        public List<string> Deleted { get; } = [];
        public bool? IsEnabled(string path) => State.TryGetValue(path, out var e) ? e : null;
        public void SetEnabled(string path, bool enabled)
        {
            if (!State.ContainsKey(path)) throw new InvalidOperationException("tâche absente");
            State[path] = enabled;
        }
    }
}
