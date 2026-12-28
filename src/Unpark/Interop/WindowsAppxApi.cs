using Unpark.Core.Debloat;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace Unpark.Interop;

/// <summary>
/// Liste des applis Windows via l'API PackageManager (Windows 10 et 11), pour le compte connecté à la session (FindPackagesForUser).
/// LECTURE SEULE depuis la v1.7.0 : Unpark ne désinstalle plus aucune appli. La liste sert seulement à reconnaître le logiciel du
/// constructeur d'un portable (forme du PC).
/// </summary>
/// <param name="userSid">SID du compte connecté s'il diffère de celui d'Unpark, sinon null (compte d'Unpark).</param>
public sealed class WindowsAppxApi(string? userSid = null) : IAppxApi
{
    private readonly PackageManager _manager = new();

    public IReadOnlyList<AppxPackageInfo> ListForCurrentUser()
    {
        var list = new List<AppxPackageInfo>();
        foreach (var p in _manager.FindPackagesForUser(userSid ?? string.Empty))
        {
            try
            {
                string display;
                try { display = p.DisplayName; } catch { display = ""; }
                list.Add(new AppxPackageInfo(
                    p.Id.Name, p.Id.FamilyName, p.Id.FullName, display,
                    p.IsFramework, p.IsResourcePackage, p.SignatureKind == PackageSignatureKind.System));
            }
            catch
            {
                // Paquet illisible : ignoré.
            }
        }
        return list;
    }
}
