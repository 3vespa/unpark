namespace Unpark.Core.Logging;

public interface IActionLog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

/// <summary>
/// Journal de toutes les actions : un fichier par jour, %AppData%\Unpark\logs\unpark-AAAA-MM-JJ.log.
/// Les journaux de plus de 60 jours sont supprimés au démarrage. Une erreur d'écriture du journal ne bloque jamais l'appli.
/// </summary>
public sealed class ActionLog : IActionLog
{
    private const int KeepDays = 60;
    private readonly string _dir;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();

    public ActionLog(string dir, Func<DateTime>? now = null)
    {
        _dir = dir;
        _now = now ?? (() => DateTime.Now);
        try
        {
            Directory.CreateDirectory(_dir);
            PurgeOld();
        }
        catch
        {
            // Dossier inaccessible : on continue sans journal plutôt que de planter.
        }
    }

    public string CurrentFile => Path.Combine(_dir, $"unpark-{_now():yyyy-MM-dd}.log");

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("ATTENTION", message);
    public void Error(string message, Exception? exception = null) =>
        Write("ERREUR", exception is null ? message : $"{message} — {Describe(exception)}");

    /// <summary>
    /// Erreur et ses causes : « XamlParseException : … → FileNotFoundException : … System.Windows.Controls.Ribbon … ».
    /// La vraie cause est souvent l'erreur interne (cas de la v0.11.0).
    /// </summary>
    public static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var e = exception; e is not null && parts.Count < 6; e = e.InnerException)
        {
            if (e is AggregateException { InnerExceptions.Count: > 1 } agg)
            {
                parts.Add($"{e.GetType().Name} : {string.Join(" | ", agg.InnerExceptions.Take(3).Select(i => $"{i.GetType().Name} : {i.Message}"))}");
                break;
            }
            parts.Add($"{e.GetType().Name} : {e.Message}");
        }
        return string.Join(" → ", parts);
    }

    /// <summary>
    /// UTF-8 avec BOM : Windows PowerShell 5.1 (Select-String, Get-Content) et le Bloc-notes reconnaissent alors les accents
    /// (« priorité » et non « priorit� »). Le BOM n'est écrit qu'en tête d'un fichier neuf.
    /// </summary>
    internal static readonly System.Text.UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);

    private string? _bomChecked;

    private void Write(string level, string message)
    {
        var line = $"{_now():yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}";
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(_dir);
                var file = CurrentFile;
                if (_bomChecked != file)
                {
                    AddBomIfMissing(file);
                    _bomChecked = file;
                }
                File.AppendAllText(file, line, Utf8Bom); // fichier neuf : BOM puis la ligne ; fichier existant : la ligne seule
            }
            catch
            {
                // Pas de journal plutôt qu'un plantage.
            }
        }
    }

    /// <summary>Journal du jour commencé par une version précédente (sans BOM) : BOM ajouté une fois, contenu inchangé.</summary>
    private static void AddBomIfMissing(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length == 0) return;
        var head = new byte[3];
        using (var read = File.OpenRead(file))
            if (read.Read(head, 0, 3) == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return;
        var bytes = File.ReadAllBytes(file);
        var tmp = file + ".tmp";
        using (var write = File.Create(tmp))
        {
            write.Write(Utf8Bom.GetPreamble());
            write.Write(bytes);
        }
        File.Move(tmp, file, overwrite: true);
    }

    private void PurgeOld()
    {
        var limit = _now().Date.AddDays(-KeepDays);
        foreach (var file in Directory.EnumerateFiles(_dir, "unpark-*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (DateTime.TryParseExact(name["unpark-".Length..], "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var day) && day < limit)
                File.Delete(file);
        }
    }
}
