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

/// <summary>Description d'un élément de l'ancien mode Maximal (plus affichée depuis la v1.7.0 : gardée avec les réglages, pour annuler).</summary>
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

/// <summary>
/// Ancien mode Maximal (v1.6.0 à v1.6.6), **retiré en v1.7.0** (nouvelle ligne « Ton PC bien réglé, rien d'autre ») : plus aucun élément
/// n'est proposé, plus aucune appli n'est désinstallée, plus aucun service n'est coupé. Ce qui reste ici sert seulement à défaire ce qu'une
/// ancienne version a appliqué (« Tout annuler », carte « Anciens réglages d'Unpark ») : préfixe des identifiants (clés de backup.json) et
/// liste protégée, toujours vérifiée par les tests.
/// </summary>
public static class MaximalMode
{
    /// <summary>Préfixe des identifiants de l'ancien mode Maximal (clés de sauvegarde : ne jamais les renommer).</summary>
    public const string IdPrefix = "maximal.";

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
    /// Valeurs de Windows que le Diagnostic surveille (<see cref="Diagnostics.WindowsDefaults"/>) et qu'un élément de l'ancien mode Maximal changeait :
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
}
