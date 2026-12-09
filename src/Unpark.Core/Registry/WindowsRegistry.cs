using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Unpark.Core.Registry;

/// <summary>
/// Le vrai registre Windows, vue 64 bits (l'appli est 64 bits).
/// <see cref="RegHive.CurrentUser"/> est le profil du compte connecté à la session (HKEY_USERS\SID), celui que lisent Paramètres
/// et l'Explorateur, même quand Unpark tourne élevé sous un autre compte. Sans compte identifié, c'est HKCU (profil d'Unpark).
/// </summary>
/// <param name="userSid">SID du compte connecté, ou null pour utiliser HKCU.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsRegistry(string? userSid = null) : IRegistry
{
    /// <summary>Profil utilisé pour HKCU : SID du compte connecté, ou null (HKCU d'Unpark).</summary>
    public string? UserSid { get; } = userSid;

    /// <summary>Racine et chemin de la clé, dans HKEY_USERS\SID pour un profil précis.</summary>
    private (RegistryKey Root, string Key) Locate(RegHive hive, string key, string? pathSid)
    {
        if (hive == RegHive.LocalMachine) return (RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64), key);
        var sid = pathSid ?? UserSid;
        if (sid is null) return (RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64), key);
        return (RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64), $@"{sid}\{key}");
    }

    public bool IsUserHiveLoaded(string sid)
    {
        using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
        using var hive = users.OpenSubKey(sid);
        return hive is not null;
    }

    public RegValue? Get(RegPath path)
    {
        var (root, sub) = Locate(path.Hive, path.Key, path.UserSid);
        using var _ = root;
        using var key = root.OpenSubKey(sub);
        if (key is null) return null;
        var data = key.GetValue(path.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (data is null) return null;
        return key.GetValueKind(path.Name) switch
        {
            RegistryValueKind.DWord => RegValue.DWord(unchecked((uint)(int)data)),
            RegistryValueKind.QWord => RegValue.QWord((long)data),
            RegistryValueKind.String => RegValue.String((string)data),
            RegistryValueKind.ExpandString => RegValue.ExpandString((string)data),
            RegistryValueKind.MultiString => RegValue.MultiString((string[])data),
            RegistryValueKind.Binary => RegValue.Binary((byte[])data),
            var other => throw new NotSupportedException($"Type de valeur non géré : {other} ({path})."),
        };
    }

    public void Set(RegPath path, RegValue value)
    {
        EnsureHiveLoaded(path);
        var (root, sub) = Locate(path.Hive, path.Key, path.UserSid);
        using var _ = root;
        using var key = root.CreateSubKey(sub, writable: true);
        switch (value.Kind)
        {
            case RegKind.DWord: key.SetValue(path.Name, unchecked((int)(uint)value.Number), RegistryValueKind.DWord); break;
            case RegKind.QWord: key.SetValue(path.Name, value.Number, RegistryValueKind.QWord); break;
            case RegKind.String: key.SetValue(path.Name, value.Text ?? "", RegistryValueKind.String); break;
            case RegKind.ExpandString: key.SetValue(path.Name, value.Text ?? "", RegistryValueKind.ExpandString); break;
            case RegKind.MultiString: key.SetValue(path.Name, value.Lines ?? [], RegistryValueKind.MultiString); break;
            case RegKind.Binary: key.SetValue(path.Name, value.Bytes ?? [], RegistryValueKind.Binary); break;
        }
    }

    public IReadOnlyList<string> ValueNames(RegHive hive, string key)
    {
        var (root, sub) = Locate(hive, key, null);
        using var _ = root;
        using var k = root.OpenSubKey(sub);
        return k?.GetValueNames().Where(n => n.Length > 0).ToList() ?? [];
    }

    public IReadOnlyList<string> SubKeyNames(RegHive hive, string key)
    {
        var (root, sub) = Locate(hive, key, null);
        using var _ = root;
        using var k = root.OpenSubKey(sub);
        return k?.GetSubKeyNames().ToList() ?? [];
    }

    public void Delete(RegPath path)
    {
        var (root, sub) = Locate(path.Hive, path.Key, path.UserSid);
        using var _ = root;
        using var key = root.OpenSubKey(sub, writable: true);
        key?.DeleteValue(path.Name, throwOnMissingValue: false);
    }

    /// <summary>Jamais de clé créée à la racine de HKEY_USERS : le profil visé doit être chargé (session ouverte).</summary>
    private void EnsureHiveLoaded(RegPath path)
    {
        if (path.Hive != RegHive.CurrentUser || (path.UserSid ?? UserSid) is not { } sid) return;
        if (!IsUserHiveLoaded(sid))
            throw new InvalidOperationException($"Le profil Windows {sid} n'est pas chargé (ce compte n'a pas de session ouverte) : rien n'a été écrit.");
    }
}
