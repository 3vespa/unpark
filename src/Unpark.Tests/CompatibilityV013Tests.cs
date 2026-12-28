using System.Runtime.CompilerServices;
using Unpark.Core;
using Unpark.Core.Backup;
using Unpark.Core.Debloat;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Unpark.Core.Startup;

namespace Unpark.Tests;

/// <summary>
/// Passage à .NET 10 (v0.14.0) : les fichiers de %AppData%\Unpark écrits par la v0.13.0 (.NET 8) doivent être relus
/// à l'identique. Fixtures/v0.13.0 a été généré par le VRAI code de la v0.13.0 sur le runtime .NET 8 (worktree du tag v0.13.0,
/// réglages appliqués sur faux registre et faux plans), pas reconstitué à la main.
/// </summary>
public class CompatibilityV013Tests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _dir.Dispose();

    private static string Fixture(string name, [CallerFilePath] string file = "") =>
        Path.Combine(Path.GetDirectoryName(file)!, "Fixtures", "v0.13.0", name);

    /// <summary>Copie de travail (les stores réécrivent leur fichier : la fixture ne doit jamais changer).</summary>
    private string Copy(string name)
    {
        var dest = Path.Combine(_dir.Path, name);
        File.Copy(Fixture(name), dest);
        return dest;
    }

    [Fact]
    public void Sauvegarde_Tout_annuler_de_la_v0_13_0_relue_sans_perte()
    {
        var backup = new BackupStore(Copy("backup.json"), _log);
        Assert.Null(backup.LoadWarning);
        Assert.Equal(
            ["gaming.gamemode", "gaming.gamedvr", "gaming.windowedgames", "gaming.hags", "gaming.mouseaccel", "gaming.memoryintegrity",
             "power.portable", "power.cool", "power.mode", "startup:RunUser:Steam"],
            backup.Entries.Select(e => e.SettingId));

        var dvr = new RegPath(RegHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
        Assert.Equal(RegValue.DWord(1), backup.GetOriginal(GamingSettings.GameDvrId, dvr.BackupKey)!.Registry);
        Assert.False(backup.GetOriginal(GamingSettings.GameModeId, new RegPath(RegHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled").BackupKey)!.Exists);
        Assert.Equal(RegValue.String("6"), backup.GetOriginal(GamingSettings.MouseId, new RegPath(RegHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1").BackupKey)!.Registry);
        Assert.Equal(PowerSettings.Balanced.ToString(), backup.GetOriginal("power.portable", "text:power.previousScheme")!.Text);
        Assert.Equal(["gaming.memoryintegrity"], backup.PendingRestarts(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc), backup.RestorePointOfferedUtc);
    }

    [Fact]
    public void Tout_annuler_avec_la_sauvegarde_de_la_v0_13_0_remet_le_PC_d_origine()
    {
        // PC tel que la v0.13.0 l'a laissé : réglages appliqués (sauvegarde jetable), puis sauvegarde réelle de la v0.13.0.
        var reg = new FakeRegistry();
        var ui = new FakeSystemUi(reg);
        var pc = new FakePower { Battery = true };
        var scratch = new SettingContext(reg, new BackupStore(Path.Combine(_dir.Path, "jetable.json"), _log), _log);
        ui.SetMouse(new MouseParams(6, 10, 1));
        reg.Values[MemoryIntegritySetting.EnabledPath] = RegValue.DWord(1);
        reg.Values[new RegPath(RegHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled")] = RegValue.DWord(1);
        reg.Values[new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Steam")] = RegValue.String("steam.exe");
        var original = reg.Values.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var s in GamingSettings.Create(scratch, ui, 26200).Where(s => s.Id != GamingSettings.AccessibilityShortcutsId)) s.Apply(); // absent de la v0.13.0
        new PowerModeSetting(scratch, pc, pc).Apply(); // v0.13.0 : réglait le mode sans changer de plan (avant le plan Portable)
        new UnparkPowerPlan(scratch, pc, pc, PowerSettings.PortableProfile).Apply();
        new CoolModeSetting(scratch, pc, pc).Apply();
        var startupScratch = new StartupService(scratch, new FakeTasks(), new StartupFolders("", ""));
        startupScratch.Toggle(startupScratch.List().Single(), enable: false).Setting.Apply();
        Assert.Equal(PowerSettings.UnparkPortable, pc.Active);

        // « Tout annuler » de la v0.14.0, avec le fichier écrit par la v0.13.0.
        var backup = new BackupStore(Copy("backup.json"), _log);
        var ctx = new SettingContext(reg, backup, _log);
        var startup = new StartupService(ctx, new FakeTasks(), new StartupFolders("", ""));
        var engine = new SettingsEngine(ctx,
            [new UnparkPowerPlan(ctx, pc, pc), new UnparkPowerPlan(ctx, pc, pc, PowerSettings.PortableProfile), new PowerModeSetting(ctx, pc, pc),
             new CoolModeSetting(ctx, pc, pc), .. GamingSettings.Create(ctx, ui, 26200)],
            () => DateTime.MinValue, startup.Resolve);
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));

        Assert.False(backup.HasAnyEntry);
        Assert.Equal(PowerSettings.Balanced, pc.Active);
        Assert.False(pc.Schemes.ContainsKey(PowerSettings.UnparkPortable));
        Assert.Equal(original.OrderBy(kv => kv.Key.ToString()).Select(kv => $"{kv.Key}={kv.Value}"),
                     reg.Values.OrderBy(kv => kv.Key.ToString()).Select(kv => $"{kv.Key}={kv.Value}"));
    }

    [Fact]
    public void Preferences_historique_du_Debloat_et_dernier_diagnostic_relus()
    {
        Assert.False(new PreferencesStore(Copy("preferences.json"), _log).AutoUpdate);

        var history = new RemovedAppsHistory(_log, Copy("debloat.json")).History();
        Assert.Equal(["Microsoft.BingNews", "Clipchamp.Clipchamp"], history.Select(a => a.Name));
        Assert.Equal("ms-windows-store://pdp/?PFN=Microsoft.BingNews_8wekyb3d8bbwe", history[0].StoreUrl);

        var saved = new DiagnosticStore(Copy("diagnostic.json"), _log).Load();
        Assert.NotNull(saved);
        Assert.Equal(new DateTime(2026, 11, 29, 18, 1, 0, DateTimeKind.Utc), saved!.SavedUtc.ToUniversalTime());
        Assert.True(saved.Data.Windows!.RiotVanguard);
        Assert.Equal(@"\\.\DISPLAY1", saved.Data.Displays[0].DeviceName);
        Assert.Contains("Unpark Portable", DiagnosticAnalyzer.Report(saved.Data, DiagnosticAnalyzer.Analyze(saved.Data)));
    }
}
