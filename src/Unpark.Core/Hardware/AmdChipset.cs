using Unpark.Core.Registry;

namespace Unpark.Core.Hardware;

/// <summary>Pilote chipset d'AMD vu dans Windows (lecture seule).</summary>
/// <param name="Installed">Paquet « AMD Chipset Software » (ou ancien « AMD Chipset Drivers ») trouvé dans les programmes installés.</param>
/// <param name="Version">Sa version, si lisible.</param>
/// <param name="VCacheDriver">Service du pilote « AMD 3D V-Cache Performance Optimizer » présent (installé avec le paquet).</param>
public sealed record AmdChipsetData(bool Installed, string? Version, bool VCacheDriver);

/// <summary>
/// Processeurs Ryzen : pilote chipset d'AMD et pilote 3D V-Cache. Sur un Ryzen X3D à deux CCD (7900X3D, 7950X3D, 9900X3D, 9950X3D),
/// le pilote 3D V-Cache, avec le Mode Jeu, envoie les jeux sur le CCD qui a le cache 3D : sans lui, un jeu peut tourner sur l'autre.
/// </summary>
public static class AmdChipset
{
    private static readonly string[] UninstallRoots =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    ];
    private const string Services = @"SYSTEM\CurrentControlSet\Services";

    /// <summary>Lit le paquet et le pilote 3D V-Cache. Rien n'est modifié.</summary>
    public static AmdChipsetData Read(IRegistry registry)
    {
        string? version = null;
        var installed = false;
        foreach (var root in UninstallRoots)
        foreach (var sub in Safe(() => registry.SubKeyNames(RegHive.LocalMachine, root)))
        {
            var name = registry.Get(new RegPath(RegHive.LocalMachine, $@"{root}\{sub}", "DisplayName"))?.Text ?? "";
            if (!IsChipsetPackage(name)) continue;
            installed = true;
            version ??= registry.Get(new RegPath(RegHive.LocalMachine, $@"{root}\{sub}", "DisplayVersion"))?.Text;
        }
        var vcache = Safe(() => registry.SubKeyNames(RegHive.LocalMachine, Services)).Any(s =>
            IsVCacheName(s) || IsVCacheName(registry.Get(new RegPath(RegHive.LocalMachine, $@"{Services}\{s}", "DisplayName"))?.Text ?? ""));
        return new AmdChipsetData(installed, version, vcache);
    }

    public static bool IsChipsetPackage(string displayName) =>
        displayName.Contains("AMD Chipset Software", StringComparison.OrdinalIgnoreCase)
        || displayName.Contains("AMD Chipset Drivers", StringComparison.OrdinalIgnoreCase);

    /// <summary>Service ou nom affiché du pilote 3D V-Cache (« amd3dvcache… », « AMD 3D V-Cache Performance Optimizer »).</summary>
    public static bool IsVCacheName(string name) =>
        name.Contains("3dvcache", StringComparison.OrdinalIgnoreCase) || name.Contains("V-Cache", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ryzen de bureau (pas un processeur pour portable : suffixes U, H, HS, HX… ou « Ryzen AI »).</summary>
    public static bool IsDesktopRyzen(string cpuName)
    {
        var m = System.Text.RegularExpressions.Regex.Match(cpuName, @"Ryzen\s+(?:Threadripper\s+)?\d+\s+(?:PRO\s+)?(\d{4})([A-Z0-9]*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || cpuName.Contains("Ryzen AI", StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = m.Groups[2].Value.ToUpperInvariant();
        return suffix is "" or "X" or "X3D" or "G" or "GE" or "XT" or "F" or "E" or "GT" or "X3D2";
    }

    /// <summary>Ryzen X3D à deux CCD, dont un seul a le cache 3D.</summary>
    public static bool IsDualCcdX3D(string cpuName) =>
        System.Text.RegularExpressions.Regex.IsMatch(cpuName, @"\b(7900X3D|7950X3D|9900X3D|9950X3D)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static IReadOnlyList<string> Safe(Func<IReadOnlyList<string>> read)
    {
        try { return read(); }
        catch { return []; }
    }
}
