using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Lien PCIe du SSD qui porte un lecteur (« C: ») : lecture seule des propriétés de périphérique de Windows (cfgmgr32, comme le Gestionnaire
/// de périphériques), sans pilote ni accès au disque. Disque → contrôleur NVMe (PCI) → port PCIe parent (processeur ou chipset).
/// Toute valeur absente ou incohérente donne null : le diagnostic se passe alors du lien.
/// </summary>
[SupportedOSPlatform("windows")]
public static unsafe class WindowsPcie
{
    // DEVPKEY_PciDevice_* (pciprop.h) : 9 vitesse actuelle, 10 largeur actuelle, 11 vitesse max, 12 largeur max.
    // Vitesse = champ du registre PCIe : 1 = 2,5 GT/s (Gen1), 2 = 5 (Gen2), 3 = 8 (Gen3), 4 = 16 (Gen4), 5 = 32 (Gen5), 6 = 64 (Gen6).
    private static readonly Guid PciDevice = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62");
    private const uint CurrentSpeed = 9, CurrentWidth = 10, MaxSpeed = 11, MaxWidth = 12;
    private const uint DevpropTypeUint32 = 0x7;

    /// <summary>
    /// Lien du disque qui porte <paramref name="driveLetter"/>, avec le texte brut pour le journal ; (null, raison) sinon.
    /// <paramref name="cpuGen"/> : génération PCIe du processeur, utilisée quand le maximum d'un port AMD du processeur est illisible.
    /// </summary>
    public static (PcieLink? Link, string Log) ForDrive(string driveLetter, int? cpuGen = null)
    {
        var letter = driveLetter.TrimEnd(':', '\\');
        var disk = WindowsDiagnostics.Wmi(@"root\Microsoft\Windows\Storage", $"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{letter[0]}'")
            .Select(o => Convert.ToInt64(o["DiskNumber"])).FirstOrDefault(-1);
        if (disk < 0) return (null, "disque du lecteur introuvable");
        var pnp = WindowsDiagnostics.Wmi(@"root\cimv2", $"SELECT PNPDeviceID FROM Win32_DiskDrive WHERE Index = {disk}")
            .Select(o => o["PNPDeviceID"] as string).FirstOrDefault(id => !string.IsNullOrEmpty(id));
        if (pnp is null) return (null, $"disque {disk} sans identifiant PnP");
        if (CM_Locate_DevNodeW(out var node, pnp, 0) != 0) return (null, $"périphérique {pnp} introuvable");

        // Remonter jusqu'au premier périphérique PCI : le contrôleur NVMe (directement parent du disque avec le pilote de Windows).
        uint controller = 0;
        for (var i = 0; i < 4 && controller == 0; i++)
        {
            if (CM_Get_Parent(out var parent, node, 0) != 0) break;
            if (DeviceId(parent)?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true) controller = parent;
            node = parent;
        }
        if (controller == 0) return (null, "contrôleur PCI introuvable (SSD SATA, USB ou RAID)");
        var gen = Read(controller, CurrentSpeed);
        var width = Read(controller, CurrentWidth);
        var ssdGen = Read(controller, MaxSpeed);
        var ssdWidth = Read(controller, MaxWidth);
        int? portGen = null, portWidth = null;
        string? portId = null, aboveId = null;
        if (CM_Get_Parent(out var port, controller, 0) == 0)
        {
            portId = DeviceId(port);
            if (portId?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true)
            {
                portGen = Read(port, MaxSpeed);
                portWidth = Read(port, MaxWidth);
                if (CM_Get_Parent(out var above, port, 0) == 0) aboveId = DeviceId(above);
            }
        }
        var raw = $"contrôleur {DeviceId(controller)} : actuel {gen}/x{width}, max SSD {ssdGen}/x{ssdWidth}, " +
                  $"emplacement {portId ?? "?"} (sous {aboveId ?? "?"}) : max {portGen?.ToString() ?? "non lu"}/x{portWidth?.ToString() ?? "non lu"}";
        var link = Validate(gen, width, ssdGen, ssdWidth, portGen, portWidth);
        if (link is { PortMaxGen: null } && IsAmdCpuPort(portId, aboveId) && cpuGen is >= 1 and <= 6 && link.Gen <= cpuGen)
        {
            link = link with { PortMaxGen = cpuGen, PortMaxWidth = null, PortFromCpu = true };
            raw += $" → port du processeur AMD, maximum déduit du processeur : Gen{cpuGen}";
        }
        return (link, raw);
    }

    /// <summary>
    /// Port PCIe du processeur AMD : pont AMD (VEN_1022) directement sous le complexe racine PCI (ACPI PNP0A08 / PNP0A03).
    /// Les ports du chipset sont derrière d'autres ponts PCI. (Chez Intel, les ports du chipset sont aussi sous la racine : pas de déduction.)
    /// Exemple : PCI\VEN_1022&amp;DEV_1634 (Renoir / Cezanne, Ryzen 4000 et 5000 G, 5500, 5700).
    /// </summary>
    public static bool IsAmdCpuPort(string? portId, string? aboveId) =>
        portId?.StartsWith(@"PCI\VEN_1022&", StringComparison.OrdinalIgnoreCase) == true
        && aboveId is not null
        && (aboveId.StartsWith(@"ACPI\PNP0A08", StringComparison.OrdinalIgnoreCase) || aboveId.StartsWith(@"ACPI\PNP0A03", StringComparison.OrdinalIgnoreCase));

    /// <summary>Lien cohérent, ou null (valeurs hors des plages PCIe, ou lien actuel plus rapide que le maximum annoncé).</summary>
    public static PcieLink? Validate(int? gen, int? width, int? ssdGen, int? ssdWidth, int? portGen, int? portWidth)
    {
        static bool G(int? g) => g is >= 1 and <= 6;
        static bool W(int? w) => w is 1 or 2 or 4 or 8 or 16;
        if (!G(gen) || !W(width) || !G(ssdGen) || !W(ssdWidth) || gen > ssdGen || width > ssdWidth) return null;
        if (!G(portGen) || !W(portWidth) || gen > portGen) (portGen, portWidth) = (null, null);
        return new(gen!.Value, width!.Value, ssdGen!.Value, ssdWidth!.Value, portGen, portWidth);
    }

    private static int? Read(uint node, uint pid)
    {
        var key = new DevPropKey { Fmtid = PciDevice, Pid = pid };
        uint value, size = 4;
        return CM_Get_DevNode_PropertyW(node, &key, out var type, &value, ref size, 0) == 0 && type == DevpropTypeUint32 && size == 4
            ? (int)value : null;
    }

    private static string? DeviceId(uint node)
    {
        var buffer = stackalloc char[512];
        return CM_Get_Device_IDW(node, buffer, 512, 0) == 0 ? new string(buffer) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey { public Guid Fmtid; public uint Pid; }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_IDW(uint devInst, char* buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_PropertyW(uint devInst, DevPropKey* key, out uint type, void* buffer, ref uint size, uint flags);
}
