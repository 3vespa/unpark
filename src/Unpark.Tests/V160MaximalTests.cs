using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.6.0 : mode Maximal, partie annulable. Cadre (risque, étiquettes, avertissement, liste protégée), services par le gestionnaire de
/// services, éléments repris de WinUtil, Brave, plan d'alimentation Maximal (PC fixe), Diagnostic « appliqué par le mode Maximal ».
/// </summary>
public sealed class V160MaximalTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakeServiceConfig _svc = new();
    private readonly FakePower _power = new();
    private readonly BackupStore _backup;
    private bool _laptop;

    public V160MaximalTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();

    private SettingContext Ctx => new(_reg, _backup, _log);
    private IReadOnlyList<ISetting> Create(int build = 26100) =>
        MaximalSettings.Create(Ctx, _svc, _power, _power, new MaximalEnvironment(build, () => _laptop));
    private ISetting Get(string id, int build = 26100) => Create(build).Single(s => s.Id == id);
    private SettingsEngine Engine(IEnumerable<ISetting> settings) => new(Ctx, settings, () => DateTime.UtcNow.AddHours(-1));
    private static RegPath Start(string service) => new(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{service}", "Start");

    // ---------- Cadre ----------

    [Fact]
    public void Chaque_element_a_un_risque_une_explication_et_un_identifiant_maximal()
    {
        var settings = Create();
        Assert.Equal(settings.Count, settings.Select(s => s.Id).Distinct().Count());
        Assert.All(settings, s =>
        {
            Assert.StartsWith(MaximalMode.IdPrefix, s.Id);
            var m = Assert.IsAssignableFrom<IMaximalItem>(s);
            Assert.False(string.IsNullOrWhiteSpace(m.Effect));
            Assert.False(string.IsNullOrWhiteSpace(m.Breaks));
            Assert.False(m.Definitive); // v1.6.0 : tout est annulable ; les désinstallations « Définitif » arrivent en v1.7.0
            Assert.IsAssignableFrom<IConditionalSetting>(s);
            if (m.Risk != MaximalRisk.Safe) Assert.False(m.DefaultChecked); // un élément orange n'est jamais coché d'office
        });
    }

    [Fact]
    public void Liste_avec_les_options_d_Unpark_sans_les_recommandes_ni_l_integrite_de_la_memoire()
    {
        var catalog = new[]
        {
            new CatalogEntry(new Dummy("gaming.gamemode"), SettingTheme.Games, true, null),
            new CatalogEntry(new Dummy(GamingSettings.MouseId), SettingTheme.Games, false, null),
            new CatalogEntry(new Dummy(GamingSettings.HagsId), SettingTheme.Games, false, null),
            new CatalogEntry(new Dummy(GamingSettings.MemoryIntegrityId), SettingTheme.Games, false, null),
            new CatalogEntry(new Dummy("defaut-windows.service-sysmain"), SettingTheme.WindowsServices, false, null),
            new CatalogEntry(new Dummy("debloat.edgesidebar"), SettingTheme.MicrosoftApps, false, "Edge affiche « Votre navigateur est géré par votre organisation »"),
        };
        var items = MaximalMode.Build(catalog, Create());
        var ids = items.Select(i => i.Setting.Id).ToList();
        Assert.DoesNotContain("gaming.gamemode", ids);                 // déjà dans le mode Recommandé
        Assert.DoesNotContain(GamingSettings.MemoryIntegrityId, ids);  // rouge : v1.7.0
        Assert.DoesNotContain("defaut-windows.service-sysmain", ids);  // « Remettre par défaut » : jamais un choix du Maximal
        Assert.Equal(MaximalRisk.Safe, items.Single(i => i.Setting.Id == GamingSettings.MouseId).Risk);
        Assert.True(items.Single(i => i.Setting.Id == GamingSettings.MouseId).DefaultChecked);
        Assert.Equal(MaximalRisk.Breaks, items.Single(i => i.Setting.Id == GamingSettings.HagsId).Risk);
        Assert.False(items.Single(i => i.Setting.Id == "debloat.edgesidebar").DefaultChecked); // mention « géré » : jamais d'office
        Assert.Contains(MaximalSettings.SysMainId, ids);
        Assert.Equal(MaximalRisk.Breaks, items.Single(i => i.Setting.Id == MaximalSettings.SysMainId).Risk); // SysMain : option orange
        Assert.Equal(UserDiagStatus.Flagged, items.Single(i => i.Setting.Id == MaximalSettings.SpoolerId).UserDiag);
        Assert.Equal("Peut casser une fonction", items.Single(i => i.Setting.Id == MaximalSettings.SysMainId).RiskText);
    }

    [Fact]
    public void Jamais_dans_le_mode_Sain_ni_dans_la_page_Reglages()
    {
        // SettingCatalog.Describe ne connaît pas les identifiants « maximal. » : ni carte de Réglages, ni mode Recommandé (règle 3).
        Assert.All(Create(), s => Assert.Null(SettingCatalog.Describe(s, null, false)));
    }

    [Fact]
    public void Avertissement_a_accepter_et_point_de_restauration_obligatoire()
    {
        Assert.Contains("maître de ton PC", MaximalMode.Warning);
        Assert.Contains("« Définitif »", MaximalMode.Warning);
        Assert.Contains("« Signalé par UserDiag »", MaximalMode.Warning);
        Assert.Contains("mode Recommandé suffit", MaximalMode.Warning);
        Assert.Contains("point de restauration", MaximalMode.Warning);
        Assert.Contains("ne l'active jamais", MaximalMode.NoProtectionWarning);
        var flow = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "MaximalFlow.cs"));
        Assert.Contains("MaximalMode.Warning, danger: true)", flow);
        Assert.Contains("MaximalMode.NoProtectionWarning", flow);
        Assert.Contains("MaximalMode.RestorePointFailedWarning", flow);
        Assert.Contains("SafetyFlow.CreateRestorePointAsync()", flow);
    }

    // ---------- Liste protégée ----------

    [Fact]
    public void Liste_protegee_jamais_touchee()
    {
        foreach (var protectedService in new[] { "vgc", "vgk", "FACEIT", "EasyAntiCheat", "BEService", "wuauserv", "WinDefend", "WerSvc",
                     "TabletInputService", "XblAuthManager", "GamingServices", "InstallService", "edgeupdatem", "BcastDVRUserService" })
            Assert.True(MaximalMode.IsProtectedService(protectedService), protectedService);
        // Choix de l'utilisateur (10/12/2026) : WSearch en option rouge, edgeupdate en manuel (jamais désactivé).
        Assert.False(MaximalMode.IsProtectedService("WSearch"));
        Assert.False(MaximalMode.IsProtectedService("edgeupdate"));

        foreach (var s in Create())
        {
            if (s is MaximalServiceSetting service) Assert.False(MaximalMode.IsProtectedService(service.Service), service.Service);
            if (s is RegistrySetting r)
                foreach (var c in r.Changes)
                {
                    Assert.False(MaximalMode.IsProtectedKey(c.Path.Key), c.Path.ToString());
                    // Type de démarrage d'un service : seulement par un MaximalServiceSetting (gestionnaire de services).
                    // Exception : « Localisation coupée » (stratégie + lfsvc), construit sur le même ServiceStartRegistry (test dédié).
                    if (ServiceStartRegistry.ServiceOf(c.Path) is { } svc)
                    {
                        if (s.Id != MaximalSettings.LocationId) Assert.IsType<MaximalServiceSetting>(s);
                        Assert.False(MaximalMode.IsProtectedService(svc), svc);
                    }
                    Assert.DoesNotContain("hosts", c.Path.Key, StringComparison.OrdinalIgnoreCase);
                }
        }
        var ctx = Ctx with { Registry = new ServiceStartRegistry(_reg, _svc) };
        Assert.Throws<ArgumentException>(() => new MaximalServiceSetting(ctx, "maximal.test", "vgk", "Vanguard", MaximalSettings.Disabled,
            MaximalRisk.Breaks, "x", "y", UserDiagStatus.None, false));
        Assert.Throws<ArgumentException>(() => new MaximalServiceSetting(Ctx, "maximal.test", "DiagTrack", "DiagTrack", MaximalSettings.Disabled,
            MaximalRisk.Breaks, "x", "y", UserDiagStatus.None, false)); // sans gestionnaire de services : refusé
    }

    // ---------- Services ----------

    [Fact]
    public void Service_change_par_le_gestionnaire_de_services_puis_tout_annuler_le_remet()
    {
        _svc.Start["DiagTrack"] = 2;
        var setting = Get(MaximalSettings.DiagTrackId);
        var engine = Engine(Create());
        Assert.Null(((IConditionalSetting)setting).UnavailableReason());
        var result = engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.DiagTrackId));
        Assert.True(result.Success, result.Message);
        Assert.True(result.RestartRequired);
        Assert.Equal(4, _svc.Start["DiagTrack"]);
        Assert.Equal([("DiagTrack", 4)], _svc.Changes);
        Assert.Null(_reg.Get(Start("DiagTrack"))); // jamais écrit dans le registre
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(2, _svc.Start["DiagTrack"]);
        Assert.Null(_backup.Get(MaximalSettings.DiagTrackId));
    }

    [Fact]
    public void Service_deja_manuel_ou_absent_pas_propose()
    {
        _svc.Start["TrkWks"] = 4; // déjà désactivé : le passer en manuel ne ferait rien
        Assert.Contains("ne démarre pas automatiquement", ((IConditionalSetting)Get(MaximalSettings.TrkWksId)).UnavailableReason());
        _svc.Start["TrkWks"] = 3; // déjà en manuel : disponible, affiché « Déjà en place »
        Assert.Null(((IConditionalSetting)Get(MaximalSettings.TrkWksId)).UnavailableReason());
        Assert.True(Get(MaximalSettings.TrkWksId).IsApplied());
        Assert.Contains("n'existe pas", ((IConditionalSetting)Get(MaximalSettings.MapsBrokerId)).UnavailableReason());
        var engine = Engine(Create());
        Assert.False(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.MapsBrokerId)).Success);
        Assert.Empty(_svc.Changes);
    }

    [Fact]
    public void Spouleur_seulement_sans_imprimante_physique()
    {
        _svc.Start["Spooler"] = 2;
        RegPath Port(string printer) => new(RegHive.LocalMachine, $@"{MaximalSettings.PrintersKey}\{printer}", "Port");
        _reg.Values[Port("Microsoft Print to PDF")] = RegValue.String("PORTPROMPT:");
        _reg.Values[Port("OneNote (Desktop)")] = RegValue.String("nul:");
        Assert.Null(((IConditionalSetting)Get(MaximalSettings.SpoolerId)).UnavailableReason());
        _reg.Values[Port("HP LaserJet")] = RegValue.String("USB001");
        Assert.Contains("HP LaserJet", ((IConditionalSetting)Get(MaximalSettings.SpoolerId)).UnavailableReason());
        _reg.Values.Remove(Port("HP LaserJet"));
        _reg.Values[Port("Imprimante inconnue")] = RegValue.String("PortBizarre"); // port inconnu : compte comme physique
        Assert.NotNull(((IConditionalSetting)Get(MaximalSettings.SpoolerId)).UnavailableReason());
    }

    // ---------- Éléments repris de WinUtil ----------

    [Fact]
    public void Fin_de_tache_seulement_sur_Windows_11_23H2_et_plus()
    {
        Assert.NotNull(((IConditionalSetting)Get(MaximalSettings.EndTaskId, build: 22621)).UnavailableReason());
        var engine = Engine(Create());
        Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.EndTaskId)).Success);
        Assert.Equal(1, _reg.Get(new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask"))!.Number);
        engine.RevertAll();
        Assert.Null(_reg.Get(new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask")));
    }

    [Fact]
    public void PowerShell_7_seulement_s_il_est_installe()
    {
        Assert.Contains("PowerShell 7", ((IConditionalSetting)Get(MaximalSettings.PwshTelemetryId)).UnavailableReason());
        _reg.Values[new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\PowerShellCore\InstalledVersions\{31ab5147-9a97-4452-8443-d9709f0516e1}", "SemanticVersion")] = RegValue.String("7.5.0");
        var engine = Engine(Create());
        Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.PwshTelemetryId)).Success);
        Assert.Equal("1", _reg.Get(new(RegHive.LocalMachine, MaximalSettings.EnvironmentKey, "POWERSHELL_TELEMETRY_OPTOUT"))!.Text);
    }

    [Fact]
    public void Brave_allege_par_ses_strategies_Tor_garde_et_jamais_contre_une_strategie_en_place()
    {
        Assert.Contains("Brave n'est pas installé", ((IConditionalSetting)Get(MaximalSettings.BraveId)).UnavailableReason());
        _reg.Values[new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\BraveSoftware Brave-Browser", "DisplayName")] = RegValue.String("Brave");
        var brave = (MaximalRegistrySetting)Get(MaximalSettings.BraveId);
        Assert.Equal(8, brave.Changes.Count);
        Assert.DoesNotContain(brave.Changes, c => c.Path.Name == "TorDisabled");
        Assert.Equal(0, brave.Changes.Single(c => c.Path.Name == "BraveAIChatEnabled").Desired.Number); // polarité inversée : 0 = Leo coupé
        Assert.All(brave.Changes, c => Assert.Equal(MaximalSettings.BravePolicies, c.Path.Key));
        Assert.False(brave.DefaultChecked); // mention « géré par votre organisation »

        _reg.Values[new(RegHive.LocalMachine, MaximalSettings.BravePolicies, "BraveRewardsDisabled")] = RegValue.DWord(0); // organisation
        Assert.Contains("stratégie", ((IConditionalSetting)Get(MaximalSettings.BraveId)).UnavailableReason());
    }

    // ---------- Alimentation (PC fixe) ----------

    private void UnparkPlanWithNvme(uint tolerance = 100)
    {
        var plan = _power.MakeScheme("Unpark Performance", ac: 1, dc: 1);
        plan.Values[(MaximalSettings.SubDisk, MaximalSettings.NvmePrimaryLatencyTolerance)] = (tolerance, tolerance);
        plan.Values[(MaximalSettings.SubDisk, MaximalSettings.NvmeSecondaryLatencyTolerance)] = (tolerance, tolerance);
        _power.Schemes[PowerSettings.Unpark] = plan;
        _power.Active = PowerSettings.Unpark;
    }

    [Fact]
    public void NVMe_tolerance_a_zero_sur_le_plan_Unpark_puis_valeurs_d_avant_remises()
    {
        UnparkPlanWithNvme(tolerance: 100);
        var engine = Engine(Create());
        var nvme = engine.Catalog.Single(s => s.Id == MaximalSettings.NvmeId);
        Assert.Null(((IConditionalSetting)nvme).UnavailableReason());
        Assert.True(engine.Apply(nvme).Success);
        Assert.Equal(0u, _power.ReadAc(PowerSettings.Unpark, MaximalSettings.SubDisk, MaximalSettings.NvmePrimaryLatencyTolerance));
        Assert.Equal(0u, _power.ReadAc(PowerSettings.Unpark, MaximalSettings.SubDisk, MaximalSettings.NvmeSecondaryLatencyTolerance));
        Assert.Contains(_power.Commands, c => c == $"/setactive {PowerSettings.Unpark}");
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(100u, _power.ReadAc(PowerSettings.Unpark, MaximalSettings.SubDisk, MaximalSettings.NvmePrimaryLatencyTolerance));
    }

    [Fact]
    public void PC_fixe_neuf_Recommande_puis_Maximal_dans_le_meme_lot_installe_Unpark_Performance_et_les_options_dessus()
    {
        // Windows neuf : Unpark Performance n'existe pas encore. Les réglages NVMe existent dans les plans de Windows.
        foreach (var scheme in _power.Schemes.Values)
        {
            scheme.Values[(MaximalSettings.SubDisk, MaximalSettings.NvmePrimaryLatencyTolerance)] = (100, 100);
            scheme.Values[(MaximalSettings.SubDisk, MaximalSettings.NvmeSecondaryLatencyTolerance)] = (100, 100);
        }
        var plan = new UnparkPowerPlan(Ctx, _power, _power) { KeepValue = (def, value) => MaximalSettings.KeepPowerValue(def, value, _backup) };
        var maximal = Create();
        var nvme = maximal.Single(s => s.Id == MaximalSettings.NvmeId);
        var usb = maximal.Single(s => s.Id == MaximalSettings.UsbSuspendId);
        // Disponibilité vérifiée AVANT d'appliquer le lot (comme SafetyFlow.ApplyManyAsync) : les options ne sont pas écartées.
        Assert.Null(((IConditionalSetting)nvme).UnavailableReason());
        Assert.Null(((IConditionalSetting)usb).UnavailableReason());

        var engine = Engine([plan, .. maximal]);
        var results = new[] { plan, nvme, usb }.Select(engine.Apply).ToList();
        Assert.All(results, r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.Unpark, _power.Active);
        Assert.Equal(0u, _power.ReadAc(PowerSettings.Unpark, MaximalSettings.SubDisk, MaximalSettings.NvmePrimaryLatencyTolerance));
        Assert.Equal(0u, _power.ReadAc(PowerSettings.Unpark, MaximalSettings.SubUsb, MaximalSettings.UsbSelectiveSuspend));
        Assert.True(plan.IsApplied()); // la veille USB à 0 est gardée par le plan (KeepValue) : le Recommandé reste « En place »
        Assert.True(nvme.IsApplied());
        Assert.True(usb.IsApplied());

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(PowerSettings.Balanced, _power.Active);
        Assert.False(_power.Schemes.ContainsKey(PowerSettings.Unpark));
    }

    [Fact]
    public void Alimentation_Maximal_seulement_sur_PC_fixe_avec_le_plan_Unpark_actif()
    {
        UnparkPlanWithNvme();
        _laptop = true;
        Assert.Contains("PC fixe", ((IConditionalSetting)Get(MaximalSettings.NvmeId)).UnavailableReason());
        _laptop = false;
        // Plan Unpark pas encore actif : disponible (le mode Maximal applique d'abord le mode Recommandé, qui l'active, dans le même lot)…
        _power.Active = PowerSettings.Balanced;
        Assert.Null(((IConditionalSetting)Get(MaximalSettings.UsbSuspendId)).UnavailableReason());
        // … mais jamais appliqué sur un autre plan : échec clair, rien de changé.
        var engine = Engine(Create());
        var result = engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.UsbSuspendId));
        Assert.False(result.Success);
        Assert.Contains("n'est pas actif", result.Message);
        Assert.DoesNotContain(_power.Commands, c => c.StartsWith("/setacvalueindex", StringComparison.Ordinal));
        // Veille moderne : pas de plan Unpark Performance, donc pas d'options d'alimentation.
        var ms = MaximalSettings.Create(Ctx, _svc, _power, _power, new MaximalEnvironment(26100, () => false, ModernStandby: () => true));
        Assert.Contains("veille moderne", ((IConditionalSetting)ms.Single(s => s.Id == MaximalSettings.NvmeId)).UnavailableReason());
        Assert.DoesNotContain(Create().OfType<MaximalPowerSetting>(), s => s.DefaultChecked); // options orange : jamais d'office
    }

    [Fact]
    public void Veille_selective_USB_desactivee_gardee_par_le_plan_Unpark()
    {
        var usb = PowerSettings.All.Single(d => d.Setting == MaximalSettings.UsbSelectiveSuspend);
        Assert.Equal(1u, usb.Value);   // le mode Recommandé la laisse activée
        Assert.False(usb.Accepts(0));   // 0 d'une ancienne version (v0.10.0) : remis à 1
        Assert.False(MaximalSettings.KeepPowerValue(usb, 0, _backup));
        _backup.RecordOriginal(MaximalSettings.UsbSuspendId, "Veille USB", "powercfg:test", BackupValue.OfText("1"));
        Assert.True(MaximalSettings.KeepPowerValue(usb, 0, _backup));  // option du Maximal active : ni écrasée ni « pas en place »
        Assert.False(MaximalSettings.KeepPowerValue(usb, 2, _backup));

        // Plan Unpark réappliqué (mode Recommandé) pendant que l'option est active : la valeur 0 est gardée.
        var plan = new UnparkPowerPlan(Ctx, _power, _power) { KeepValue = (d, v) => MaximalSettings.KeepPowerValue(d, v, _backup) };
        plan.Apply();
        _power.Schemes[PowerSettings.Unpark].Values[(usb.SubGroup, usb.Setting)] = (0, 0);
        Assert.True(plan.IsApplied());
        plan.Apply();
        Assert.Equal(0u, _power.ReadAc(PowerSettings.Unpark, usb.SubGroup, usb.Setting));
        Assert.Contains("Microsoft déconseille", Get(MaximalSettings.UsbSuspendId).Description);
        Assert.Contains("aucun gain pour la souris ni les FPS", ((IMaximalItem)Get(MaximalSettings.UsbSuspendId)).Breaks);
    }

    [Fact]
    public void Ni_AHCI_ni_USB3_LPM_ni_delai_NVMe_sans_source_Microsoft()
    {
        var guids = Create().OfType<MaximalPowerSetting>().SelectMany(s => s.Values.Select(v => v.Setting)).ToList();
        Assert.DoesNotContain(new Guid("0b2d69d7-a2a1-449c-9680-f91c70521c60"), guids); // AHCI HIPM/DIPM : pas de page Microsoft
        Assert.DoesNotContain(new Guid("d4e98f31-5ffe-4ce1-be31-1b38b384c009"), guids); // USB 3 LPM : GUID non confirmé
        Assert.DoesNotContain(new Guid("d639518a-e56d-4345-8af2-b9f32fb26109"), guids); // délai NVMe : sens de 0 non documenté
    }

    // ---------- Diagnostic ----------

    [Fact]
    public void Diagnostic_affiche_applique_par_le_mode_Maximal_au_lieu_d_une_ligne_orange()
    {
        Assert.True(MaximalMode.AppliedByMaximal("defaut-windows.service-sysmain", id => id == MaximalSettings.SysMainId));
        Assert.False(MaximalMode.AppliedByMaximal("defaut-windows.service-sysmain", _ => false));
        Assert.False(MaximalMode.AppliedByMaximal("defaut-windows.service-dps", _ => true));

        var data = new WindowsData("Unpark", true, null, null, 0, null, [], false, 0,
            ChangedDefaults: [new("defaut-windows.service-sysmain", "Désactivé (SysMain ; Windows : démarrage automatique)", ByMaximal: true)]);
        var checks = DiagnosticAnalyzer.ForeignChanges(data);
        var line = checks.Single(c => c.Title.Contains("SysMain"));
        Assert.Equal(DiagStatus.Info, line.Status);
        Assert.Contains("appliqué par le mode Maximal", line.Value);
        Assert.Null(line.Action); // pas de « Remettre par défaut » : c'est un choix de l'utilisateur
        Assert.Contains(checks, c => c.Status == DiagStatus.Green);
    }

    [Fact]
    public void Licence_de_WinUtil_mentionnee()
    {
        var notices = File.ReadAllText(Path.Combine(Src(), "..", "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("MIT License", notices);
        Assert.Contains("Copyright (c) 2022 CT Tech Group LLC", notices);
        Assert.Contains("https://github.com/ChrisTitusTech/winutil", notices);
    }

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

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
