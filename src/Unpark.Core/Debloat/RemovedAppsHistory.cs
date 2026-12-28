using System.Text.Json;
using Unpark.Core.Logging;

namespace Unpark.Core.Debloat;

/// <summary>Appli installée (paquet Appx/MSIX) pour le compte connecté.</summary>
public sealed record AppxPackageInfo(
    string Name, string FamilyName, string FullName, string DisplayName, bool IsFramework, bool IsResource, bool IsSystem);

/// <summary>
/// Liste des applis Windows (lecture seule). Implémenté avec PackageManager dans l'appli, remplacé par une fausse version dans les tests.
/// v1.7.0 : plus de retrait d'appli (le Debloat et le mode Maximal sont retirés).
/// </summary>
public interface IAppxApi
{
    /// <summary>Applis du compte connecté à la session (pas forcément celui sous lequel tourne Unpark).</summary>
    IReadOnlyList<AppxPackageInfo> ListForCurrentUser();
}

/// <summary>Appli retirée par une ancienne version d'Unpark (réinstallable depuis le Microsoft Store, si Microsoft l'y propose encore).</summary>
public sealed record RemovedApp(string Name, string FamilyName, string DisplayName, DateTime RemovedUtc)
{
    /// <summary>Page de l'appli dans le Microsoft Store : l'ouvrir ne télécharge rien.</summary>
    public string StoreUrl => "ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(FamilyName);
}

/// <summary>
/// v1.7.0 : historique des applis qu'une ancienne version d'Unpark a désinstallées (debloat.json), en lecture seule. Unpark ne désinstalle
/// plus rien et ne réinstalle rien à la place de l'utilisateur : la page Optimiser propose seulement d'ouvrir la page du Store de chaque appli.
/// </summary>
public sealed class RemovedAppsHistory(IActionLog log, string historyFile)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public IReadOnlyList<RemovedApp> History()
    {
        try
        {
            return File.Exists(historyFile)
                ? JsonSerializer.Deserialize<List<RemovedApp>>(File.ReadAllText(historyFile), Json) ?? []
                : [];
        }
        catch (Exception e)
        {
            log.Warn($"Historique des applis retirées illisible : {e.Message}");
            return [];
        }
    }
}
