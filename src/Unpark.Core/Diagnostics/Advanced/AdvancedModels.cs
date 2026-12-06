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

/// <summary>Ce que renvoie un lancement : le diagnostic rapide (null s'il a été arrêté avant la fin) et le diagnostic avancé.</summary>
public sealed record AdvancedOutcome(DiagnosticData? Quick, AdvancedRun Run);
