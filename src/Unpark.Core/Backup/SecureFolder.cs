using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Unpark.Core.Logging;

namespace Unpark.Core.Backup;

/// <summary>
/// Dossier de la sauvegarde « Tout annuler » : C:\ProgramData\Unpark\sauvegardes\SID. Il ne dépend d'aucun profil (ni de celui du
/// compte d'administration utilisé pour l'élévation), et seuls les administrateurs et SYSTEM peuvent y écrire. Sans cette protection,
/// un compte standard pourrait modifier la sauvegarde, et Unpark (élevé) réécrirait ses valeurs dans HKLM lors de « Tout annuler ».
/// Le compte connecté peut lire sa sauvegarde.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SecureFolder
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    /// <summary>C:\ProgramData\Unpark\sauvegardes\SID</summary>
    public static string BackupFolder(string sid) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Unpark", "sauvegardes", sid);

    /// <summary>
    /// Crée (ou vérifie) C:\ProgramData\Unpark, …\sauvegardes et …\SID avec propriétaire « Administrateurs » et droits protégés.
    /// Un dossier existant dont le propriétaire n'est ni « Administrateurs » ni SYSTEM a pu être préparé par un autre compte :
    /// il est mis de côté (renommé, jamais lu ni supprimé) et recréé.
    /// </summary>
    public static void Ensure(string sid, IActionLog log)
    {
        var folder = BackupFolder(sid);
        var backups = Path.GetDirectoryName(folder)!;
        var root = Path.GetDirectoryName(backups)!;
        Secure(root, reader: Users, log);
        Secure(backups, reader: Users, log);
        Secure(folder, reader: new SecurityIdentifier(sid), log);
    }

    private static void Secure(string path, SecurityIdentifier reader, IActionLog log)
    {
        var dir = new DirectoryInfo(path);
        if (dir.Exists && !Trusted(dir))
        {
            var aside = $"{path}.non-fiable-{DateTime.Now:yyyyMMdd-HHmmss}";
            Directory.Move(path, aside);
            log.Warn($"Dossier {path} créé par un autre compte : mis de côté dans {aside} (jamais lu), puis recréé");
            dir = new DirectoryInfo(path);
        }
        var security = new DirectorySecurity();
        security.SetOwner(Admins);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        if (!dir.Exists) dir.Create(security);
        else dir.SetAccessControl(security);
    }

    private static bool Trusted(DirectoryInfo dir)
    {
        var owner = dir.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
        return owner is not null && (owner.Equals(Admins) || owner.Equals(System));
    }
}
