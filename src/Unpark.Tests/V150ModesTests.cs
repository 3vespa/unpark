using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Measurements;
using Unpark.Core.Modes;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Privacy;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>v1.5.0 : catalogue commun des réglages, mode Sain (100 % annulable), mesure avant / après.</summary>
public sealed class V150ModesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public V150ModesTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);

    private sealed class Tasks : IScheduledTaskApi
    {
        public bool? IsEnabled(string path) => true;
        public void SetEnabled(string path, bool enabled) { }
    }

    private sealed class Stub(string id) : ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => "";
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }

    private IReadOnlyList<CatalogEntry> Catalog(bool hags = false)
    {
        var settings = new List<ISetting>
        {
            new Stub(UnparkPowerPlan.SettingId), new Stub("power.portable"), new Stub(CoolModeSetting.SettingId), new Stub(TrueShutdownSetting.SettingId),
            new Stub(GamingSettings.GameModeId), new Stub(GamingSettings.HagsId), new Stub(GamingSettings.MouseId), new Stub(GamingSettings.MemoryIntegrityId),
            new Stub(GamingSettings.AccessibilityShortcutsId), new Stub(NetworkSettings.NicPowerSavingId), new Stub(NetworkSettings.WifiRoamingId),
            new Stub(NetworkSettings.DeliveryOptimizationId), new Stub(GamingSettings.VisualFxId), new Stub("disk.scheduled"), new Stub("dynamic.autostart"),
        };
        settings.AddRange(PrivacySettings.Create(Ctx, PrivacyEnvironment.All, new Tasks()));
        settings.AddRange(WindowsDefaults.Create(Ctx, new FakeServiceConfig()));
        return SettingCatalog.Build(settings, UnparkPowerPlan.SettingId, hags);
    }

    [Fact]
    public void Chaque_reglage_a_un_theme_et_le_mode_Sain_reprend_seulement_le_recommande()
    {
        var all = Catalog();
        var sain = HealthyMode.Select(all).Select(e => e.Setting.Id).ToHashSet();
        Assert.Contains(UnparkPowerPlan.SettingId, sain);
        Assert.Contains(GamingSettings.GameModeId, sain);
        Assert.Contains(GamingSettings.AccessibilityShortcutsId, sain);
        Assert.Contains(NetworkSettings.NicPowerSavingId, sain);
        Assert.Contains("privacy.tasks.telemetry", sain);
        Assert.DoesNotContain("debloat.widgets", sain);         // décoché par défaut dans Unpark : reste un choix de la page Réglages
        Assert.DoesNotContain("power.portable", sain);           // un seul réglage d'alimentation : celui adapté au PC
        Assert.DoesNotContain(TrueShutdownSetting.SettingId, sain);
        Assert.DoesNotContain(GamingSettings.MemoryIntegrityId, sain); // jamais, même marqué recommandé un jour
        Assert.DoesNotContain(GamingSettings.MouseId, sain);
        Assert.DoesNotContain(GamingSettings.HagsId, sain);
        Assert.DoesNotContain("privacy.tasks.appraiser", sain);
        Assert.DoesNotContain("debloat.backgroundapps", sain);
        Assert.DoesNotContain(sain, id => id.StartsWith(WindowsDefaults.IdPrefix)); // services et valeurs par défaut : jamais en un clic
        Assert.Contains(GamingSettings.HagsId, HealthyMode.Select(Catalog(hags: true)).Select(e => e.Setting.Id));

        Assert.DoesNotContain(all, e => e.Setting.Id is GamingSettings.VisualFxId or "disk.scheduled" or "dynamic.autostart"); // gardés pour « Tout annuler » seulement
        Assert.Equal(SettingTheme.Privacy, all.Single(e => e.Setting.Id == NetworkSettings.DeliveryOptimizationId).Theme);
        Assert.DoesNotContain(NetworkSettings.DeliveryOptimizationId, sain);
        Assert.Equal(SettingTheme.MicrosoftApps, all.Single(e => e.Setting.Id == "debloat.widgets").Theme);
        Assert.Equal(SettingTheme.Privacy, all.Single(e => e.Setting.Id == "privacy.advertisingid").Theme);
        Assert.Equal(SettingTheme.Power, all.Single(e => e.Setting.Id == TrueShutdownSetting.SettingId).Theme);
        Assert.Equal(SettingTheme.WindowsServices, all.Single(e => e.Setting.Id == WindowsDefaults.GameBarId).Theme);
    }

    [Fact]
    public void Mode_Sain_100_pourcent_annulable_aucune_desinstallation_ni_nettoyage()
    {
        // Le mode Sain ne passe que par des ISetting du moteur (sauvegarde + relecture) : ni DebloatService, ni CleanupService.
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "OptimizeViewModel.cs"));
        Assert.Contains("HealthyMode.Select", vm);
        Assert.DoesNotContain("S.Debloat.", vm);
        Assert.DoesNotContain("S.Cleanup.", vm);
        Assert.Contains("SafetyFlow.ApplyManyAsync", vm);
    }

    // ---------- Échoué, jamais appliqué ----------

    private sealed class Silent(string id) : ISetting // Windows « accepte » l'écriture mais rien ne change
    {
        public string Id => id;
        public string Name => "Silencieux";
        public string Description => "";
        public bool RequiresRestart => false;
        public bool Works { get; set; }
        private bool _on;
        public bool IsApplied() => _on;
        public void Apply() { if (Works) _on = true; }
        public void Revert() => _on = false;
    }

    [Fact]
    public void Reglage_non_pris_en_compte_affiche_en_echec_jamais_applique()
    {
        var s = new Silent("test.silent");
        var engine = new SettingsEngine(Ctx, [s], () => DateTime.UtcNow);
        var result = engine.Apply(s);
        Assert.False(result.Success);
        Assert.Equal("test.silent", result.SettingId);
        Assert.NotNull(engine.LastFailure("test.silent"));
        var summary = ApplySummary.Of([result, new OperationResult(true, "ok")], skipped: 2);
        Assert.StartsWith("1 réglage(s) appliqué(s) et vérifié(s), 1 en échec (non appliqué(s), rien n'a été modifié), 2 ignoré(s)", summary);
        Assert.Contains("Silencieux", summary);

        s.Works = true;
        Assert.True(engine.Apply(s).Success);
        Assert.Null(engine.LastFailure("test.silent")); // réussi depuis : plus d'échec affiché
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "SettingItemViewModel.cs"));
        Assert.Contains("Échoué : non appliqué", vm);
    }

    // ---------- Mesure ----------

    private sealed class FakeSource(int processes, long used, double cpu, TimeSpan uptime) : ISnapshotSource
    {
        public int ProcessCount() => processes;
        public (long Used, long Total) Memory() => (used, 16L << 30);
        public double CpuPercent(TimeSpan duration, CancellationToken stop) => cpu;
        public TimeSpan Uptime() => uptime;
    }

    [Fact]
    public void Mesure_avant_apres_comparee_et_gardee()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var before = Snapshots.Take(new FakeSource(182, 4200L << 20, 3.4, TimeSpan.FromMinutes(12)), () => now, CancellationToken.None);
        var after = Snapshots.Take(new FakeSource(151, 3700L << 20, 2.1, TimeSpan.FromMinutes(3)), () => now, CancellationToken.None);
        var lines = Snapshots.Compare(before, after);
        Assert.Equal(["-31", "−500 Mo", "−1,3 pt"], lines.Select(l => l.Change));
        Assert.All(lines, l => Assert.True(l.Better));
        Assert.Null(Snapshots.Caveat(before));
        Assert.NotNull(Snapshots.Caveat(after)); // 3 min après le démarrage : comparaison moins fiable
        Assert.Equal(TimeSpan.FromMinutes(2), Snapshots.WaitBeforeMeasure(TimeSpan.FromMinutes(3)));

        var file = Path.Combine(_dir.Path, "mesures.json");
        var store = new MeasurementStore(file, _log);
        store.SetBefore(before, "Windows avant le mode Sain");
        store.SetAfter(after, "Mode Sain");
        var again = new MeasurementStore(file, _log);
        Assert.Equal((before, after, "Mode Sain"), (again.Before, again.After, again.AfterLabel));
        again.SetBefore(after, "Nouvelle référence");
        Assert.Null(again.After); // nouvelle référence : l'ancienne mesure « après » ne compte plus
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
