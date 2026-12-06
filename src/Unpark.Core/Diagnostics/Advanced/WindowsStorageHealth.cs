using System.Management;
using System.Runtime.Versioning;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Température d'un disque par les compteurs de fiabilité du stockage de Windows (MSFT_StorageReliabilityCounter, ce que montre
/// Get-StorageReliabilityCounter) : lecture seule, sans pilote ni outil ajouté, droits administrateur (Unpark les a). null si illisible.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsStorageHealth
{
    public static int? TemperatureC(string driveLetter)
    {
        var letter = driveLetter.TrimEnd(':', '\\')[0];
        var disk = WindowsDiagnostics.Wmi(@"root\Microsoft\Windows\Storage", $"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{letter}'")
            .Select(o => Convert.ToInt64(o["DiskNumber"])).FirstOrDefault(-1);
        if (disk < 0) return null;
        using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", $"SELECT * FROM MSFT_PhysicalDisk WHERE DeviceId = '{disk}'");
        foreach (ManagementObject physical in searcher.Get())
            using (physical)
                foreach (ManagementObject counter in physical.GetRelated("MSFT_StorageReliabilityCounter"))
                    using (counter)
                        if (counter["Temperature"] is { } t && Convert.ToInt32(t) is > 0 and < 120 and var c) return c;
        return null;
    }
}
