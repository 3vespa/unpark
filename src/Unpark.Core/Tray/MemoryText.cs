namespace Unpark.Core.Tray;

/// <summary>
/// v1.8.0 : ligne du journal qui note la mémoire d'Unpark quand il est près de l'horloge, pour vérifier l'objectif
/// (moins de 50 Mo de mémoire privée en fond). Mêmes chiffres que le Gestionnaire des tâches et que <c>Get-Process Unpark</c>.
/// </summary>
public static class MemoryText
{
    /// <summary>Objectif en fond, en Mo de mémoire privée.</summary>
    public const int TargetMb = 50;

    public static double Mb(long bytes) => Math.Round(bytes / 1024d / 1024d, 1);

    public static string Line(string when, long privateBytes, long workingSet, long managedHeap) =>
        $"Mémoire ({when}) : privée {Format(privateBytes)}, active {Format(workingSet)}, dont objets .NET {Format(managedHeap)}"
        + (Mb(privateBytes) <= TargetMb ? "" : $" (au-dessus de l'objectif de {TargetMb} Mo)");

    private static string Format(long bytes) => Mb(bytes).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " Mo";
}
