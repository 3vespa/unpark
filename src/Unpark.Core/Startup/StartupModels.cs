using Unpark.Core.Registry;

namespace Unpark.Core.Startup;

public enum StartupSource
{
    RunUser,
    RunMachine,
    RunMachine32,
    FolderUser,
    FolderCommon,
    LogonTask,
}

/// <summary>Un programme lancé au démarrage de Windows.</summary>
public sealed record StartupEntry(
    StartupSource Source,
    string Name,
    string Command,
    bool Enabled,
    /// <summary>Valeur StartupApproved qui active/désactive l'entrée (null pour une tâche planifiée).</summary>
    RegPath? ApprovedPath,
    /// <summary>Chemin de la tâche planifiée (null sinon).</summary>
    string? TaskPath)
{
    /// <summary>Identifiant stable, utilisé comme clé dans backup.json.</summary>
    public string Id => $"startup:{Source}:{(Source == StartupSource.LogonTask ? TaskPath : Name)}";

    /// <summary>
    /// Programme utilisé par un anti-triche ou par Sécurité Windows : Unpark refuse de le désactiver (null sinon).
    /// </summary>
    public string? Protection => Unpark.Core.Gaming.AntiCheat.StartupProtection(Name, Command);

    public string DisplayName => Source is StartupSource.FolderUser or StartupSource.FolderCommon && Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
        ? Name[..^4]
        : Name;

    public string SourceText => Source switch
    {
        StartupSource.RunUser => "Registre (utilisateur)",
        StartupSource.RunMachine => "Registre (tous les utilisateurs)",
        StartupSource.RunMachine32 => "Registre (tous les utilisateurs, 32 bits)",
        StartupSource.FolderUser => "Dossier Démarrage (utilisateur)",
        StartupSource.FolderCommon => "Dossier Démarrage (tous les utilisateurs)",
        StartupSource.LogonTask => "Tâche planifiée (ouverture de session)",
        _ => Source.ToString(),
    };
}

/// <summary>Tâche planifiée déclenchée à l'ouverture de session (hors tâches de Microsoft).</summary>
public sealed record LogonTask(string Path, string Name, string Command, bool Enabled);

/// <summary>Planificateur de tâches. Remplacé par une fausse version dans les tests.</summary>
public interface ILogonTaskApi
{
    IReadOnlyList<LogonTask> List();
    void SetEnabled(string path, bool enabled);
}

/// <summary>Dossiers Démarrage (utilisateur et commun).</summary>
public sealed record StartupFolders(string User, string Common)
{
    public static StartupFolders Default => new(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));

    private const string UserShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    private const string ShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";

    /// <summary>
    /// Dossiers du compte connecté. Si Unpark tourne sous le même compte, ceux de Windows pour ce compte ; sinon, le dossier Démarrage
    /// lu dans le profil du compte connecté (registre déjà redirigé vers lui), comme le fait l'Explorateur.
    /// </summary>
    public static StartupFolders For(SessionUsers? users, IRegistry registry) =>
        users is { Differs: true } u ? Default with { User = UserStartup(registry, u.Target.Sid) ?? "" } : Default;

    /// <summary>
    /// « User Shell Folders\Startup » du profil (HKCU redirigé), avec %USERPROFILE% (ProfileList\SID\ProfileImagePath) et %APPDATA%
    /// remplacés par les dossiers de ce compte ; à défaut « Shell Folders\Startup » (chemin déjà développé). null si introuvable.
    /// </summary>
    internal static string? UserStartup(IRegistry registry, string sid)
    {
        var profile = registry.Get(new RegPath(RegHive.LocalMachine, $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{sid}", "ProfileImagePath"))?.Text;
        string? Expand(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var text = raw;
            if (text.Contains("%USERPROFILE%", StringComparison.OrdinalIgnoreCase))
            {
                if (profile is null) return null;
                text = text.Replace("%USERPROFILE%", profile.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            if (text.Contains("%APPDATA%", StringComparison.OrdinalIgnoreCase))
            {
                var appData = Expand(registry.Get(new RegPath(RegHive.CurrentUser, UserShellFolders, "AppData"))?.Text);
                if (appData is null) return null;
                text = text.Replace("%APPDATA%", appData.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            return text.Contains('%') ? null : text; // autre variable : propre au compte d'Unpark, on ne devine pas
        }
        return Expand(registry.Get(new RegPath(RegHive.CurrentUser, UserShellFolders, "Startup"))?.Text)
               ?? registry.Get(new RegPath(RegHive.CurrentUser, ShellFolders, "Startup"))?.Text;
    }
}
