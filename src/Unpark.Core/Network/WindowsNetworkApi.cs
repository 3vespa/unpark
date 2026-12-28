using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Unpark.Core.Commands;

namespace Unpark.Core.Network;

/// <summary>
/// Cartes réseau sur un vrai Windows. Lecture : WMI (MSFT_NetAdapter, MSFT_NetAdapterAdvancedPropertySettingData, les classes
/// derrière Get-NetAdapter) et l'API Wi-Fi documentée (wlanapi.dll). Écriture : Set-NetAdapterAdvancedProperty puis Restart-NetAdapter,
/// les commandes officielles de Windows. Aucun pilote, aucun réglage TCP caché.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsNetworkApi(ICommandRunner commands) : INetworkApi
{
    private const string Scope = @"root\StandardCimv2";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(3);
    private readonly Lock _lock = new();
    private (DateTime At, IReadOnlyList<NetAdapterInfo> Value)? _adapters;
    private (DateTime At, IReadOnlyList<NetAdvancedProperty> Value)? _properties;

    public IReadOnlyList<NetAdapterInfo> Adapters()
    {
        lock (_lock)
        {
            if (_adapters is { } c && DateTime.UtcNow - c.At < CacheFor) return c.Value;
        }
        var list = Wmi("SELECT * FROM MSFT_NetAdapter").Select(o =>
        {
            var name = Str(o, "Name");
            var description = Str(o, "InterfaceDescription");
            var medium = UInt(o, "NdisPhysicalMedium");
            var kind = medium is 1 or 9 ? NetKind.Wifi
                : medium == 14 ? NetKind.Ethernet
                : description.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) || description.Contains("Wireless", StringComparison.OrdinalIgnoreCase) ? NetKind.Wifi
                : description.Contains("Ethernet", StringComparison.OrdinalIgnoreCase) ? NetKind.Ethernet
                : NetKind.Other;
            var physical = !Bool(o, "Virtual") && (Bool(o, "HardwareInterface") || Bool(o, "ConnectorPresent")) && !NetworkRules.IsVirtual(name, description);
            var speed = (long)Math.Min(long.MaxValue, Math.Max(ULong(o, "ReceiveLinkSpeed"), ULong(o, "Speed")));
            DateTime? driverDate = DateTime.TryParse(Str(o, "DriverDate"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) ? d : null;
            return new NetAdapterInfo(name, description, Str(o, "InterfaceGuid"), (int)UInt(o, "InterfaceIndex"), kind,
                UInt(o, "MediaConnectState") == 1, physical, speed, driverDate, Str(o, "DriverVersionString"));
        }).ToList();
        lock (_lock) _adapters = (DateTime.UtcNow, list);
        return list;
    }

    public IReadOnlyList<NetAdvancedProperty> AdvancedProperties()
    {
        lock (_lock)
        {
            if (_properties is { } c && DateTime.UtcNow - c.At < CacheFor) return c.Value;
        }
        var guids = Adapters().ToDictionary(a => a.Name, a => a.Guid, StringComparer.OrdinalIgnoreCase);
        var list = Wmi("SELECT * FROM MSFT_NetAdapterAdvancedPropertySettingData")
            .Select(o => (Adapter: Str(o, "Name"), Object: o))
            .Where(x => guids.ContainsKey(x.Adapter))
            .Select(x => new NetAdvancedProperty(
                guids[x.Adapter], x.Adapter, Str(x.Object, "RegistryKeyword"), Str(x.Object, "DisplayName"), Str(x.Object, "DisplayValue"),
                (x.Object["RegistryValue"] as string[])?.FirstOrDefault() ?? "",
                (x.Object["ValidRegistryValues"] as string[]) ?? [], (x.Object["ValidDisplayValues"] as string[]) ?? []))
            .Where(p => p.Keyword.Length > 0)
            .ToList();
        lock (_lock) _properties = (DateTime.UtcNow, list);
        return list;
    }

    private static readonly Regex SafeKeyword = new(@"^\*?[A-Za-z0-9_.\-]{1,64}$");
    private static readonly Regex SafeValue = new(@"^[A-Za-z0-9_.\- ]{0,64}$");
    private static readonly Regex SafeGuid = new(@"^\{[0-9A-Fa-f\-]{36}\}$");

    public void SetAdvancedProperties(string adapterGuid, IReadOnlyList<(string Keyword, string Value)> values, bool? allowTurnOff = null)
    {
        if (!SafeGuid.IsMatch(adapterGuid)) throw new ArgumentException($"Identifiant de carte inattendu : {adapterGuid}");
        foreach (var (k, v) in values)
            if (!SafeKeyword.IsMatch(k) || !SafeValue.IsMatch(v)) throw new ArgumentException($"Propriété inattendue : {k} = {v}");

        // Toutes les propriétés d'abord, sans redémarrer la carte ; puis un seul redémarrage (une seule coupure).
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine($"$a = Get-NetAdapter -IncludeHidden | Where-Object {{ $_.InterfaceGuid -eq '{adapterGuid}' }} | Select-Object -First 1");
        script.AppendLine("if (-not $a) { [Console]::Error.WriteLine('Carte réseau introuvable.'); exit 3 }");
        foreach (var (k, v) in values)
            script.AppendLine($"Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword '{k}' -RegistryValue '{v}' -NoRestart");
        if (allowTurnOff is { } allow)
            script.AppendLine($"Set-NetAdapterPowerManagement -Name $a.Name -AllowComputerToTurnOffDevice {(allow ? "Enabled" : "Disabled")} -NoRestart");
        script.AppendLine("$wasUp = $a.Status -eq 'Up'");
        script.AppendLine("Restart-NetAdapter -Name $a.Name -Confirm:$false");
        // Carte connectée avant : on attend qu'elle le soit de nouveau (20 s au plus), pour que l'état relu juste après soit le bon.
        script.AppendLine("if ($wasUp) { $end = (Get-Date).AddSeconds(20); while ((Get-NetAdapter -Name $a.Name).Status -ne 'Up' -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500 } }");

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ToString()));
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var result = commands.Run(powershell, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}");
        lock (_lock) { _adapters = null; _properties = null; _turnOff = null; }
        if (!result.Ok)
            throw new InvalidOperationException($"Windows a refusé de changer les propriétés de la carte réseau ({result.Text}).");
    }

    private (DateTime At, IReadOnlyDictionary<string, bool> Value)? _turnOff;

    /// <summary>
    /// « Autoriser l'ordinateur à éteindre ce périphérique » de chaque carte physique, lu par Get-NetAdapterPowerManagement (valeurs
    /// Enabled / Disabled ; Unsupported ignoré). Gardé 3 secondes, comme les autres lectures.
    /// </summary>
    public IReadOnlyDictionary<string, bool> TurnOffAllowed()
    {
        lock (_lock)
        {
            if (_turnOff is { } c && DateTime.UtcNow - c.At < CacheFor) return c.Value;
        }
        const string script = "Get-NetAdapter -Physical | ForEach-Object { $pm = Get-NetAdapterPowerManagement -Name $_.Name -ErrorAction SilentlyContinue; " +
                              "if ($pm) { \"$($_.InterfaceGuid)|$($pm.AllowComputerToTurnOffDevice)\" } }";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var result = commands.Run(powershell, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}");
        var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (result.Ok)
            foreach (var line in result.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (line.Split('|') is [var guid, var state] && SafeGuid.IsMatch(guid))
                {
                    if (state.Equals("Enabled", StringComparison.OrdinalIgnoreCase)) map[guid] = true;
                    else if (state.Equals("Disabled", StringComparison.OrdinalIgnoreCase)) map[guid] = false;
                }
        lock (_lock) _turnOff = (DateTime.UtcNow, map);
        return map;
    }

    // ---------- Connexion limitée (INetworkCostManager, API documentée de Windows) ----------

    public bool? IsMetered()
    {
        object? manager = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")); // NetworkListManager
            manager = type is null ? null : Activator.CreateInstance(type);
            if (manager is not INetworkCostManager costs) return null;
            return costs.GetCost(out var cost, IntPtr.Zero) == 0 ? NetworkRules.IsMeteredCost(cost) : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (manager is not null && Marshal.IsComObject(manager)) Marshal.ReleaseComObject(manager);
        }
    }

    [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetworkCostManager
    {
        [PreserveSig] int GetCost(out uint cost, IntPtr destIPAddr);
        [PreserveSig] int GetDataPlanStatus(IntPtr dataPlanStatus, IntPtr destIPAddr);
        [PreserveSig] int SetDestinationAddresses(uint length, IntPtr destIPAddrList, short append);
    }

    // ---------- Wi-Fi (wlanapi.dll, API documentée) ----------

    public WifiLink? Wifi()
    {
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) != 0) return null;
        try
        {
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out var list) != 0) return null;
            try
            {
                var count = Marshal.ReadInt32(list, 0);
                for (var i = 0; i < count; i++)
                {
                    // WLAN_INTERFACE_INFO : GUID (16 octets), description (256 caractères), état (4 octets) = 532 octets, après 8 octets d'en-tête.
                    var item = list + 8 + i * 532;
                    var guid = Marshal.PtrToStructure<Guid>(item);
                    var state = Marshal.ReadInt32(item, 16 + 512);
                    if (state != 1) continue; // wlan_interface_state_connected
                    if (ReadLink(handle, guid) is { } link) return link;
                }
                return null;
            }
            finally { WlanFreeMemory(list); }
        }
        finally { WlanCloseHandle(handle, IntPtr.Zero); }
    }

    /// <summary>
    /// Nom du réseau Wi-Fi connecté (SSID) et nom du profil, lus seulement pour les MASQUER dans un rapport partagé ou copié :
    /// jamais affichés, jamais envoyés, jamais écrits dans le journal.
    /// </summary>
    public static IReadOnlyList<string> ConnectedWifiNames()
    {
        var names = new List<string>();
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) != 0) return names;
            try
            {
                if (WlanEnumInterfaces(handle, IntPtr.Zero, out var list) != 0) return names;
                try
                {
                    var count = Marshal.ReadInt32(list, 0);
                    for (var i = 0; i < count; i++)
                    {
                        var item = list + 8 + i * 532;
                        var guid = Marshal.PtrToStructure<Guid>(item);
                        if (Marshal.ReadInt32(item, 16 + 512) != 1) continue;
                        if (WlanQueryInterface(handle, ref guid, 7, IntPtr.Zero, out var size, out var data, out _) != 0) continue;
                        try
                        {
                            if (size < 588) continue;
                            // Profil : 256 caractères à l'octet 8 ; SSID : longueur (4 octets) puis 32 octets, à l'octet 520.
                            if (Marshal.PtrToStringUni(data + 8) is { Length: > 0 } profile) names.Add(profile);
                            var length = Math.Clamp(Marshal.ReadInt32(data, 520), 0, 32);
                            var ssid = new byte[length];
                            Marshal.Copy(data + 524, ssid, 0, length);
                            if (length > 0) names.Add(System.Text.Encoding.UTF8.GetString(ssid));
                        }
                        finally { WlanFreeMemory(data); }
                    }
                }
                finally { WlanFreeMemory(list); }
            }
            finally { WlanCloseHandle(handle, IntPtr.Zero); }
        }
        catch { /* pas de Wi-Fi : rien à masquer */ }
        return names.Distinct().ToList();
    }

    private static WifiLink? ReadLink(IntPtr handle, Guid guid)
    {
        // WLAN_CONNECTION_ATTRIBUTES (opcode 7) : état, mode, profil (512 octets), puis WLAN_ASSOCIATION_ATTRIBUTES à l'octet 520.
        if (WlanQueryInterface(handle, ref guid, 7, IntPtr.Zero, out var size, out var data, out _) != 0) return null;
        byte[] bssid;
        int signal, rxKbps;
        try
        {
            if (size < 588) return null;
            const int assoc = 520;
            bssid = new byte[6];
            Marshal.Copy(data + assoc + 40, bssid, 0, 6);       // DOT11_SSID (36) + type de réseau (4)
            signal = Marshal.ReadInt32(data, assoc + 56);         // + BSSID (6) + bourrage (2) + type PHY (4) + index PHY (4)
            rxKbps = Marshal.ReadInt32(data, assoc + 60);
        }
        finally { WlanFreeMemory(data); }

        var channel = 0;
        if (WlanQueryInterface(handle, ref guid, 8, IntPtr.Zero, out var csize, out var cdata, out _) == 0)
        {
            try { if (csize >= 4) channel = Marshal.ReadInt32(cdata); }
            finally { WlanFreeMemory(cdata); }
        }

        // Fréquence et puissance (dBm) de la borne connectée, dans la liste des bornes visibles.
        int? rssi = null;
        var band = WifiBand.Unknown;
        if (WlanGetNetworkBssList(handle, ref guid, IntPtr.Zero, 1, false, IntPtr.Zero, out var bssList) == 0)
        {
            try
            {
                var items = Marshal.ReadInt32(bssList, 4);
                for (var i = 0; i < items; i++)
                {
                    var entry = bssList + 8 + i * 360; // WLAN_BSS_ENTRY : 360 octets
                    var mac = new byte[6];
                    Marshal.Copy(entry + 40, mac, 0, 6);
                    if (!mac.AsSpan().SequenceEqual(bssid)) continue;
                    rssi = Marshal.ReadInt32(entry, 56);
                    band = NetworkRules.BandFromFrequencyKhz((uint)Marshal.ReadInt32(entry, 92));
                    break;
                }
            }
            finally { WlanFreeMemory(bssList); }
        }
        if (band == WifiBand.Unknown) band = NetworkRules.BandFromChannel(channel);
        return new WifiLink(Math.Clamp(signal, 0, 100), rssi is < 0 and > -120 ? rssi : null, band, channel, rxKbps / 1000);
    }

    // ---------- Outils ----------

    private static List<ManagementBaseObject> Wmi(string query)
    {
        using var searcher = new ManagementObjectSearcher(Scope, query);
        return searcher.Get().Cast<ManagementBaseObject>().ToList();
    }

    private static object? Prop(ManagementBaseObject o, string name)
    {
        try { return o[name]; }
        catch (ManagementException) { return null; } // propriété absente sur cette version de Windows
    }

    private static string Str(ManagementBaseObject o, string name) => Prop(o, name)?.ToString() ?? "";
    private static uint UInt(ManagementBaseObject o, string name) => Prop(o, name) is { } v ? Convert.ToUInt32(v) : 0;
    private static ulong ULong(ManagementBaseObject o, string name) => Prop(o, name) is { } v ? Convert.ToUInt64(v) : 0;
    private static bool Bool(ManagementBaseObject o, string name) => Prop(o, name) is true;

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved,
        out uint dataSize, out IntPtr data, out int opcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetNetworkBssList(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr dot11Ssid, int bssType,
        [MarshalAs(UnmanagedType.Bool)] bool securityEnabled, IntPtr reserved, out IntPtr bssList);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
