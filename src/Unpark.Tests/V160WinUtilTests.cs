using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Unpark.Core.Startup;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.6.0, liste validée par l'utilisateur le 10/12/2026 : éléments repris de WinUtil (localisation, services du préréglage, WSearch en
/// rouge, stockage réservé, Accueil et Galerie, programmes de mise à jour, applis compagnons, Edge allégé, effets visuels), applis au
/// démarrage (nom et éditeur, rien de coché), liste protégée des logiciels RGB et de périphériques.
/// </summary>
public sealed class V160WinUtilTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakeServiceConfig _svc = new();
    private readonly FakePower _power = new();
    private readonly BackupStore _backup;

    public V160WinUtilTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();

    private SettingContext Ctx => new(_reg, _backup, _log);
    private IReadOnlyList<ISetting> Create(int build = 26100, bool edge = true) =>
        MaximalSettings.Create(Ctx, _svc, _power, _power, new MaximalEnvironment(build, () => false, edge));
    private ISetting Get(string id, int build = 26100, bool edge = true) => Create(build, edge).Single(s => s.Id == id);
    private SettingsEngine Engine(IEnumerable<ISetting> settings) => new(Ctx, settings, () => DateTime.UtcNow.AddHours(-1));
    private static string? Reason(ISetting s) => ((IConditionalSetting)s).UnavailableReason();
    private static IMaximalItem M(ISetting s) => (IMaximalItem)s;
    private static RegPath Start(string service) => new(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{service}", "Start");

    /// <summary>Service présent dans le registre (pour l'énumération) et dans le gestionnaire de services (type de démarrage).</summary>
    private void AddService(string name, int start)
    {
        _reg.Values[new(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "ImagePath")] = RegValue.String($@"C:\{name}.exe");
        _svc.Start[name] = start;
    }

    // ---------- Risques et cases cochées ----------

    [Fact]
    public void Risques_et_cases_cochees_comme_valide_par_l_utilisateur()
    {
        var all = Create();
        void Check(string id, MaximalRisk risk, bool chosen)
        {
            var m = M(all.Single(s => s.Id == id));
            Assert.Equal(risk, m.Risk);
            Assert.Equal(chosen, m.DefaultChecked);
        }
        Check(MaximalSettings.WSearchId, MaximalRisk.Risky, false);
        Check(MaximalSettings.SharedAccessId, MaximalRisk.Breaks, false);
        Check(MaximalSettings.StorSvcId, MaximalRisk.Safe, true);
        Check(MaximalSettings.LocationId, MaximalRisk.Breaks, false);
        Check(MaximalSettings.TransparencyId, MaximalRisk.Breaks, false);
        Check(MaximalSettings.ReservedStorageId, MaximalRisk.Breaks, false);
        Check(MaximalSettings.HomeGalleryId, MaximalRisk.Safe, true);
        Check(MaximalSettings.UpdatersId, MaximalRisk.Safe, true);
        Check(MaximalSettings.DeviceMetadataId, MaximalRisk.Safe, false); // peut empêcher l'installation d'un logiciel de souris ou de clavier
        Check(MaximalSettings.EdgeId, MaximalRisk.Safe, true);
        Assert.Contains("point d'accès mobile", M(all.Single(s => s.Id == MaximalSettings.SharedAccessId)).Breaks);
        Assert.Contains("lente", M(all.Single(s => s.Id == MaximalSettings.WSearchId)).Breaks);
        Assert.Contains("7 Go", all.Single(s => s.Id == MaximalSettings.ReservedStorageId).Description);
    }

    [Fact]
    public void Placebos_ecartes_WerSvc_CscService_MPO()
    {
        var all = Create();
        Assert.DoesNotContain(all, s => s is MaximalServiceSetting m && m.Service is "WerSvc" or "CscService");
        Assert.True(MaximalMode.IsProtectedService("WerSvc"));
        var source = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Modes", "MaximalSettings.cs"));
        Assert.DoesNotContain("OverlayTestMode", source); // MPO : aucune page Microsoft trouvée
        Assert.DoesNotContain("AllowTelemetry", source);
        Assert.DoesNotContain("DisableWindowsConsumerFeatures", source);
        Assert.DoesNotContain("icacls", source, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- Services ----------

    [Fact]
    public void WSearch_en_rouge_par_le_gestionnaire_de_services_et_le_Diagnostic_le_reconnait()
    {
        _svc.Start["WSearch"] = 2;
        var engine = Engine(Create());
        Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.WSearchId)).Success);
        Assert.Equal(4, _svc.Start["WSearch"]);
        Assert.Null(_reg.Get(Start("WSearch")));
        Assert.True(MaximalMode.AppliedByMaximal(WindowsDefaults.IdPrefix + "service-wsearch", id => _backup.Get(id) is not null));
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(2, _svc.Start["WSearch"]);
    }

    [Fact]
    public void Localisation_strategie_et_lfsvc_par_le_gestionnaire_de_services()
    {
        var policy = new RegPath(RegHive.LocalMachine, MaximalSettings.LocationPolicyKey, "DisableLocation");
        Assert.Contains("lfsvc", Reason(Get(MaximalSettings.LocationId)));
        _svc.Start["lfsvc"] = 3;
        var engine = Engine(Create());
        Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.LocationId)).Success);
        Assert.Equal(1, _reg.Get(policy)!.Number);
        Assert.Equal([("lfsvc", 4)], _svc.Changes);
        Assert.Null(_reg.Get(Start("lfsvc"))); // jamais par le registre
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Null(_reg.Get(policy));
        Assert.Equal(3, _svc.Start["lfsvc"]);
    }

    [Fact]
    public void Programmes_de_mise_a_jour_en_manuel_jamais_desactives_et_jamais_ceux_des_peripheriques()
    {
        AddService("gupdate", 2);
        AddService("GoogleUpdaterService131.0.6778.0", 2);
        AddService("AdobeARMservice", 2);
        AddService("edgeupdate", 2);
        AddService("edgeupdatem", 3);
        AddService("LGHUBUpdaterService", 2);
        AddService("Spooler", 2);
        var setting = (MaximalUpdatersSetting)Get(MaximalSettings.UpdatersId);
        Assert.Equal(["AdobeARMservice", "edgeupdate", "GoogleUpdaterService131.0.6778.0", "gupdate"], setting.Automatic().Order(StringComparer.OrdinalIgnoreCase));
        var engine = Engine(Create());
        Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.UpdatersId)).Success);
        Assert.All(_svc.Changes, c => Assert.Equal(MaximalSettings.Manual, c.Item2));
        Assert.Equal(4, _svc.Changes.Count);
        Assert.Equal(2, _svc.Start["LGHUBUpdaterService"]);
        Assert.Equal(3, _svc.Start["edgeupdatem"]);
        Assert.Null(_reg.Get(Start("gupdate")));
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.All(new[] { "gupdate", "GoogleUpdaterService131.0.6778.0", "AdobeARMservice", "edgeupdate" }, s => Assert.Equal(2, _svc.Start[s]));
    }

    [Fact]
    public void Programmes_de_mise_a_jour_absents_indisponible()
    {
        AddService("gupdate", 3);
        Assert.NotNull(Reason(Get(MaximalSettings.UpdatersId)));
    }

    [Fact]
    public void Services_manuels_par_defaut_desactivables_SharedAccess_et_lfsvc()
    {
        // Windows 11 : SharedAccess démarre sur déclencheur (manuel). Désactivé, il ne peut plus démarrer du tout.
        _svc.Start["SharedAccess"] = 3;
        var engine = Engine(Create());
        var shared = engine.Catalog.Single(s => s.Id == MaximalSettings.SharedAccessId);
        Assert.Null(Reason(shared));
        Assert.True(engine.Apply(shared).Success);
        Assert.Equal(4, _svc.Start["SharedAccess"]);
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(3, _svc.Start["SharedAccess"]);
        // Passer en manuel un service déjà manuel ne changerait rien : « Déjà en place », pas d'écriture.
        _svc.Start["StorSvc"] = 3;
        Assert.True(Get(MaximalSettings.StorSvcId).IsApplied());
        _svc.Start["StorSvc"] = 2;
        Assert.True(Engine(Create()).Apply(Get(MaximalSettings.StorSvcId)).Success);
        Assert.Equal(3, _svc.Start["StorSvc"]);
    }

    [Fact]
    public void Service_refuse_par_Windows_echoue_jamais_en_place()
    {
        // Windows ne prend pas le changement (service protégé par le système, par exemple) : relecture fausse, échec, rien de changé.
        _svc.Start["WSearch"] = 2;
        _svc.IgnoreChanges.Add("WSearch");
        var engine = Engine(Create());
        var result = engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.WSearchId));
        Assert.False(result.Success);
        Assert.NotNull(engine.LastFailure(MaximalSettings.WSearchId));
        Assert.Null(_backup.Get(MaximalSettings.WSearchId));
        Assert.Equal(2, _svc.Start["WSearch"]);
    }

    [Fact]
    public void Echec_jamais_affiche_En_place_dans_les_pages()
    {
        foreach (var vm in new[] { "OptimizeViewModel.cs", "SettingItemViewModel.cs" })
        {
            var source = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", vm));
            Assert.DoesNotContain("!state.applied && state.failure", source);
            Assert.DoesNotContain("state.Applied ? null : state.Failure", source);
        }
        var optimize = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "OptimizeViewModel.cs"));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(optimize, @"StateText = IsFailed \? ""Échoué : non appliqué — "" \+ state\.failure").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(optimize, @"AlreadyApplied = state\.applied && !IsFailed;").Count);
    }

    [Theory]
    [InlineData("Deployment Image Servicing and Management tool\r\nVersion: 10.0.26100.1\r\n\r\nImage Version: 10.0.26100.2605\r\n\r\nReserved storage is enabled.\r\nThe operation completed successfully.", true)]
    [InlineData("Reserved storage is disabled.\r\nThe operation completed successfully.", false)]
    [InlineData("Reserved Storage State : Disabled", false)]
    [InlineData("Error: 87\r\nThe get-reservedstoragestate option is unknown.", null)]
    public void Sortie_de_DISM_lue_sans_erreur_silencieuse(string output, bool? expected)
    {
        var log = new MemoryLog();
        Assert.Equal(expected, MaximalReservedStorageSetting.Parse(new(0, output, ""), log));
        if (expected is null) Assert.Contains(log.Lines, l => l.Contains("illisible")); // noté dans le journal
    }

    // ---------- Stockage réservé (DISM) ----------

    private sealed class FakeDism(bool enabled) : ICommandRunner
    {
        public bool Enabled = enabled;
        public bool Refuse;
        /// <summary>Refus réel vu sur le PC de l'utilisateur le 10/12/2026 (journal) : code -2146498187, « Error: 0x800f0975 ».</summary>
        public bool InUse;
        public List<string> Calls { get; } = [];
        public CommandResult Run(string program, string arguments)
        {
            Assert.Equal("DISM.exe", program);
            Calls.Add(arguments);
            if (arguments.Contains("/Get-ReservedStorageState"))
                return new(0, $"Deployment Image Servicing and Management tool\r\nReserved storage is {(Enabled ? "enabled" : "disabled")}.\r\nThe operation completed successfully.", "");
            if (InUse)
                return new(-2146498187, "Deployment Image Servicing and Management tool\r\nVersion: 10.0.26100.10068\r\n\r\nImage Version: 10.0.26300.10248\r\n\r\n\r\n" +
                    "Error: 0x800f0975\r\n\r\nThis operation is not supported when reserved storage is in use. Please\r\nwait for any servicing operations to complete " +
                    "and then try again later.\r\n\r\nThe DISM log file can be found at C:\\WINDOWS\\Logs\\DISM\\dism.log", "");
            if (Refuse) return new(87, "", "This operation is not supported when reserved storage is in use.");
            Enabled = arguments.EndsWith("/State:Enabled", StringComparison.Ordinal);
            return new(0, "The operation completed successfully.", "");
        }
    }

    [Fact]
    public void Stockage_reserve_desactive_puis_remis()
    {
        var dism = new FakeDism(enabled: true);
        var setting = new MaximalReservedStorageSetting(Ctx, dism, MaximalSettings.ReservedStorageId);
        Assert.Null(setting.UnavailableReason());
        Assert.False(setting.IsApplied());
        var engine = Engine([setting]);
        Assert.True(engine.Apply(setting).Success);
        Assert.False(dism.Enabled);
        Assert.Contains("/Online /English /Set-ReservedStorageState /State:Disabled", dism.Calls);
        Assert.All(dism.Calls, c => Assert.StartsWith("/Online /English ", c)); // /Online puis /English (syntaxe documentée) : sortie en anglais
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.True(dism.Enabled);
        Assert.Null(_backup.Get(MaximalSettings.ReservedStorageId));
    }

    [Fact]
    public void Stockage_reserve_refuse_par_DISM_pendant_une_mise_a_jour()
    {
        var dism = new FakeDism(enabled: true) { Refuse = true };
        var setting = new MaximalReservedStorageSetting(Ctx, dism, MaximalSettings.ReservedStorageId);
        var result = Engine([setting]).Apply(setting);
        Assert.False(result.Success);
        Assert.True(dism.Enabled);
    }

    [Fact]
    public void Stockage_reserve_deja_desactive_rien_a_remettre()
    {
        var dism = new FakeDism(enabled: false);
        var setting = new MaximalReservedStorageSetting(Ctx, dism, MaximalSettings.ReservedStorageId);
        Assert.True(setting.IsApplied());
        // DISM absent ou illisible : indisponible.
        Assert.NotNull(Reason(Get(MaximalSettings.ReservedStorageId))); // FakePower ne connaît pas DISM
    }

    // ---------- Registre (Accueil et Galerie, transparence, Edge, applis compagnons) ----------

    [Fact]
    public void Accueil_et_Galerie_seulement_sur_Windows_11_et_tout_annuler_les_remet()
    {
        Assert.NotNull(Reason(Get(MaximalSettings.HomeGalleryId, build: 19045)));
        var engine = Engine(Create());
        Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == MaximalSettings.HomeGalleryId)).Success);
        var home = new RegPath(RegHive.CurrentUser, $@"Software\Classes\CLSID\{MaximalSettings.HomeClsid}", "System.IsPinnedToNameSpaceTree");
        Assert.Equal(0, _reg.Get(home)!.Number);
        Assert.Equal(1, _reg.Get(new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo"))!.Number);
        engine.RevertAll();
        Assert.Null(_reg.Get(home));
    }

    [Fact]
    public void Edge_allege_seulement_si_Edge_est_installe_et_sans_strategie_obsolete()
    {
        Assert.Contains("Edge", Reason(Get(MaximalSettings.EdgeId, edge: false)));
        var edge = (RegistrySetting)Get(MaximalSettings.EdgeId);
        Assert.All(edge.Changes, c => Assert.Equal(MaximalSettings.EdgePolicies, c.Path.Key));
        var names = edge.Changes.Select(c => c.Path.Name).ToList();
        Assert.DoesNotContain("EdgeCollectionsEnabled", names); // obsolète depuis Edge 152
        Assert.DoesNotContain("WalletDonationEnabled", names);  // dépréciée
        // Jamais une valeur déjà écrite par la page Réglages (sinon deux sauvegardes pour la même valeur).
        foreach (var name in new[] { "DiagnosticData", "PersonalizationReportingEnabled", "UserFeedbackAllowed", "ShowRecommendationsEnabled",
                     "BackgroundModeEnabled", "StartupBoostEnabled", "HubsSidebarEnabled" })
            Assert.DoesNotContain(name, names);
    }

    [Fact]
    public void Strategie_deja_en_place_autrement_jamais_ecrasee()
    {
        _reg.Values[new(RegHive.LocalMachine, MaximalSettings.DeviceMetadataKey, "PreventDeviceMetadataFromNetwork")] = RegValue.DWord(0);
        Assert.Contains("stratégie", Reason(Get(MaximalSettings.DeviceMetadataId)));
    }

    [Fact]
    public void Effets_visuels_personnalises_gardent_quatre_effets_et_tout_annuler_remet_l_etat_exact()
    {
        var ui = new FakeSystemUi(_reg);
        // État d'avant : un effet déjà coupé par l'utilisateur, Peek absent (valeur de Windows), ombres des icônes à 1.
        var tooltips = VisualEffectsSetting.Effects.Single(e => e.SetAction == 0x1017);
        ui.Effects[tooltips.SetAction] = false;
        var shadow = new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow");
        _reg.Values[shadow] = RegValue.DWord(1);
        _reg.Values[MaximalVisualEffectsSetting.FxMode] = RegValue.DWord(0);
        var before = new Dictionary<uint, bool>(ui.Effects);
        var registryBefore = MaximalVisualEffectsSetting.RegistryEffects.ToDictionary(r => r.Path, r => _reg.Get(r.Path));

        var all = MaximalSettings.Create(Ctx, _svc, _power, _power, new MaximalEnvironment(26100, () => false), ui);
        var fx = all.Single(s => s.Id == MaximalSettings.VisualFxId);
        Assert.Equal(MaximalRisk.Breaks, M(fx).Risk);
        Assert.False(M(fx).DefaultChecked);
        Assert.Contains("garde les miniatures, le lissage des polices, le déplacement fluide des fenêtres", fx.Description, StringComparison.OrdinalIgnoreCase);

        var engine = Engine(all);
        Assert.True(engine.Apply(fx).Success);
        Assert.Equal(3, _reg.Get(MaximalVisualEffectsSetting.FxMode)!.Number); // « Paramètres personnalisés », pas « meilleures performances »
        Assert.All(MaximalVisualEffectsSetting.Effects, e => Assert.False(ui.Effects[e.SetAction]));
        Assert.All(MaximalVisualEffectsSetting.RegistryEffects, r => Assert.Equal(0, _reg.Get(r.Path)!.Number));
        // Les quatre effets gardés : déplacement des fenêtres jamais coupé, miniatures, animations de la barre des tâches et polices jamais écrites.
        Assert.True(ui.Effects[0x0025]);
        Assert.DoesNotContain(MaximalVisualEffectsSetting.Effects, e => e.GetAction == MaximalVisualEffectsSetting.DragFullWindowsGet);
        Assert.All(MaximalVisualEffectsSetting.NeverTouched, p => Assert.Null(_reg.Get(p)));

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(before, ui.Effects);
        foreach (var (path, value) in registryBefore) Assert.Equal(value?.ToString(), _reg.Get(path)?.ToString());
        Assert.Null(_reg.Get(MaximalVisualEffectsSetting.RegistryEffects[0].Path)); // Peek absent avant : de nouveau absent
        Assert.Equal(0, _reg.Get(MaximalVisualEffectsSetting.FxMode)!.Number);
        Assert.Null(_backup.Get(MaximalSettings.VisualFxId));
    }

    [Fact]
    public void Ancien_reglage_des_effets_visuels_plus_dans_la_liste_du_Maximal()
    {
        var fx = new VisualEffectsSetting(Ctx, new FakeSystemUi(_reg));
        // L'ancien réglage (gardé seulement pour « Tout annuler » des anciennes sauvegardes) n'est ni dans le catalogue, ni un élément du Maximal.
        Assert.Null(SettingCatalog.Describe(fx, null, false));
        Assert.Throws<InvalidOperationException>(() => MaximalMode.Build([], [fx]));
        Assert.DoesNotContain("VisualFxId", File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Modes", "MaximalMode.cs")));
    }

    // ---------- Liste protégée RGB et périphériques ----------

    [Theory]
    [InlineData(null, "iCUE", @"""C:\Program Files\Corsair\Corsair iCUE5 Software\iCUE.exe"" --autorun")]
    [InlineData(null, "Razer Synapse Service", null)]
    [InlineData(null, "RzActionSvc", null)]
    [InlineData(null, "LGHUBUpdaterService", null)]
    [InlineData(null, "LGHUB", @"""C:\Program Files\LGHUB\lghub.exe"" --background")]
    [InlineData(null, "ArmouryCrateService", null)]
    [InlineData(null, "LightingService", null)]
    [InlineData(null, "MSI_Center_Service", null)]
    [InlineData(null, "Mystic_Light_Service", null)]
    [InlineData(null, "NZXT CAM", null)]
    [InlineData(null, "SignalRgbLauncher", null)]
    [InlineData(null, "OpenRGB", null)]
    [InlineData(null, "SteelSeriesGG", null)]
    [InlineData(null, "HyperX NGENUITY", null)]
    [InlineData(null, "Wootility", null)]
    [InlineData("Corsair Memory, Inc.", "Outil inconnu", null)]
    [InlineData("Razer Inc.", "Outil inconnu", null)]
    [InlineData("Logitech", "Outil inconnu", null)]
    [InlineData("ASUSTeK Computer Inc.", "Outil inconnu", null)]
    [InlineData("Micro-Star International CO., LTD.", "Outil inconnu", null)]
    [InlineData("NZXT, Inc.", "Outil inconnu", null)]
    [InlineData("WhirlwindFX", "Outil inconnu", null)]
    [InlineData("SteelSeries ApS", "Outil inconnu", null)]
    [InlineData("HP Inc.", "Outil inconnu", null)]
    [InlineData("Wooting Technologies B.V.", "Outil inconnu", null)]
    public void Logiciels_RGB_et_de_peripheriques_proteges(string? publisher, string name, string? command) =>
        Assert.Equal(PeripheralSoftware.Reason, PeripheralSoftware.Protection(publisher, name, command));

    [Theory]
    [InlineData("Discord Inc.", "Discord", @"C:\Users\x\AppData\Local\Discord\Update.exe --processStart Discord.exe")]
    [InlineData("Valve", "Steam", @"""C:\Program Files (x86)\Steam\steam.exe"" -silent")]
    [InlineData("Spotify Ltd", "Spotify", @"C:\Users\x\AppData\Roaming\Spotify\Spotify.exe /minimized")]
    [InlineData("Microsoft Corporation", "OneDrive", @"""C:\Program Files\Microsoft OneDrive\OneDrive.exe"" /background")]
    [InlineData("TechSmith Corporation", "Camtasia", null)]
    [InlineData(null, "gupdate", null)]
    [InlineData(null, "AdobeARMservice", null)]
    public void Programmes_ordinaires_non_proteges(string? publisher, string name, string? command) =>
        Assert.Null(PeripheralSoftware.Protection(publisher, name, command));

    [Fact]
    public void Aucun_service_du_mode_Maximal_n_est_un_logiciel_de_peripherique()
    {
        foreach (var s in Create().OfType<MaximalServiceSetting>())
            Assert.Null(PeripheralSoftware.Protection(null, s.Service));
        foreach (var name in new[] { "CorsairService", "LGHUBUpdaterService", "ArmouryCrateService", "RzActionSvc", "NZXT CAM" })
        {
            Assert.True(MaximalMode.IsProtectedService(name), name);
            Assert.False(MaximalUpdatersSetting.IsUpdater(name), name);
        }
    }

    // ---------- Applis au démarrage ----------

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private StartupService Startup()
    {
        var user = Directory.CreateDirectory(Path.Combine(_dir.Path, "user")).FullName;
        var common = Directory.CreateDirectory(Path.Combine(_dir.Path, "common")).FullName;
        return new StartupService(Ctx, new FakeTasks(), new StartupFolders(user, common));
    }

    [Fact]
    public void Applis_au_demarrage_nom_et_editeur_rien_coche_et_peripheriques_proteges()
    {
        _reg.Values[new(RegHive.CurrentUser, RunKey, "Discord")] = RegValue.String(@"C:\Apps\Discord\Update.exe --processStart Discord.exe");
        _reg.Values[new(RegHive.CurrentUser, RunKey, "Outil")] = RegValue.String(@"""C:\Apps\Outil\outil.exe"" /tray");
        _reg.Values[new(RegHive.CurrentUser, RunKey, "Riot Vanguard")] = RegValue.String(@"""C:\Program Files\Riot Vanguard\vgtray.exe""");
        _reg.Values[new(RegHive.CurrentUser, RunKey, "Ancien")] = RegValue.String(@"C:\Apps\ancien.exe");
        _reg.Values[new(RegHive.CurrentUser, ApprovedRun, "Ancien")] = RegValue.Binary([3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]); // coupé par l'utilisateur
        var publishers = new Dictionary<string, string> { [@"C:\Apps\Discord\Update.exe"] = "Discord Inc.", [@"C:\Apps\Outil\outil.exe"] = "Corsair Memory, Inc." };
        var items = MaximalStartup.Items(Ctx, Startup(), p => publishers.GetValueOrDefault(p));

        Assert.Equal(["Discord", "Outil", "Riot Vanguard"], items.Select(i => i.Name).Order());
        Assert.All(items, i => { Assert.False(M(i).DefaultChecked); Assert.Equal(MaximalGroup.Startup, M(i).Group); });
        var discord = items.Single(i => i.Name == "Discord");
        Assert.Contains("Discord Inc.", discord.Description);
        Assert.DoesNotContain("impact", discord.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Reason(discord));
        Assert.Equal(PeripheralSoftware.Reason, Reason(items.Single(i => i.Name == "Outil"))); // éditeur Corsair : protégé
        Assert.NotNull(Reason(items.Single(i => i.Name == "Riot Vanguard"))); // anti-triche

        var engine = Engine(items);
        Assert.True(engine.Apply(discord).Success);
        Assert.False(StartupService.IsEnabled(_reg.Get(new(RegHive.CurrentUser, ApprovedRun, "Discord"))));
        Assert.False(engine.Apply(items.Single(i => i.Name == "Outil")).Success);
        discord.Revert();
        Assert.Null(_reg.Get(new(RegHive.CurrentUser, ApprovedRun, "Discord")));
    }

    [Fact]
    public void Taches_de_demarrage_des_logiciels_RGB_jamais_touchees()
    {
        var tasks = new FakeTasks();
        tasks.Tasks.Add(new LogonTask(@"\Razer\Synapse3", "Razer Synapse 3", @"""C:\Program Files (x86)\Razer\Synapse3\Razer Synapse 3.exe""", true));
        tasks.Tasks.Add(new LogonTask(@"\ASUS\ArmouryCrate", "ArmouryCrateControlInterface", @"C:\Program Files\ASUS\ArmouryCrate\ArmouryCrate.exe", true));
        tasks.Tasks.Add(new LogonTask(@"\Discord\Update", "DiscordUpdate", @"C:\Apps\Discord\Update.exe", true));
        var user = Directory.CreateDirectory(Path.Combine(_dir.Path, "u2")).FullName;
        var common = Directory.CreateDirectory(Path.Combine(_dir.Path, "c2")).FullName;
        var items = MaximalStartup.Items(Ctx, new StartupService(Ctx, tasks, new StartupFolders(user, common)), _ => null);
        Assert.Equal(PeripheralSoftware.Reason, Reason(items.Single(i => i.Name == "Razer Synapse 3")));
        Assert.Equal(PeripheralSoftware.Reason, Reason(items.Single(i => i.Name == "ArmouryCrateControlInterface")));
        Assert.Null(Reason(items.Single(i => i.Name == "DiscordUpdate")));
        var engine = Engine(items);
        Assert.False(engine.Apply(items.Single(i => i.Name == "Razer Synapse 3")).Success);
        Assert.True(tasks.Tasks.Single(t => t.Name == "Razer Synapse 3").Enabled);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\App\app.exe"" --tray", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Apps\Discord\Update.exe --processStart Discord.exe", @"C:\Apps\Discord\Update.exe")]
    [InlineData(@"C:\Apps\tool.bat /x", @"C:\Apps\tool.bat")]
    [InlineData("", null)]
    public void Chemin_du_programme_dans_une_commande(string command, string? expected) =>
        Assert.Equal(expected, MaximalStartup.ExecutablePath(command));

    [Fact]
    public void Stockage_reserve_0x800f0975_message_clair_echec_garde_apres_redemarrage()
    {
        var dism = new FakeDism(enabled: true) { InUse = true };
        var setting = new MaximalReservedStorageSetting(Ctx, dism, MaximalSettings.ReservedStorageId);
        var failures = Path.Combine(_dir.Path, "echecs.json");
        var engine = new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow.AddHours(-1), failuresFile: failures);
        var result = engine.Apply(setting);
        Assert.False(result.Success);
        Assert.True(dism.Enabled); // rien de changé
        Assert.Null(_backup.Get(MaximalSettings.ReservedStorageId));
        // Message clair : la cause et quoi faire, sans la sortie complète de DISM (elle reste dans le journal).
        Assert.Contains("0x800f0975", result.Message);
        Assert.Contains("Windows Update", result.Message);
        Assert.Contains("redémarre", result.Message);
        Assert.DoesNotContain("dism.log", result.Message);
        Assert.Contains(_log.Lines, l => l.Contains("dism.log"));
        // Après un redémarrage (nouveau moteur, même fichier) : la ligne dit encore « Échoué » et pourquoi.
        var after = new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow, failuresFile: failures);
        Assert.Equal(result.Message, after.LastFailure(MaximalSettings.ReservedStorageId));
        // Une fois la mise à jour terminée : réussi, l'échec est oublié, et le fichier disparaît.
        dism.InUse = false;
        Assert.True(after.Apply(setting).Success);
        Assert.Null(after.LastFailure(MaximalSettings.ReservedStorageId));
        Assert.False(File.Exists(failures));
        Assert.Null(new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow, failuresFile: failures).LastFailure(MaximalSettings.ReservedStorageId));
    }

    [Fact]
    public void Stockage_reserve_autre_refus_message_court_avec_code()
    {
        var message = MaximalReservedStorageSetting.RefusalMessage(new CommandResult(87, "", "The parameter is incorrect."));
        Assert.Contains("code 87", message);
        Assert.Contains("journal", message);
        Assert.DoesNotContain("parameter", message);
    }

    [Fact]
    public void WSearch_automatique_differe_disponible_et_applique_coche_dans_le_Maximal()
    {
        // Sur le PC de l'utilisateur : WSearch en AUTO_START (DELAYED). Le gestionnaire de services donne 2 (le différé est une autre valeur).
        _svc.Start["WSearch"] = 2;
        var all = Create();
        var wsearch = all.Single(s => s.Id == MaximalSettings.WSearchId);
        Assert.Null(Reason(wsearch));
        Assert.False(wsearch.IsApplied());
        var item = MaximalMode.Build([], all).Single(i => i.Setting.Id == MaximalSettings.WSearchId);
        Assert.Equal(MaximalRisk.Risky, item.Risk);
        Assert.False(item.DefaultChecked); // rouge : à cocher soi-même
        var result = Engine(all).Apply(wsearch);
        Assert.True(result.Success, result.Message);
        Assert.Equal([("WSearch", 4)], _svc.Changes);
        Assert.True(wsearch.IsApplied());
    }

    [Fact]
    public void Element_coche_mais_ecarte_jamais_en_silence()
    {
        // Récapitulatif : chaque élément écarté avec sa raison.
        var summary = ApplySummary.Of([new OperationResult(true, "ok")],
            ["Indexation de Windows Search (WSearch) désactivée : indisponible : Le service WSearch n'existe pas sur ce PC."]);
        Assert.Contains("1 non appliqué(s) car écarté(s)", summary);
        Assert.Contains("• Indexation de Windows Search (WSearch) désactivée : indisponible : Le service WSearch n'existe pas sur ce PC.", summary);
        // Interface : les cochés indisponibles sont transmis au parcours du Maximal, qui les note dans le journal et les montre ;
        // les écartés au moment d'appliquer sont notés aussi ; la ligne en échec dit pourquoi.
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "OptimizeViewModel.cs"));
        Assert.Contains("i.IsChosen && !i.IsAvailable && !i.AlreadyApplied", vm);
        Assert.Contains("MaximalFlow.ApplyAsync(healthy, chosen, omitted, apps)", vm);
        Assert.Contains("Mode Maximal : indisponible sur ce PC", vm);
        Assert.Contains("\"Échoué : non appliqué — \" + state.failure", vm);
        var flow = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "MaximalFlow.cs"));
        Assert.Contains("coché mais écarté", flow);
        Assert.Contains("élément(s) coché(s) : {string.Join", flow);
        var safety = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "SafetyFlow.cs"));
        Assert.Contains("S.Log.Warn($\"Écarté : ", safety);
        Assert.Contains("ApplySummary.Of(results, skipped, restart)", safety);
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains("Paths.FailuresFile", services);
    }

    [Fact]
    public void Etiquettes_UserDiag_selon_le_test_de_l_utilisateur()
    {
        // Test UserDiag du 10/12/2026, Maximal appliqué : exactement 10 services relevés, aucun réglage du registre, ni PcaSvc.
        AddService("edgeupdate", 2);
        var flagged = new[]
        {
            MaximalSettings.DiagTrackId, MaximalSettings.TrkWksId, MaximalSettings.MapsBrokerId, MaximalSettings.SpoolerId,
            MaximalSettings.StorSvcId, MaximalSettings.SharedAccessId, MaximalSettings.WSearchId, MaximalSettings.SysMainId,
            MaximalSettings.LocationId, MaximalSettings.UpdatersId,
        };
        var items = MaximalMode.Build([], Create());
        foreach (var item in items)
            Assert.True((flagged.Contains(item.Setting.Id) ? UserDiagStatus.Flagged : UserDiagStatus.None) == item.UserDiag,
                $"{item.Setting.Id} : {item.UserDiag}");
        Assert.All(flagged, id => Assert.Contains(items, i => i.Setting.Id == id));
        Assert.Equal(UserDiagStatus.None, items.Single(i => i.Setting.Id == MaximalSettings.PcaSvcId).UserDiag);
    }

    [Fact]
    public void Mises_a_jour_Google_ou_Adobe_sans_Edge_peut_etre_signale()
    {
        AddService("gupdate", 2);
        AddService("AdobeARMservice", 2);
        Assert.Equal(UserDiagStatus.Probable, M(Get(MaximalSettings.UpdatersId)).UserDiag);
    }

    /// <summary>Services du Maximal et leur état de départ sur le PC de l'utilisateur (sc.exe qc avant le Maximal, 10/12/2026).</summary>
    private static readonly (string Service, int Start)[] UserServices =
    [
        ("DiagTrack", 2), ("TrkWks", 2), ("MapsBroker", 2), ("PcaSvc", 2), ("Spooler", 2), ("StorSvc", 2), ("SharedAccess", 3),
        ("WSearch", 2), ("SysMain", 2), ("lfsvc", 3), ("edgeupdate", 2),
    ];

    private SettingsEngine EngineWithDefaults(out IReadOnlyList<ISetting> maximal)
    {
        foreach (var (service, start) in UserServices) AddService(service, start);
        maximal = Create().Where(s => s is MaximalServiceSetting || s.Id is MaximalSettings.LocationId or MaximalSettings.UpdatersId).ToList();
        return new SettingsEngine(Ctx, [.. WindowsDefaults.Create(Ctx, _svc), .. maximal], () => DateTime.UtcNow.AddHours(-1));
    }

    [Fact]
    public void Maximal_applique_deux_fois_puis_Tout_annuler_remet_tous_les_services()
    {
        var engine = EngineWithDefaults(out var maximal);
        Assert.Equal(11, maximal.Count);
        foreach (var round in new[] { 1, 2 }) // deuxième passage : même lot, éléments déjà en place compris
            foreach (var s in maximal)
                Assert.True(engine.Apply(s).Success, $"passage {round} : {s.Id}");
        foreach (var (service, _) in UserServices)
            Assert.Equal(service is "TrkWks" or "MapsBroker" or "PcaSvc" or "StorSvc" or "edgeupdate" ? 3 : 4, _svc.Start[service]);
        // La sauvegarde garde l'état d'avant le premier passage, jamais celui laissé par le premier passage.
        Assert.Equal(2u, _backup.GetOriginal(MaximalSettings.SysMainId, Start("SysMain").BackupKey)!.Registry!.Number);
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        foreach (var (service, start) in UserServices) Assert.Equal(start, _svc.Start[service]);
        Assert.Empty(_backup.Entries);
    }

    [Fact]
    public void Tout_annuler_garde_les_valeurs_de_Windows_remises_par_le_Diagnostic()
    {
        // Cas du journal de l'utilisateur (10/12/2026) : SysMain et Spooler désactivés par un autre outil, remis par défaut par le
        // Diagnostic (sauvegarde : 4), puis désactivés par le Maximal (sauvegarde : 2). Choix de l'utilisateur : « Tout annuler » garde la
        // valeur de Windows (2) et oublie la sauvegarde de la correction, quel que soit l'ordre des deux.
        foreach (var maximalFirst in new[] { false, true })
        {
            foreach (var e in _backup.Entries) _backup.RemoveEntry(e.SettingId);
            var engine = EngineWithDefaults(out var maximal);
            _svc.Start["SysMain"] = 4;
            _svc.Start["Spooler"] = 4;
            void Repair()
            {
                foreach (var id in new[] { "service-sysmain", "service-spooler" })
                    Assert.True(engine.Apply(engine.Catalog.Single(s => s.Id == WindowsDefaults.IdPrefix + id)).Success);
            }
            void Maximal()
            {
                foreach (var id in new[] { MaximalSettings.SysMainId, MaximalSettings.SpoolerId })
                    Assert.True(engine.Apply(maximal.Single(s => s.Id == id)).Success);
            }
            if (maximalFirst) { _svc.Start["SysMain"] = 2; _svc.Start["Spooler"] = 2; Maximal(); Repair(); Maximal(); }
            else { Repair(); Maximal(); }
            Assert.Equal(4, _svc.Start["SysMain"]);
            var confirm = RevertAllText.Confirm(_backup.Entries);
            var kept = confirm[confirm.IndexOf("Gardées", StringComparison.Ordinal)..];
            Assert.Contains("les laisse comme Windows les règle", kept);
            Assert.Contains("SysMain", kept);
            Assert.Contains("Spouleur", kept);
            Assert.DoesNotContain("désactivé (sans imprimante)", kept); // l'élément du Maximal est dans la liste normale
            var results = engine.RevertAll();
            Assert.All(results, r => Assert.True(r.Success, r.Message));
            Assert.Contains(results, r => r.Message.Contains("valeur de Windows gardée"));
            Assert.Equal(2, _svc.Start["SysMain"]);
            Assert.Equal(2, _svc.Start["Spooler"]);
            Assert.Empty(_backup.Entries);
        }
        var safety = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "SafetyFlow.cs"));
        Assert.Contains("Dialogs.Confirm(RevertAllText.Confirm(entries))", safety);
    }

    [Fact]
    public void Annuler_sur_la_ligne_remet_encore_la_valeur_de_l_autre_outil()
    {
        var engine = EngineWithDefaults(out _);
        _svc.Start["SysMain"] = 4;
        var repair = engine.Catalog.Single(s => s.Id == WindowsDefaults.IdPrefix + "service-sysmain");
        Assert.True(engine.Apply(repair).Success);
        Assert.True(engine.Revert(repair).Success); // choix explicite, ligne par ligne
        Assert.Equal(4, _svc.Start["SysMain"]);
    }

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
