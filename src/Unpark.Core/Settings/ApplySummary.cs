namespace Unpark.Core.Settings;

/// <summary>
/// Récapitulatif après plusieurs réglages : un réglage n'est compté « appliqué » que si le moteur l'a relu en place ; les échecs sont listés
/// avec leur raison, et les réglages ignorés (indisponibles sur ce PC ou refusés à l'avertissement) sont comptés à part.
/// </summary>
public static class ApplySummary
{
    public static string Of(IReadOnlyList<OperationResult> results, int skipped, string restart = "") =>
        Of(results, Enumerable.Repeat("", skipped).ToList(), restart);

    /// <param name="skipped">Éléments écartés avant l'application, chacun avec sa raison (« Nom : raison ») ; vide : raison non détaillée.</param>
    public static string Of(IReadOnlyList<OperationResult> results, IReadOnlyList<string> skipped, string restart = "")
    {
        var ok = results.Count(r => r.Success);
        var failed = results.Where(r => !r.Success).ToList();
        var text = $"{ok} réglage(s) appliqué(s) et vérifié(s)";
        if (failed.Count > 0) text += $", {failed.Count} en échec (non appliqué(s), rien n'a été modifié)";
        if (skipped.Count > 0) text += $", {skipped.Count} non appliqué(s) car écarté(s) (indisponible(s) sur ce PC ou refusé(s))";
        text += ".";
        if (failed.Count > 0) text += "\n\nEn échec :\n" + string.Join("\n", failed.Select(f => "• " + f.Message));
        var detailed = skipped.Where(l => l.Length > 0).ToList();
        if (detailed.Count > 0) text += "\n\nÉcartés :\n" + string.Join("\n", detailed.Select(l => "• " + l));
        return text + restart;
    }
}
