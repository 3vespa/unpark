namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Composants jugés par le diagnostic avancé (une carte verte / orange / rouge chacun).</summary>
/// <remarks>Latency (v1.4.6) : ajoutée à la fin, l'historique enregistre les noms.</remarks>
public enum AdvancedComponent { Processor, Memory, Graphics, Storage, HardwareErrors, Latency }

/// <summary>
/// Résultat d'un composant. <paramref name="Score"/> : mesure chiffrée comparable d'un test à l'autre (plus haut = mieux),
/// absente tant que le composant n'a pas de test sous charge.
/// </summary>
/// <param name="Method">Version de la méthode de mesure (absente = 1). Deux scores de méthodes différentes ne sont jamais comparés.</param>
/// <param name="Disturbance">Programme(s) en arrière-plan qui ont faussé le score (« Windows Defender (MsMpEng) 18 % »), sinon null :
/// ce résultat n'est alors ni comparé, ni utilisé comme référence pour le test suivant.</param>
public sealed record ComponentResult(AdvancedComponent Component, DiagStatus Status, string Value, string Explanation, double? Score = null,
    int? Method = null, string? Disturbance = null);

/// <summary>
/// Un diagnostic avancé, tel qu'il est gardé dans l'historique local (%AppData%\Unpark\diagnostic-avance.json).
/// Seulement des modèles et des résultats : rien d'autre ne sort de la mesure, et rien ne quitte le PC.
/// </summary>
/// <param name="Completed">Faux si le test a été arrêté (par l'utilisateur ou par une sécurité).</param>
/// <param name="StopReason">Pourquoi le test s'est arrêté avant la fin, sinon null.</param>
public sealed record AdvancedRun(
    DateTime StartedUtc,
    DateTime EndedUtc,
    bool Completed,
    string? StopReason,
    string Cpu,
    string Gpu,
    IReadOnlyList<ComponentResult> Results)
{
    public TimeSpan Duration => EndedUtc - StartedUtc;
}

/// <summary>Ce que renvoie un lancement : le diagnostic rapide (null s'il a été arrêté avant sa fin) et le diagnostic avancé.</summary>
public sealed record AdvancedOutcome(DiagnosticData? Quick, AdvancedRun Run);

/// <summary>Mesures du test processeur : charges 1 cœur et tous les cœurs, fréquences relevées, bridage signalé par Windows.</summary>
/// <param name="BaseMhz">Fréquence de base.</param>
/// <param name="SingleMhz">Fréquence du cœur le plus rapide pendant la charge 1 cœur (moyenne).</param>
/// <param name="MultiMhz">Fréquence moyenne de tous les cœurs pendant la charge tous les cœurs.</param>
/// <param name="PerformanceLimit">« % Performance Limit » moyen pendant la charge tous les cœurs (100 = aucun bridage).</param>
/// <param name="FirmwareThrottling">Événements « vitesse du processeur limitée par le microprogramme » pendant le test.</param>
/// <param name="Temperature">Température la plus haute relevée pendant les charges (HWiNFO, sinon zone ACPI), null si non disponible.</param>
/// <param name="CpuName">Nom Windows du processeur (limite de température, CpuReference).</param>
public sealed record CpuMeasures(StressResult Single, StressResult Multi, double? BaseMhz, double? SingleMhz, double? MultiMhz,
    double? PerformanceLimit, int? FirmwareThrottling, CpuTemperature? Temperature = null, string? CpuName = null);

/// <summary>Une étape de test sous charge : son composant, et la mesure (qui renvoie le résultat du composant).</summary>
public sealed record AdvancedStage(AdvancedComponent Component, string Label,
    Func<DiagnosticData, IProgress<string>, CancellationToken, ComponentResult> Run);

/// <summary>Mesures du test du SSD (ou du disque) qui contient Windows, sur un fichier temporaire écrit puis relu.</summary>
/// <param name="Drive">Lecteur testé (« C: »).</param>
/// <param name="Model">Nom du disque (diagnostic rapide), null si inconnu.</param>
/// <param name="Media">Type vu par le diagnostic rapide (« SSD NVMe », « SSD », « HDD (disque dur) »…), null si inconnu.</param>
/// <param name="SeqReadMBps">Lecture séquentielle (blocs de 1 Mo, 8 à la fois), en Mo/s.</param>
/// <param name="SeqWriteMBps">Écriture séquentielle (blocs de 1 Mo, 8 à la fois, écrits jusqu'au disque), en Mo/s.</param>
/// <param name="RandomReadIops">Lectures de 4 Ko au hasard, une à la fois, par seconde.</param>
/// <param name="RandomLatencyUs">Durée moyenne d'une de ces lectures, en microsecondes.</param>
/// <param name="Errors">Blocs relus différents de ceux écrits.</param>
/// <param name="FreePercent">Place libre sur le lecteur avant le test, en %.</param>
/// <param name="Link">Lien PCIe du SSD NVMe (null : SATA, illisible).</param>
/// <param name="TempBeforeC">Température du SSD avant le test (compteurs de fiabilité de Windows), null si illisible ; <paramref name="TempAfterC"/> : juste après.</param>
/// <param name="WriteStartMBps">Écriture pendant le premier quart du fichier ; <paramref name="WriteEndMBps"/> : pendant le dernier quart.</param>
public sealed record StorageMeasures(string Drive, string? Model, string? Media, long FileBytes, double SeqReadMBps, double SeqWriteMBps,
    double RandomReadIops, double RandomLatencyUs, long Errors, double? FreePercent, PcieLink? Link = null, string? Cpu = null,
    int? TempBeforeC = null, int? TempAfterC = null, double WriteStartMBps = 0, double WriteEndMBps = 0);

/// <summary>
/// Lien PCIe d'un SSD NVMe : génération (1 à 5) et nombre de lignes, actuels et maximum du SSD, et maximum de l'emplacement
/// (port PCIe du processeur ou du chipset auquel il est branché), lus dans les propriétés de périphérique de Windows.
/// </summary>
/// <param name="PortFromCpu">Maximum de l'emplacement DÉDUIT du processeur (port du processeur dont la propriété est illisible) :
/// sert aux explications, jamais à un orange (la carte mère peut limiter un port, ex. B450 avec un Ryzen 5000).</param>
public sealed record PcieLink(int Gen, int Width, int SsdMaxGen, int SsdMaxWidth, int? PortMaxGen, int? PortMaxWidth, bool PortFromCpu = false);

/// <summary>Mesures du test de la carte graphique : charge DirectX vérifiée, et capteurs NVIDIA pendant la charge (absents ailleurs).</summary>
/// <param name="Adapter">Carte qui a fait le test (celle qui a le plus de mémoire vidéo).</param>
/// <param name="Sensors">Capteurs lus (NVIDIA par NVML) : fréquence, utilisation, température, bridage.</param>
/// <param name="ClockMhz">Fréquence moyenne pendant la charge (sans les premières secondes).</param>
/// <param name="CardMaxMhz">Fréquence maximale de cette carte (sommet de sa courbe de boost).</param>
/// <param name="RatedBoostMhz">Boost prévu par la fiche technique (GpuReference), null si inconnu.</param>
/// <param name="ThrottleReasons">Toutes les raisons de bridage vues pendant la charge (bits NVML).</param>
public sealed record GpuMeasures(string Adapter, long Dispatches, long Errors, TimeSpan Elapsed, bool Sensors, double? ClockMhz, int? CardMaxMhz,
    int? RatedBoostMhz, double? UtilizationPercent, int? MaxTemperatureC, ulong ThrottleReasons)
{
    /// <summary>Score : lancements de calcul par seconde × 10 (plus haut = plus rapide ; comparable sur le même PC).</summary>
    public double Score => Elapsed.TotalSeconds > 0 ? Dispatches / Elapsed.TotalSeconds * 10 : 0;
}
