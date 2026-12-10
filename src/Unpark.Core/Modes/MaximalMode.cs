using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Privacy;
using Unpark.Core.Settings;

namespace Unpark.Core.Modes;

/// <summary>Niveau de risque d'un élément du mode Maximal (pastille de couleur).</summary>
public enum MaximalRisk
{
    /// <summary>Vert : rien d'utile ne casse.</summary>
    Safe,
    /// <summary>Orange : peut casser une fonction (expliquée sous l'élément).</summary>
    Breaks,
    /// <summary>Rouge : risqué ou très gênant au quotidien (indexation de Windows Search en v1.6.0 ; VBS en v1.7.0).</summary>
    Risky,
}

/// <summary>Ce que UserDiag dit de cette modification.</summary>
public enum UserDiagStatus
{
    /// <summary>Rien de connu.</summary>
    None,
    /// <summary>Probablement signalé (service désactivé…) : à confirmer par un test.</summary>
    Probable,
    /// <summary>Déjà signalé par UserDiag lors d'un test.</summary>
    Flagged,
}

/// <summary>Groupe d'affichage de la liste du mode Maximal.</summary>
public enum MaximalGroup { UnparkOptions, WinUtil, Services, Power, Startup }

/// <summary>Description d'un élément propre au mode Maximal (services, éléments repris de WinUtil, plan d'alimentation).</summary>
public interface IMaximalItem
{
    MaximalGroup Group { get; }
    MaximalRisk Risk { get; }
    /// <summary>Ce que l'élément fait, en une phrase.</summary>
    string Effect { get; }
    /// <summary>Ce qui peut casser (ou « rien »).</summary>
    string Breaks { get; }
    UserDiagStatus UserDiag { get; }
    /// <summary>« Définitif » : « Tout annuler » ne le remet pas (aucun en v1.6.0 : les désinstallations arrivent en v1.7.0).</summary>
    bool Definitive { get; }
    bool DefaultChecked { get; }
}

/// <summary>Un élément de la liste du mode Maximal, prêt à afficher.</summary>
/// <param name="NotConcerned">
/// Réglage qui ne concerne pas ce PC mais qu'Unpark a appliqué (avant le correctif du 10/12/2026, la liste proposait le plan Unpark Portable,
/// le mode « Meilleures performances » et le Mode frais sur un PC fixe) : affiché en gris avec cette raison, jamais cochable, seulement « Annuler ».
/// </param>
public sealed record MaximalItem(
    ISetting Setting, MaximalGroup Group, MaximalRisk Risk, string Effect, string Breaks,
    UserDiagStatus UserDiag = UserDiagStatus.None, bool Definitive = false, bool DefaultChecked = false, string? NotConcerned = null)
{
    public string RiskText => MaximalMode.RiskText(Risk);
}

/// <summary>
/// Mode Maximal (v1.6.0, partie annulable) : le mode Recommandé, puis une liste à cocher qui va plus loin. Chaque élément a un niveau de risque,
/// une explication, et les étiquettes « Définitif » et « Signalé par UserDiag » quand elles s'appliquent. Avant d'appliquer : un avertissement
/// à accepter et un point de restauration obligatoire (sans lui, Unpark prévient et demande confirmation).
/// Jamais touché : la liste protégée (<see cref="ProtectedServices"/>, <see cref="ProtectedRegistryKeys"/>), vérifiée par des tests.
/// </summary>
public static class MaximalMode
{
    /// <summary>Préfixe des identifiants propres au mode Maximal (clés de sauvegarde : ne jamais les renommer).</summary>
    public const string IdPrefix = "maximal.";

    public static string RiskText(MaximalRisk risk) => risk switch
    {
        MaximalRisk.Safe => "Sans risque",
        MaximalRisk.Breaks => "Peut casser une fonction",
        _ => "Risqué",
    };

    public static string GroupTitle(MaximalGroup group) => group switch
    {
        MaximalGroup.UnparkOptions => "Options d'Unpark",
        MaximalGroup.WinUtil => "Confort et confidentialité",
        MaximalGroup.Services => "Services Windows",
        MaximalGroup.Power => "Alimentation (PC fixe)",
        _ => "Applis au démarrage",
    };

    public const string DefinitiveLabel = "Définitif";
    public const string UserDiagFlaggedLabel = "Signalé par UserDiag";
    public const string UserDiagProbableLabel = "Peut être signalé par UserDiag";

    /// <summary>Avertissement à accepter avant d'appliquer le mode Maximal.</summary>
    public const string Warning =
        "Mode Maximal : tu es maître de ton PC, et tu choisis ce qui est appliqué.\n\n" +
        "• Les éléments orange peuvent couper une fonction de Windows, les rouges gênent au quotidien : lis l'explication de chacun avant de le cocher.\n" +
        "• Les éléments marqués « Signalé par UserDiag » sont des modifications que cet outil relève par rapport à Windows d'origine (il en classe certaines en simple préférence ou en paramètre non critique).\n" +
        "• Les éléments marqués « Définitif » ne peuvent pas être annulés par Unpark : tu en prends la responsabilité.\n" +
        "• Un point de restauration Windows est créé avant.\n\n" +
        "Pour un PC propre sans aucun risque, le mode Recommandé suffit.\n\n" +
        "J'ai compris, appliquer le mode Maximal ?";

    /// <summary>Protection du système désactivée : pas de point de restauration possible.</summary>
    public const string NoProtectionWarning =
        "La protection du système est désactivée sur ce PC : impossible de créer un point de restauration avant le mode Maximal. " +
        "Unpark ne l'active jamais de force.\n\nChaque élément reste annulable avec « Tout annuler ». Continuer sans point de restauration ?";

    /// <summary>Création du point de restauration en échec.</summary>
    public const string RestorePointFailedWarning =
        "Le point de restauration n'a pas pu être créé.\n\nChaque élément reste annulable avec « Tout annuler ». Continuer sans point de restauration ?";

    /// <summary>
    /// Services jamais touchés par le mode Maximal (noms de service Windows) : anti-triche, mises à jour, sécurité, saisie, recherche,
    /// Store et jeux (Game Bar, Xbox Identity, Gaming Services : le pilote 3D V-Cache et le Game Pass en ont besoin), et le cœur de Windows.
    /// WSearch n'y est plus depuis le 10/12/2026 (choix de l'utilisateur : option rouge du Maximal). Le service de mise à jour d'Edge
    /// (edgeupdate) non plus : il peut passer en manuel (jamais désactivé), les tâches planifiées d'Edge continuent les mises à jour.
    /// Les logiciels RGB et de périphériques sont protégés à part, par éditeur et par mots : <see cref="PeripheralSoftware"/>.
    /// </summary>
    public static readonly IReadOnlySet<string> ProtectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Anti-triche
        "vgc", "vgk", "FACEIT", "FACEITService", "EasyAntiCheat", "EasyAntiCheat_EOS", "EasyAntiCheat_EOSSys", "BEService", "BEDaisy",
        // Mises à jour de Windows et des applis
        "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS", "DoSvc", "TrustedInstaller", "InstallService", "ClipSVC", "AppXSvc", "LicenseManager",
        "edgeupdatem", "MicrosoftEdgeElevationService",
        // Sécurité
        "WinDefend", "WdNisSvc", "WdNisDrv", "WdFilter", "WdBoot", "Sense", "SecurityHealthService", "wscsvc", "mpssvc", "BFE", "SgrmBroker",
        "sppsvc", "CryptSvc", "KeyIso", "VaultSvc", "SamSs", "EventLog", "AppIDSvc", "applockerfltr", "webthreatdefsvc", "webthreatdefusersvc",
        // Saisie, recherche, maintenance
        "TabletInputService", "TextInputManagementService", "Schedule", "defragsvc", "WerSvc",
        // Jeux et Store
        "XblAuthManager", "GamingServices", "GamingServicesNet", "BcastDVRUserService", "XboxGipSvc", "amd3dvcache", "amd3dvcacheSvc",
        // Cœur de Windows
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "Power", "PlugPlay", "ProfSvc", "UserManager", "Winmgmt", "Dhcp", "Dnscache", "nsi",
        "NlaSvc", "netprofm", "Audiosrv", "AudioEndpointBuilder", "Themes", "ShellHWDetection", "StateRepository", "CoreMessagingRegistrar",
        "BrokerInfrastructure", "SystemEventsBroker", "TimeBrokerSvc", "gpsvc", "iphlpsvc", "DPS",
    };

    /// <summary>Clés de registre (HKLM, préfixes) jamais écrites par le mode Maximal : Defender, SmartScreen, Windows Update, intégrité du code.</summary>
    public static readonly IReadOnlyList<string> ProtectedRegistryKeys =
    [
        @"SOFTWARE\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate",
        @"SOFTWARE\Microsoft\WindowsUpdate",
        @"SOFTWARE\Policies\Microsoft\Windows\System\EnableSmartScreen",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SmartScreenEnabled",
        @"SYSTEM\CurrentControlSet\Control\CI",
        @"SYSTEM\CurrentControlSet\Control\DeviceGuard",
        @"SYSTEM\CurrentControlSet\Services\WinDefend",
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance",
    ];

    /// <summary>Le service est-il protégé (liste ci-dessus, ou logiciel RGB et de périphérique) ?</summary>
    public static bool IsProtectedService(string service) =>
        ProtectedServices.Contains(service) || PeripheralSoftware.Protection(null, service) is not null;

    /// <summary>La clé (HKLM) est-elle dans la liste protégée ?</summary>
    public static bool IsProtectedKey(string key) =>
        ProtectedRegistryKeys.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Valeurs de Windows que le Diagnostic surveille (<see cref="Diagnostics.WindowsDefaults"/>) et qu'un élément du mode Maximal change :
    /// identifiant du Diagnostic → identifiant du mode Maximal. Le Diagnostic affiche alors « appliqué par le mode Maximal » au lieu d'une
    /// ligne orange, quand la sauvegarde d'Unpark contient cet élément.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> CoveredDefaults = new Dictionary<string, string>
    {
        [Diagnostics.WindowsDefaults.IdPrefix + "service-sysmain"] = MaximalSettings.SysMainId,
        [Diagnostics.WindowsDefaults.IdPrefix + "service-spooler"] = MaximalSettings.SpoolerId,
        [Diagnostics.WindowsDefaults.IdPrefix + "service-wsearch"] = MaximalSettings.WSearchId,
    };

    /// <summary>La valeur surveillée par le Diagnostic (<paramref name="defaultId"/>) a-t-elle été changée par le mode Maximal ?</summary>
    public static bool AppliedByMaximal(string defaultId, Func<string, bool> inBackup) =>
        CoveredDefaults.TryGetValue(defaultId, out var maximalId) && inBackup(maximalId);

    /// <summary>
    /// Liste du mode Maximal : les options d'Unpark qui ne sont pas dans le mode Recommandé (sauf l'Intégrité de la mémoire, prévue en v1.7.0
    /// avec les éléments rouges), puis les éléments propres au mode Maximal. Les réglages absents de ce PC sont gardés : la page les affiche
    /// « indisponible » avec la raison.
    /// </summary>
    public static IReadOnlyList<MaximalItem> Build(IEnumerable<CatalogEntry> catalog, IEnumerable<ISetting> maximalSettings)
    {
        var items = new List<MaximalItem>();
        foreach (var e in catalog)
        {
            if (e.Recommended || e.Theme == SettingTheme.WindowsServices || ExcludedOptions.Contains(e.Setting.Id)) continue;
            items.Add(Option(e));
        }
        foreach (var s in maximalSettings)
        {
            if (s is not IMaximalItem m) throw new InvalidOperationException($"« {s.Name} » n'a pas de description pour le mode Maximal.");
            items.Add(new(s, m.Group, m.Risk, m.Effect, m.Breaks, m.UserDiag, m.Definitive, m.DefaultChecked));
        }
        return items;
    }

    /// <summary>
    /// Réglages d'alimentation qui ne concernent pas ce PC (<see cref="DeviceForm.NotConcerned"/>) mais qu'Unpark a appliqués : affichés en gris
    /// pour pouvoir les annuler un par un. Ceux qu'Unpark n'a pas appliqués n'apparaissent pas.
    /// </summary>
    public static IReadOnlyList<MaximalItem> NotConcernedApplied(IEnumerable<ISetting> settings, DeviceForm device, Func<string, bool> inBackup) =>
        settings.Where(s => device.NotConcerned(s.Id) is not null && inBackup(s.Id))
            .Select(s => new MaximalItem(s, MaximalGroup.UnparkOptions, MaximalRisk.Breaks, s.Description,
                "Ne correspond pas à ce PC : clique sur « Annuler » pour revenir à l'état d'avant (le mode Recommandé remet ensuite le bon réglage).",
                DefaultChecked: false, NotConcerned: device.NotConcerned(s.Id)))
            .ToList();

    /// <summary>Options d'Unpark jamais dans le mode Maximal de la v1.6.0.</summary>
    public static readonly IReadOnlySet<string> ExcludedOptions = new HashSet<string>
    {
        GamingSettings.MemoryIntegrityId, // rouge, bloquée avec Vanguard ou FACEIT : v1.7.0
    };

    /// <summary>Risque et explication d'une option d'Unpark (réglage existant, décoché dans le mode Recommandé).</summary>
    private static MaximalItem Option(CatalogEntry e)
    {
        var s = e.Setting;
        var managed = e.Note?.Contains("géré par votre organisation", StringComparison.Ordinal) == true;
        var (risk, breaks) = s.Id switch
        {
            GamingSettings.HagsId => (MaximalRisk.Breaks, "Dépend du pilote : parfois mieux, parfois moins bien. Si un jeu saccade, annule-le."),
            GamingSettings.MouseId => (MaximalRisk.Safe, "Rien : la visée devient seulement constante (sans effet sur les FPS)."),
            NetworkSettings.WifiRoamingId => (MaximalRisk.Breaks, "Moins bon si tu te déplaces entre deux bornes Wi-Fi."),
            NetworkSettings.DeliveryOptimizationId => (MaximalRisk.Safe, "Rien : les mises à jour viennent toujours de Microsoft."),
            GameFoldersIndexingSetting.SettingId => (MaximalRisk.Safe, "Les fichiers des dossiers de jeux n'apparaissent plus dans la recherche de Windows."),
            TrueShutdownSetting.SettingId => (MaximalRisk.Safe, "Plus de veille prolongée ni de démarrage rapide sur un PC fixe : le démarrage peut prendre quelques secondes de plus."),
            "privacy.startrecentfiles" => (MaximalRisk.Safe, "On perd la liste des fichiers récents (Démarrer, Explorateur, barre des tâches)."),
            _ when s is IWarnedSetting w => (MaximalRisk.Breaks, w.Warning.Replace(" Continuer ?", "", StringComparison.Ordinal)),
            _ when managed => (MaximalRisk.Safe, "Edge affiche « Votre navigateur est géré par votre organisation » tant que c'est appliqué."),
            _ => (MaximalRisk.Safe, e.Note ?? "Rien d'utile ne casse."),
        };
        return new(s, MaximalGroup.UnparkOptions, risk, s.Description, breaks, UserDiagStatus.None, Definitive: false,
            DefaultChecked: risk == MaximalRisk.Safe && !managed);
    }
}
