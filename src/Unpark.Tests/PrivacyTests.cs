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
            "privacy.optionaldiagnostics", "privacy.tailoredexperiences", "privacy.feedbackfrequency", "privacy.activityhistory",
            "privacy.app.accountinfo", "privacy.app.contacts", "privacy.app.calendar", "privacy.app.callhistory", "privacy.app.tasks", "privacy.app.appdiagnostics",
        ], PrivacySettings.Definitions.Select(d => d.Id));
        Assert.Equal(["Général", "Entrée manuscrite et saisie", "Diagnostics et commentaires", "Historique des activités", "Autorisations des applis"],
            PrivacySettings.Definitions.Select(d => d.Group).Distinct());
    }

    [Fact]
    public void Contacts_calendrier_et_taches_decoches_avec_avertissement()
    {
        var unchecked_ = PrivacySettings.Definitions.Where(d => !d.DefaultChecked).Select(d => d.Id).ToList();
        Assert.Equal(["privacy.app.contacts", "privacy.app.calendar", "privacy.app.tasks"], unchecked_);
        var settings = PrivacySettings.Create(Ctx);
        foreach (var id in unchecked_)
        {
            var warned = Assert.IsAssignableFrom<IWarnedSetting>(settings.Single(s => s.Id == id));
            Assert.Contains("Teams", warned.Warning);
        }
        Assert.All(settings.Where(s => !unchecked_.Contains(s.Id)), s => Assert.IsNotAssignableFrom<IWarnedSetting>(s));
    }

    [Fact]
    public void Tout_appliquer_puis_Tout_annuler_remet_exactement_l_etat_d_origine()
    {
        var adPath = new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
        _reg.Set(adPath, RegValue.DWord(1)); // valeur d'origine présente
        var before = _reg.Values.ToDictionary(kv => kv.Key, kv => kv.Value);

        var settings = PrivacySettings.Create(Ctx);
        var engine = new SettingsEngine(Ctx, settings, () => DateTime.UtcNow);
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
}
