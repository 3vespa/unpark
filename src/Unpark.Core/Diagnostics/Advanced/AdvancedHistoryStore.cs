using System.Text.Json;
using System.Text.Json.Serialization;
using Unpark.Core.Logging;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Historique local des diagnostics avancés (%AppData%\Unpark\diagnostic-avance.json) pour comparer avant / après.
/// Les <see cref="MaxRuns"/> derniers tests, du plus ancien au plus récent. Rien n'est envoyé.
/// Un fichier abîmé ou d'un autre format est ignoré (et remplacé au test suivant).
/// </summary>
public sealed class AdvancedHistoryStore(string file, IActionLog log)
{
    public const int MaxRuns = 20;
    private const int Format = 1;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        // Couleurs et composants en texte : un fichier reste lisible si l'ordre des valeurs change dans une version future.
        Converters = { new JsonStringEnumConverter() },
    };

    private sealed record FileContent(int Format, IReadOnlyList<AdvancedRun> Runs);

    public IReadOnlyList<AdvancedRun> Load()
    {
        try
        {
            if (!File.Exists(file)) return [];
            var content = JsonSerializer.Deserialize<FileContent>(File.ReadAllText(file), Json);
            if (content is null || content.Format != Format || content.Runs is null) return [];
            return content.Runs.Where(r => r?.Results is not null).OrderBy(r => r.StartedUtc).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            log.Warn($"Historique du diagnostic avancé illisible, ignoré : {e.Message}");
            return [];
        }
    }

    /// <summary>Ajoute un test et garde les <see cref="MaxRuns"/> plus récents. Renvoie l'historique enregistré.</summary>
    public IReadOnlyList<AdvancedRun> Add(AdvancedRun run)
    {
        var runs = Load().Append(run).OrderBy(r => r.StartedUtc).TakeLast(MaxRuns).ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileContent(Format, runs), Json));
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log.Warn($"Diagnostic avancé non enregistré dans l'historique : {e.Message}");
        }
        return runs;
    }
}
