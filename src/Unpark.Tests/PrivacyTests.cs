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
            "privacy.advertisingid", "privacy.settingssuggestions", "privacy.applaunchtracking", "privacy.languagelist", "privacy.inking",
            "privacy.optionaldiagnostics", "privacy.tailoredexperiences", "privacy.feedbackfrequency", "privacy.ceip", "privacy.activityhistory",
            "privacy.searchweb", "privacy.searchhighlights", "privacy.startrecommendations", "privacy.startrecentfiles", "privacy.lockscreentips", "privacy.tips",
            "privacy.recall", "privacy.onlinespeech", "privacy.edgetelemetry",
            "privacy.app.accountinfo", "privacy.app.contacts", "privacy.app.calendar", "privacy.app.callhistory", "privacy.app.tasks", "privacy.app.appdiagnostics",
            "debloat.widgets", "debloat.newsinterests", "debloat.edgebackground", "debloat.edgestartupboost", "debloat.edgesidebar",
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
        string[] warned_ = ["privacy.app.contacts", "privacy.app.calendar", "privacy.app.tasks", "privacy.startrecentfiles", "privacy.onlinespeech"];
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
        var view = File.ReadAllText(Path.Combine(Src(), "Unpark", "Views", "DebloatView.xaml"));
        Assert.Contains("C'est de la vie privée : aucun effet sur les FPS.", view);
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
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "DebloatViewModel.cs"));
        Assert.Contains("new OneClickItemViewModel(setting, def.DefaultChecked, def.Note)", vm);
        Assert.Contains("new OneClickItemViewModel(setting, false, Unpark.Core.Network.DeliveryOptimizationSetting.ManagedNote)", vm); // envoi P2P décoché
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
        // Pas de stratégie des applis en arrière-plan (casse alarmes et notifications), ni de stratégie Copilot obsolète.
        Assert.DoesNotContain(PrivacySettings.Definitions.SelectMany(d => d.Changes),
            c => c.Path.Name is "LetAppsRunInBackground" or "TurnOffWindowsCopilot");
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
        Assert.Equal(new PrivacyEnvironment(false, false, false), env);
        _reg.Set(new RegPath(RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge", "DisplayVersion"), RegValue.String("131.0"));
        string? asked = null;
        env = PrivacyEnvironment.Detect(_reg, 26100, dir => { asked = dir; return true; });
        Assert.Equal(new PrivacyEnvironment(true, true, true), env);
        Assert.EndsWith(PrivacyEnvironment.RecallPackageFolder, asked);
        Assert.True(PrivacyEnvironment.Detect(_reg, 26100, _ => throw new IOException()).EdgeInstalled); // lecture du dossier en échec : Recall absent
        Assert.False(PrivacyEnvironment.Detect(_reg, 26100, _ => throw new IOException()).RecallPresent);
    }

    [Fact]
    public void Section_Desactiver_sans_desinstaller_dans_la_page_Debloat()
    {
        var view = File.ReadAllText(Path.Combine(Src(), "Unpark", "Views", "DebloatView.xaml"));
        Assert.Contains("Désactiver sans désinstaller", view);
        Assert.Contains("{Binding DisableItems}", view);
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "DebloatViewModel.cs"));
        Assert.Contains("PrivacySection.DisableWithoutUninstall ? DisableItems : PrivacyItems", vm);
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains("PrivacySettings.Create(Context, PrivacyEnvironment.Detect(", services);
    }
}
