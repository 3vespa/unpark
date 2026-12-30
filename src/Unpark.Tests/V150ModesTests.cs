using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Privacy;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>v1.5.0 : catalogue commun des réglages, mode Recommandé (100 % annulable), sans mesure avant / après (retirée).</summary>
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
            new Stub(UnparkPowerPlan.SettingId), new Stub("power.portable"), new Stub(PowerModeSetting.SettingId), new Stub(CoolModeSetting.SettingId), new Stub(TrueShutdownSetting.SettingId),
            new Stub(GamingSettings.GameModeId), new Stub(GamingSettings.HagsId), new Stub(GamingSettings.MouseId), new Stub(GamingSettings.MemoryIntegrityId),
            new Stub(GamingSettings.AccessibilityShortcutsId), new Stub(NetworkSettings.NicPowerSavingId), new Stub(NetworkSettings.WifiRoamingId),
            new Stub(NetworkSettings.DeliveryOptimizationId), new Stub(GamingSettings.VisualFxId), new Stub("disk.scheduled"), new Stub("dynamic.autostart"),
        };
        settings.AddRange(PrivacySettings.Create(Ctx, PrivacyEnvironment.All, new Tasks()));
        settings.AddRange(WindowsDefaults.Create(Ctx, new FakeServiceConfig()));
        return SettingCatalog.Build(settings, PowerModeSetting.SettingId, hags);
    }

    [Fact]
    public void Chaque_reglage_a_un_theme_et_le_mode_Sain_reprend_seulement_le_recommande()
    {
        var all = Catalog();
        var sain = HealthyMode.Select(all).Select(e => e.Setting.Id).ToHashSet();
        Assert.Contains(PowerModeSetting.SettingId, sain);       // v1.7.0 : plan Équilibré + « Meilleures performances »
        Assert.DoesNotContain(all, e => e.Setting.Id is UnparkPowerPlan.SettingId or "power.portable"); // anciens plans : seulement pour annuler
        Assert.Contains(GamingSettings.GameModeId, sain);
        Assert.Contains(GamingSettings.AccessibilityShortcutsId, sain);
        // v1.7.0 : retirés (aucun gain mesurable, effet non prouvé), gardés seulement pour annuler.
        Assert.DoesNotContain(NetworkSettings.NicPowerSavingId, sain);
        Assert.DoesNotContain("privacy.tasks.telemetry", sain);
        Assert.DoesNotContain(all, e => SettingCatalog.IsRetired(e.Setting.Id));
        Assert.DoesNotContain("debloat.widgets", sain);         // décoché par défaut dans Unpark : reste un choix de la page Réglages
        Assert.DoesNotContain("power.portable", sain);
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
        // Le mode Recommandé ne passe que par des ISetting du moteur (sauvegarde + relecture) : ni DebloatService, ni CleanupService.
        // v1.8.0 : le mode Recommandé est le bouton « Tout corriger » de Mon PC (HealthyMode.FixAll = Select sans confidentialité ni applis).
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "MyPcViewModel.cs"))
                 + File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "MyPcScan.cs"));
        Assert.Contains("HealthyMode.FixAll", vm);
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
        Assert.StartsWith("1 réglage(s) appliqué(s) et vérifié(s), 1 en échec (non appliqué(s), rien n'a été modifié), 2 non appliqué(s) car écarté(s)", summary);
        Assert.Contains("Silencieux", summary);

        s.Works = true;
        Assert.True(engine.Apply(s).Success);
        Assert.Null(engine.LastFailure("test.silent")); // réussi depuis : plus d'échec affiché
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "SettingItemViewModel.cs"));
        Assert.Contains("Échoué : non appliqué", vm);
    }

    // ---------- Mesure avant / après : retirée ----------

    /// <summary>La mesure avant / après est retirée (page Optimiser, fenêtres, code) : ni pour le mode Recommandé, ni pour le Maximal.</summary>
    [Fact]
    public void Mesure_avant_apres_retiree()
    {
        Assert.False(Directory.Exists(Path.Combine(Src(), "Unpark.Core", "Measurements")));
        var optimize = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "MyPcViewModel.cs"))
                     + File.ReadAllText(Path.Combine(Src(), "Unpark", "Views", "MyPcView.xaml"));
        foreach (var gone in new[] { "Measure", "Snapshot", "Mesurer après", "Mesure de référence", "Gain mesuré" })
            Assert.DoesNotContain(gone, optimize);
        foreach (var f in Directory.EnumerateFiles(Src(), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains("/obj/") && !f.Contains("/bin/") && !f.EndsWith("V150ModesTests.cs")))
            Assert.DoesNotMatch(@"MeasurementStore|ISnapshotSource|Unpark\.Core\.Measurements|MeasurementsFile", File.ReadAllText(f));
    }

    /// <summary>
    /// Réglages : un clic sur « Réglages » dans le menu, même quand un thème est ouvert, revient à toutes les catégories ; en quittant la page
    /// puis en y revenant aussi. (Interface WPF, non exécutable sous Linux : vérifié dans les sources.)
    /// </summary>
    [Fact]
    public void Reglages_revient_toujours_a_toutes_les_categories()
    {
        var tweaks = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "TweaksViewModel.cs"));
        Assert.Contains("public override void OnNavigatedTo() => Back();", tweaks);
        Assert.Matches(@"private void Back\(\)\s*\{\s*Query = """";\s*OpenCard = null;", tweaks);
        var main = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "MainViewModel.cs"));
        Assert.Matches(@"OnSelectedPageChanged\(LazyPage<PageViewModel> value\)\s*\{\s*CurrentPage = value.Value;\s*CurrentPage.OnNavigatedTo\(\);", main);
        Assert.Contains("public void ReselectCurrentPage() => CurrentPage.OnNavigatedTo();", main);
        Assert.Contains(@"PreviewMouseLeftButtonUp=""OnNavClicked""", File.ReadAllText(Path.Combine(Src(), "Unpark", "MainWindow.xaml")));
        var window = File.ReadAllText(Path.Combine(Src(), "Unpark", "MainWindow.xaml.cs"));
        Assert.Contains("ReferenceEquals(page, vm.SelectedPage)) vm.ReselectCurrentPage();", window);
        // « Corriger » du Diagnostic : la page s'ouvre (retour aux catégories), puis la carte demandée.
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Matches(@"Navigate\(typeof\(ViewModels.TweaksViewModel\)\);\s*OpenTweaksRequested\?.Invoke\(cardKey\);", services);
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
