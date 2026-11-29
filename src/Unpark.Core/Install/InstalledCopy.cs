using Unpark.Core.Logging;
using Unpark.Core.Registry;

namespace Unpark.Core.Install;

/// <summary>
/// Version installée par l'installateur (Unpark-Setup-vX.Y.Z.exe, NSIS) : entrée « Applications installées » de Windows.
/// L'installateur écrit cette entrée ; la mise à jour automatique remplace ensuite l'exe sur place (comme pour l'exe portable),
/// donc l'appli tient elle-même à jour la version affichée. L'exe portable n'est jamais concerné (il n'est pas dans ce dossier).
/// </summary>
public static class InstalledCopy
{
    /// <summary>Clé écrite par installer/unpark.nsi (vue 64 bits, comme WindowsRegistry).</summary>
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Unpark";
    public static readonly RegPath InstallLocation = new(RegHive.LocalMachine, UninstallKey, "InstallLocation");
    public static readonly RegPath DisplayVersion = new(RegHive.LocalMachine, UninstallKey, "DisplayVersion");

    /// <summary>true si <paramref name="exePath"/> est l'exe du dossier installé (et pas un exe portable lancé ailleurs).</summary>
    public static bool IsInstalled(IRegistry registry, string? exePath)
    {
        if (string.IsNullOrEmpty(exePath) || registry.Get(InstallLocation)?.Text is not { Length: > 0 } location) return false;
        try
        {
            static string Normalize(string dir) => Path.GetFullPath(dir).TrimEnd('\\', '/');
            return string.Equals(Normalize(Path.GetDirectoryName(exePath)!), Normalize(location), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// Au lancement : si c'est la version installée et que la version affichée par Windows est ancienne (mise à jour
    /// automatique), la corrige. Renvoie true si elle a été corrigée.
    /// </summary>
    public static bool SyncDisplayVersion(IRegistry registry, string? exePath, string version, IActionLog log)
    {
        if (!IsInstalled(registry, exePath)) return false;
        var current = registry.Get(DisplayVersion)?.Text;
        if (current == version) return false;
        registry.Set(DisplayVersion, RegValue.String(version));
        log.Info($"Version affichée dans « Applications installées » : {current ?? "(absente)"} → {version}");
        return true;
    }
}
