using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Power;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>
/// Cas réel (v1.0.1) : PC fixe en veille moderne, un seul plan (Équilibré), « Windows a refusé de copier les plans existants ».
/// Causes : la veille moderne n'était vérifiée que sur les portables (le PC fixe partait sur Unpark Performance), Équilibré
/// était copié en dernier, et la réussite était vérifiée dans la liste des plans, que Windows filtre en veille moderne.
/// </summary>
public class ModernStandbyTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    private readonly BackupStore _backup;
    private readonly SettingContext _ctx;
    private static Guid U => PowerSettings.Unpark;

    public ModernStandbyTests()
    {
        _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
        _ctx = new SettingContext(_reg, _backup, _log);
        // Le PC du cas réel : veille moderne, seul Équilibré existe, Performances optimales refusé, liste filtrée.
        _pc.ModernStandby = true;
        _pc.Schemes.Remove(PowerSettings.HighPerformance);
        _pc.CannotDuplicate.Add(PowerSettings.Ultimate);
        _pc.ListOnlyBalanced = true;
        _pc.Chassis.Add(3); // boîtier de PC fixe
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void PC_fixe_en_veille_moderne_mode_d_alimentation_et_pas_de_plan()
    {
        var form = DeviceDetection.Read(_pc, _reg, []);
        Assert.False(form.IsLaptop);
        Assert.True(form.ModernStandby);
        Assert.Equal(PowerChoice.PowerMode, form.Choice);
        // Sans veille moderne, rien ne change pour un PC fixe.
        _pc.ModernStandby = false;
        Assert.Equal(PowerChoice.Performance, DeviceDetection.Read(_pc, _reg, []).Choice);
    }

    [Fact]
    public void Plan_cree_quand_meme_si_demande_Equilibre_copie_en_premier_et_plan_retrouve_malgre_la_liste_filtree()
    {
        var plan = new UnparkPowerPlan(_ctx, _pc, _pc);
        plan.Apply(); // échouait en v1.0.1 avec « Windows a refusé de copier les plans existants »
        Assert.StartsWith($"/duplicatescheme {PowerSettings.Balanced} {U}", _pc.Commands.First(c => c.StartsWith("/duplicatescheme")));
        Assert.Single(_pc.Commands, c => c.StartsWith("/duplicatescheme")); // une seule copie
        Assert.True(plan.IsInstalled());
        Assert.Equal(U, _pc.Active);
    }

    [Fact]
    public void Refus_de_Windows_message_clair_avec_la_reponse_de_powercfg_et_le_mode_d_alimentation()
    {
        _pc.CannotDuplicate.Add(PowerSettings.Balanced);
        var e = Assert.Throws<InvalidOperationException>(new UnparkPowerPlan(_ctx, _pc, _pc).Apply);
        Assert.Contains("Windows a refusé de créer le plan Unpark Performance", e.Message);
        Assert.Contains("Paramètre non valide (simulé)", e.Message); // réponse de powercfg reprise
        Assert.Contains("veille moderne", e.Message);
        Assert.Contains("Meilleures performances", e.Message);
    }

    [Fact]
    public void Plan_cache_laisse_par_une_ancienne_tentative_supprime_par_Tout_annuler()
    {
        // Ancienne version : copie réussie mais crue ratée (plan caché de la liste), sauvegarde « le plan n'existait pas ».
        _backup.RecordOriginal("power.unpark", "Plan", "text:power.previousScheme", BackupValue.OfText(PowerSettings.Balanced.ToString()));
        _backup.RecordOriginal("power.unpark", "Plan", "text:power.unparkExisted", BackupValue.OfText("non"));
        _pc.Run("powercfg.exe", $"/duplicatescheme {PowerSettings.Balanced} {U}");
        Assert.DoesNotContain(U, _pc.ListSchemes());

        new UnparkPowerPlan(_ctx, _pc, _pc).Revert();
        Assert.False(_pc.Schemes.ContainsKey(U));
        Assert.Null(_backup.Get("power.unpark"));
    }

    [Fact]
    public void Diagnostic_statut_veille_moderne_et_plan_Equilibre_en_simple_information()
    {
        DiagCheck Line(string title, bool? ms, bool laptop = false) => DiagnosticAnalyzer
            .Windows(new WindowsData("Utilisation normale", true, null, null, 3, 2, [], laptop, 0, ModernStandby: ms), [])
            .Single(c => c.Title == title);
        var ms = Line("Veille moderne (S0 faible consommation)", true);
        Assert.Equal("Oui", ms.Value);
        Assert.Contains("Meilleures performances", ms.Explanation);
        Assert.Equal(DiagFix.PowerPlan, ms.Fix);
        Assert.Equal("Non (veille classique)", Line("Veille moderne (S0 faible consommation)", false).Value);
        Assert.Equal(DiagStatus.Info, Line("Plan d'alimentation", true).Status);     // PC fixe en veille moderne : plus d'orange
        Assert.Equal(DiagStatus.Orange, Line("Plan d'alimentation", false).Status);  // PC fixe classique : inchangé
        // Lecture impossible : pas de ligne (rien d'inventé).
        Assert.DoesNotContain(DiagnosticAnalyzer.Windows(new WindowsData("x", true, null, null, 3, 2, [], false, 0), []),
            c => c.Title.StartsWith("Veille moderne"));
    }

    private static string Src(string rel, [CallerFilePath] string file = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "..", rel));

    [Fact]
    public void Mode_d_alimentation_jamais_d_ecriture_dans_le_registre_et_API_appelee_avec_le_GUID_par_valeur()
    {
        var laptop = Src(Path.Combine("Unpark.Core", "Power", "LaptopPower.cs"));
        var cls = laptop[laptop.IndexOf("public sealed class PowerModeSetting", StringComparison.Ordinal)..laptop.IndexOf("public sealed class CoolModeSetting", StringComparison.Ordinal)];
        Assert.DoesNotContain("Registry.Set", cls);
        Assert.DoesNotContain("Registry.Delete", cls);
        Assert.DoesNotContain("RevertFromBackup", cls); // remettrait la valeur du registre de la v1.0.2
        var api = Src(Path.Combine("Unpark.Core", "Power", "WindowsPowerApi.cs"));
        Assert.Contains("PowerSetActiveOverlayScheme(Guid overlaySchemeGuid)", api);
        Assert.Contains("PowerGetActualOverlayScheme(out Guid actualOverlayGuid)", api);
        Assert.DoesNotContain("PowerSetActiveOverlayScheme(ref Guid", api);
        // Mode portable : le plan Unpark Portable et le Mode frais passent par powercfg, jamais par cette clé.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(laptop, "\"[^\"\\r\\n]*PowerSchemes\"")); // une seule chaîne : la clé de relecture v1.0.2
    }
}
