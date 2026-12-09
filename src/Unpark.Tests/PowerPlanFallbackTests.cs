using Unpark.Core.Backup;
using Unpark.Core.Power;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>
/// v1.4.4 : portable dont le constructeur a remplacé les plans de Windows par le sien (« EXM ») : Équilibré et Performances élevées
/// absents. Avant, la création du plan échouait, et sur batterie les valeurs d'Équilibré étaient introuvables.
/// </summary>
public class PowerPlanFallbackTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    private readonly BackupStore _backup;
    private readonly SettingContext _ctx;
    private static readonly Guid Exm = new("7a6d3c51-0000-4000-8000-00000000e0e0");

    public PowerPlanFallbackTests()
    {
        _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
        _ctx = new SettingContext(_reg, _backup, _log);
        _pc.Schemes.Remove(PowerSettings.Balanced);
        _pc.Schemes.Remove(PowerSettings.HighPerformance);
        _pc.CannotDuplicate.Add(PowerSettings.Ultimate);
        _pc.Schemes[Exm] = _pc.MakeScheme("EXM", ac: 33, dc: 22);
        _pc.Active = Exm;
        _pc.Battery = true;
    }

    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_cree_a_partir_du_plan_du_constructeur_valeurs_EXM_sur_batterie_puis_retour_a_EXM(bool portable)
    {
        var profile = portable ? PowerSettings.PortableProfile : PowerSettings.PerformanceProfile;
        var plan = new UnparkPowerPlan(_ctx, _pc, _pc, profile);
        var u = profile.Scheme;

        plan.Apply();
        Assert.Contains($"/duplicatescheme {Exm} {u}", _pc.Commands);
        Assert.Equal(u, _pc.Active);
        Assert.True(plan.IsApplied());
        // Sur batterie : les valeurs du plan du constructeur, puisqu'Équilibré n'existe pas.
        Assert.All(profile.Settings.Where(d => _pc.ReadDc(u, d.SubGroup, d.Setting) is not null),
            d => Assert.Equal(22u, _pc.ReadDc(u, d.SubGroup, d.Setting)));
        Assert.Contains(_log.Lines, l => l.Contains("plan Équilibré absent") && l.Contains("« EXM »"));

        plan.Revert();
        Assert.Equal(Exm, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(u));
        Assert.Empty(_backup.Entries);
    }

    [Fact]
    public void Ancien_plan_supprime_et_pas_d_Equilibre_retour_a_un_autre_plan_du_PC()
    {
        var plan = new UnparkPowerPlan(_ctx, _pc, _pc);
        plan.Apply();
        var other = Guid.NewGuid();
        _pc.Schemes[other] = _pc.MakeScheme("Silencieux", 1, 1);
        _pc.Schemes.Remove(Exm); // l'utilisateur a supprimé le plan EXM entre-temps
        plan.Revert();
        Assert.Equal(other, _pc.Active);
        Assert.False(_pc.Schemes.ContainsKey(PowerSettings.Unpark));
    }

    [Fact]
    public void PC_normal_inchange_Equilibre_reste_la_reference_sur_batterie()
    {
        var pc = new FakePower { Battery = true };
        var plan = new UnparkPowerPlan(_ctx, pc, pc);
        plan.Apply();
        Assert.StartsWith($"/duplicatescheme {PowerSettings.HighPerformance}", pc.Commands.First(c => c.StartsWith("/duplicatescheme")));
        Assert.All(PowerSettings.PerformanceProfile.Settings.Where(d => pc.ReadDc(PowerSettings.Unpark, d.SubGroup, d.Setting) is not null),
            d => Assert.Equal(5u, pc.ReadDc(PowerSettings.Unpark, d.SubGroup, d.Setting))); // valeurs d'Équilibré
    }
}
