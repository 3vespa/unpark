using System.Runtime.Versioning;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;
using Unpark.Core.Startup;

namespace Unpark.Core.Bilan;

/// <summary>
/// Lectures du Bilan sur un vrai Windows. LECTURE SEULE : WMI, registre, liste des applis au démarrage.
/// Rien de lent ni d'externe : pas de nvidia-smi, pas de réseau, aucun processus ouvert (ni de jeu ni d'anti-triche).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsBilanSource(IRegistry registry, StartupService startup, Func<bool> isLaptop, Unpark.Core.Network.INetworkApi network) : IBilanSource
{
    public IReadOnlyList<DisplayData> Displays() => WindowsDiagnostics.ReadDisplays();
    public RamData Ram() => WindowsDiagnostics.ReadRam();
    public BoardData Board() => WindowsDiagnostics.ReadBoard();
    public IReadOnlyList<GpuData> Gpus() => WindowsDiagnostics.ReadGpuDrivers();
    public IReadOnlyList<DiskData> Disks() => WindowsDiagnostics.ReadDisks();
    public IReadOnlyList<VolumeData> Volumes() => WindowsDiagnostics.ReadVolumes();
    public string SystemDrive() => Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
    public IReadOnlyList<GameFolder> Games() => GameLibraries.Find(registry);
    public bool IsLaptop() => isLaptop();

    public IReadOnlyList<BilanStartupApp> Startup() =>
        startup.List().Where(x => x.Enabled).Select(x => new BilanStartupApp(x.Name, x.Command)).ToList();

    /// <summary>Activé par défaut quand la valeur n'existe pas (même lecture que le Diagnostic).</summary>
    public bool GameMode() =>
        registry.Get(new RegPath(RegHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled")) is not { Number: 0 };

    public HagsState Hags() =>
        registry.Get(new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode")) switch
        {
            null => HagsState.NotSet,
            { Number: 2 } => HagsState.On,
            _ => HagsState.Off,
        };

    public bool VariableRefreshRate() => GamingState.VariableRefreshRate(registry);

    public BiosData Bios() => WindowsDiagnostics.ReadBios();
    public IReadOnlyList<DeviceDriver> SystemDrivers() => Bilan.SystemDrivers.Read(registry);
    public IReadOnlyList<Unpark.Core.Network.NetAdapterInfo> NetworkAdapters() => network.Adapters();
    public Unpark.Core.Hardware.AmdChipsetData AmdChipsetPackage() => Unpark.Core.Hardware.AmdChipset.Read(registry);
}
