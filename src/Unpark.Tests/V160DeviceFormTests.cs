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

    private static string RecommendedPower(DeviceForm d) => d.Choice switch
    {
        PowerChoice.PortablePlan => Portable,
        PowerChoice.PowerMode => Mode,
        _ => Unpark,
    };

    private static List<string> PowerIds(DeviceForm d) =>
        SettingCatalog.Build(Settings, RecommendedPower(d), false, d).Where(e => e.Theme == SettingTheme.Power).Select(e => e.Setting.Id).Order().ToList();

    private static List<string> MaximalIds(DeviceForm d) =>
        MaximalMode.Build(SettingCatalog.Build(Settings, RecommendedPower(d), false, d), []).Select(i => i.Setting.Id).ToList();

    private static List<string> HealthyIds(DeviceForm d) =>
        HealthyMode.Select(SettingCatalog.Build(Settings, RecommendedPower(d), false, d)).Select(e => e.Setting.Id).ToList();

    [Fact]
    public void PC_fixe_seulement_Unpark_Performance_et_l_arret_complet()
    {
        var d = Desktop;
        Assert.Equal([Shutdown, Unpark], PowerIds(d));
        Assert.DoesNotContain(Portable, MaximalIds(d));
        Assert.DoesNotContain(Mode, MaximalIds(d));
        Assert.DoesNotContain(Cool, MaximalIds(d));
        Assert.Contains(Shutdown, MaximalIds(d));
        Assert.Contains(Unpark, HealthyIds(d));
        Assert.Equal("Non concerné : PC portable uniquement", d.NotConcerned(Portable));
        Assert.Equal("Non concerné : PC portable uniquement", d.NotConcerned(Cool));
        Assert.Equal("Non concerné : PC en veille moderne uniquement", d.NotConcerned(Mode));
        Assert.Null(d.NotConcerned(Unpark));
    }

    [Fact]
    public void Portable_plan_Unpark_Portable_et_Mode_frais()
    {
        var d = Laptop;
        Assert.Equal([Cool, Portable, Shutdown], PowerIds(d));
        Assert.Contains(Cool, MaximalIds(d)); // Mode frais : option des portables
        Assert.DoesNotContain(Unpark, MaximalIds(d));
        Assert.DoesNotContain(Mode, MaximalIds(d));
        Assert.Contains(Portable, HealthyIds(d));
        Assert.DoesNotContain(Unpark, HealthyIds(d));
        Assert.Equal("Non concerné : PC fixe uniquement", d.NotConcerned(Unpark));
    }

    [Fact]
    public void Veille_moderne_sur_PC_fixe_mode_d_alimentation_seulement()
    {
        var d = DesktopModernStandby;
        Assert.Equal([Mode, Shutdown], PowerIds(d));
        Assert.DoesNotContain(Unpark, MaximalIds(d));
        Assert.DoesNotContain(Portable, MaximalIds(d));
        Assert.DoesNotContain(Cool, MaximalIds(d)); // PC fixe : pas de Mode frais
        Assert.Contains(Mode, HealthyIds(d));
        Assert.Contains("veille moderne", d.NotConcerned(Unpark));
    }

    [Fact]
    public void Veille_moderne_sur_portable_mode_d_alimentation_et_Mode_frais()
    {
        var d = LaptopModernStandby;
        Assert.Equal([Cool, Mode, Shutdown], PowerIds(d));
        Assert.DoesNotContain(Portable, MaximalIds(d));
        Assert.DoesNotContain(Unpark, MaximalIds(d));
        Assert.Contains(Mode, HealthyIds(d));
    }

    [Fact]
    public void Sans_forme_connue_rien_n_est_ecarte()
    {
        // Appelants qui ne connaissent pas la forme du PC (anciens tests) : comportement d'avant.
        Assert.Equal(5, SettingCatalog.Build(Settings, Unpark, false).Count(e => e.Theme == SettingTheme.Power));
    }

    [Fact]
    public void Identifiant_du_plan_portable_identique_au_profil()
    {
        Assert.Equal(DeviceForm.PortablePlanId, PowerSettings.PortableProfile.SettingId);
    }

    // ---------- Réglages appliqués par erreur (avant le correctif) ----------

    [Fact]
    public void PC_fixe_reglages_portables_appliques_par_erreur_affiches_en_gris_pour_les_annuler()
    {
        // Capture de l'utilisateur : Unpark Portable, « Meilleures performances » et Mode frais tous « En place (Unpark) » sur un PC fixe.
        var inBackup = new HashSet<string> { Portable, Mode, Cool, Unpark };
        var items = MaximalMode.NotConcernedApplied(Settings, Desktop, inBackup.Contains);
        Assert.Equal([Cool, Mode, Portable], items.Select(i => i.Setting.Id).Order());
        Assert.All(items, i =>
        {
            Assert.NotNull(i.NotConcerned);
            Assert.StartsWith("Non concerné", i.NotConcerned);
            Assert.False(i.DefaultChecked);
            Assert.Contains("Annuler", i.Breaks);
        });
        // Unpark Performance concerne ce PC : jamais en gris.
        Assert.DoesNotContain(items, i => i.Setting.Id == Unpark);
        // Rien d'appliqué : rien d'affiché.
        Assert.Empty(MaximalMode.NotConcernedApplied(Settings, Desktop, _ => false));
        // Portable sans veille moderne : le plan Portable et le Mode frais le concernent ; le plan de PC fixe et le mode de la veille moderne non.
        Assert.Equal([Mode, Unpark], MaximalMode.NotConcernedApplied(Settings, Laptop, inBackup.Contains).Select(i => i.Setting.Id).Order());
    }

    [Fact]
    public void Liste_et_compteur_du_Maximal_ignorent_les_reglages_non_concernes()
    {
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "OptimizeViewModel.cs"));
        Assert.Contains("MaximalMode.NotConcernedApplied(S.Engine.Catalog, device", vm);
        Assert.Contains("MaximalItems.Where(i => !i.IsNotConcerned)", vm);
        Assert.Contains("IsChosen = false;", vm);
        var view = File.ReadAllText(Path.Combine(Src(), "Unpark", "Views", "MaximalChoiceDialog.xaml"));
        Assert.Contains("Binding IsNotConcerned", view);
    }

    // ---------- Retouches de la page Réglages et de la légende ----------

    [Fact]
    public void Legende_du_Maximal_avec_le_rouge()
    {
        var view = File.ReadAllText(Path.Combine(Src(), "Unpark", "Views", "MaximalChoiceDialog.xaml"));
        Assert.Contains("Rouge : risqué, à cocher seulement si tu sais ce que tu fais.", view);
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
        Assert.Equal(PowerChoice.Performance, form.Choice);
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
        Assert.Equal(PowerChoice.PowerMode, m.Choice);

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
