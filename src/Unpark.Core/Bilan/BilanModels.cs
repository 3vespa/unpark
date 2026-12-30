using Unpark.Core.Diagnostics;

namespace Unpark.Core.Bilan;

// « Bilan du PC » (v1.6.3) : écran d'accueil, lecture seule, moins de 10 secondes.
// Rien n'est modifié sans un clic sur « Corriger ». Une lecture impossible donne « Non vérifiable », jamais un faux résultat.

/// <summary>✅ OK, ⚠️ À regarder, ℹ️ Info, « Non vérifiable » (lecture impossible sur ce PC), ou ❌ (v1.8.0 : pilote absent).</summary>
public enum BilanStatus { Ok, Warn, Info, Unknown, Bad }

/// <summary>Bouton « Corriger » : une correction qu'Unpark sait faire sans risque, et que « Tout annuler » sait défaire.</summary>
public abstract record BilanFix;

/// <summary>Passer l'écran à sa fréquence maximale (confirmation, retour automatique après 15 s sans réponse).</summary>
public sealed record RefreshRateFix(RefreshRateAction Rate) : BilanFix;

/// <summary>Appliquer un réglage d'Unpark (sauvegardé avant, relu après, annulable).</summary>
public sealed record SettingFix(string SettingId, bool RequiresRestart) : BilanFix;

/// <summary>
/// v1.8.0 : plusieurs réglages d'Unpark appliqués d'un coup (ligne « Réglages de jeu de Windows » de Mon PC).
/// </summary>
public sealed record SettingsFix(IReadOnlyList<string> SettingIds, bool RequiresRestart) : BilanFix;

/// <summary>v1.8.0 : « Remettre par défaut » une valeur de Windows changée par un autre outil (ids <c>defaut-windows.*</c>).</summary>
public sealed record DefaultFix(string SettingId) : BilanFix;

/// <summary>v1.8.0 : « Remettre comme avant » un ancien réglage d'Unpark (retiré, ou d'un autre type de PC).</summary>
public sealed record LegacyFix(string SettingId) : BilanFix;

/// <summary>Où mène le bouton sous l'explication « Comment faire ».</summary>
public enum HowToTarget { None, Bios, WebPage, WindowsSettings }

/// <summary>Type d'un bouton de ligne (v1.8.0) : page officielle (liste fermée <see cref="OfficialPages"/>), page du Microsoft Store, Paramètres, BIOS.</summary>
public enum BilanLinkKind { WebPage, Store, WindowsSettings, Bios }

/// <summary>Bouton affiché directement sur la ligne (« Page officielle », « Redémarrer dans le BIOS »…). Rien n'est changé par ce bouton.</summary>
public sealed record BilanLink(string Text, BilanLinkKind Kind, string? Uri = null);

/// <summary>
/// « Comment faire » : explication dépliable sur la ligne, avec un bouton facultatif (redémarrer dans le BIOS, page officielle du pilote,
/// page d'Unpark, page de Paramètres). Rien n'est changé par ce bouton sans une confirmation de plus (BIOS) ou un autre clic.
/// </summary>
public sealed record BilanHowTo(string Steps, HowToTarget Target = HowToTarget.None, string? ButtonText = null, string? Uri = null);

public sealed record BilanCheck(string Title, BilanStatus Status, string Value, string Explanation)
{
    public BilanFix? Fix { get; init; }
    public BilanHowTo? HowTo { get; init; }
    /// <summary>Boutons de la ligne (pilotes, BIOS, applis retirées). Vide le plus souvent.</summary>
    public IReadOnlyList<BilanLink> Links { get; init; } = [];
    /// <summary>
    /// v1.8.0 : clé stable du problème pour les notifications (« ecran », « xmp », « pilote-graphique »…), null si la ligne n'en déclenche jamais.
    /// </summary>
    public string? NotifyKey { get; init; }
    /// <summary>v1.8.0 : ligne ℹ️ qui ne demande rien (simple information) : rangée avec les points OK, pas en haut de Mon PC.</summary>
    public bool NothingToDo { get; init; }
}

/// <summary>Appli lancée avec Windows (seulement les activées), pour la ligne « Applis au démarrage ».</summary>
public sealed record BilanStartupApp(string Name, string Command);

/// <summary>
/// Données lues pour le Bilan. Chaque champ null = lecture impossible ou trop longue sur ce PC (affiché « Non vérifiable »).
/// </summary>
public sealed record BilanData(
    IReadOnlyList<DisplayData>? Displays,
    RamData? Ram,
    BoardData? Board,
    IReadOnlyList<GpuData>? Gpus,
    IReadOnlyList<DiskData>? Disks,
    IReadOnlyList<VolumeData>? Volumes,
    string? SystemDrive,
    IReadOnlyList<GameFolder>? Games,
    bool? IsLaptop,
    IReadOnlyList<BilanStartupApp>? Startup,
    bool? GameMode,
    HagsState? Hags,
    bool? VariableRefreshRate,
    BiosData? Bios = null,
    IReadOnlyList<DeviceDriver>? SystemDrivers = null,
    IReadOnlyList<Unpark.Core.Network.NetAdapterInfo>? NetworkAdapters = null,
    Unpark.Core.Hardware.AmdChipsetData? AmdChipsetPackage = null);

/// <summary>BIOS (Win32_BIOS) : version, date de sortie, éditeur (AMI, Phoenix…).</summary>
public sealed record BiosData(string Version, DateTime? Date, string Vendor);

/// <summary>
/// Pilote d'un périphérique « Système » (classe {4d36e97d-…} du registre : DriverDesc, DriverVersion, DriverDate, ProviderName, MatchingDeviceId).
/// Sert au pilote chipset (AMD : PCI\VEN_1022, Intel : PCI\VEN_8086).
/// </summary>
public sealed record DeviceDriver(string Name, string Version, DateTime? Date, string Provider, string HardwareId);

/// <summary>Planification GPU (HwSchMode) : valeur absente = choix de Windows selon la carte et le pilote.</summary>
public enum HagsState { NotSet, On, Off }

/// <summary>Sources du Bilan (vrai Windows ou faux PC des tests). Chaque lecture peut lever une exception : elle devient « Non vérifiable ».</summary>
public interface IBilanSource
{
    IReadOnlyList<DisplayData> Displays();
    RamData Ram();
    BoardData Board();
    /// <summary>Cartes graphiques et pilotes, par WMI seulement (pas de nvidia-smi : trop lent pour le Bilan).</summary>
    IReadOnlyList<GpuData> Gpus();
    IReadOnlyList<DiskData> Disks();
    IReadOnlyList<VolumeData> Volumes();
    /// <summary>Lettre du disque système, « C: ».</summary>
    string SystemDrive();
    IReadOnlyList<GameFolder> Games();
    bool IsLaptop();
    IReadOnlyList<BilanStartupApp> Startup();
    bool GameMode();
    HagsState Hags();
    bool VariableRefreshRate();
    /// <summary>v1.8.0 : BIOS (Win32_BIOS).</summary>
    BiosData Bios();
    /// <summary>v1.8.0 : pilotes des périphériques « Système » (registre, lecture seule).</summary>
    IReadOnlyList<DeviceDriver> SystemDrivers();
    /// <summary>v1.8.0 : cartes réseau physiques (Ethernet et Wi-Fi) et leur pilote.</summary>
    IReadOnlyList<Unpark.Core.Network.NetAdapterInfo> NetworkAdapters();
    /// <summary>Paquet « AMD Chipset Software » des programmes installés (sa version est celle du paquet, pas d'un sous-pilote).</summary>
    Unpark.Core.Hardware.AmdChipsetData AmdChipsetPackage();
}
