namespace Unpark.Core.Settings;

/// <summary>
/// Récapitulatif après plusieurs réglages : un réglage n'est compté « appliqué » que si le moteur l'a relu en place ; les échecs sont listés
/// avec leur raison, et les réglages ignorés (indisponibles sur ce PC ou refusés à l'avertissement) sont comptés à part.
/// </summary>
public static class ApplySummary
{
    public static string Of(IReadOnlyList<OperationResult> results, int skipped, string restart = "")
    {
        var ok = results.Count(r => r.Success);
        var failed = results.Where(r => !r.Success).ToList();
        var text = $"{ok} réglage(s) appliqué(s) et vérifié(s)";
        if (failed.Count > 0) text += $", {failed.Count} en échec (non appliqué(s), rien n'a été modifié)";
        if (skipped > 0) text += $", {skipped} ignoré(s) (indisponible(s) sur ce PC ou refusé(s))";
        text += ".";
        if (failed.Count > 0) text += "\n\n" + string.Join("\n", failed.Select(f => "• " + f.Message));
        return text + restart;
    }
}
