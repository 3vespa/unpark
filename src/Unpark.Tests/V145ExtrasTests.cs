using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Registry;
using Unpark.Core.RestorePoints;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>
/// v1.4.5 (suite) : raccourcis d'accessibilité, précision du pointeur, boutons du Diagnostic (Game Bar, Optimisation de la
/// distribution sur « PC sur Internet ») et point de restauration proposé seulement si la protection du système est active.
/// </summary>
public sealed class V145ExtrasTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;
    private readonly FakeSystemUi _ui;

    public V145ExtrasTests()
    {
        _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
        _ui = new FakeSystemUi(_reg);
    }
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);
    private static RegPath Flags(string key) => new(RegHive.CurrentUser, $@"Control Panel\Accessibility\{key}", "Flags");

    // ---------- Raccourcis d'accessibilité ----------

    [Fact]
    public void Raccourcis_coupes_fonctions_gardees_puis_Tout_annuler_remet_les_valeurs_de_Windows()
    {
        // Windows neuf : 510 / 126 / 62 dans le profil et dans la session.
        _reg.Set(Flags("StickyKeys"), RegValue.String("510"));
        _reg.Set(Flags("Keyboard Response"), RegValue.String("126"));
        _reg.Set(Flags("ToggleKeys"), RegValue.String("62"));
        var before = _reg.Values.ToDictionary(kv => kv.Key, kv => kv.Value);
        var setting = new AccessibilityShortcutsSetting(Ctx, _ui);
        Assert.False(setting.IsApplied());

        var engine = new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow);
        Assert.True(engine.Apply(setting).Success);
        Assert.Equal(["506", "122", "58"], new[] { "StickyKeys", "Keyboard Response", "ToggleKeys" }.Select(k => _reg.Get(Flags(k))!.Text));
        Assert.Equal([506u, 122u, 58u], new[] { AccessFeature.StickyKeys, AccessFeature.FilterKeys, AccessFeature.ToggleKeys }.Select(f => _ui.Access[f]));

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success));
        Assert.Equal(before.OrderBy(k => k.Key.ToString()), _reg.Values.OrderBy(k => k.Key.ToString()));
        Assert.Equal([510u, 126u, 62u], new[] { AccessFeature.StickyKeys, AccessFeature.FilterKeys, AccessFeature.ToggleKeys }.Select(f => _ui.Access[f]));
    }

    [Fact]
    public void Seul_l_indicateur_du_raccourci_change_et_valeur_absente_redevient_absente()
    {
        _reg.Set(Flags("StickyKeys"), RegValue.String("511")); // touches rémanentes activées par l'utilisateur : gardées
        var setting = new AccessibilityShortcutsSetting(Ctx, _ui);
        var engine = new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow);
        Assert.True(engine.Apply(setting).Success);
        Assert.Equal("507", _reg.Get(Flags("StickyKeys"))!.Text); // 511 sans 0x4 : la fonction reste activée
        Assert.Equal("122", _reg.Get(Flags("Keyboard Response"))!.Text); // absente : valeur de Windows sans le raccourci

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success));
        Assert.Equal("511", _reg.Get(Flags("StickyKeys"))!.Text);
        Assert.Null(_reg.Get(Flags("Keyboard Response")));
        Assert.Null(_reg.Get(Flags("ToggleKeys")));
        Assert.Equal(AccessibilityShortcutsSetting.HotkeyActive, _ui.Access[AccessFeature.FilterKeys] & AccessibilityShortcutsSetting.HotkeyActive);
    }

    [Fact]
    public void Coche_par_defaut_dans_le_Gaming_en_1_clic_et_precision_du_pointeur_deja_geree()
    {
        var settings = GamingSettings.Create(Ctx, _ui, 22631);
        Assert.Contains(settings, s => s.Id == GamingSettings.AccessibilityShortcutsId);
        Assert.True(Classify(GamingSettings.AccessibilityShortcutsId).Recommended); // recommandé : dans le mode Recommandé
        var mouse = settings.Single(s => s.Id == GamingSettings.MouseId);
        Assert.Contains("entrée brute (Valorant, CS2", mouse.Description);
        Assert.False(Classify(GamingSettings.MouseId).Recommended); // optionnelle
        Assert.StartsWith("Optionnel", Classify(GamingSettings.MouseId).Note);
    }


    private static Unpark.Core.Modes.CatalogEntry Classify(string id, bool hags = false) =>
        Unpark.Core.Modes.SettingCatalog.Describe(new CatalogStub(id), "power.unpark", hags)!;

    private sealed class CatalogStub(string id) : Unpark.Core.Settings.ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => "";
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }

    // ---------- Diagnostic : Game Bar ----------

    [Fact]
    public void Game_Bar_en_arriere_plan_orange_avec_bouton_pour_le_couper_et_Tout_annuler()
    {
        var w = new WindowsData("Équilibré", true, null, null, 0, null, [], false, 0, GameBarCaptures: true, GameBarBackgroundRecording: true);
        var line = DiagnosticAnalyzer.GamingWindows(w).Single(c => c.Title == "Captures de la Xbox Game Bar");
        Assert.Equal(DiagStatus.Orange, line.Status);
        var action = Assert.IsType<RestoreDefaultAction>(line.Action);
        Assert.Equal((WindowsDefaults.GameBarId, "Couper l'enregistrement"), (action.Id, action.Label));
        // Déjà la valeur de Windows : pas de bouton.
        Assert.Null(DiagnosticAnalyzer.GamingWindows(w with { GameBarBackgroundRecording = false }).Single(c => c.Title == "Captures de la Xbox Game Bar").Action);

        var path = new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled");
        _reg.Set(path, RegValue.DWord(1));
        Assert.Empty(WindowsDefaults.Changed(_reg)); // pas de ligne en double dans « Réglages système de Windows »
        var settings = WindowsDefaults.Create(Ctx, new FakeServiceConfig());
        var engine = new SettingsEngine(Ctx, settings, () => DateTime.UtcNow);
        Assert.True(engine.Apply(settings.Single(s => s.Id == WindowsDefaults.GameBarId)).Success);
        Assert.Equal(0, _reg.Get(path)!.Number);
        Assert.All(engine.RevertEachLine(Ctx.Backup), r => Assert.True(r.Success));
        Assert.Equal(1, _reg.Get(path)!.Number);
    }

    // ---------- Diagnostic : Optimisation de la distribution ----------

    [Fact]
    public void PC_sur_Internet_orange_avec_bouton_reseau_local_et_rien_si_deja_par_defaut()
    {
        var internet = DiagnosticAnalyzer.DeliveryOptimization(new DeliveryOptimizationState(null, 3, null));
        Assert.Equal(DiagStatus.Orange, internet.Status);
        var action = Assert.IsType<RestoreDefaultAction>(internet.Action);
        Assert.Equal((WindowsDefaults.DeliveryInternetId, "Repasser sur réseau local"), (action.Id, action.Label));
        Assert.Null(DiagnosticAnalyzer.DeliveryOptimization(new DeliveryOptimizationState(null, 1, null)).Action); // réseau local : par défaut
        Assert.Null(DiagnosticAnalyzer.DeliveryOptimization(new DeliveryOptimizationState(1, 3, null)).Action);    // stratégie : Unpark n'y touche pas

        var path = DeliveryOptimizationLanSetting.SettingsPath;
        _reg.Set(path, RegValue.DWord(3));
        var setting = WindowsDefaults.Create(Ctx, new FakeServiceConfig()).Single(s => s.Id == WindowsDefaults.DeliveryInternetId);
        var engine = new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow);
        Assert.True(engine.Apply(setting).Success);
        Assert.Equal(1, _reg.Get(path)!.Number);
        Assert.Equal("S-1-5-20", _reg.Values.Keys.Single(k => k.Name == "DownloadMode").UserSid); // profil du service réseau, jamais celui de l'utilisateur
        Assert.All(engine.RevertEachLine(Ctx.Backup), r => Assert.True(r.Success));
        Assert.Equal(3, _reg.Get(path)!.Number);
        Assert.Single(_reg.Values);
    }

    // ---------- Point de restauration ----------

    [Fact]
    public void Protection_du_systeme_lue_jamais_activee_de_force()
    {
        var service = new RestorePointService(new FakeRestoreApi(), _reg, _log);
        Assert.Null(service.IsProtectionEnabled()); // illisible : on propose quand même
        _reg.Set(RestorePointService.ProtectedVolumes, RegValue.MultiString([@"\\?\Volume{1234}\:(C%3A)"]));
        Assert.True(service.IsProtectionEnabled());
        _reg.Set(RestorePointService.ProtectedVolumes, RegValue.MultiString([]));
        Assert.False(service.IsProtectionEnabled());
        _reg.Set(RestorePointService.ProtectedVolumes, RegValue.MultiString([@"\\?\Volume{1234}\:(C%3A)"]));
        _reg.Set(RestorePointService.DisableSrPolicy, RegValue.DWord(1));
        Assert.False(service.IsProtectionEnabled());

        var flow = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "SafetyFlow.cs"));
        Assert.Contains("IsProtectionEnabled) == false", flow);
        Assert.DoesNotContain("Continuer quand même la modification", flow); // un échec ne bloque plus
        var code = Directory.EnumerateFiles(Path.Combine(Src(), "Unpark.Core"), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText);
        Assert.DoesNotContain(code, c => c.Contains("Enable-ComputerRestore") || c.Contains("DisableSR\"), RegValue"));
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
