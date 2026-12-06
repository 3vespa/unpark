using System.Text.RegularExpressions;
using Unpark.Core.Commands;
using Unpark.Core.Debloat;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace Unpark.Interop;

/// <summary>
/// Applis Windows via l'API PackageManager (Windows 10 et 11), pour le compte connecté à la session seulement.
/// Si Unpark tourne élevé sous un autre compte, la liste est lue pour le SID du compte connecté (FindPackagesForUser), et le retrait
/// passe par l'outil officiel Remove-AppxPackage -User (droits administrateur), car PackageManager ne retire que pour le compte appelant.
/// </summary>
/// <param name="userSid">SID du compte connecté s'il diffère de celui d'Unpark, sinon null (compte d'Unpark).</param>
public sealed partial class WindowsAppxApi(string? userSid = null, ICommandRunner? commands = null) : IAppxApi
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

    public void Remove(string fullName)
    {
        if (userSid is null)
        {
            var result = _manager.RemovePackageAsync(fullName).AsTask().GetAwaiter().GetResult();
            if (result.ExtendedErrorCode is { } error)
                throw new InvalidOperationException($"{result.ErrorText} (0x{error.HResult:X8})");
            return;
        }
        // Noms de paquet et SID : caractères sûrs uniquement (rien d'autre ne passe dans la ligne de commande).
        if (!PackageName().IsMatch(fullName)) throw new InvalidOperationException($"Nom de paquet inattendu : {fullName}");
        if (!Sid().IsMatch(userSid)) throw new InvalidOperationException($"SID inattendu : {userSid}");
        var runner = commands ?? throw new InvalidOperationException("Retrait pour un autre compte impossible : outil de commande absent.");
        var powershell = System.IO.Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var run = runner.Run(powershell,
            $"-NoProfile -NonInteractive -Command \"Remove-AppxPackage -Package '{fullName}' -User '{userSid}' -ErrorAction Stop\"");
        if (!run.Ok) throw new InvalidOperationException($"Remove-AppxPackage a échoué : {run.Text}");
    }

    [GeneratedRegex(@"^[A-Za-z0-9._~\-]{3,200}$")]
    private static partial Regex PackageName();

    [GeneratedRegex(@"^S-1-[0-9\-]{3,180}$")]
    private static partial Regex Sid();
}
