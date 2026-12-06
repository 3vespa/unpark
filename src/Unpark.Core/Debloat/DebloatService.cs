using System.Text.Json;
using Unpark.Core.Logging;

namespace Unpark.Core.Debloat;

/// <summary>Appli installée (paquet Appx/MSIX) pour le compte connecté.</summary>
public sealed record AppxPackageInfo(
    string Name, string FamilyName, string FullName, string DisplayName, bool IsFramework, bool IsResource, bool IsSystem);

/// <summary>Gestion des applis Windows. Implémenté avec PackageManager dans l'appli, remplacé par une fausse version dans les tests.</summary>
public interface IAppxApi
{
    /// <summary>Applis du compte connecté à la session (pas forcément celui sous lequel tourne Unpark).</summary>
    IReadOnlyList<AppxPackageInfo> ListForCurrentUser();
    /// <summary>Retire l'appli pour le compte connecté. Lève une erreur (message Windows) en cas d'échec.</summary>
    void Remove(string fullName);
}

public sealed record DebloatCandidate(AppxPackageInfo Package, string DisplayName, AppPolicy Policy)
{
    public bool DefaultChecked => Policy == AppPolicy.Recommended;
}

/// <summary>Appli retirée par Unpark (réinstallable depuis le Microsoft Store).</summary>
public sealed record RemovedApp(string Name, string FamilyName, string DisplayName, DateTime RemovedUtc)
{
    public string StoreUrl => $"ms-windows-store://pdp/?PFN={FamilyName}";
}

public sealed record DebloatResult(DebloatCandidate App, bool Success, string? Error);

/// <summary>
/// Debloat : retire des applis préinstallées pour l'utilisateur courant seulement.
/// Pas d'« Annuler » possible (une appli retirée doit être réinstallée) : chaque retrait est noté dans
/// %AppData%\Unpark\debloat.json avec le lien Microsoft Store pour la réinstaller.
/// </summary>
public sealed class DebloatService(IAppxApi appx, IActionLog log, string historyFile)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Applis proposées : seulement celles du catalogue (recommandées ou optionnelles). Jamais les composants système,
    /// frameworks, applis « jamais », ni aucune appli inconnue (jeu du Store / Game Pass, éditeur de jeu ou d'anti-triche…).
    /// </summary>
    public IReadOnlyList<DebloatCandidate> Candidates()
    {
        return appx.ListForCurrentUser()
            .Where(p => !p.IsFramework && !p.IsResource && !p.IsSystem)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Select(p =>
            {
                var entry = AppCatalog.Find(p.Name);
                var name = entry?.FrenchName ?? (string.IsNullOrWhiteSpace(p.DisplayName) || p.DisplayName.StartsWith("ms-resource:") ? p.Name : p.DisplayName);
                return new DebloatCandidate(p, name, AppCatalog.PolicyOf(p.Name));
            })
            .Where(c => c.Policy != AppPolicy.Never)
            .OrderBy(c => c.Policy)
            .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Retire les applis, puis relit la liste des applis du compte connecté : une appli encore présente est un échec
    /// (jamais un faux succès), et elle n'entre pas dans l'historique.
    /// </summary>
    public IReadOnlyList<DebloatResult> Remove(IEnumerable<DebloatCandidate> apps)
    {
        var results = RemoveAll(apps);
        if (!results.Any(r => r.Success)) return results;
        HashSet<string> still;
        try { still = appx.ListForCurrentUser().Select(p => p.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase); }
        catch (Exception e)
        {
            log.Error("Debloat : relecture des applis impossible après le retrait", e);
            return results.Select(r => r.Success ? r with { Success = false, Error = $"retrait non vérifié (relecture impossible : {e.Message})" } : r).ToList();
        }
        return results.Select(r =>
        {
            if (!r.Success) return r;
            if (still.Contains(r.App.Package.FullName))
            {
                log.Error($"Vérification : « {r.App.DisplayName} » ({r.App.Package.FullName}) est toujours installée pour ce compte après le retrait");
                return r with { Success = false, Error = "Windows indique qu'elle est toujours installée pour ton compte : rien n'a été retiré." };
            }
            AddToHistory(new RemovedApp(r.App.Package.Name, r.App.Package.FamilyName, r.App.DisplayName, DateTime.UtcNow));
            return r;
        }).ToList();
    }

    private List<DebloatResult> RemoveAll(IEnumerable<DebloatCandidate> apps)
    {
        var results = new List<DebloatResult>();
        foreach (var app in apps)
        {
            // Double sécurité : une appli « jamais » ou inconnue ne peut pas être retirée, même si elle arrive ici.
            if (AppCatalog.PolicyOf(app.Package.Name) == AppPolicy.Never)
            {
                results.Add(new(app, false, "Appli protégée : jamais retirée."));
                continue;
            }
            try
            {
                appx.Remove(app.Package.FullName);
                log.Info($"Debloat : « {app.DisplayName} » ({app.Package.FullName}) retirée pour le compte connecté");
                results.Add(new(app, true, null));
            }
            catch (Exception e)
            {
                log.Error($"Debloat : « {app.DisplayName} » non retirée", e);
                results.Add(new(app, false, e.Message));
            }
        }
        return results;
    }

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
            log.Warn($"Historique du Debloat illisible : {e.Message}");
            return [];
        }
    }

    private void AddToHistory(RemovedApp app)
    {
        var list = History().Where(a => !a.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)).Append(app).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(historyFile)!);
        var tmp = historyFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(list, Json));
        File.Move(tmp, historyFile, overwrite: true);
    }
}
