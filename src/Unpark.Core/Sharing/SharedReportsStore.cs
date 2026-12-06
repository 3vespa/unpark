using System.Text.Json;
using Unpark.Core.Logging;

namespace Unpark.Core.Sharing;

/// <summary>Chiffre les codes de suppression sur ce PC (DPAPI dans l'appli ; sans effet dans les tests).</summary>
public interface ISecretProtector
{
    string Protect(string secret);
    string Unprotect(string protectedSecret);
}

/// <summary>Un envoi fait depuis ce PC (« Mes rapports en ligne »).</summary>
public sealed record SharedReport(string Id, DateTime SentUtc, string? Url, string? PublicUrl, bool Stats, string Summary, string ProtectedCode);

/// <summary>
/// Liste locale des envois (%AppData%\Unpark\rapports-en-ligne.json), sans compte : c'est le code de suppression, gardé chiffré
/// sur ce PC, qui permet de supprimer. Perdre ce fichier = ne plus pouvoir supprimer soi-même (demande alors sur le Discord).
/// </summary>
public sealed class SharedReportsStore(string file, ISecretProtector protector, IActionLog log)
{
    private const int Format = 1;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private sealed record FileContent(int Format, List<SharedReport> Reports);
    private readonly object _lock = new();

    public IReadOnlyList<SharedReport> Load()
    {
        lock (_lock) return Read().OrderByDescending(r => r.SentUtc).ToList();
    }

    public SharedReport Add(ShareResponse response, ShareFlags flags, string summary, DateTime sentUtc)
    {
        var entry = new SharedReport(response.Id, sentUtc, response.Url, response.PublicUrl, flags.Stats, summary, protector.Protect(response.DeleteCode));
        lock (_lock)
        {
            var list = Read();
            list.RemoveAll(r => r.Id == entry.Id);
            list.Add(entry);
            Write(list);
        }
        return entry;
    }

    public string DeleteCode(SharedReport report) => protector.Unprotect(report.ProtectedCode);

    public void Remove(string id)
    {
        lock (_lock)
        {
            var list = Read();
            if (list.RemoveAll(r => r.Id == id) > 0) Write(list);
        }
    }

    private List<SharedReport> Read()
    {
        try
        {
            if (!File.Exists(file)) return [];
            var content = JsonSerializer.Deserialize<FileContent>(File.ReadAllText(file), Json);
            return content is { Format: Format, Reports: not null } ? content.Reports : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Warn($"Liste des rapports en ligne illisible : {e.Message}");
            return [];
        }
    }

    // Erreur d'écriture remontée : l'utilisateur doit savoir que le code n'est pas gardé.
    private void Write(List<SharedReport> list)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new FileContent(Format, list), Json));
        File.Move(tmp, file, overwrite: true);
    }
}
