using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Modes;
using Unpark.Core.Power;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.7.0 : les plans Unpark Performance et Unpark Portable sont remplacés par le réglage officiel de Windows, sur tous les PC
/// (fixe, portable, veille moderne, Ryzen X3D) : plan Équilibré + mode « Meilleures performances » sur secteur. Un PC qui a encore un
/// plan Unpark y passe tout seul au lancement ; « Tout annuler » remet le plan d'AVANT Unpark.
/// </summary>
public sealed class V170PowerTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    private readonly BackupStore _backup;

    public V170PowerTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();

    private SettingContext Ctx => new(_reg, _backup, _log);
    private PowerModeSetting Mode() => new(Ctx, _pc, _pc);
    private UnparkPowerPlan Performance() => new(Ctx, _pc, _pc);
    private UnparkPowerPlan Portable() => new(Ctx, _pc, _pc, PowerSettings.PortableProfile);
    private SettingsEngine Engine() => new(Ctx, [Performance(), Portable(), Mode()], () => DateTime.UtcNow.AddHours(-1));
    private string? Migrate() => PowerPlanMigration.Run(Ctx, _pc, Mode(), [Performance(), Portable()]);
    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    // ---------- Le nouveau réglage ----------

    [Fact]
    public void PC_fixe_plan_Equilibre_et_Meilleures_performances_puis_annuler_remet_le_plan_d_avant()
    {
        _pc.Active = PowerSettings.HighPerformance;
        var result = Engine().Apply(Mode());
        Assert.True(result.Success, result.Message);
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.Equal(PowerModeSetting.BestPerformance, _pc.ActualOverlay);
        Assert.True(Mode().IsApplied());
        // Le plan de Windows n'est jamais modifié : aucune valeur écrite, aucun plan créé.
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("/set") && !c.StartsWith("/setactive"));
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("/duplicatescheme"));

        Assert.All(Engine().RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.HighPerformance, _pc.Active);
        Assert.Equal(Guid.Empty, _pc.ActualOverlay);
        Assert.False(_backup.HasAnyEntry);
    }

    [Fact]
    public void Deja_sur_Equilibre_seul_le_mode_change_et_annuler_garde_Equilibre()
    {
        Assert.True(Engine().Apply(Mode()).Success);
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("/setactive"));
        Assert.All(Engine().RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.Equal(Guid.Empty, _pc.ActualOverlay);
    }

    [Fact]
    public void Portable_sur_batterie_rien_ne_change_la_batterie_garde_la_valeur_de_Windows()
    {
        _pc.Battery = true;
        _pc.OnAc = false;
        Assert.Equal(PowerModeSetting.PlugInMessage, Mode().UnavailableReason());
        Assert.False(Engine().Apply(Mode()).Success);
        Assert.Empty(_pc.AppliedOverlays);

        _pc.OnAc = true; // branché : le mode « sur secteur » se règle ; le mode sur batterie de Windows n'est jamais touché
        Assert.True(Engine().Apply(Mode()).Success);
        Assert.Equal([PowerModeSetting.BestPerformance], _pc.AppliedOverlays);
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("/setdcvalueindex"));
    }

    [Fact]
    public void Plan_Equilibre_absent_plan_du_constructeur_garde_et_mode_regle()
    {
        var oem = Guid.NewGuid();
        _pc.Schemes.Remove(PowerSettings.Balanced);
        _pc.Schemes[oem] = _pc.MakeScheme("EXM", 5, 5);
        _pc.Active = oem;
        Assert.True(Engine().Apply(Mode()).Success);
        Assert.Equal(oem, _pc.Active);
        Assert.True(Mode().IsApplied());
    }

    [Fact]
    public void Ryzen_X3D_plus_d_exception_meme_reglage_que_les_autres_PC()
    {
        // L'ancien plan gardait tous les cœurs actifs, ce qui gênait le pilote 3D V-Cache des X3D à deux CCD. Le plan Équilibré laisse
        // Windows et ce pilote stationner les cœurs : aucune exception à faire. Le Diagnostic garde seulement sa ligne « pilote 3D V-Cache ».
        var device = new DeviceForm(false, false, [], [3], false);
        Assert.Null(device.NotConcerned(PowerModeSetting.SettingId));
        Assert.DoesNotContain("X3D", File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Power", "LaptopPower.cs")).Replace("Ryzen X3D", ""));
    }

    // ---------- Anciens plans : seulement pour annuler ----------

    [Fact]
    public void Plans_Unpark_retires_jamais_proposes_ni_appliques()
    {
        Assert.True(SettingCatalog.IsRetired(UnparkPowerPlan.SettingId));
        Assert.True(SettingCatalog.IsRetired(DeviceForm.PortablePlanId));
        Assert.False(SettingCatalog.IsRetired(PowerModeSetting.SettingId));
        Assert.Null(SettingCatalog.Describe(Performance(), PowerModeSetting.SettingId, false));
        var refused = Engine().Apply(Performance());
        Assert.False(refused.Success);
        Assert.Contains("n'est plus proposé par Unpark", refused.Message);
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.Unpark));
        Assert.Contains("plan Équilibré et le mode « Meilleures performances »", RetiredSettings.Reason(UnparkPowerPlan.SettingId));
    }

    // ---------- Passage automatique à la v1.7.0 ----------

    [Fact]
    public void Ancien_plan_Unpark_Performance_passe_sur_Equilibre_puis_Tout_annuler_remet_le_plan_d_avant_Unpark()
    {
        // PC laissé par la v1.6 : plan d'avant = Performances élevées, puis Unpark Performance installé et actif.
        _pc.Active = PowerSettings.HighPerformance;
        Performance().Apply();
        Assert.Equal(PowerSettings.Unpark, _pc.Active);

        var summary = Migrate();
        Assert.NotNull(summary);
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.Unpark));
        Assert.Equal(PowerModeSetting.BestPerformance, _pc.ActualOverlay);
        Assert.Null(_backup.Get(UnparkPowerPlan.SettingId));
        Assert.DoesNotContain(PowerSettings.Every.Where(d => d.HiddenByDefault).Select(d => d.Setting), s => !_pc.Hidden.Contains(s)); // paramètres recachés
        Assert.Contains(_log.Lines, l => l.Contains("[Passage à la v1.7.0]") && l.Contains("Unpark Performance"));
        Assert.Contains(_log.Lines, l => l.Contains("plan d'avant Unpark : « Performances élevées »"));
        Assert.Contains("plans supprimés : Unpark Performance", summary);

        // Une seule fois : au lancement suivant, il n'y a plus rien à faire.
        Assert.Null(Migrate());

        Assert.All(Engine().RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.HighPerformance, _pc.Active);
        Assert.Equal(Guid.Empty, _pc.ActualOverlay);
        Assert.False(_backup.HasAnyEntry);
    }

    [Fact]
    public void Ancien_plan_Unpark_Portable_sur_batterie_plan_Equilibre_mode_regle_plus_tard()
    {
        _pc.Battery = true;
        Portable().Apply();
        _pc.OnAc = false;

        Assert.NotNull(Migrate());
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.UnparkPortable));
        Assert.Empty(_pc.AppliedOverlays);
        Assert.Contains(_log.Lines, l => l.Contains("PC sur batterie"));
        // « Tout annuler » sur batterie : rien à remettre pour le mode, le plan d'avant (Équilibré) reste.
        Assert.All(Engine().RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.False(_backup.HasAnyEntry);
    }

    [Fact]
    public void Plan_Unpark_installe_sans_sauvegarde_supprime_et_Equilibre_comme_plan_d_avant()
    {
        // Sauvegarde perdue (PC réinstallé, fichier supprimé) : le plan existe, actif, sans rien dans backup.json.
        Performance().Apply();
        _backup.RemoveEntry(UnparkPowerPlan.SettingId);

        Assert.NotNull(Migrate());
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.Unpark));
        Assert.All(Engine().RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
    }

    [Fact]
    public void Les_deux_anciens_plans_installes_tous_deux_supprimes()
    {
        _pc.Active = PowerSettings.HighPerformance;
        Performance().Apply();
        Portable().Apply();
        Assert.NotNull(Migrate());
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.Unpark));
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.UnparkPortable));
        Assert.All(Engine().RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.HighPerformance, _pc.Active);
    }

    [Fact]
    public void Sans_plan_Unpark_rien_ne_change()
    {
        _pc.Active = PowerSettings.HighPerformance;
        Assert.Null(Migrate());
        Assert.Empty(_pc.Commands);
        Assert.Empty(_pc.AppliedOverlays);
        Assert.False(_backup.HasAnyEntry);
    }

    [Fact]
    public void Appli_passe_au_lancement_avant_la_fenetre_et_recommande_le_meme_reglage_partout()
    {
        var app = File.ReadAllText(Path.Combine(Src(), "Unpark", "App.xaml.cs"));
        Assert.True(app.IndexOf("MigratePowerPlans()", StringComparison.Ordinal) is > 0 and var i && i < app.IndexOf("var window = new MainWindow();", StringComparison.Ordinal));
        // Jamais pendant la désinstallation : « Tout annuler » s'en charge (le passage vient après ce cas).
        Assert.True(app.IndexOf(App("UninstallRevertArg"), StringComparison.Ordinal) < app.IndexOf("MigratePowerPlans()", StringComparison.Ordinal));
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains("RecommendedPowerAsync() => Task.FromResult<ISetting>(PowerMode)", services);
        // v1.8.0 : plus de page Alimentation, la ligne de Mon PC applique le même réglage (power.mode).
        Assert.False(File.Exists(Path.Combine(Src(), "Unpark", "ViewModels", "PowerPlanViewModel.cs")));
        Assert.Contains("MyPcRules.Power(", File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "MyPcScan.cs")));
    }

    private static string App(string arg) => $"e.Args.Contains({arg}";

    [Fact]
    public void Page_ne_fait_pas_explique_les_plans_personnalises()
    {
        var item = NotDone.Items.Single(i => i.Title.StartsWith("Plans d'alimentation personnalisés", StringComparison.Ordinal));
        Assert.Contains("Bitsum Highest Performance", item.Title + item.Promise);
        Assert.Contains("Ultimate", item.Title + item.Promise);
        Assert.Contains("Équilibré + Meilleures performances", item.Why);
        Assert.Contains("consomme plus au repos", item.Why);
    }
}

public sealed class V170PowerDiagnosticTests
{
    private static Unpark.Core.Diagnostics.DiagCheck Line(string plan, bool? balanced, Guid? mode, bool laptop = false) =>
        Unpark.Core.Diagnostics.DiagnosticAnalyzer.PowerPlan(
            new Unpark.Core.Diagnostics.WindowsData(plan, true, null, null, 3, 2, [], laptop, 0, BalancedActive: balanced, AcPowerMode: mode));

    [Fact]
    public void Equilibre_et_Meilleures_performances_en_vert_plan_personnalise_en_information()
    {
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Green, Line("Utilisation normale", true, PowerModeSetting.BestPerformance).Status);
        var custom = Line("Unpark Performance", false, Guid.Empty);
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Info, custom.Status);
        Assert.Contains("pas de gain prouvé", custom.Explanation);
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Info, Line("Performances élevées", false, Guid.Empty).Status);
        // Équilibré sans « Meilleures performances » : orange sur PC fixe, information sur portable.
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Orange, Line("Utilisation normale", true, Guid.Empty).Status);
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Info, Line("Utilisation normale", true, Guid.Empty, laptop: true).Status);
        // Plan Économie d'énergie sur PC fixe : orange.
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Orange, Line("Économie d'énergie", false, Guid.Empty).Status);
    }
}
