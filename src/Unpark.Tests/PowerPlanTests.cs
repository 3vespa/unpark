using Unpark.Core.Backup;
using Unpark.Core.Power;
using Unpark.Core.Settings;

namespace Unpark.Tests;

public class PowerPlanTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    private BackupStore _backup;

    public PowerPlanTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();

    private UnparkPowerPlan Plan() => new(new SettingContext(_reg, _backup, _log), _pc, _pc);
    private static Guid U => PowerSettings.Unpark;
    private static readonly PowerSettingDef MinCores = PowerSettings.All.First(d => d.Alias == "CPMINCORES");
    private static readonly PowerSettingDef Standby = PowerSettings.All.First(d => d.Alias == "STANDBYIDLE");

    [Fact]
    public void Installe_depuis_Performances_elevees_comme_Bitsum_regle_et_active()
    {
        var plan = Plan();
        plan.Apply();

        Assert.Equal(U, _pc.Active);
        Assert.Equal("Unpark Performance", _pc.Schemes[U].Name);
        Assert.Contains(_pc.Commands, c => c.StartsWith($"/duplicatescheme {PowerSettings.HighPerformance} {U}"));
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith($"/duplicatescheme {PowerSettings.Ultimate}"));
        foreach (var d in PowerSettings.All)
            Assert.Equal(d.Value, _pc.ReadAc(U, d.SubGroup, d.Setting));
        Assert.True(plan.IsApplied());
        // Alias powercfg utilisés quand ils existent.
        Assert.Contains($"/setacvalueindex {U} SUB_PROCESSOR CPMINCORES 100", _pc.Commands);
        Assert.Contains("-attributes SUB_PROCESSOR CPMINCORES -ATTRIB_HIDE", _pc.Commands);
    }

    [Fact]
    public void Sans_Performances_elevees_utilise_Performances_optimales_puis_Equilibre()
    {
        _pc.CannotDuplicate.Add(PowerSettings.HighPerformance);
        Plan().Apply();
        Assert.Contains($"/duplicatescheme {PowerSettings.Ultimate} {U}", _pc.Commands);
        Assert.Equal(U, _pc.Active);

        var pc2 = new FakePower();
        pc2.CannotDuplicate.Add(PowerSettings.Ultimate);
        pc2.CannotDuplicate.Add(PowerSettings.HighPerformance);
        new UnparkPowerPlan(new SettingContext(_reg, new BackupStore(Path.Combine(_dir.Path, "b2.json"), _log), _log), pc2, pc2).Apply();
        Assert.Equal(U, pc2.Active);
        Assert.Equal(100u, pc2.ReadAc(U, MinCores.SubGroup, MinCores.Setting));
    }

    [Fact]
    public void Supprimer_revient_a_l_ancien_plan_supprime_Unpark_et_recache()
    {
        _pc.Active = PowerSettings.HighPerformance;
        var plan = Plan();
        plan.Apply();
        Assert.DoesNotContain(MinCores.Setting, _pc.Hidden);

        plan.Revert();
        Assert.Equal(PowerSettings.HighPerformance, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(U));
        Assert.Contains(MinCores.Setting, _pc.Hidden);
        Assert.False(_backup.HasAnyEntry);
    }

    [Fact]
    public void Revenir_a_l_ancien_plan_garde_Unpark_installe_et_la_sauvegarde()
    {
        var plan = Plan();
        plan.Apply();
        plan.SwitchToPrevious();
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.True(plan.IsInstalled());
        Assert.False(plan.IsApplied());

        // Réactivation puis suppression : l'ancien plan mémorisé reste celui d'avant Unpark.
        plan.Apply();
        Assert.Equal(U, _pc.Active);
        plan.Revert();
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
    }

    [Fact]
    public void Portable_valeurs_agressives_sur_secteur_seulement()
    {
        _pc.Battery = true;
        _pc.Schemes[PowerSettings.Balanced].Values[(Standby.SubGroup, Standby.Setting)] = (900, 600);
        Plan().Apply();
        Assert.Equal(0u, _pc.ReadAc(U, Standby.SubGroup, Standby.Setting));     // secteur : jamais
        Assert.Equal(600u, _pc.ReadDc(U, Standby.SubGroup, Standby.Setting));   // batterie : comme Équilibré
    }

    [Fact]
    public void Variantes_coeurs_efficaces_ignorees_si_absentes()
    {
        var pc = new FakePower();
        var optional = PowerSettings.All.Where(d => d.Optional).ToList();
        foreach (var d in optional) pc.MissingSettings.Add(d.Setting);
        pc.Schemes[PowerSettings.HighPerformance] = pc.MakeScheme("Performances élevées", 50, 50);
        var plan = new UnparkPowerPlan(new SettingContext(_reg, _backup, _log), pc, pc);
        plan.Apply();
        Assert.Equal(U, pc.Active);
        Assert.DoesNotContain(pc.Commands, c => optional.Any(d => c.Contains(d.Setting.ToString())));
        Assert.True(plan.IsApplied());
        Assert.DoesNotContain(plan.GetStatus().Settings, s => s.Def.Optional);
    }

    [Fact]
    public void Ancien_plan_supprime_entre_temps_retour_sur_Equilibre()
    {
        _pc.Schemes[new Guid("11111111-2222-3333-4444-555555555555")] = _pc.MakeScheme("Mon plan", 1, 1);
        _pc.Active = new Guid("11111111-2222-3333-4444-555555555555");
        var plan = Plan();
        plan.Apply();
        _pc.Schemes.Remove(new Guid("11111111-2222-3333-4444-555555555555"));
        plan.Revert();
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(U));
    }

    [Fact]
    public void Echec_en_cours_remet_tout_comme_avant_via_le_moteur()
    {
        _pc.Active = PowerSettings.HighPerformance;
        _pc.MissingSettings.Clear();
        var failing = new FailingSetactive(_pc);
        var plan = new UnparkPowerPlan(new SettingContext(_reg, _backup, _log), _pc, failing);
        var engine = new SettingsEngine(new SettingContext(_reg, _backup, _log), [plan], () => DateTime.MinValue);
        var result = engine.Apply(plan);
        Assert.False(result.Success);
        Assert.Equal(PowerSettings.HighPerformance, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(U));
        Assert.Contains(MinCores.Setting, _pc.Hidden);
        Assert.False(_backup.HasAnyEntry);
    }

    /// <summary>powercfg qui refuse d'activer le plan Unpark (simule une erreur Windows en fin d'installation).</summary>
    private sealed class FailingSetactive(FakePower inner) : Unpark.Core.Commands.ICommandRunner
    {
        public Unpark.Core.Commands.CommandResult Run(string program, string arguments) =>
            arguments == $"/setactive {PowerSettings.Unpark}" ? new(1, "", "refusé (simulé)") : inner.Run(program, arguments);
    }
}

public class PowerFormatTests
{
    [Fact]
    public void Valeurs_lisibles_en_francais()
    {
        var all = PowerSettings.All;
        Assert.Equal("100 %", all.First(d => d.Alias == "CPMINCORES").Format(100));
        Assert.Equal("Agressif", all.First(d => d.Alias == "PERFBOOSTMODE").Format(2));
        Assert.Equal("Jamais", all.First(d => d.Alias == "STANDBYIDLE").Format(0));
        Assert.Equal("20 min", all.First(d => d.Alias == "DISKIDLE").Format(1200));
        Assert.Equal("Économies maximales", all.First(d => d.Alias == "ASPM").Format(2));
        PowerSettingDef ById(string guid) => all.First(d => d.Setting == new Guid(guid));
        Assert.Equal("1 intervalle", PowerSettings.Every.First(d => d.Setting == new Guid("2ddd5a84-5a71-437e-912a-db0b8c788732")).Format(1)); // plan Portable
        Assert.Equal("20 intervalles", PowerSettings.Every.First(d => d.Setting == new Guid("2ddd5a84-5a71-437e-912a-db0b8c788732")).Format(20));
        Assert.Equal("15 ms", ById("4d2b0152-7d5c-498b-88e2-34345392a2c5").Format(15));
        Assert.Equal("Activée", ById("5d76a2ca-e8c0-402f-a133-2158492d58ad").Format(0));
        Assert.Equal("Performances maximales", ById("12bbebe6-58d6-4636-95bb-3217ef867c1a").Format(0));
        Assert.Equal("Activée", ById("48e6b7a6-50f5-4782-a5d4-53bb8f07e226").Format(1));
        // Le texte affiché dans la page correspond à la valeur réglée.
        foreach (var d in all) Assert.Equal(d.ValueText, d.Format(d.Value));
        Assert.Equal("—", all[0].Format(null));
    }
}

/// <summary>
/// Référence : plan « Bitsum Highest Performance » de ParkControl (export powercfg /query, valeurs sur secteur).
/// Gardée ici pour que l'alignement reste vérifié sans le fichier d'export.
/// </summary>
public class BitsumAlignmentTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    public void Dispose() => _dir.Dispose();

    private static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");

    /// <summary>
    /// Réglages de performance de Bitsum gardés par Unpark : (sous-groupe, réglage) → valeur sur secteur.
    /// v1.5.0 : sans les cinq réglages fins du stationnement (aucun effet avec 100 % de cœurs actifs minimum).
    /// </summary>
    public static readonly TheoryData<string, string, uint, string> Bitsum = new()
    {
        { "54533251-82be-4824-96c1-47b60b740d00", "0cc5b647-c1df-4637-891a-dec35c318583", 100, "CPMINCORES" },
        { "54533251-82be-4824-96c1-47b60b740d00", "0cc5b647-c1df-4637-891a-dec35c318584", 100, "CPMINCORES1" },
        { "54533251-82be-4824-96c1-47b60b740d00", "ea062031-0e34-4ff1-9b6d-eb1059334028", 100, "CPMAXCORES" },
        { "54533251-82be-4824-96c1-47b60b740d00", "4d2b0152-7d5c-498b-88e2-34345392a2c5", 15, "PERFCHECK" },
        { "54533251-82be-4824-96c1-47b60b740d00", "5d76a2ca-e8c0-402f-a133-2158492d58ad", 0, "IDLEDISABLE" },
        { "54533251-82be-4824-96c1-47b60b740d00", "893dee8e-2bef-41e0-89c6-b55d0929964c", 100, "PROCTHROTTLEMIN" },
        { "54533251-82be-4824-96c1-47b60b740d00", "893dee8e-2bef-41e0-89c6-b55d0929964d", 100, "PROCTHROTTLEMIN1" },
        { "54533251-82be-4824-96c1-47b60b740d00", "bc5038f7-23e0-4960-96da-33abaf5935ec", 100, "PROCTHROTTLEMAX" },
        { "54533251-82be-4824-96c1-47b60b740d00", "bc5038f7-23e0-4960-96da-33abaf5935ed", 100, "PROCTHROTTLEMAX1" },
        { "54533251-82be-4824-96c1-47b60b740d00", "be337238-0d82-4146-a960-4f3749d470c7", 2, "PERFBOOSTMODE" },
        { "0012ee47-9041-4b5d-9b77-535fba8b1442", "6738e2c4-e8a5-4a42-b16a-e040e769756e", 0, "DISKIDLE" },
        { "501a4d13-42af-4429-9fd1-a8139f2c5b1e", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, "ASPM" },
        { "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 1, "Suspension sélective USB" },
        { "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, "Wi-Fi" },
        { "238c9fa8-0aad-41ed-83f4-97be242c8f20", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", 0, "STANDBYIDLE" },
    };

    private UnparkPowerPlan Plan(FakePower pc) =>
        new(new SettingContext(new FakeRegistry(), new BackupStore(Path.Combine(_dir.Path, Guid.NewGuid() + ".json"), _log), _log), pc, pc);

    [Theory]
    [MemberData(nameof(Bitsum))]
    public void Valeur_sur_secteur_identique_a_Bitsum(string sub, string setting, uint value, string name)
    {
        var def = PowerSettings.All.SingleOrDefault(d => d.Setting == new Guid(setting));
        Assert.True(def is not null, $"{name} absent du plan Unpark");
        Assert.Equal(new Guid(sub), def!.SubGroup);
        Assert.Equal(value, def.Value);

        Plan(_pc).Apply();
        Assert.Equal(value, _pc.ReadAc(PowerSettings.Unpark, def.SubGroup, def.Setting));
    }

    [Fact]
    public void Reglages_fins_du_stationnement_retires_car_sans_effet_avec_100_pourcent_de_coeurs()
    {
        string[] parking = ["2430ab6f-a520-44a2-9601-f7f23b5134b1", "2ddd5a84-5a71-437e-912a-db0b8c788732", "dfd10d17-d5eb-45dd-877a-9a34ddd15c82",
                            "c7be0679-2817-4d69-9d02-519a537ed0c6", "71021b41-c749-4d21-be74-a00f335d582b"];
        Assert.DoesNotContain(PowerSettings.All, d => parking.Contains(d.Setting.ToString()));
        Assert.Equal(100u, PowerSettings.All.Single(d => d.Alias == "CPMINCORES").Value); // c'est ce qui les rend inutiles
        Assert.Contains(PowerSettings.Portable, d => d.Setting == new Guid(parking[1])); // Portable (50 %) garde son délai de réveil
    }

    [Fact]
    public void Exactement_les_reglages_de_performance_de_Bitsum_rien_de_plus()
    {
        var expected = Bitsum.Select(row => new Guid((string)row[1])).ToHashSet();
        Assert.Equal(expected.OrderBy(g => g), PowerSettings.All.Select(d => d.Setting).OrderBy(g => g));
    }

    [Fact]
    public void Affichage_luminosite_multimedia_fond_ecran_et_batterie_jamais_touches()
    {
        string[] untouched =
        [
            "7516b95f-f776-4464-8c53-06167f40cc99", // Affichage (extinction, luminosité, luminosité adaptative)
            "9596fb26-9850-41fd-ac3e-f7c3c00afd4b", // Multimédia
            "0d7dbae2-4294-402a-ba8e-26777e8488cd", // Fond d'écran (diaporama)
            "e73a048d-bf27-4f12-9731-8b2076e8891f", // Batterie
            "4f971e89-eebd-4455-a8de-9e59040e7347", // Boutons d'alimentation
        ];
        Assert.DoesNotContain(PowerSettings.All, d => untouched.Contains(d.SubGroup.ToString()));
        Plan(_pc).Apply();
        Assert.DoesNotContain(_pc.Commands, c => untouched.Any(c.Contains) ||
            c.Contains("SUB_VIDEO") || c.Contains("SUB_BATTERY") || c.Contains("VIDEONORMALLEVEL") || c.Contains("VIDEOIDLE"));
    }

    [Fact]
    public void Etats_de_repos_du_processeur_jamais_desactives()
    {
        // IDLEDISABLE = 1 empêcherait le processeur de se reposer (chauffe, consommation) : Unpark garde 0, comme Bitsum.
        Assert.Equal(0u, PowerSettings.All.Single(d => d.Setting == new Guid("5d76a2ca-e8c0-402f-a133-2158492d58ad")).Value);
    }

    [Fact]
    public void Portable_sur_batterie_valeurs_Equilibre_pour_tous_les_reglages()
    {
        _pc.Battery = true;
        foreach (var d in PowerSettings.All)
            _pc.Schemes[PowerSettings.Balanced].Values[(d.SubGroup, d.Setting)] = (d.Value + 1, 3);
        Plan(_pc).Apply();
        foreach (var d in PowerSettings.All)
        {
            Assert.Equal(d.Value, _pc.ReadAc(PowerSettings.Unpark, d.SubGroup, d.Setting)); // secteur : Bitsum
            Assert.Equal(3u, _pc.ReadDc(PowerSettings.Unpark, d.SubGroup, d.Setting));       // batterie : Équilibré
        }
    }

    [Fact]
    public void PC_fixe_meme_valeur_sur_batterie_que_sur_secteur()
    {
        Plan(_pc).Apply();
        foreach (var d in PowerSettings.All)
            Assert.Equal(d.Value, _pc.ReadDc(PowerSettings.Unpark, d.SubGroup, d.Setting));
    }

    [Fact]
    public void Reglages_fins_du_stationnement_regles_sans_etre_rendus_visibles()
    {
        var fine = PowerSettings.All.Where(d => d.SubGroup == SubProcessor && !d.HiddenByDefault).Select(d => d.Setting).ToList();
        foreach (var g in fine) _pc.Hidden.Add(g);   // cachés par Windows
        Plan(_pc).Apply();
        Assert.All(fine, g => Assert.Contains(g, _pc.Hidden));
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("-attributes") && fine.Any(g => c.Contains(g.ToString())));
    }

    [Fact]
    public void Nom_et_identifiant_propres_a_Unpark_jamais_ceux_de_Bitsum()
    {
        Plan(_pc).Apply();
        Assert.Equal("Unpark Performance", _pc.Schemes[PowerSettings.Unpark].Name);
        Assert.NotEqual(new Guid("b91cfc59-909e-4173-b061-c663ba2851e0"), PowerSettings.Unpark);
        Assert.DoesNotContain(_pc.Commands, c => c.Contains("b91cfc59", StringComparison.OrdinalIgnoreCase) || c.Contains("Bitsum"));
    }

    [Fact]
    public void Plan_deja_installe_par_une_ancienne_version_mis_a_jour_en_reappliquant()
    {
        var plan = Plan(_pc);
        plan.Apply();
        var usb = PowerSettings.All.Single(d => d.Setting == new Guid("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"));
        _pc.Schemes[PowerSettings.Unpark].Values[(usb.SubGroup, usb.Setting)] = (0, 0);   // valeur de la v0.10.0
        Assert.False(plan.IsApplied());                                                   // la page propose de ré-appliquer
        plan.Apply();
        Assert.True(plan.IsApplied());
        Assert.Equal(1u, _pc.ReadAc(PowerSettings.Unpark, usb.SubGroup, usb.Setting));
    }
}
