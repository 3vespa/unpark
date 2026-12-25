using Unpark.Core.Diagnostics;

namespace Unpark.Core.Bilan;

// « Bilan du PC » (v1.6.3) : écran d'accueil, lecture seule, moins de 10 secondes.
// Rien n'est modifié sans un clic sur « Corriger ». Une lecture impossible donne « Non vérifiable », jamais un faux résultat.

/// <summary>✅ OK, ⚠️ À regarder, ℹ️ Info, ou « Non vérifiable » (lecture impossible sur ce PC).</summary>
public enum BilanStatus { Ok, Warn, Info, Unknown }

/// <summary>Bouton « Corriger » : une correction qu'Unpark sait faire sans risque, et que « Tout annuler » sait défaire.</summary>
public abstract record BilanFix;

/// <summary>Passer l'écran à sa fréquence maximale (confirmation, retour automatique après 15 s sans réponse).</summary>
public sealed record RefreshRateFix(RefreshRateAction Rate) : BilanFix;

/// <summary>Appliquer un réglage d'Unpark (sauvegardé avant, relu après, annulable).</summary>
public sealed record SettingFix(string SettingId, bool RequiresRestart) : BilanFix;

/// <summary>Où mène le bouton sous l'explication « Comment faire ».</summary>
public enum HowToTarget { None, Bios, WebPage, UnparkCleanup, UnparkStartup, WindowsSettings }

/// <summary>
/// « Comment faire » : explication dépliable sur la ligne, avec un bouton facultatif (redémarrer dans le BIOS, page officielle du pilote,
/// page d'Unpark, page de Paramètres). Rien n'est changé par ce bouton sans une confirmation de plus (BIOS) ou un autre clic.
/// </summary>
public sealed record BilanHowTo(string Steps, HowToTarget Target = HowToTarget.None, string? ButtonText = null, string? Uri = null);

public sealed record BilanCheck(string Title, BilanStatus Status, string Value, string Explanation)
{
    public BilanFix? Fix { get; init; }
    public BilanHowTo? HowTo { get; init; }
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
    bool? VariableRefreshRate);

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
}
