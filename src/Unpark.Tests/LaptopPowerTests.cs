using Unpark.Core.Backup;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>
/// Portables : détection, plan Unpark Portable, veille moderne (mode d'alimentation), Mode frais, logiciels du constructeur.
/// Tout est testé sur un Windows simulé (FakePower, FakeRegistry) : WMI, veille moderne et mode d'alimentation réels
/// restent à vérifier sur un vrai portable.
/// </summary>
public class LaptopPowerTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    private readonly BackupStore _backup;
    private readonly SettingContext _ctx;

    private static Guid P => PowerSettings.UnparkPortable;
    private static Guid Sub => PowerSettings.ProcessorSubGroup;

    public LaptopPowerTests()
    {
        _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
        _ctx = new SettingContext(_reg, _backup, _log);
        // Équilibré du constructeur : valeurs distinctes sur secteur (30) et sur batterie (7), pour vérifier d'où vient chaque valeur.
        _pc.Schemes[PowerSettings.Balanced] = _pc.MakeScheme("Utilisation normale", ac: 30, dc: 7);
        _pc.Battery = true;
    }

    public void Dispose() => _dir.Dispose();

    private UnparkPowerPlan Portable() => new(_ctx, _pc, _pc, PowerSettings.PortableProfile);
    private UnparkPowerPlan Performance() => new(_ctx, _pc, _pc);
    private CoolModeSetting Cool() => new(_ctx, _pc, _pc);
    private PowerModeSetting Mode() => new(_ctx, _pc, _pc);
    private static PowerSettingDef Def(string label) => PowerSettings.Portable.Single(d => d.Label.StartsWith(label));

    // ---------- Détection ----------

    [Theory]
    [InlineData(new[] { 10 }, false, true)]   // notebook
    [InlineData(new[] { 9 }, true, true)]     // laptop
    [InlineData(new[] { 31 }, true, true)]    // convertible
    [InlineData(new[] { 3 }, true, false)]    // bureau + onduleur USB qui se déclare comme batterie : PC fixe
    [InlineData(new[] { 7 }, false, false)]   // tour
    [InlineData(new[] { 2 }, true, true)]     // boîtier inconnu : on se fie à la batterie
    [InlineData(new[] { 2 }, false, false)]
    [InlineData(new int[0], true, true)]
    public void Portable_detecte_par_le_boitier_puis_la_batterie(int[] chassis, bool battery, bool laptop) =>
        Assert.Equal(laptop, DeviceDetection.IsLaptop(chassis, battery));

    [Fact]
    public void PC_fixe_rien_ne_change_Unpark_Performance()
    {
        _pc.Chassis.Add(3);
        var form = DeviceDetection.Read(_pc, _reg, []);
        Assert.False(form.IsLaptop);
    }

    [Fact]
    public void Portable_classique_plan_Unpark_Portable_veille_moderne_mode_d_alimentation()
    {
        _pc.Chassis.Add(10);
        Assert.True(DeviceDetection.Read(_pc, _reg, []).IsLaptop);
        _pc.ModernStandby = true;
        Assert.True(DeviceDetection.Read(_pc, _reg, []).ModernStandby);
    }

    [Fact]
    public void WMI_illisible_on_se_fie_a_la_batterie()
    {
        _pc.FailChassis = true;
        Assert.True(DeviceDetection.Read(_pc, _reg, []).IsLaptop);
        _pc.Battery = false;
        Assert.False(DeviceDetection.Read(_pc, _reg, []).IsLaptop);
    }

    [Fact]
    public void Logiciels_du_constructeur_par_service_ou_appli_du_Store()
    {
        Assert.Empty(OemPowerSoftware.Detect(_reg, ["Microsoft.BingNews", "LenovoSomething.Else"]));
        _reg.Values[new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\ArmouryCrateService", "ImagePath")] = RegValue.String("x");
        Assert.Equal(["Armoury Crate (ASUS)"], OemPowerSoftware.Detect(_reg, []));
        Assert.Contains("Omen Gaming Hub (HP)", OemPowerSoftware.Detect(_reg, ["AD2F1837.OMENCommandCenter"]));
        Assert.Contains("Lenovo Vantage", OemPowerSoftware.Detect(_reg, ["E046963F.LenovoCompanion"]));

        _pc.Chassis.Add(10);
        Assert.Equal(["Armoury Crate (ASUS)"], DeviceDetection.Read(_pc, _reg, []).OemSoftware);
        // PC fixe : rien n'est cherché (aucun conseil de logiciel constructeur).
        _pc.Chassis.Clear();
        _pc.Chassis.Add(7);
        Assert.Empty(DeviceDetection.Read(_pc, _reg, []).OemSoftware);
    }

    // ---------- Plan Unpark Portable ----------

    [Fact]
    public void Valeurs_du_tableau_valide()
    {
        var expected = new Dictionary<string, uint>
        {
            ["Cœurs actifs minimum"] = 50, ["Cœurs actifs maximum"] = 100, ["Stationnement : délai avant de réveiller"] = 1,
            ["Inactivité du processeur"] = 0, ["État minimal du processeur"] = 5, ["État maximal du processeur"] = 100,
            ["Mode boost du processeur"] = 2, ["Préférence performances / énergie"] = 20, ["Arrêt du disque dur"] = 0,
            ["Wi-Fi"] = 0, ["Mise en veille"] = 0,
        };
        Assert.Equal(expected.Count, PowerSettings.Portable.Count);
        foreach (var (label, value) in expected) Assert.Equal(value, Def(label).Value);
        // ASPM et suspension USB : jamais touchés sur un portable (valeurs d'Équilibré, réglées par le constructeur).
        Assert.DoesNotContain(PowerSettings.Portable, d => d.Alias == "ASPM" || d.Label.Contains("USB"));
    }

    [Fact]
    public void Installe_depuis_Equilibre_secteur_selon_le_tableau_batterie_selon_Equilibre()
    {
        var plan = Portable();
        plan.Apply();

        Assert.Equal(P, _pc.Active);
        Assert.Equal("Unpark Portable", _pc.Schemes[P].Name);
        // Copie d'Équilibré, même si Performances élevées existe.
        Assert.Contains(_pc.Commands, c => c.StartsWith($"/duplicatescheme {PowerSettings.Balanced} {P}"));
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith($"/duplicatescheme {PowerSettings.HighPerformance}"));
        foreach (var d in PowerSettings.Portable)
        {
            Assert.Equal(d.Value, _pc.ReadAc(P, d.SubGroup, d.Setting));
            Assert.Equal(7u, _pc.ReadDc(P, d.SubGroup, d.Setting)); // batterie : valeur d'Équilibré
        }
        // Non listé : valeur d'Équilibré conservée (ex. ASPM).
        var aspm = PowerSettings.All.Single(d => d.Alias == "ASPM");
        Assert.Equal(30u, _pc.ReadAc(P, aspm.SubGroup, aspm.Setting));
        Assert.True(plan.IsApplied());
        Assert.Equal("Plan d'alimentation Unpark Portable", plan.Name);
    }

    [Fact]
    public void Batterie_toujours_selon_Equilibre_meme_si_la_batterie_n_est_pas_detectee()
    {
        _pc.Battery = false; // portable reconnu par son boîtier, batterie illisible
        Portable().Apply();
        Assert.All(PowerSettings.Portable, d => Assert.Equal(7u, _pc.ReadDc(P, d.SubGroup, d.Setting)));
    }

    [Fact]
    public void Supprimer_remet_l_ancien_plan_et_recache_les_parametres()
    {
        var hiddenBefore = _pc.Hidden.ToHashSet();
        var plan = Portable();
        plan.Apply();
        plan.Revert();
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(P));
        Assert.Equal(hiddenBefore, _pc.Hidden);
        Assert.Null(_backup.Get(plan.Id));
    }

    [Fact]
    public void Passer_d_Unpark_Performance_a_Unpark_Portable_proprement()
    {
        var original = PowerSettings.Balanced;
        Performance().Apply();
        Assert.Equal(PowerSettings.Unpark, _pc.Active);

        // Bouton « Passer à Unpark Portable » : suppression d'Unpark Performance, puis installation.
        Performance().Revert();
        Portable().Apply();
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.Unpark));
        Assert.Equal(P, _pc.Active);
        // L'ancien plan mémorisé reste le plan d'origine (pas Unpark Performance).
        Portable().Revert();
        Assert.Equal(original, _pc.Active);
        Assert.False(_backup.HasAnyEntry);
    }

    // ---------- Mode frais ----------

    [Fact]
    public void Mode_frais_99_pourcent_secteur_et_batterie_texte_honnete_et_annulable()
    {
        Assert.Equal("Moins de chaleur et de bruit, mais moins de performances en jeu. Utile pour la bureautique ou si ton portable surchauffe.",
            Cool().Description);
        var plan = Portable();
        plan.Apply();
        var cool = Cool();
        Assert.False(cool.IsApplied()); // désactivé par défaut

        cool.Apply();
        Assert.Equal(99u, _pc.ReadAc(P, Sub, PowerSettings.ProcThrottleMax));
        Assert.Equal(99u, _pc.ReadDc(P, Sub, PowerSettings.ProcThrottleMax));
        Assert.Equal(99u, _pc.ReadAc(P, Sub, PowerSettings.ProcThrottleMaxEfficient)); // cœurs efficaces aussi (Intel hybride)
        Assert.True(cool.IsApplied());
        // Le plan Portable reste « en place » et ne réécrase jamais le 99 %.
        Assert.True(plan.IsApplied());
        plan.Apply();
        Assert.Equal(99u, _pc.ReadAc(P, Sub, PowerSettings.ProcThrottleMax));
        Assert.Equal(99u, _pc.ReadDc(P, Sub, PowerSettings.ProcThrottleMax));

        cool.Revert();
        Assert.Equal(100u, _pc.ReadAc(P, Sub, PowerSettings.ProcThrottleMax));
        Assert.Equal(7u, _pc.ReadDc(P, Sub, PowerSettings.ProcThrottleMax));
        Assert.Null(_backup.Get(cool.Id));
    }

    [Fact]
    public void Mode_frais_sur_Equilibre_puis_plan_Portable_le_plafond_herite_est_leve_a_l_annulation()
    {
        Cool().Apply(); // sur Équilibré (veille moderne, ou avant d'installer le plan)
        Portable().Apply(); // copie d'Équilibré plafonné : hérite du 99 %
        Assert.Equal(99u, _pc.ReadAc(P, Sub, PowerSettings.ProcThrottleMax));

        Cool().Revert();
        Assert.Equal(30u, _pc.ReadAc(PowerSettings.Balanced, Sub, PowerSettings.ProcThrottleMax)); // Équilibré remis
        Assert.Equal(7u, _pc.ReadDc(PowerSettings.Balanced, Sub, PowerSettings.ProcThrottleMax));
        Assert.Equal(100u, _pc.ReadAc(P, Sub, PowerSettings.ProcThrottleMax)); // plafond hérité levé
        Assert.Equal(7u, _pc.ReadDc(P, Sub, PowerSettings.ProcThrottleMax));
        Assert.True(Portable().IsApplied());
    }

    [Fact]
    public void Mode_frais_plan_supprime_entre_temps_l_annulation_ne_plante_pas()
    {
        Portable().Apply();
        Cool().Apply();
        Portable().Revert(); // plan Portable supprimé, Équilibré réactivé
        Cool().Revert();
        Assert.Null(_backup.Get(CoolModeSetting.SettingId));
        Assert.Equal(30u, _pc.ReadAc(PowerSettings.Balanced, Sub, PowerSettings.ProcThrottleMax));
    }

    // ---------- Veille moderne : mode d'alimentation ----------

    [Fact]
    public void Veille_moderne_meilleures_performances_par_l_API_de_Windows_sans_plan_ni_registre()
    {
        var mode = Mode();
        Assert.False(mode.IsApplied());
        mode.Apply();
        Assert.Equal(PowerModeSetting.BestPerformance, _pc.ActualOverlay);
        Assert.Equal([PowerModeSetting.BestPerformance], _pc.AppliedOverlays);
        Assert.True(mode.IsApplied());
        Assert.Empty(_reg.Values); // AUCUNE écriture dans le registre (refusée en v1.0.2)
        Assert.False(_pc.Schemes.ContainsKey(P));
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("/duplicatescheme") || c.StartsWith("/setactive"));

        mode.Revert(); // mode « Équilibré (recommandé) » d'origine remis
        Assert.Equal(Guid.Empty, _pc.ActualOverlay);
        Assert.Empty(_reg.Values);
        Assert.Null(_backup.Get(mode.Id));
    }

    [Fact]
    public void Mode_d_origine_quelconque_sauvegarde_et_remis()
    {
        var efficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        _pc.ActualOverlay = efficiency;
        var mode = Mode();
        mode.Apply();
        Assert.Equal(efficiency.ToString(), _backup.GetOriginal(mode.Id, PowerModeSetting.OriginalKey)!.Text);
        mode.Revert();
        Assert.Equal(efficiency, _pc.ActualOverlay);
    }

    [Fact]
    public void Sur_batterie_rien_n_est_change_et_le_PC_doit_etre_branche()
    {
        _pc.OnAc = false;
        var mode = Mode();
        Assert.Contains("Branche ton PC sur secteur", ((Unpark.Core.Gaming.IConditionalSetting)mode).UnavailableReason());
        Assert.False(new SettingsEngine(_ctx, [mode], () => DateTime.MinValue).Apply(mode).Success);
        Assert.Empty(_pc.AppliedOverlays); // le mode « sur batterie » n'est jamais touché
        Assert.Null(_backup.Get(mode.Id));

        // Appliqué branché, annulé sur batterie : refusé (sauvegarde gardée), puis réussi une fois branché.
        _pc.OnAc = true;
        mode.Apply();
        _pc.OnAc = false;
        Assert.Throws<InvalidOperationException>(mode.Revert);
        Assert.NotNull(_backup.Get(mode.Id));
        Assert.Equal(PowerModeSetting.BestPerformance, _pc.ActualOverlay);
        _pc.OnAc = true;
        mode.Revert();
        Assert.Equal(Guid.Empty, _pc.ActualOverlay);
    }

    [Fact]
    public void Refus_ou_mode_qui_ne_prend_pas_message_clair()
    {
        _pc.FailSetOverlay = true;
        Assert.Contains("refusé", Assert.Throws<InvalidOperationException>(Mode().Apply).Message);
        _pc.FailSetOverlay = false;
        _pc.IgnoreSetOverlay = true;
        var e = Assert.Throws<InvalidOperationException>(Mode().Apply);
        Assert.Contains("n'a pas appliqué le mode « Meilleures performances »", e.Message);
        Assert.Contains("« Équilibré (recommandé) »", e.Message);
    }

    [Fact]
    public void Sauvegarde_de_la_v1_0_2_relue_sans_jamais_ecrire_dans_le_registre()
    {
        // v1.0.2 : la valeur d'origine du registre avait été notée, puis l'écriture refusée (rien n'avait changé).
        _backup.RecordOriginal(PowerModeSetting.SettingId, "Mode", PowerModeSetting.LegacyAcOverlayPath.BackupKey, BackupValue.Absent);
        Mode().Revert();
        Assert.Null(_backup.Get(PowerModeSetting.SettingId));
        Assert.Empty(_reg.Values);
        Assert.Empty(_pc.AppliedOverlays); // déjà en « Équilibré (recommandé) » : rien à remettre

        // v1.0.2 sur un PC où l'écriture avait marché : mode d'origine lu dans la sauvegarde, remis par l'API.
        var better = new Guid("3af9b8d9-7c97-431d-ad78-34a8bfea439f");
        _backup.RecordOriginal(PowerModeSetting.SettingId, "Mode", PowerModeSetting.LegacyAcOverlayPath.BackupKey,
            BackupValue.Of(RegValue.String(better.ToString())));
        _pc.ActualOverlay = PowerModeSetting.BestPerformance;
        Mode().Revert();
        Assert.Equal(better, _pc.ActualOverlay);
        Assert.Empty(_reg.Values);
    }

    // ---------- Diagnostic ----------

    [Fact]
    public void Diagnostic_portable_sous_Equilibre_simple_information_PC_fixe_orange()
    {
        Unpark.Core.Diagnostics.DiagCheck Plan(string name, bool laptop) => Unpark.Core.Diagnostics.DiagnosticAnalyzer
            .Windows(new Unpark.Core.Diagnostics.WindowsData(name, true, null, null, 3, 2, [], laptop, 0), [])
            .Single(c => c.Title == "Plan d'alimentation");
        // v1.7.0 : le réglage conseillé est Équilibré + « Meilleures performances » sur tous les PC ; plan Unpark : simple information.
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Info, Plan("Utilisation normale", laptop: true).Status);
        Assert.Contains("Meilleures performances", Plan("Utilisation normale", laptop: true).Explanation);
        Assert.DoesNotContain("Unpark Portable", Plan("Utilisation normale", laptop: true).Explanation);
        Assert.Equal(Unpark.Core.Diagnostics.DiagStatus.Info, Plan("Unpark Portable", laptop: true).Status);
    }

    // ---------- Tout annuler ----------

    [Fact]
    public void Tout_annuler_remet_l_etat_d_origine_exact()
    {
        var before = Snapshot();
        var overlayBefore = _pc.ActualOverlay;
        Portable().Apply();
        Cool().Apply();
        Mode().Apply();

        var engine = new SettingsEngine(_ctx, [Performance(), Portable(), Mode(), Cool()], () => DateTime.MinValue);
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));

        Assert.Equal(before, Snapshot());
        Assert.Equal(overlayBefore, _pc.ActualOverlay);
        Assert.Empty(_reg.Values);
        Assert.False(_backup.HasAnyEntry);
    }

    private string Snapshot() =>
        $"actif={_pc.Active};caches={string.Join(",", _pc.Hidden.Order())};" +
        string.Join("|", _pc.Schemes.OrderBy(s => s.Key).Select(s =>
            $"{s.Key}:{s.Value.Name}:" + string.Join(",", s.Value.Values.OrderBy(v => v.Key.Setting).Select(v => $"{v.Key.Setting}={v.Value.Ac}/{v.Value.Dc}"))));
}
