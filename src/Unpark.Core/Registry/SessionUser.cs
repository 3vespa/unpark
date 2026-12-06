using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace Unpark.Core.Registry;

/// <summary>Un compte Windows : SID et nom lisible (DOMAINE\nom).</summary>
public sealed record WindowsAccount(string Sid, string Name)
{
    public override string ToString() => $"{Name} ({Sid})";
}

/// <summary>
/// Compte sous lequel tourne Unpark (élevé) et compte connecté à la session Windows. Ils diffèrent quand l'élévation passe par un
/// autre compte : compte standard qui tape le mot de passe d'un administrateur, ou « Protection administrateur » de Windows 11
/// (compte d'administration caché du système). Paramètres, l'Explorateur et les jeux lisent le profil du compte connecté :
/// c'est là que les réglages « utilisateur » doivent être écrits et relus.
/// </summary>
/// <param name="Session">Compte connecté à la session, ou null s'il n'a pas pu être identifié (on garde alors le profil d'Unpark).</param>
public sealed record SessionUsers(WindowsAccount Process, WindowsAccount? Session)
{
    /// <summary>Profil où vont les réglages « utilisateur ».</summary>
    public WindowsAccount Target => Session ?? Process;

    /// <summary>Unpark tourne sous un autre compte que celui de la session.</summary>
    public bool Differs => Session is not null && !string.Equals(Session.Sid, Process.Sid, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ligne du journal au démarrage.</summary>
    public string Describe() =>
        Session is null ? $"Compte d'Unpark : {Process} ; compte de la session non identifié : réglages utilisateur écrits dans le profil d'Unpark (HKCU)"
        : Differs ? $"Compte d'Unpark (élevé) : {Process} ; compte connecté : {Session} : réglages utilisateur écrits dans son profil (HKEY_USERS\\{Session.Sid})"
        : $"Compte : {Process} (même compte pour Unpark et la session)";

    /// <summary>
    /// Lit les deux comptes par les API documentées de Windows : jeton du processus, et Services Bureau à distance
    /// (WTSQuerySessionInformation) pour le nom du compte de la session en cours, traduit en SID par LookupAccountName.
    /// Le profil du compte connecté doit être chargé dans HKEY_USERS (c'est toujours le cas pendant sa session).
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static SessionUsers Detect(Action<string>? warn = null)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var process = new WindowsAccount(identity.User!.Value, identity.Name);
        WindowsAccount? session = null;
        try
        {
            var user = QuerySession(WtsUserName);
            var domain = QuerySession(WtsDomainName);
            if (string.IsNullOrEmpty(user)) throw new InvalidOperationException("aucun compte dans cette session");
            var name = string.IsNullOrEmpty(domain) ? user : $@"{domain}\{user}";
            var sid = TranslateToSid(name) ?? FindLoadedProfileSid(user)
                      ?? throw new InvalidOperationException($"SID introuvable pour {name}");
            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
            using var hive = users.OpenSubKey(sid);
            if (hive is null) throw new InvalidOperationException($"profil de {name} non chargé dans HKEY_USERS");
            session = new WindowsAccount(sid, name);
        }
        catch (Exception e)
        {
            warn?.Invoke($"Compte de la session non identifié ({e.Message}) : réglages utilisateur écrits dans le profil d'Unpark");
        }
        return new SessionUsers(process, session);
    }

    [SupportedOSPlatform("windows")]
    private static string? TranslateToSid(string account)
    {
        try { return ((SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier))).Value; }
        catch (Exception e) when (e is IdentityNotMappedException or SystemException) { return null; }
    }

    /// <summary>
    /// Secours (compte en ligne non traduisible hors connexion) : le profil chargé dans HKEY_USERS dont le dossier porte ce nom
    /// (HKLM\…\ProfileList\SID\ProfileImagePath). Seulement s'il y en a exactement un.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string? FindLoadedProfileSid(string user)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var list = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
        if (list is null) return null;
        var loaded = users.GetSubKeyNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matches = list.GetSubKeyNames()
            .Where(sid => sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) || sid.StartsWith("S-1-12-1-", StringComparison.Ordinal))
            .Where(loaded.Contains)
            .Where(sid =>
            {
                using var k = list.OpenSubKey(sid);
                var path = k?.GetValue("ProfileImagePath") as string;
                return path is not null && string.Equals(Path.GetFileName(path.TrimEnd('\\')), user, StringComparison.OrdinalIgnoreCase);
            })
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private const int WtsUserName = 5;
    private const int WtsDomainName = 7;
    private static readonly IntPtr WtsCurrentServer = IntPtr.Zero;
    private const int WtsCurrentSession = -1;

    [SupportedOSPlatform("windows")]
    private static string? QuerySession(int infoClass)
    {
        if (!WTSQuerySessionInformationW(WtsCurrentServer, WtsCurrentSession, infoClass, out var buffer, out _))
            throw new InvalidOperationException($"WTSQuerySessionInformation : erreur {Marshal.GetLastWin32Error()}");
        try { return Marshal.PtrToStringUni(buffer); }
        finally { WTSFreeMemory(buffer); }
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
