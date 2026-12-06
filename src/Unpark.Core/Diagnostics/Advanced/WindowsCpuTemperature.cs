using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Température du processeur sans pilote : d'abord HWiNFO (mémoire partagée, si l'utilisateur l'a lancé avec « Shared Memory Support »),
/// sinon les zones thermiques ACPI de Windows (WMI, approximatif : souvent la carte mère), sinon null (« non disponible »).
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsCpuTemperature
{
    public static CpuTemperature? Read() => ReadHwinfo() ?? ReadWmi();

    /// <summary>Température lue dans HWiNFO, ou null (HWiNFO fermé, partage désactivé ou arrêté).</summary>
    public static CpuTemperature? ReadHwinfo()
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting(HwinfoSensors.MappingName, MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            var header = new byte[HwinfoSensors.HeaderSize];
            view.ReadArray(0, header, 0, header.Length);
            var size = HwinfoSensors.RequiredSize(header);
            if (size <= 0 || size > view.Capacity || size > 64 * 1024 * 1024) return null;
            var all = new byte[size];
            view.ReadArray(0, all, 0, all.Length);
            return HwinfoSensors.CpuTemperature(HwinfoSensors.Parse(all));
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Zone thermique ACPI la plus chaude (MSAcpi_ThermalZoneTemperature, sinon compteur « Thermal Zone Information »), ou null.</summary>
    public static CpuTemperature? ReadWmi()
    {
        foreach (var (scope, query, field) in new[]
        {
            (@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature", "CurrentTemperature"),
            (@"root\cimv2", "SELECT HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation", "HighPrecisionTemperature"),
        })
        {
            try
            {
                var values = WindowsDiagnostics.Wmi(scope, query).Select(o => o[field]).Where(v => v is not null).Select(Convert.ToInt64).ToList();
                if (HwinfoSensors.AcpiCelsius(values) is { } c) return new(c, "zone thermique ACPI de Windows", Exact: false);
            }
            catch
            {
                // Classe absente sur ce PC : source suivante.
            }
        }
        return null;
    }
}
