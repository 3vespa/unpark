namespace Unpark.Core;

/// <summary>
/// Emplacements des fichiers d'Unpark : %AppData%\Unpark (préférences, historiques) et %AppData%\Unpark\logs (journal).
/// La sauvegarde « Tout annuler » est dans C:\ProgramData\Unpark\sauvegardes\SID (voir SecureFolder) ; <see cref="BackupFile"/> est
/// son ancien emplacement, repris automatiquement au lancement.
/// </summary>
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
    /// <summary>Derniers échecs d'application (v1.6.0) : la ligne d'un réglage dit encore « Échoué » et pourquoi après un redémarrage.</summary>
    public string FailuresFile => Path.Combine(Root, "echecs.json");
    public string PreferencesFile => Path.Combine(Root, "preferences.json");
    /// <summary>Mises à jour téléchargées et vérifiées, en attente d'installation.</summary>
    public string UpdatesDir => Path.Combine(Root, "updates");
}
