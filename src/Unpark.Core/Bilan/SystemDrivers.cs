using System.Globalization;
using Unpark.Core.Registry;

namespace Unpark.Core.Bilan;

/// <summary>
/// v1.8.0 : pilotes des périphériques de la classe « Système » (chipset), lus dans le registre (LECTURE SEULE) :
/// HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e97d-e325-11ce-bfc1-08002be10318}\0000, 0001… (DriverDesc, DriverVersion, DriverDate,
/// ProviderName, MatchingDeviceId). Plus rapide que WMI (Win32_PnPSignedDriver) et sans rien ouvrir d'autre.
/// </summary>
public static class SystemDrivers
{
    public const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e97d-e325-11ce-bfc1-08002be10318}";

    public static IReadOnlyList<DeviceDriver> Read(IRegistry registry)
    {
        var result = new List<DeviceDriver>();
        foreach (var sub in registry.SubKeyNames(RegHive.LocalMachine, ClassKey))
        {
            if (sub.Length != 4 || !sub.All(char.IsDigit)) continue; // « 0000 »… ; « Properties » est refusé
            string Text(string name) => registry.Get(new RegPath(RegHive.LocalMachine, $@"{ClassKey}\{sub}", name))?.Text?.Trim() ?? "";
            var id = Text("MatchingDeviceId");
            if (id.Length == 0) continue;
            result.Add(new DeviceDriver(Text("DriverDesc"), Text("DriverVersion"), ParseDate(Text("DriverDate")), Text("ProviderName"), id));
        }
        return result;
    }

    /// <summary>« 6-21-2006 » ou « 06/21/2006 » (mois-jour-année, format du registre), sinon null.</summary>
    public static DateTime? ParseDate(string text) =>
        DateTime.TryParseExact(text.Replace('/', '-'), ["M-d-yyyy", "MM-dd-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
