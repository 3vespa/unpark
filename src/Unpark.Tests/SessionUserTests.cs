using Unpark.Core.Backup;
using Unpark.Core.Debloat;
using Unpark.Core.Gaming;
using Unpark.Core.Privacy;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Unpark.Core.Startup;
using Unpark.Core.Cleanup;

namespace Unpark.Tests;

/// <summary>
/// v1.4.1 : réglages « utilisateur » écrits dans le profil du compte connecté (celui que lit Paramètres), même quand Unpark est élevé
/// sous un autre compte ; et vérification de chaque réglage après application (jamais de faux succès).
/// </summary>
public class SessionUserTests : IDisposable
{
    private const string UserSid = "S-1-5-21-1-2-3-1001";
    private const string AdminSid = "S-1-5-21-1-2-3-500";
    private static readonly SessionUsers Elevated = new(new WindowsAccount(AdminSid, @"PC\Admin"), new WindowsAccount(UserSid, @"PC\Joueur"));

    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public SessionUserTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log) { UserSid = UserSid };
    public void Dispose() => _dir.Dispose();

    private SettingContext Ctx(SessionUsers? users = null) => new(_reg, _backup, _log, users ?? Elevated);
    private SettingsEngine Engine(SettingContext ctx, params ISetting[] settings) => new(ctx, settings, () => DateTime.UtcNow);

    private static readonly RegPath AdId = new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");

    // ---------- Comptes ----------

    [Fact]
    public void Comptes_differents_cible_le_compte_connecte()
    {
        Assert.True(Elevated.Differs);
        Assert.Equal(UserSid, Elevated.Target.Sid);
        Assert.Contains(@"HKEY_USERS\" + UserSid, Elevated.Describe());
        var same = new SessionUsers(new WindowsAccount(UserSid, "PC\\Joueur"), new WindowsAccount(UserSid, "PC\\Joueur"));
        Assert.False(same.Differs);
        var unknown = new SessionUsers(new WindowsAccount(AdminSid, "PC\\Admin"), null);
        Assert.False(unknown.Differs);
        Assert.Equal(AdminSid, unknown.Target.Sid); // compte de la session inconnu : profil d'Unpark, comme avant
    }

    [Fact]
    public void Le_SID_ne_change_pas_la_cle_de_sauvegarde_mais_apparait_dans_le_journal()
    {
        var withSid = AdId with { UserSid = UserSid };
        Assert.Equal(AdId.BackupKey, withSid.BackupKey);
        Assert.StartsWith(@"HKU\" + UserSid + @"\Software", withSid.ToString());
        Assert.Equal(withSid.ToString(), Ctx().Describe(AdId));
        Assert.Equal(AdId.ToString(), Ctx(new SessionUsers(new WindowsAccount(UserSid, "x"), null)).Describe(AdId));
        Assert.NotEqual(AdId, withSid); // deux profils distincts pour la fausse version du registre
    }

    [Fact]
    public void Nouvelle_sauvegarde_note_le_profil_vise()
    {
        var s = PrivacySettings.Create(Ctx()).Single(x => x.Id == "privacy.advertisingid");
        Assert.True(Engine(Ctx(), s).Apply(s).Success);
        Assert.Equal(UserSid, _backup.Get(s.Id)!.UserSid);
        Assert.Contains(_log.Lines, l => l.Contains(@"HKU\" + UserSid + @"\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo\Enabled"));
    }

    // ---------- Vérification après application ----------

    [Fact]
    public void Ecriture_sans_effet_donne_une_erreur_claire_et_rien_n_est_garde()
    {
        _reg.Values[AdId] = RegValue.DWord(1);
        _reg.IgnoreWritesOn.Add(AdId); // l'écriture « réussit » mais Paramètres ne voit rien (bug v1.4.0)
        var s = PrivacySettings.Create(Ctx()).Single(x => x.Id == "privacy.advertisingid");

        var result = Engine(Ctx(), s).Apply(s);

        Assert.False(result.Success);
        Assert.Contains("Windows n'a pas pris en compte", result.Message);
        Assert.Contains("vaut 1 (DWord) au lieu de 0 (DWord)", result.Message);
        Assert.Contains("Rien n'a été modifié", result.Message);
        Assert.Null(_backup.Get(s.Id));                    // annulé : pas d'entrée « appliqué » fantôme
        Assert.Equal(RegValue.DWord(1), _reg.Get(AdId));
        Assert.Contains(_log.Lines, l => l.StartsWith("ERROR Vérification"));
    }

    [Fact]
    public void Relecture_impossible_est_une_erreur()
    {
        var s = new ThrowingCheck();
        var result = Engine(Ctx(), s).Apply(s);
        Assert.False(result.Success);
        Assert.Contains("relecture impossible", result.Message);
        Assert.True(s.Reverted);
    }

    [Fact]
    public void Reglage_bien_applique_reste_un_succes()
    {
        var s = PrivacySettings.Create(Ctx()).Single(x => x.Id == "privacy.app.contacts");
        var result = Engine(Ctx(), s).Apply(s);
        Assert.True(result.Success);
        Assert.Equal(RegValue.String("Deny"), _reg.Get(new RegPath(RegHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\contacts", "Value")));
    }

    /// <summary>Chaque réglage de registre (Gaming, Confidentialité, Réseau) : succès s'il est écrit, erreur s'il ne l'est pas.</summary>
    [Fact]
    public void Tous_les_reglages_de_registre_sont_verifies()
    {
        var ctx = Ctx();
        var ui = new FakeSystemUi(_reg);
        // Windows 11 et Windows 10 : chaque réglage de confidentialité est vérifié dans l'environnement où il est proposé.
        var privacy = PrivacySettings.Create(ctx, PrivacyEnvironment.All).Where(s => s.Id != "debloat.newsinterests")
            .Concat(PrivacySettings.Create(ctx, PrivacyEnvironment.All with { IsWindows11 = false }).Where(s => s.Id == "debloat.newsinterests"));
        var settings = GamingSettings.Create(ctx, ui, 22631).Concat(privacy)
            .Append(new Unpark.Core.Network.DeliveryOptimizationSetting(ctx))
            .Where(s => s is RegistrySetting or WarnedPrivacySetting or WindowedGamesSetting)
            .ToList();
        Assert.True(settings.Count >= 20);
        _reg.Values[MemoryIntegritySetting.EnabledPath] = RegValue.DWord(1); // activée : sinon déjà « en place » (absente = désactivée)
        foreach (var s in settings)
        {
            var paths = s switch
            {
                RegistrySetting r => r.Changes.Select(c => c.Path).ToList(),
                WarnedPrivacySetting w => w.Definition.Changes.Select(c => c.Path).ToList(),
                _ => [WindowedGamesSetting.ValuePath],
            };
            foreach (var p in paths) _reg.IgnoreWritesOn.Add(p);
            var failed = Engine(ctx, s).Apply(s);
            Assert.False(failed.Success, s.Id);
            Assert.Null(_backup.Get(s.Id));
            foreach (var p in paths) _reg.IgnoreWritesOn.Remove(p);

            Assert.True(Engine(ctx, s).Apply(s).Success, s.Id);
            Assert.True(s.IsApplied(), s.Id);
        }
    }

    // ---------- Souris ----------

    [Fact]
    public void Souris_en_place_seulement_si_le_profil_de_l_utilisateur_est_ecrit()
    {
        var ui = new LiveOnlyMouse();
        var mouse = new MouseAccelerationSetting(Ctx(), ui);
        var speed = new RegPath(RegHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed");
        _reg.Values[speed] = RegValue.String("1");
        _reg.Values[new RegPath(RegHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1")] = RegValue.String("6");
        _reg.Values[new RegPath(RegHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2")] = RegValue.String("10");

        Assert.True(Engine(Ctx(), mouse).Apply(mouse).Success);
        Assert.Equal(RegValue.String("0"), _reg.Get(speed));   // profil du compte connecté, pas seulement la session
        Assert.True(mouse.IsApplied());

        _reg.Values[speed] = RegValue.String("1");            // session OK, profil pas écrit : reviendrait à la reconnexion
        Assert.False(mouse.IsApplied());

        Engine(Ctx(), mouse).Revert(mouse);
        Assert.Equal(1, ui.Current.Speed);
        Assert.Equal(RegValue.String("1"), _reg.Get(speed));
    }

    // ---------- Annulation des sauvegardes d'avant la v1.4.1 ----------

    [Fact]
    public void Ancienne_sauvegarde_sans_SID_est_annulee_dans_le_profil_du_compte_d_Unpark()
    {
        // v1.4.0, élevé sous le compte Admin : la valeur a été écrite dans le profil d'Admin, l'original y était absent.
        var adminPath = AdId with { UserSid = AdminSid };
        _reg.Values[adminPath] = RegValue.DWord(0);
        _reg.Values[AdId] = RegValue.DWord(1);                 // profil du joueur : jamais touché par la v1.4.0
        var legacy = new BackupStore(Path.Combine(_dir.Path, "old.json"), _log);   // pas de SID : ancienne entrée
        legacy.RecordOriginal("privacy.advertisingid", "Identifiant de publicité désactivé", AdId.BackupKey, BackupValue.Absent);
        var ctx = new SettingContext(_reg, legacy, _log, Elevated);

        var s = PrivacySettings.Create(ctx).Single(x => x.Id == "privacy.advertisingid");
        Assert.True(Engine(ctx, s).Revert(s).Success);

        Assert.Null(_reg.Get(adminPath));                       // remis comme avant dans le profil d'Admin
        Assert.Equal(RegValue.DWord(1), _reg.Get(AdId));        // le profil du joueur n'est pas modifié
        Assert.Null(legacy.Get(s.Id));
    }

    [Fact]
    public void Ancienne_sauvegarde_meme_compte_est_annulee_normalement()
    {
        _reg.Values[AdId] = RegValue.DWord(0);
        var legacy = new BackupStore(Path.Combine(_dir.Path, "old.json"), _log);
        legacy.RecordOriginal("privacy.advertisingid", "x", AdId.BackupKey, BackupValue.Of(RegValue.DWord(1)));
        var same = new SessionUsers(new WindowsAccount(UserSid, "PC\\Joueur"), new WindowsAccount(UserSid, "PC\\Joueur"));
        var ctx = new SettingContext(_reg, legacy, _log, same);
        var s = PrivacySettings.Create(ctx).Single(x => x.Id == "privacy.advertisingid");
        Assert.True(Engine(ctx, s).Revert(s).Success);
        Assert.Equal(RegValue.DWord(1), _reg.Get(AdId));
    }

    [Fact]
    public void Sauvegarde_d_un_autre_compte_non_connecte_refusee_sans_rien_changer()
    {
        const string Other = "S-1-5-21-1-2-3-1002";
        _reg.LoadedHives = [UserSid, AdminSid];
        _reg.Values[AdId] = RegValue.DWord(0);
        var store = new BackupStore(Path.Combine(_dir.Path, "other.json"), _log) { UserSid = Other };
        store.RecordOriginal("privacy.advertisingid", "Identifiant de publicité désactivé", AdId.BackupKey, BackupValue.Of(RegValue.DWord(1)));
        var ctx = new SettingContext(_reg, store, _log, Elevated);
        var s = PrivacySettings.Create(ctx).Single(x => x.Id == "privacy.advertisingid");

        var result = Engine(ctx, s).Revert(s);

        Assert.False(result.Success);
        Assert.Contains("autre compte Windows", result.Message);
        Assert.Equal(RegValue.DWord(0), _reg.Get(AdId));
        Assert.NotNull(store.Get(s.Id));                        // sauvegarde gardée pour plus tard
    }

    // ---------- Dossier Démarrage ----------

    [Fact]
    public void Dossier_Demarrage_du_compte_connecte_lu_dans_son_profil()
    {
        _reg.Values[new RegPath(RegHive.LocalMachine, $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{UserSid}", "ProfileImagePath")] =
            RegValue.ExpandString(@"C:\Users\Joueur");
        const string Usf = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
        _reg.Values[new RegPath(RegHive.CurrentUser, Usf, "AppData")] = RegValue.ExpandString(@"%USERPROFILE%\AppData\Roaming");
        _reg.Values[new RegPath(RegHive.CurrentUser, Usf, "Startup")] =
            RegValue.ExpandString(@"%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup");

        Assert.Equal(@"C:\Users\Joueur\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup",
            StartupFolders.For(Elevated, _reg).User);
    }

    [Fact]
    public void Dossier_Demarrage_variable_inconnue_on_prend_le_chemin_deja_developpe()
    {
        _reg.Values[new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", "Startup")] =
            RegValue.ExpandString(@"%ONEDRIVE%\Startup");
        _reg.Values[new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders", "Startup")] =
            RegValue.String(@"D:\Joueur\Startup");
        Assert.Equal(@"D:\Joueur\Startup", StartupFolders.For(Elevated, _reg).User);
    }

    // ---------- Debloat ----------

    [Fact]
    public void Appli_encore_installee_apres_le_retrait_est_un_echec()
    {
        var appx = new FakeAppx().Add("Microsoft.BingNews", "Microsoft News").Add("king.com.CandyCrushSaga");
        var news = appx.Packages[0].FullName;
        appx.IgnoreRemove.Add(news);
        var service = new DebloatService(appx, _log, Path.Combine(_dir.Path, "debloat.json"));

        var results = service.Remove(service.Candidates());

        Assert.False(results.Single(r => r.App.Package.FullName == news).Success);
        Assert.Contains("toujours installée", results.Single(r => r.App.Package.FullName == news).Error);
        Assert.True(results.Single(r => r.App.Package.Name == "king.com.CandyCrushSaga").Success);
        Assert.Equal(["king.com.CandyCrushSaga"], service.History().Select(h => h.Name));
    }

    private sealed class LiveOnlyMouse : ISystemUiApi
    {
        public MouseParams Current { get; private set; } = new(6, 10, 1);
        public MouseParams GetMouse() => Current;
        public void SetMouse(MouseParams value) => Current = value; // la session change, le profil (registre) non
        public bool GetEffect(VisualEffect effect) => false;
        public void SetEffect(VisualEffect effect, bool on) { }
        public uint GetAccessFlags(AccessFeature feature) => 0;
        public void SetAccessFlags(AccessFeature feature, uint flags) { }
    }

    private sealed class ThrowingCheck : ISetting
    {
        public bool Reverted { get; private set; }
        public string Id => "test.throw";
        public string Name => "Test";
        public string Description => "";
        public bool RequiresRestart => false;
        public bool IsApplied() => throw new InvalidOperationException("API absente");
        public void Apply() { }
        public void Revert() => Reverted = true;
    }
}

/// <summary>v1.4.1 : sauvegarde déplacée (reprise de l'ancienne), TEMP du compte connecté.</summary>
public class BackupMoveAndTempTests : IDisposable
{
    private const string UserSid = "S-1-5-21-1-2-3-1001";
    private const string AdminSid = "S-1-5-21-1-2-3-500";
    private readonly TempDir _dir = new();
    private readonly MemoryLog _log = new();
    private readonly FakeRegistry _reg = new();
    public void Dispose() => _dir.Dispose();

    private string Old => Path.Combine(_dir.Path, "appdata", "backup.json");
    private string New => Path.Combine(_dir.Path, "programdata", UserSid, "backup.json");
    private static readonly RegPath AdId = new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
    private static readonly RegPath Hags = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");

    private BackupStore OldStore() => new(Old, _log);

    [Fact]
    public void Ancienne_sauvegarde_reprise_avec_le_profil_du_compte_qui_l_a_ecrite()
    {
        var old = OldStore();
        old.RecordOriginal("privacy.advertisingid", "Pub", AdId.BackupKey, BackupValue.Absent);
        old.RecordOriginal("gaming.hags", "HAGS", Hags.BackupKey, BackupValue.Of(RegValue.DWord(1)));
        old.MarkRestartNeeded("gaming.hags");

        Assert.Equal(2, BackupStore.ImportLegacy(New, Old, AdminSid, _log));

        var store = new BackupStore(New, _log);
        Assert.Equal(["privacy.advertisingid", "gaming.hags"], store.Entries.Select(e => e.SettingId));
        Assert.All(store.Entries, e => Assert.Equal(AdminSid, e.UserSid));     // écrites par la v1.4.0 dans le profil d'Admin
        Assert.Equal(RegValue.DWord(1), store.GetOriginal("gaming.hags", Hags.BackupKey)!.Registry);
        Assert.Contains("gaming.hags", store.PendingRestarts(DateTime.MinValue));
        Assert.False(File.Exists(Old));                                         // renommée, jamais supprimée
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Old)!, "backup.repris-*.json"));
        Assert.Equal(0, BackupStore.ImportLegacy(New, Old, AdminSid, _log));    // une seule fois
    }

    [Fact]
    public void Reprise_ne_remplace_jamais_une_entree_de_la_nouvelle_sauvegarde()
    {
        var current = new BackupStore(New, _log) { UserSid = UserSid };
        current.RecordOriginal("privacy.advertisingid", "Pub", AdId.BackupKey, BackupValue.Of(RegValue.DWord(1)));
        var old = OldStore();
        old.RecordOriginal("privacy.advertisingid", "Pub", AdId.BackupKey, BackupValue.Absent);
        old.RecordOriginal("gaming.hags", "HAGS", Hags.BackupKey, BackupValue.Absent);

        Assert.Equal(1, BackupStore.ImportLegacy(New, Old, AdminSid, _log));

        var store = new BackupStore(New, _log);
        Assert.Equal(UserSid, store.Get("privacy.advertisingid")!.UserSid);
        Assert.Equal(RegValue.DWord(1), store.GetOriginal("privacy.advertisingid", AdId.BackupKey)!.Registry);
        Assert.Contains(_log.Lines, l => l.Contains("déjà présent(s) gardé(s)"));
    }

    [Fact]
    public void Ancienne_sauvegarde_illisible_laissee_en_place()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Old)!);
        File.WriteAllText(Old, "{ pas du json");
        Assert.Equal(0, BackupStore.ImportLegacy(New, Old, AdminSid, _log));
        Assert.True(File.Exists(Old));
        Assert.False(File.Exists(New));
    }

    [Fact]
    public void Reprise_puis_tout_annuler_remet_le_profil_d_Admin()
    {
        var adminPath = AdId with { UserSid = AdminSid };
        _reg.Values[adminPath] = RegValue.DWord(0);
        _reg.Values[AdId] = RegValue.DWord(1);
        OldStore().RecordOriginal("privacy.advertisingid", "Pub", AdId.BackupKey, BackupValue.Absent);
        BackupStore.ImportLegacy(New, Old, AdminSid, _log);

        // Plus tard, un autre administrateur élève Unpark pour le même joueur : le profil d'Admin doit être chargé, sinon refus clair.
        var store = new BackupStore(New, _log) { UserSid = UserSid };
        var users = new SessionUsers(new WindowsAccount("S-1-5-21-1-2-3-501", @"PC\Admin2"), new WindowsAccount(UserSid, @"PC\Joueur"));
        var ctx = new SettingContext(_reg, store, _log, users);
        var engine = new SettingsEngine(ctx, PrivacySettings.Create(ctx), () => DateTime.UtcNow);

        Assert.All(engine.RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Null(_reg.Get(adminPath));
        Assert.Equal(RegValue.DWord(1), _reg.Get(AdId));
    }

    // ---------- TEMP du compte connecté ----------

    private void Profile(string temp)
    {
        _reg.Values[new RegPath(RegHive.LocalMachine, $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{UserSid}", "ProfileImagePath")] =
            RegValue.ExpandString(@"C:\Users\Joueur");
        _reg.Values[new RegPath(RegHive.CurrentUser, UserProfilePaths.UserShellFolders, "Local AppData")] = RegValue.ExpandString(@"%USERPROFILE%\AppData\Local");
        _reg.Values[new RegPath(RegHive.CurrentUser, "Environment", "TEMP")] = RegValue.ExpandString(temp);
    }

    private static readonly SessionUsers Elevated = new(new WindowsAccount(AdminSid, @"PC\Admin"), new WindowsAccount(UserSid, @"PC\Joueur"));

    [Fact]
    public void TEMP_lu_dans_le_profil_du_compte_connecte()
    {
        Profile(@"%USERPROFILE%\AppData\Local\Temp");
        var paths = Unpark.Core.Cleanup.CleanupPaths.For(Elevated, _reg);
        Assert.Equal(@"C:\Users\Joueur\AppData\Local\Temp", paths.UserTemp);
        Assert.Equal(@"C:\Users\Joueur", paths.GuardedProfile);
        Profile(@"%LOCALAPPDATA%\Temp");
        Assert.Equal(@"C:\Users\Joueur\AppData\Local\Temp", Unpark.Core.Cleanup.CleanupPaths.For(Elevated, _reg).UserTemp);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Users\Joueur")]
    [InlineData(@"C:\Users\Joueur\..\Admin\AppData\Local\Temp")]
    [InlineData(@"C:\Users\JoueurBis\Temp")]
    [InlineData(@"%SYSTEMROOT%\Temp")]
    public void TEMP_hors_du_profil_jamais_propose(string temp)
    {
        Profile(temp);
        var paths = Unpark.Core.Cleanup.CleanupPaths.For(Elevated, _reg);
        Assert.Equal("", paths.UserTemp);
        var service = new Unpark.Core.Cleanup.CleanupService(new FakeCleanupSystem(), _log, paths);
        Assert.DoesNotContain(service.Targets, t => t.Id == "temp-user");
    }

    [Fact]
    public void Meme_compte_TEMP_de_Windows_comme_avant()
    {
        var same = new SessionUsers(new WindowsAccount(UserSid, "x"), new WindowsAccount(UserSid, "x"));
        Assert.Equal(Path.GetTempPath(), Unpark.Core.Cleanup.CleanupPaths.For(same, _reg).UserTemp);
        Assert.Null(Unpark.Core.Cleanup.CleanupPaths.For(same, _reg).GuardedProfile);
    }

    [Fact]
    public void Lien_dans_le_TEMP_d_un_autre_compte_jamais_suivi()
    {
        var profile = Path.Combine(_dir.Path, "Joueur");
        var temp = Path.Combine(profile, "Temp");
        var outside = Path.Combine(_dir.Path, "Windows");
        Directory.CreateDirectory(temp);
        Directory.CreateDirectory(outside);
        var precious = Path.Combine(outside, "systeme.dll");
        File.WriteAllText(precious, "x");
        File.SetLastWriteTimeUtc(precious, DateTime.UtcNow.AddDays(-3));
        Directory.CreateSymbolicLink(Path.Combine(temp, "piege"), outside);
        var old = Path.Combine(temp, "vieux.tmp");
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));

        Assert.True(Unpark.Core.Cleanup.CleanupService.LinkOnTheWay(Path.Combine(temp, "piege", "systeme.dll"), temp));
        var paths = new Unpark.Core.Cleanup.CleanupPaths(temp, Path.Combine(_dir.Path, "wt"), Path.Combine(_dir.Path, "wu")) { GuardedProfile = profile };
        new Unpark.Core.Cleanup.CleanupService(new FakeCleanupSystem(), _log, paths).Clean(["temp-user"]);

        Assert.True(File.Exists(precious));
        Assert.False(File.Exists(old));

        // Le TEMP lui-même remplacé par un lien : rien n'est touché.
        Directory.Delete(temp, recursive: true);
        Directory.CreateSymbolicLink(temp, outside);
        new Unpark.Core.Cleanup.CleanupService(new FakeCleanupSystem(), _log, paths).Clean(["temp-user"]);
        Assert.True(File.Exists(precious));
    }
}
