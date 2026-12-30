using System.Security.Principal;
using Unpark.Core;
using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Debloat;
using Unpark.Core.Diagnostics;
using Unpark.Core.Disks;
using Unpark.Core.Display;
using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Privacy;
using Unpark.Core.Legacy;
using Unpark.Core.Logging;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.RestorePoints;
using Unpark.Core.Settings;
using Unpark.Core.Startup;
using Unpark.Core.SystemInfo;
using Unpark.Core.Updates;
using Unpark.Interop;

namespace Unpark.Services;

/// <summary>Assemble les services de l'appli (créés une seule fois au démarrage).</summary>
public sealed class AppServices
{
    public static AppServices Current { get; private set; } = null!;

    private AppServices()
    {
        Paths = AppPaths.Default;
        Log = new ActionLog(Paths.LogsDir);
        // Réglages « utilisateur » (HKCU, applis, dossier Démarrage) : profil du compte connecté à la session, celui que lit Paramètres,
        // même si Unpark tourne élevé sous un autre compte (compte standard + mot de passe administrateur, Protection administrateur).
        Users = SessionUsers.Detect(Log.Warn);
        BackupFile = PrepareBackupFile(Users, Paths, Log);
        Backup = new BackupStore(BackupFile, Log) { UserSid = Users.Target.Sid };
        Registry = new WindowsRegistry(Users.Differs ? Users.Target.Sid : null);
        Context = new SettingContext(Registry, Backup, Log, Users);
        Commands = new ProcessCommandRunner();
        var userAppx = Users.Differs ? Users.Target.Sid : null;
        Power = new WindowsPowerApi();
        PowerPlan = new UnparkPowerPlan(Context, Power, Commands)
        {
            // Veille USB désactivée par l'ancien mode Maximal (v1.6.0 à v1.6.6) : gardée tant que sa sauvegarde existe (« Remettre comme avant » la remet).
            KeepValue = (def, value) => Unpark.Core.Modes.MaximalSettings.KeepPowerValue(def, value, Backup),
        };
        // Anciens plans Unpark Performance et Portable (retirés en v1.7.0) : gardés seulement pour annuler et pour le passage automatique.
        PortablePlan = new UnparkPowerPlan(Context, Power, Commands, PowerSettings.PortableProfile);
        // v1.7.0 : plan Équilibré + mode « Meilleures performances » sur secteur, sur tous les PC ; Mode frais en option sur portable.
        PowerMode = new PowerModeSetting(Context, Power, Commands);
        CoolMode = new CoolModeSetting(Context, Power, Commands);
        // « Garder actif » (v1.7.0) : veille sélective USB du plan actif coupée (la carte réseau est dans les réglages réseau).
        UsbAlwaysOn = new UsbAlwaysOnSetting(Context, Power, Commands);
        var systemUi = new WindowsSystemUiApi();
        Network = new WindowsNetworkApi(Commands);
        // Réglages réseau (économies d'énergie de la carte, Wi-Fi, envoi P2P des mises à jour) : sur la page Gaming et dans le Gaming en 1 clic.
        SearchIndex = new WindowsSearchIndexApi();
        // Indexation : dossiers de jeux relus à chaque lecture (bibliothèques ajoutées ou déplacées entre-temps).
        var gameFolders = new GameFoldersIndexingSetting(Context, SearchIndex, () => GameLibraries.Find(Registry).Select(g => g.Path).ToList());
        // « Vrai arrêt du PC » : PC fixe = veille prolongée coupée ; portable = démarrage rapide seulement.
        var trueShutdown = new TrueShutdownSetting(Context, Power, Commands);
        Gaming = [.. GamingSettings.Create(Context, systemUi, WindowsVersionInfo.Read(Registry).Build), .. NetworkSettings.Create(Context, Network), gameFolders, trueShutdown];
        var legacy = GamingSettings.Legacy(Context, systemUi);
        // v1.7.0 : plus aucune désinstallation. Seul l'historique des applis retirées par une ancienne version est relu (liens du Store).
        RemovedApps = new RemovedAppsHistory(Log, Paths.DebloatHistoryFile);
        Startup = new StartupService(Context, new WindowsLogonTaskApi(), StartupFolders.For(Users, Registry));
        // Mode dynamique (retiré en v0.9.1) : seulement pour que « Tout annuler » défasse ce qu'une ancienne version avait fait.
        var legacyDynamic = new LegacyDynamicAutostart(Context, new WindowsLegacyDynamicSystem(System.IO.Path.Combine(Paths.Root, "dynamic.json")));
        ScheduledOptimization = new ScheduledOptimizationSetting(Context, new WindowsScheduledOptimizationApi());
        RefreshRate = new RefreshRateChanger(Context, new WindowsDisplayModeApi());
        // Confidentialité et « Désactiver sans désinstaller » : réglages proposés seulement si la fonction existe (Edge, Recall, Windows 10 ou 11).
        var tasks = new WindowsScheduledTaskApi();
        var privacyEnv = PrivacyEnvironment.Detect(Registry, WindowsVersionInfo.Read(Registry).Build, System.IO.Directory.Exists);
        Privacy = PrivacySettings.Create(Context, privacyEnv, tasks);
        // Valeurs de Windows changées par d'autres optimiseurs : remises seulement à la demande depuis le Diagnostic.
        // Types de démarrage des services : lus et remis par le gestionnaire de services de Windows (voir ServiceConfig.cs).
        var services = new WindowsServiceConfigApi();
        Defaults = WindowsDefaults.Create(Context, services);
        // Ancien mode Maximal (retiré en v1.7.0) : ses réglages restent connus, jamais proposés, seulement pour les remettre comme avant
        // (« Tout annuler », carte « Anciens réglages d'Unpark »). « Fin de tâche » est la seule option gardée, dans la page Réglages.
        RetiredMaximal = Unpark.Core.Modes.MaximalSettings.Create(Context, services, Power, Commands,
            new Unpark.Core.Modes.MaximalEnvironment(WindowsVersionInfo.Read(Registry).Build, () => DeviceFormAsync().GetAwaiter().GetResult().IsLaptop,
                privacyEnv.EdgeInstalled, () => DeviceFormAsync().GetAwaiter().GetResult().ModernStandby), systemUi);
        Engine = new SettingsEngine(Context, [PowerPlan, PortablePlan, PowerMode, CoolMode, UsbAlwaysOn, .. Gaming, .. Privacy, .. legacy, ScheduledOptimization, .. Defaults, .. RetiredMaximal], SettingsEngine.SystemLastBootUtc,
            id => id == LegacyDynamicAutostart.SettingId ? legacyDynamic : RefreshRate.Resolve(id) ?? Startup.Resolve(id),
            Paths.FailuresFile);
        Preferences = new PreferencesStore(Paths.PreferencesFile, Log);
        LastDiagnostic = new DiagnosticStore(Paths.DiagnosticFile, Log);
        Share = new Unpark.Core.Sharing.ShareClient(AppInfo.Version);
        SharedReports = new Unpark.Core.Sharing.SharedReportsStore(Paths.SharedReportsFile, new Interop.Dpapi(), Log);
        Updates = new UpdateService(new HttpUpdateClient(AppInfo.Version), Log, Paths.UpdatesDir, AppInfo.Version);
        UpdateInstaller = new UpdateInstaller(Log);
        SystemInfo = new SystemInfoService(new WmiHardwareInfoApi(), Registry, Power, Startup);
        Diagnostics = new WindowsDiagnostics(Registry, Power, Startup, Commands, Log, Network, SearchIndex, services, tasks,
            legacy: LegacySettings);
        _hags = new Lazy<Task<HagsAdvice>>(() => Task.Run(() =>
        {
            try { return HagsAdvice.For(new WmiHardwareInfoApi().Gpus().Select(g => g.Name)); }
            catch { return HagsAdvice.For([]); }
        }));
        RestorePoints = new RestorePointService(new WmiRestorePointApi(), Registry, Log);
        _device = new Lazy<Task<DeviceForm>>(() => Task.Run(() =>
        {
            IEnumerable<string> packages;
            try { packages = new WindowsAppxApi(userAppx).ListForCurrentUser().Select(p => p.Name).ToList(); }
            catch { packages = []; }
            var form = DeviceDetection.Read(Power, Registry, packages);
            Log.Info($"Forme du PC : {form.Summary} ({form.Basis})" +
                     (form.IsLaptop ? $", logiciel constructeur : {(form.OemSoftware.Count > 0 ? string.Join(", ", form.OemSoftware) : "aucun")}" : ""));
            return form;
        }));
    }

    public AppPaths Paths { get; }
    /// <summary>Sauvegarde « Tout annuler » utilisée (C:\ProgramData\Unpark\sauvegardes\SID\backup.json, ou l'ancien emplacement en secours).</summary>
    public string BackupFile { get; }

    /// <summary>
    /// Sauvegarde « Tout annuler » dans un dossier protégé lié au compte connecté (C:\ProgramData\Unpark\sauvegardes\SID), avec reprise
    /// automatique de l'ancienne (%AppData%\Unpark\backup.json du compte d'Unpark). Si ce dossier est inutilisable, l'ancien emplacement
    /// est gardé (rien n'est perdu) et l'erreur est notée dans le journal.
    /// </summary>
    private static string PrepareBackupFile(SessionUsers users, AppPaths paths, ActionLog log)
    {
        try
        {
            SecureFolder.Ensure(users.Target.Sid, log);
            var file = System.IO.Path.Combine(SecureFolder.BackupFolder(users.Target.Sid), "backup.json");
            BackupStore.ImportLegacy(file, paths.BackupFile, users.Process.Sid, log);
            log.Info($"Sauvegarde « Tout annuler » : {file}");
            return file;
        }
        catch (Exception e)
        {
            log.Error($"Dossier protégé de la sauvegarde inutilisable : ancien emplacement gardé ({paths.BackupFile})", e);
            return paths.BackupFile;
        }
    }
    /// <summary>Compte d'Unpark et compte connecté à la session.</summary>
    public SessionUsers Users { get; }
    public ActionLog Log { get; }
    public BackupStore Backup { get; }
    public IRegistry Registry { get; }
    public SettingContext Context { get; }
    public SettingsEngine Engine { get; }
    public RestorePointService RestorePoints { get; }
    public ICommandRunner Commands { get; }
    public IPowerApi Power { get; }
    public UnparkPowerPlan PowerPlan { get; }
    public UnparkPowerPlan PortablePlan { get; }
    public PowerModeSetting PowerMode { get; }
    public UsbAlwaysOnSetting UsbAlwaysOn { get; }
    public CoolModeSetting CoolMode { get; }
    public IReadOnlyList<ISetting> Gaming { get; }
    public INetworkApi Network { get; }
    /// <summary>Confidentialité (page Réglages) : vie privée, pas de gain de FPS.</summary>
    public IReadOnlyList<ISetting> Privacy { get; }
    /// <summary>Réglages de l'ancien mode Maximal : jamais proposés (sauf « Fin de tâche »), gardés pour les remettre comme avant.</summary>
    public IReadOnlyList<ISetting> RetiredMaximal { get; }

    /// <summary>
    /// Anciens réglages d'Unpark encore en place (v1.7.0) : réglages retirés ou d'un autre type de PC, avec une sauvegarde. Lecture seule ;
    /// appelé hors du fil de l'interface (la forme du PC peut être lue à la première demande).
    /// </summary>
    public IReadOnlyList<Unpark.Core.Diagnostics.LegacySettingData> LegacySettings() =>
        Unpark.Core.Modes.RetiredSettings.Applied(Engine.Catalog, id => Backup.Get(id) is not null, DeviceFormAsync().GetAwaiter().GetResult());

    /// <summary>Éditeur d'un programme, lu dans les informations de version du fichier (null si absent ou illisible).</summary>
    private static string? FilePublisher(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        var company = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim();
        return string.IsNullOrEmpty(company) ? null : company;
    }
    /// <summary>Remise des valeurs de Windows changées par d'autres optimiseurs (boutons du Diagnostic).</summary>
    public IReadOnlyList<ISetting> Defaults { get; }
    public ISearchIndexApi SearchIndex { get; }
    public StartupService Startup { get; }
    public ScheduledOptimizationSetting ScheduledOptimization { get; }
    /// <summary>Applis retirées par une ancienne version d'Unpark (lecture seule).</summary>
    public RemovedAppsHistory RemovedApps { get; }
    public SystemInfoService SystemInfo { get; }
    public WindowsDiagnostics Diagnostics { get; }
    public RefreshRateChanger RefreshRate { get; }
    public PreferencesStore Preferences { get; }
    /// <summary>Dernier diagnostic, réaffiché au lancement suivant.</summary>
    public DiagnosticStore LastDiagnostic { get; }
    public UpdateService Updates { get; }
    public UpdateInstaller UpdateInstaller { get; }
    /// <summary>Rapports en ligne : envoi / suppression (seulement sur clic) et liste locale des envois.</summary>
    public Unpark.Core.Sharing.ShareClient Share { get; }
    public Unpark.Core.Sharing.SharedReportsStore SharedReports { get; }

    private readonly Lazy<Task<DeviceForm>> _device;
    /// <summary>Portable ou PC fixe, veille moderne, logiciels du constructeur (lu une seule fois, hors du fil de l'interface).</summary>
    public Task<DeviceForm> DeviceFormAsync() => _device.Value;

    /// <summary>Réglage d'alimentation du mode Recommandé (v1.7.0, tous les PC) : plan Équilibré + mode « Meilleures performances ».</summary>
    public Task<ISetting> RecommendedPowerAsync() => Task.FromResult<ISetting>(PowerMode);

    /// <summary>
    /// Passage à la v1.7.0, au lancement : ancien plan Unpark → plan Équilibré + « Meilleures performances », plans Unpark supprimés
    /// (journal). Sans effet s'il n'y a plus de plan Unpark. Une erreur est notée, jamais bloquante.
    /// </summary>
    public void MigratePowerPlans()
    {
        try
        {
            var dependents = RetiredMaximal.Where(s => s is Unpark.Core.Modes.MaximalPowerSetting).ToList();
            if (PowerPlanMigration.Run(Context, Power, PowerMode, [PowerPlan, PortablePlan], dependents) is not null) NotifyChanged();
        }
        catch (Exception e)
        {
            Log.Error("[Passage à la v1.7.0] plans Unpark non remplacés (visibles dans « Anciens réglages d'Unpark »)", e);
        }
    }

    private readonly Lazy<Task<HagsAdvice>> _hags;
    /// <summary>Conseil HAGS selon la carte graphique (lu une seule fois).</summary>
    public Task<HagsAdvice> HagsAdviceAsync() => _hags.Value;

    /// <summary>Demande d'ouvrir une page de l'appli (ex. bouton « Corriger » du diagnostic).</summary>
    public event Action<Type>? NavigateRequested;
    public void Navigate(Type pageViewModel) => NavigateRequested?.Invoke(pageViewModel);

    /// <summary>Ouvre la page Réglages sur une carte (thème ou outil) : la page se construit à la navigation, puis reçoit la carte.</summary>
    /// <summary>v1.8.0 : ouvre un outil de « J'ai un problème » (Diagnostic, Réparer Windows).</summary>
    public event Action<string>? OpenProblemRequested;
    public void OpenProblem(string key)
    {
        Navigate(typeof(ViewModels.ProblemViewModel));
        OpenProblemRequested?.Invoke(key);
    }

    public event Action<string>? OpenTweaksRequested;
    public void OpenTweaks(string cardKey)
    {
        Navigate(typeof(ViewModels.TweaksViewModel));
        OpenTweaksRequested?.Invoke(cardKey);
    }

    /// <summary>Prévient les écrans qu'un réglage a changé (bandeau de redémarrage, compteurs…).</summary>
    public event Action? StateChanged;

    /// <summary>
    /// v1.8.0 : la fenêtre est fermée en mode icône. Seuls les écrans s'abonnent à ces événements : on les vide, sinon AppServices
    /// (qui vit tout le temps) garderait en mémoire la fenêtre et toutes ses pages. Ils se réabonnent quand la fenêtre est recréée.
    /// </summary>
    public void DetachUi()
    {
        NavigateRequested = null;
        OpenProblemRequested = null;
        OpenTweaksRequested = null;
        StateChanged = null;
        BusyChanged = null;
        BusyStopChanged = null;
    }

    private int _notifyVersion;

    /// <summary>
    /// Un réglage vient d'être appliqué ou annulé : chaque page relit son état tout de suite, puis une seconde fois 2 s plus tard
    /// (Windows peut mettre un instant à refléter certains changements, comme le redémarrage d'une carte réseau).
    /// Chaque page est prévenue séparément : une erreur dans l'une n'empêche jamais les autres de se mettre à jour.
    /// </summary>
    public void NotifyChanged()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(NotifyChanged); // toujours sur le fil de l'interface
            return;
        }
        RaiseStateChanged();
        var version = ++_notifyVersion;
        _ = Task.Delay(TimeSpan.FromSeconds(2)).ContinueWith(_ => dispatcher?.InvokeAsync(() =>
        {
            if (version == _notifyVersion) RaiseStateChanged(); // seulement la dernière demande (pas de rafale)
        }));
    }

    private void RaiseStateChanged()
    {
        foreach (var handler in StateChanged?.GetInvocationList() ?? [])
        {
            try { ((Action)handler)(); }
            catch (Exception e) { Log.Error("Mise à jour de l'affichage impossible", e); }
        }
    }

    /// <summary>Opération longue en cours (texte affiché par-dessus l'appli), null sinon.</summary>
    public event Action<string?>? BusyChanged;

    private int _busyCount;
    /// <summary>Une opération longue est en cours (application de réglages, nettoyage, diagnostic…) : jamais de redémarrage d'Unpark pendant ce temps.</summary>
    public bool IsBusy => Volatile.Read(ref _busyCount) > 0;

    /// <summary>Opération longue avec un texte d'avancement qui change.</summary>
    public async Task<T> RunBusyAsync<T>(string text, Func<IProgress<string>, Task<T>> work)
    {
        Interlocked.Increment(ref _busyCount);
        BusyChanged?.Invoke(text);
        var progress = new Progress<string>(t => BusyChanged?.Invoke(t));
        try { return await Task.Run(() => work(progress)); }
        finally
        {
            Interlocked.Decrement(ref _busyCount);
            BusyChanged?.Invoke(null);
        }
    }

    /// <summary>Bouton « Arrêter » de l'opération en cours, ou null si elle ne peut pas être arrêtée.</summary>
    public event Action<Action?>? BusyStopChanged;

    /// <summary>
    /// Opération longue avec un bouton « Arrêter » (diagnostic avancé) : le bouton annule le jeton passé à <paramref name="work"/>,
    /// qui doit s'arrêter au plus vite et rendre un résultat (partiel).
    /// </summary>
    public async Task<T> RunStoppableAsync<T>(string text, Func<IProgress<string>, CancellationToken, Task<T>> work)
    {
        using var stop = new CancellationTokenSource();
        Interlocked.Increment(ref _busyCount);
        BusyChanged?.Invoke(text);
        BusyStopChanged?.Invoke(() =>
        {
            try { stop.Cancel(); }
            catch (ObjectDisposedException) { /* déjà terminé */ }
        });
        var progress = new Progress<string>(t => BusyChanged?.Invoke(t));
        try { return await Task.Run(() => work(progress, stop.Token)); }
        finally
        {
            Interlocked.Decrement(ref _busyCount);
            BusyStopChanged?.Invoke(null);
            BusyChanged?.Invoke(null);
        }
    }

    public async Task<T> RunBusyAsync<T>(string text, Func<T> work)
    {
        Interlocked.Increment(ref _busyCount);
        BusyChanged?.Invoke(text);
        try { return await Task.Run(work); }
        finally
        {
            Interlocked.Decrement(ref _busyCount);
            BusyChanged?.Invoke(null);
        }
    }

    public static void Init()
    {
        Current = new AppServices();
        var admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        Current.Log.Info($"Démarrage {AppInfo.Name} {AppInfo.DisplayVersion} — Windows {Environment.OSVersion.Version}, administrateur : {(admin ? "oui" : "non")}");
        Current.Log.Info(Current.Users.Describe());
    }
}
