namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Composants jugés par le diagnostic avancé (une carte verte / orange / rouge chacun).</summary>
public enum AdvancedComponent { Processor, Memory, Graphics, Storage, HardwareErrors }

/// <summary>
/// Résultat d'un composant. <paramref name="Score"/> : mesure chiffrée comparable d'un test à l'autre (plus haut = mieux),
/// absente tant que le composant n'a pas de test sous charge.
/// </summary>
public sealed record ComponentResult(AdvancedComponent Component, DiagStatus Status, string Value, string Explanation, double? Score = null);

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
public sealed record CpuMeasures(StressResult Single, StressResult Multi, double? BaseMhz, double? SingleMhz, double? MultiMhz,
    double? PerformanceLimit, int? FirmwareThrottling);

/// <summary>Une étape de test sous charge : son composant, et la mesure (qui renvoie le résultat du composant).</summary>
public sealed record AdvancedStage(AdvancedComponent Component, string Label,
    Func<DiagnosticData, IProgress<string>, CancellationToken, ComponentResult> Run);
