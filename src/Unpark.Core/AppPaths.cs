namespace Unpark.Core;

/// <summary>Emplacements des fichiers d'Unpark : %AppData%\Unpark (sauvegarde) et %AppData%\Unpark\logs (journal).</summary>
public sealed class AppPaths(string root)
{
    public static AppPaths Default { get; } =
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Unpark"));

    public string Root { get; } = root;
    public string BackupFile => Path.Combine(Root, "backup.json");
    public string LogsDir => Path.Combine(Root, "logs");
    public string DebloatHistoryFile => Path.Combine(Root, "debloat.json");
    public string DiagnosticFile => Path.Combine(Root, "diagnostic.json");
    /// <summary>Historique local des diagnostics avancés (20 derniers), pour comparer avant / après.</summary>
    public string AdvancedHistoryFile => Path.Combine(Root, "diagnostic-avance.json");
    /// <summary>Rapports envoyés en ligne depuis ce PC, avec leurs codes de suppression chiffrés (DPAPI).</summary>
    public string SharedReportsFile => Path.Combine(Root, "rapports-en-ligne.json");
    public string PreferencesFile => Path.Combine(Root, "preferences.json");
    /// <summary>Mises à jour téléchargées et vérifiées, en attente d'installation.</summary>
    public string UpdatesDir => Path.Combine(Root, "updates");
}
