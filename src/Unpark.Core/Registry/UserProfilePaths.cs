namespace Unpark.Core.Registry;

/// <summary>
/// Dossiers du profil d'un compte, lus dans son registre (HKCU déjà redirigé vers le compte connecté) comme le fait l'Explorateur :
/// %USERPROFILE% = HKLM\…\ProfileList\SID\ProfileImagePath ; %APPDATA% et %LOCALAPPDATA% = « User Shell Folders » du profil.
/// Toute autre variable (propre au compte d'Unpark) n'est jamais devinée : le chemin est alors considéré comme introuvable.
/// </summary>
public static class UserProfilePaths
{
    public const string UserShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    public const string ShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";

    /// <summary>Dossier du profil (C:\Users\nom), ou null.</summary>
    public static string? ProfileFolder(IRegistry registry, string sid) =>
        registry.Get(new RegPath(RegHive.LocalMachine, $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{sid}", "ProfileImagePath"))?.Text?.TrimEnd('\\');

    /// <summary>Développe %USERPROFILE%, %APPDATA% et %LOCALAPPDATA% pour ce compte. null si une variable n'est pas résolue.</summary>
    public static string? Expand(IRegistry registry, string sid, string? raw) => Expand(registry, sid, raw, depth: 0);

    private static string? Expand(IRegistry registry, string sid, string? raw, int depth)
    {
        if (string.IsNullOrWhiteSpace(raw) || depth > 3) return null;
        var text = raw.Trim();
        if (!Replace(ref text, "%USERPROFILE%", () => ProfileFolder(registry, sid))) return null;
        if (!Replace(ref text, "%APPDATA%", () => Expand(registry, sid, ShellFolder(registry, "AppData"), depth + 1))) return null;
        if (!Replace(ref text, "%LOCALAPPDATA%", () => Expand(registry, sid, ShellFolder(registry, "Local AppData"), depth + 1))) return null;
        return text.Contains('%') ? null : text;
    }

    private static string? ShellFolder(IRegistry registry, string name) => registry.Get(new RegPath(RegHive.CurrentUser, UserShellFolders, name))?.Text;

    private static bool Replace(ref string text, string variable, Func<string?> value)
    {
        if (!text.Contains(variable, StringComparison.OrdinalIgnoreCase)) return true;
        if (value() is not { } v) return false;
        text = text.Replace(variable, v.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>
    /// Dossier TEMP du compte (HKCU\Environment\TEMP, sinon TMP), seulement s'il est dans son profil : un chemin choisi par l'utilisateur
    /// hors de son profil (C:\Windows…) ne doit jamais être vidé par Unpark, qui tourne avec les droits administrateur. null sinon.
    /// </summary>
    public static string? Temp(IRegistry registry, string sid)
    {
        var profile = ProfileFolder(registry, sid);
        if (profile is null) return null;
        foreach (var name in new[] { "TEMP", "TMP" })
        {
            var path = Expand(registry, sid, registry.Get(new RegPath(RegHive.CurrentUser, "Environment", name))?.Text);
            if (path is null) continue;
            return IsInside(path, profile) ? path : null;
        }
        return null;
    }

    /// <summary>Chemin strictement à l'intérieur du dossier (après normalisation, sans « .. »).</summary>
    public static bool IsInside(string path, string folder)
    {
        if (path.Contains("..", StringComparison.Ordinal)) return false;
        var p = path.Replace('/', '\\').TrimEnd('\\') + "\\";
        var f = folder.Replace('/', '\\').TrimEnd('\\') + "\\";
        return p.Length > f.Length && p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }
}
