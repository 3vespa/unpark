using System.Text.Json;
using Unpark.Core.Logging;

namespace Unpark.Core.Diagnostics;

/// <summary>Dernier diagnostic enregistré : données brutes lues sur le PC, et date.</summary>
public sealed record SavedDiagnostic(DateTime SavedUtc, DiagnosticData Data);

/// <summary>
/// Garde le dernier diagnostic (%AppData%\Unpark\diagnostic.json) pour le réafficher au lancement suivant.
/// On garde les DONNÉES (pas le résultat affiché) : l'analyse, rapide et sans effet sur le PC, est refaite au chargement,
/// avec les règles de la version installée. Un fichier abîmé ou d'un autre format est simplement ignoré.
/// </summary>
public sealed class DiagnosticStore(string file, IActionLog log, Func<DateTime>? utcNow = null)
{
    private const int Format = 1;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly Func<DateTime> _utcNow = utcNow ?? (() => DateTime.UtcNow);

    private sealed record FileContent(int Format, DateTime SavedUtc, DiagnosticData Data);

    public void Save(DiagnosticData data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileContent(Format, _utcNow(), data), Json));
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log.Warn($"Dernier diagnostic non enregistré : {e.Message}");
        }
    }

    public SavedDiagnostic? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            var content = JsonSerializer.Deserialize<FileContent>(File.ReadAllText(file), Json);
            if (content is null || content.Format != Format || content.Data is null) return null;
            return new SavedDiagnostic(content.SavedUtc, content.Data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            log.Warn($"Dernier diagnostic illisible, ignoré : {e.Message}");
            return null;
        }
    }

    /// <summary>« Résultat du 29/11/2026 à 14:02 : relance le diagnostic pour l'actualiser. »</summary>
    public static string SavedText(DateTime savedUtc) =>
        $"Résultat du {savedUtc.ToLocalTime():dd/MM/yyyy à HH:mm} : relance le diagnostic pour l'actualiser.";
}
