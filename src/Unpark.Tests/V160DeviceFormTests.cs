using Unpark.Core.Modes;
using Unpark.Core.Power;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// Bug du 10/12/2026 : sur un PC fixe, la liste du mode Maximal proposait le plan Unpark Portable et le mode « Meilleures performances ».
/// Seuls les réglages d'alimentation qui concernent ce PC sont proposés, dans le mode Recommandé, la page Réglages et le mode Maximal ;
/// la détection (boîtier, batterie, veille moderne) est affichée dans les Infos système.
/// </summary>
public sealed class V160DeviceFormTests
{
    private const string Unpark = UnparkPowerPlan.SettingId;
    private const string Portable = DeviceForm.PortablePlanId;
    private const string Mode = PowerModeSetting.SettingId;
    private const string Cool = CoolModeSetting.SettingId;
    private const string Shutdown = TrueShutdownSetting.SettingId;

    private sealed class Dummy(string id) : ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => "Description de " + id;
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }

    private static readonly ISetting[] Settings = [new Dummy(Unpark), new Dummy(Portable), new Dummy(Mode), new Dummy(Cool), new Dummy(Shutdown), new Dummy("gaming.gamemode")];

    private static DeviceForm Desktop => new(false, false, [], [3], false);
    private static DeviceForm Laptop => new(true, false, [], [10], true);
    private static DeviceForm DesktopModernStandby => new(false, true, [], [35], false);
    private static DeviceForm LaptopModernStandby => new(true, true, [], [31], true);

    // v1.7.0 : plan Équilibré + « Meilleures performances » sur tous les PC ; plans Unpark retirés.
    private static string RecommendedPower(DeviceForm d) => Mode;

    private static List<string> PowerIds(DeviceForm d) =>
        SettingCatalog.Build(Settings, RecommendedPower(d), false, d).Where(e => e.Theme == SettingTheme.Power).Select(e => e.Setting.Id).Order().ToList();

    private static List<string> HealthyIds(DeviceForm d) =>
        HealthyMode.Select(SettingCatalog.Build(Settings, RecommendedPower(d), false, d)).Select(e => e.Setting.Id).ToList();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Tous_les_PC_plan_Equilibre_et_Meilleures_performances_jamais_de_plan_Unpark(bool laptop, bool modernStandby)
    {
        var d = new DeviceForm(laptop, modernStandby, [], [laptop ? 10 : 3], laptop);
        Assert.Equal(laptop ? [Cool, Mode, Shutdown] : [Mode, Shutdown], PowerIds(d));
        Assert.Contains(Mode, HealthyIds(d));
        Assert.DoesNotContain(Unpark, HealthyIds(d));
        Assert.DoesNotContain(Portable, HealthyIds(d));
        Assert.Null(d.NotConcerned(Mode));
        Assert.Equal(laptop ? null : "Non concerné : PC portable uniquement", d.NotConcerned(Cool));
    }

    [Fact]
    public void Sans_forme_connue_rien_n_est_ecarte()
    {
        // Appelants qui ne connaissent pas la forme du PC (anciens tests) : comportement d'avant.
        Assert.Equal(3, SettingCatalog.Build(Settings, Mode, false).Count(e => e.Theme == SettingTheme.Power)); // plans Unpark retirés (v1.7.0)
    }

    [Fact]
    public void Identifiant_du_plan_portable_identique_au_profil()
    {
        Assert.Equal(DeviceForm.PortablePlanId, PowerSettings.PortableProfile.SettingId);
    }

    // ---------- Réglages appliqués par erreur (avant le correctif) ----------

    [Fact]
    public void PC_fixe_reglages_portables_appliques_par_erreur_listes_dans_les_anciens_reglages()
    {
        // Capture de l'utilisateur : Unpark Portable, « Meilleures performances » et Mode frais tous « En place (Unpark) » sur un PC fixe.
        // v1.7.0 : les plans Unpark sont retirés (listés dans « Anciens réglages d'Unpark ») ; le Mode frais ne concerne toujours pas un PC fixe ;
        // « Meilleures performances » concerne désormais tous les PC : jamais listé.
        var inBackup = new HashSet<string> { Portable, Mode, Cool, Unpark };
        var items = RetiredSettings.Applied(Settings, inBackup.Contains, Desktop);
        Assert.Equal([Cool, Portable, Unpark], items.Select(i => i.Id).Order());
        Assert.StartsWith("Ne correspond pas à ce PC (Non concerné", items.Single(i => i.Id == Cool).Reason);
        Assert.All(items.Where(i => i.Id != Cool), i => Assert.Contains("plan Équilibré et le mode « Meilleures performances »", i.Reason));
        Assert.Empty(RetiredSettings.Applied(Settings, _ => false, Desktop));
        Assert.Equal([Portable, Unpark], RetiredSettings.Applied(Settings, inBackup.Contains, Laptop).Select(i => i.Id).Order());
    }

    [Fact]
    public void Carte_Services_Windows_decrit_son_contenu_et_cartes_outils_marquees_Outil()
    {
        var summary = SettingCatalog.Summary(SettingTheme.WindowsServices);
        Assert.Contains("Services de Windows", summary);
        Assert.Contains("indexation de la recherche", summary);
        Assert.Contains("aucun service", summary);
        Assert.DoesNotContain("Réglages système modifiés", summary);
        var tweaks = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "TweaksViewModel.cs"));
        Assert.Contains("public const string ToolLabel = \"Outil\";", tweaks);
        Assert.Contains("card.IsTool ? TweakCardViewModel.ToolLabel", tweaks);
    }

    // ---------- Détection affichée ----------

    [Fact]
    public void Detection_PC_fixe_avec_sa_base()
    {
        var power = new FakePower();
        power.Chassis.Add(3);
        power.Battery = true; // onduleur USB : le boîtier de bureau l'emporte
        var form = DeviceDetection.Read(power, new FakeRegistry(), []);
        Assert.False(form.IsLaptop);
        Assert.False(form.ModernStandby);
        Assert.Equal("PC fixe, sans veille moderne", form.Summary);
        Assert.Contains("Boîtier SMBIOS : 3 (bureau)", form.Basis);
        Assert.Contains("batterie : oui", form.Basis);
        Assert.Contains("veille moderne (Windows) : non", form.Basis);
    }

    [Fact]
    public void Detection_portable_et_veille_moderne_avec_leur_base()
    {
        var laptop = new FakePower { Battery = true };
        laptop.Chassis.Add(10);
        var l = DeviceDetection.Read(laptop, new FakeRegistry(), []);
        Assert.Equal("PC portable, sans veille moderne", l.Summary);
        Assert.Contains("10 (notebook)", l.Basis);

        var mini = new FakePower { ModernStandby = true };
        mini.Chassis.Add(35);
        var m = DeviceDetection.Read(mini, new FakeRegistry(), []);
        Assert.Equal("PC fixe, avec veille moderne", m.Summary); // avant : la veille moderne d'un PC fixe n'était pas notée dans le journal
        Assert.True(m.ModernStandby);

        var unknown = new FakePower { FailChassis = true };
        Assert.Contains("Boîtier SMBIOS : non lu", DeviceDetection.Read(unknown, new FakeRegistry(), []).Basis);
    }

    [Fact]
    public void Infos_systeme_affichent_le_type_de_PC()
    {
        var info = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "InfoViewModel.cs"));
        Assert.Contains("\"Type de PC\"", info);
        Assert.Contains("form.Basis", info);
        foreach (var vm in new[] { "OptimizeViewModel.cs", "TweaksViewModel.cs" })
            Assert.Contains("device)", File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", vm)));
    }

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
