using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Unpark.Core.Registry;

namespace Unpark.Core.Diagnostics;

/// <summary>
/// Type de démarrage d'un service, lu et changé par le gestionnaire de services de Windows (comme « sc qc » et « sc config »).
/// Valeurs identiques à « Start » dans le registre : 2 = automatique, 3 = manuel, 4 = désactivé.
/// Remplacé par une fausse version dans les tests.
/// </summary>
public interface IServiceConfigApi
{
    /// <summary>Type de démarrage, ou null si le service n'existe pas.</summary>
    int? GetStartType(string service);
    void SetStartType(string service, int startType);
}

/// <summary>
/// Registre vu par les valeurs par défaut de Windows : « HKLM\SYSTEM\CurrentControlSet\Services\X\Start » passe par le gestionnaire
/// de services (QueryServiceConfig, ChangeServiceConfig) au lieu du registre, dont certaines clés de service sont protégées.
/// Les chemins, et donc les clés de sauvegarde de « Tout annuler », restent les mêmes. Tout le reste va au vrai registre.
/// </summary>
public sealed class ServiceStartRegistry(IRegistry inner, IServiceConfigApi services) : IRegistry
{
    private static readonly Regex ServiceKey = new(@"^SYSTEM\\CurrentControlSet\\Services\\([^\\]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Nom du service si ce chemin est son type de démarrage, sinon null.</summary>
    public static string? ServiceOf(RegPath path) =>
        path.Hive == RegHive.LocalMachine && string.Equals(path.Name, "Start", StringComparison.OrdinalIgnoreCase)
        && ServiceKey.Match(path.Key) is { Success: true } m ? m.Groups[1].Value : null;

    public RegValue? Get(RegPath path) =>
        ServiceOf(path) is { } service ? services.GetStartType(service) is { } start ? RegValue.DWord(start) : null : inner.Get(path);

    public void Set(RegPath path, RegValue value)
    {
        if (ServiceOf(path) is not { } service) { inner.Set(path, value); return; }
        if (value.Kind != RegKind.DWord || value.Number is < 2 or > 4)
            throw new InvalidOperationException($"Type de démarrage inattendu pour le service {service} : {value} (rien n'a été changé).");
        services.SetStartType(service, (int)value.Number);
    }

    public void Delete(RegPath path)
    {
        if (ServiceOf(path) is { } service)
            throw new InvalidOperationException($"Le type de démarrage du service {service} ne peut pas être supprimé (rien n'a été changé).");
        inner.Delete(path);
    }

    public IReadOnlyList<string> ValueNames(RegHive hive, string key) => inner.ValueNames(hive, key);
    public IReadOnlyList<string> SubKeyNames(RegHive hive, string key) => inner.SubKeyNames(hive, key);
    public bool IsUserHiveLoaded(string sid) => inner.IsUserHiveLoaded(sid);
}

/// <summary>Gestionnaire de services de Windows (advapi32) : API documentée, avec les droits administrateur d'Unpark.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceConfigApi : IServiceConfigApi
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorInsufficientBuffer = 122;

    public int? GetStartType(string service)
    {
        using var handle = Open(service, ServiceQueryConfig, out var missing);
        if (missing) return null;
        QueryServiceConfigW(handle!, IntPtr.Zero, 0, out var needed);
        if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer) throw Failure($"QueryServiceConfig ({service})");
        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!QueryServiceConfigW(handle!, buffer, needed, out _)) throw Failure($"QueryServiceConfig ({service})");
            return Marshal.ReadInt32(buffer, 4); // QUERY_SERVICE_CONFIG : dwServiceType, puis dwStartType
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void SetStartType(string service, int startType)
    {
        using var handle = Open(service, ServiceChangeConfig, out var missing);
        if (missing) throw new InvalidOperationException($"Le service {service} n'existe pas sur ce PC.");
        if (!ChangeServiceConfigW(handle!, ServiceNoChange, (uint)startType, ServiceNoChange, null, null, IntPtr.Zero, null, null, null, null))
            throw Failure($"ChangeServiceConfig ({service})");
    }

    private static ServiceHandle? Open(string service, uint access, out bool missing)
    {
        missing = false;
        using var manager = OpenSCManagerW(null, null, ScManagerConnect);
        if (manager.IsInvalid) throw Failure("OpenSCManager");
        var handle = OpenServiceW(manager, service, access);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        if (error == ErrorServiceDoesNotExist) { missing = true; return null; }
        throw new Win32Exception(error, $"OpenService ({service}) : {new Win32Exception(error).Message}");
    }

    private static Win32Exception Failure(string call)
    {
        var error = Marshal.GetLastWin32Error();
        return new Win32Exception(error, $"{call} : {new Win32Exception(error).Message}");
    }

    private sealed class ServiceHandle() : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ServiceHandle OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ServiceHandle OpenServiceW(ServiceHandle manager, string service, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfigW(ServiceHandle service, IntPtr config, uint size, out uint needed);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(ServiceHandle service, uint type, uint start, uint error, string? path, string? group,
        IntPtr tag, string? dependencies, string? account, string? password, string? displayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
