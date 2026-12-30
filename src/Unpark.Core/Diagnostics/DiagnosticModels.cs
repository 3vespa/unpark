namespace Unpark.Core.Diagnostics;

// Données brutes lues sur le PC (en lecture seule). Chaque champ peut être absent si la lecture a échoué.

public sealed record RamModule(long CapacityBytes, int RatedMts, int ConfiguredMts, int SmbiosType, string Locator, string Bank, string PartNumber);

public sealed record RamData(IReadOnlyList<RamModule> Modules, long TotalBytes, long AvailableBytes);

/// <param name="DeviceName">Nom Windows de l'écran (« \\.\DISPLAY1 »), nécessaire pour changer sa fréquence.</param>
public sealed record DisplayData(string Name, int Width, int Height, int CurrentHz, int MaxHz, string DeviceName = "");

/// <summary>Fabricant de la carte mère et du PC (Win32_BaseBoard, Win32_ComputerSystem) et du processeur, pour le guide XMP / EXPO.</summary>
/// <param name="CpuName">Nom complet du processeur (Win32_Processor.Name), pour la limite de vitesse de RAM de la plateforme.</param>
/// <param name="BoardVersion">v1.8.0 : révision de la carte (Win32_BaseBoard.Version, ex. « 1.0 », « 1.x », souvent « x.x » ou « Default string »).</param>
public sealed record BoardData(string BoardManufacturer, string BoardProduct, string SystemManufacturer, string SystemModel, string CpuManufacturer, string CpuName = "", string BoardVersion = "");

/// <param name="PcieGenMax">Génération maximale possible avec ce système (carte ET carte mère/processeur), selon nvidia-smi.</param>
/// <param name="PcieWidthMax">Largeur annoncée par nvidia-smi : pas fiable comme maximum de la carte (voir GpuPcie).</param>
/// <param name="PcieGenGpuMax">Génération maximale de la carte seule (« pcie.link.gen.gpumax »), si le pilote la donne.</param>
public sealed record NvidiaData(int? TemperatureC, int? PcieGenCurrent, int? PcieGenMax, int? PcieWidthCurrent, int? PcieWidthMax, long? Bar1TotalMiB,
    int? PcieGenGpuMax = null);

public sealed record GpuData(string Name, string DriverVersion, DateTime? DriverDate, NvidiaData? Nvidia, bool NvidiaSmiMissing);

/// <param name="AppCrashes">Plantages d'applis (journal Application, « Application Error » 1000), par appli, du plus fréquent au moins fréquent.</param>
/// <param name="GpuDriverResets">« Le pilote d'affichage a cessé de répondre et a récupéré » (journal Système, Display 4101).</param>
/// <param name="UnexpectedShutdowns">Redémarrages inattendus : Kernel-Power 41 et EventLog 6008 réunis (un même arrêt compte une fois).</param>
public sealed record StabilityData(int Whea, DateTime? LastWhea, int KernelPower41, DateTime? LastKernelPower41, int BugChecks, DateTime? LastBugCheck,
    IReadOnlyList<AppCrash>? AppCrashes = null, int GpuDriverResets = 0, DateTime? LastGpuDriverReset = null,
    int? UnexpectedShutdowns = null, DateTime? LastUnexpectedShutdown = null);

/// <summary>Appli qui a planté : nom du .exe (lu dans le journal, sans ouvrir aucun processus), nombre, dernier plantage.</summary>
public sealed record AppCrash(string App, int Count, DateTime? Last);

public sealed record DiskData(string Model, string Media, string Health, IReadOnlyList<string> DriveLetters);

public sealed record VolumeData(string Letter, long TotalBytes, long FreeBytes);

public sealed record GameFolder(string Launcher, string Path);

public sealed record ProcessUsage(string Name, double Percent);

public sealed record WindowsData(
    string ActivePlan,
    bool? GameMode,
    bool? Hags,
    bool? MemoryIntegrity,
    int StartupEnabled,
    double? IdleCpuPercent,
    IReadOnlyList<ProcessUsage> TopProcesses,
    bool IsLaptop,
    int AppsOnHighPerformanceGpu,
    bool RiotVanguard = false,
    bool? ModernStandby = null,
    int WindowsBuild = 0,
    bool? WindowedOptimizations = null,
    bool? GameBarCaptures = null,
    bool? GameBarBackgroundRecording = null,
    bool? MouseAcceleration = null,
    bool? VariableRefreshRate = null,
    IReadOnlyList<Unpark.Core.Gaming.BackgroundApp>? BackgroundApps = null,
    IReadOnlyList<string>? IndexedGameFolders = null,
    IReadOnlyList<GameGpuPreference>? GameGpuPreferences = null,
    int? PrivacyApplied = null,
    int? PrivacyTotal = null,
    // v1.4.4 : réglages recommandés (cochés par défaut) en place / au total, et réglages optionnels pas encore appliqués.
    int? PrivacyRecommendedApplied = null,
    int? PrivacyRecommendedTotal = null,
    int? PrivacyOptionalAvailable = null,
    string? WindowsEdition = null,
    bool? Hibernation = null,
    bool? FastStartup = null,
    long? HiberfilBytes = null,
    IReadOnlyList<ChangedDefault>? ChangedDefaults = null,
    bool WindowedOptimizationsForcedOff = false,
    // v1.7.0 : plan Équilibré actif (par son GUID, le nom dépend de la langue), et mode d'alimentation sur secteur (null : PC sur batterie ou illisible).
    bool? BalancedActive = null,
    Guid? AcPowerMode = null);

/// <summary>Valeur de Windows changée par un autre optimiseur ou un Windows modifié (voir WindowsDefaults) : identifiant et valeur lue.</summary>
public sealed record ChangedDefault(string Id, string Value);

/// <summary>Choix « Paramètres → Affichage → Graphiques » pour un exe situé dans un dossier de jeux (1 = économie d'énergie, 2 = hautes performances).</summary>
public sealed record GameGpuPreference(string Exe, int Preference);

/// <summary>Cache de shaders du pilote graphique : place occupée, et place libre sur son disque.</summary>
public sealed record ShaderCacheData(string Vendor, long Bytes, string Drive, long? FreeBytes);

/// <param name="Adapter">Carte qui porte la connexion Internet (la vraie carte, même si un VPN est actif).</param>
/// <param name="PowerSaving">Économies d'énergie actives sur les cartes connectées (« Ethernet : Energy Efficient Ethernet (Activé) »).</param>
/// <param name="WifiTuning">Réglages Wi-Fi de la carte qui peuvent être améliorés (roaming, bande préférée).</param>
/// <param name="TopProcesses">Programmes qui ont utilisé le réseau pendant la mesure, du plus gourmand au moins gourmand.</param>
/// <param name="GameServers">Ping vers des centres de données européens de serveurs de jeu.</param>
public sealed record NetworkData(string Target, int Sent, int Received, double? AverageMs, double? JitterMs, double? GatewayAverageMs, bool IsWifi,
    Unpark.Core.Network.NetAdapterInfo? Adapter = null,
    Unpark.Core.Network.WifiLink? Wifi = null,
    IReadOnlyList<string>? PowerSaving = null,
    IReadOnlyList<string>? WifiTuning = null,
    Unpark.Core.Network.DeliveryOptimizationState? DeliveryOptimization = null,
    IReadOnlyList<Unpark.Core.Network.ProcessNetUsage>? TopProcesses = null,
    IReadOnlyList<Unpark.Core.Network.VirtualAdapter>? VirtualAdapters = null,
    IReadOnlyList<Unpark.Core.Network.ServerPing>? GameServers = null);

public sealed record DiagnosticData(
    DateTime Now,
    string WindowsVersion,
    RamData? Ram,
    IReadOnlyList<DisplayData> Displays,
    IReadOnlyList<GpuData> Gpus,
    StabilityData? Stability,
    IReadOnlyList<DiskData> Disks,
    IReadOnlyList<VolumeData> Volumes,
    IReadOnlyList<GameFolder> GameFolders,
    WindowsData? Windows,
    NetworkData? Network,
    BoardData? Board = null,
    ShaderCacheData? ShaderCache = null,
    Unpark.Core.Hardware.AmdChipsetData? AmdChipset = null,
    Unpark.Core.Diagnostics.Latency.LatencyTestResult? Latency = null,
    IReadOnlyList<LegacySettingData>? Legacy = null);

/// <summary>Ancien réglage d'Unpark encore en place (v1.7.0) : identifiant (clé de sauvegarde), nom, et pourquoi il n'est plus proposé.</summary>
public sealed record LegacySettingData(string Id, string Name, string? Reason = null);

// Résultat de l'analyse.

public enum DiagStatus { Green, Orange, Red, Info }

/// <summary>Profil XMP / EXPO de la RAM, vu par le diagnostic rapide.</summary>
/// <summary><see cref="PlatformLimited"/> : la RAM tourne au maximum permis par le processeur et une carte mère non Z (XMP n'y changerait rien).</summary>
public enum XmpState { Unknown, Active, Inactive, PlatformLimited }

/// <summary>Page d'Unpark (ou de Windows) qui corrige le problème.</summary>
public enum DiagFix { None, PowerPlan, Gaming, Startup, Cleanup, DisplaySettings, GraphicsSettings, WindowsUpdate, NotificationSettings, Privacy }

public sealed record DiagCheck(string Title, DiagStatus Status, string Value, string Explanation, DiagFix Fix = DiagFix.None)
{
    /// <summary>Correction directement sur la ligne (sans changer de page), ou null.</summary>
    public DiagAction? Action { get; init; }
}

/// <summary>Correction proposée sur la ligne d'un problème du Diagnostic.</summary>
public abstract record DiagAction;

/// <summary>Bouton « Passer à X Hz » (avec confirmation et retour automatique après 15 s).</summary>
public sealed record RefreshRateAction(string DeviceName, string DisplayName, int Width, int Height, int CurrentHz, int TargetHz) : DiagAction;

/// <summary>Mini-guide dépliable pour activer XMP / EXPO dans le BIOS (impossible depuis Windows).</summary>
public sealed record BiosGuideAction(BiosGuide Guide) : DiagAction;

/// <summary>Bouton « Mettre à jour » : ouvre la page officielle des pilotes du fabricant. Unpark ne télécharge et n'installe rien.</summary>
public sealed record DriverPageAction(string Vendor, string Url) : DiagAction;

/// <summary>
/// Bouton « Réactiver » de l'Intégrité de la mémoire (Riot Vanguard installé) : annule le réglage d'Unpark s'il l'a
/// désactivée, sinon ouvre Sécurité Windows → Isolation du noyau (Unpark n'écrit rien qu'il ne sait pas annuler).
/// </summary>
public sealed record MemoryIntegrityReenableAction : DiagAction;

/// <summary>
/// Bouton « Tester » du ping sous charge (bufferbloat) : lancé seulement à la demande (environ 25 s, transfère beaucoup de données),
/// le résultat remplace la ligne.
/// </summary>
public sealed record BufferbloatTestAction : DiagAction;
/// <summary>Bouton « Réparer Windows » (v1.7.1) : ouvre l'outil de Réglages manuels. Le Diagnostic lui-même ne modifie rien.</summary>
public sealed record OpenRepairAction : DiagAction;

/// <summary>Bouton « Voir le Bilan » : ouvre la page Bilan du PC.</summary>
public sealed record OpenBilanAction : DiagAction;

/// <summary>Bouton qui ouvre une page web officielle dans le navigateur habituel (UserDiag).</summary>
public sealed record OpenWebPageAction(string Url, string Label) : DiagAction;

/// <summary>Test du taux d'interrogation de la souris (3 s de mouvements, Raw Input), seulement à la demande.</summary>
public sealed record MousePollingTestAction : DiagAction;

/// <summary>
/// Bouton « Remettre par défaut » : remet la valeur de Windows changée par un autre optimiseur (réglage WindowsDefaultSetting :
/// sauvegarde avant, relecture après, annulable par « Tout annuler »).
/// </summary>
/// <summary>v1.7.0 : « Remettre comme avant » un ancien réglage d'Unpark (annulation par sa sauvegarde).</summary>
public sealed record RevertLegacyAction(string Id) : DiagAction;

public sealed record RestoreDefaultAction(string Id, string? Label = null, string? Done = null) : DiagAction;

public sealed record DiagSection(string Title, IReadOnlyList<DiagCheck> Checks);
