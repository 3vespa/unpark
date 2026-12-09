namespace Unpark.Core.Diagnostics;

/// <summary>Résultat du test de la souris : fréquence arrondie à une valeur courante (null : pas assez de mouvements).</summary>
public sealed record MousePollingResult(int? Hz, int Reports, double MeasuredHz);

/// <summary>
/// Taux d'interrogation de la souris à partir des heures d'arrivée de ses rapports Raw Input (WM_INPUT) pendant que l'utilisateur la bouge.
/// Une souris n'envoie rien quand elle ne bouge pas : seuls les écarts courts (mouvement continu) comptent. Le nombre de rapports divisé
/// par la durée de ces écarts résiste aux messages traités par paquets (l'heure d'arrivée bouge, pas le nombre de rapports).
/// </summary>
public static class MousePolling
{
    public static readonly int[] Standard = [125, 250, 500, 1000, 2000, 4000, 8000];
    /// <summary>Écart au-delà duquel la souris est considérée arrêtée.</summary>
    public const double PauseMs = 25;
    public const int MinReports = 150;

    /// <param name="timestamps">Heures d'arrivée (Stopwatch) des rapports avec mouvement, de la souris qui en a envoyé le plus.</param>
    public static MousePollingResult Estimate(IReadOnlyList<long> timestamps, long frequency)
    {
        if (timestamps.Count < MinReports || frequency <= 0) return new(null, timestamps.Count, 0);
        var pause = PauseMs / 1000 * frequency;
        double moving = 0;
        var intervals = 0;
        for (var i = 1; i < timestamps.Count; i++)
        {
            var d = timestamps[i] - timestamps[i - 1];
            if (d < 0 || d > pause) continue;
            moving += d;
            intervals++;
        }
        if (intervals < MinReports || moving <= 0) return new(null, timestamps.Count, 0);
        var measured = intervals / (moving / frequency);
        var nearest = Standard.MinBy(s => Math.Abs(Math.Log(measured / s)));
        var hz = Math.Abs(measured - nearest) <= nearest * 0.2 ? nearest : (int)Math.Round(measured);
        return new(hz, timestamps.Count, measured);
    }
}
