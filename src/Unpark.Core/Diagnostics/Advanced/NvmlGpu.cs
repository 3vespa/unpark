using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Un relevé des capteurs d'une carte NVIDIA (null = valeur illisible).</summary>
/// <param name="ThrottleReasons">Raisons de baisse de fréquence (bits NVML, voir <see cref="NvmlGpuBits"/>).</param>
public sealed record GpuSample(int? ClockMhz, int? UtilizationPercent, int? TemperatureC, ulong? ThrottleReasons, double? PowerW);

/// <summary>
/// Capteurs d'une carte NVIDIA par NVML (nvml.dll, installée avec le pilote NVIDIA) : fréquence, utilisation, température, raisons de bridage.
/// Lecture seule, en mode utilisateur, sans pilote ajouté : c'est l'interface qu'utilisent nvidia-smi et les overlays. Si nvml.dll est absente
/// (pas de carte NVIDIA, vieux pilote), Open renvoie null et le diagnostic affiche « non disponible ».
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class NvmlGpu : IDisposable
{
    private static readonly object Gate = new();
    private static IntPtr _lib;
    private static int _users;

    private static delegate* unmanaged<int> _init, _shutdown;
    private static delegate* unmanaged<uint*, int> _count;
    private static delegate* unmanaged<uint, IntPtr*, int> _byIndex;
    private static delegate* unmanaged<IntPtr, byte*, uint, int> _name;
    private static delegate* unmanaged<IntPtr, int, uint*, int> _clock, _maxClock, _temperature, _threshold;
    private static delegate* unmanaged<IntPtr, uint*, int> _utilization, _power;
    private static delegate* unmanaged<IntPtr, ulong*, int> _throttle;

    private readonly IntPtr _device;
    private bool _disposed;

    public string Name { get; }
    /// <summary>Fréquence maximale de cette carte (sommet de sa courbe de boost), en MHz.</summary>
    public int? MaxClockMhz { get; }
    /// <summary>Température à laquelle la carte commence à se ralentir pour se protéger (°C).</summary>
    public int? SlowdownC { get; }

    private NvmlGpu(IntPtr device, string name)
    {
        _device = device;
        Name = name;
        uint v;
        MaxClockMhz = _maxClock(device, 0, &v) == 0 ? (int)v : null;           // NVML_CLOCK_GRAPHICS
        SlowdownC = _threshold != null && _threshold(device, 1, &v) == 0 && v > 0 ? (int)v : null; // NVML_TEMPERATURE_THRESHOLD_SLOWDOWN
    }

    /// <summary>
    /// Ouvre la carte NVIDIA dont le nom ressemble le plus à <paramref name="nameHint"/> (la première sinon), ou null si NVML est absente.
    /// </summary>
    public static NvmlGpu? Open(string? nameHint = null)
    {
        lock (Gate)
        {
            if (!Load()) return null;
            if (_init() != 0) return null;
            _users++;
            uint count;
            if (_count(&count) != 0 || count == 0) { Release(); return null; }
            (IntPtr Device, string Name)? best = null;
            for (uint i = 0; i < count; i++)
            {
                IntPtr device;
                if (_byIndex(i, &device) != 0) continue;
                var buffer = stackalloc byte[96];
                var name = "NVIDIA";
                if (_name(device, buffer, 96) == 0)
                {
                    var bytes = new ReadOnlySpan<byte>(buffer, 96);
                    var end = bytes.IndexOf((byte)0);
                    name = Encoding.UTF8.GetString(end >= 0 ? bytes[..end] : bytes);
                }
                if (best is null || (nameHint is not null && nameHint.Contains(name.Replace("NVIDIA ", ""), StringComparison.OrdinalIgnoreCase)))
                    best = (device, name);
            }
            if (best is null) { Release(); return null; }
            return new NvmlGpu(best.Value.Device, best.Value.Name);
        }
    }

    public GpuSample Sample()
    {
        if (_disposed) return new(null, null, null, null, null);
        uint clock, temp, power;
        ulong reasons;
        Utilization util;
        return new(
            _clock(_device, 0, &clock) == 0 ? (int)clock : null,
            _utilization(_device, (uint*)&util) == 0 ? (int)util.Gpu : null,
            _temperature(_device, 0, &temp) == 0 ? (int)temp : null,           // NVML_TEMPERATURE_GPU
            _throttle != null && _throttle(_device, &reasons) == 0 ? reasons : null,
            _power != null && _power(_device, &power) == 0 ? power / 1000.0 : null);
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_disposed) return;
            _disposed = true;
            Release();
        }
    }

    private static void Release()
    {
        if (--_users <= 0) { _users = 0; _shutdown(); }
    }

    private struct Utilization { public uint Gpu; public uint Memory; }

    private static bool Load()
    {
        if (_lib != IntPtr.Zero) return true;
        string[] paths =
        [
            Path.Combine(Environment.SystemDirectory, "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
        ];
        foreach (var path in paths)
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var lib))
            {
                try
                {
                    _init = (delegate* unmanaged<int>)NativeLibrary.GetExport(lib, "nvmlInit_v2");
                    _shutdown = (delegate* unmanaged<int>)NativeLibrary.GetExport(lib, "nvmlShutdown");
                    _count = (delegate* unmanaged<uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetCount_v2");
                    _byIndex = (delegate* unmanaged<uint, IntPtr*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetHandleByIndex_v2");
                    _name = (delegate* unmanaged<IntPtr, byte*, uint, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetName");
                    _clock = (delegate* unmanaged<IntPtr, int, uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetClockInfo");
                    _maxClock = (delegate* unmanaged<IntPtr, int, uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetMaxClockInfo");
                    _temperature = (delegate* unmanaged<IntPtr, int, uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetTemperature");
                    _utilization = (delegate* unmanaged<IntPtr, uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetUtilizationRates");
                    // Facultatives (absentes des très vieux pilotes) : null si introuvables.
                    _threshold = NativeLibrary.TryGetExport(lib, "nvmlDeviceGetTemperatureThreshold", out var t) ? (delegate* unmanaged<IntPtr, int, uint*, int>)t : null;
                    _throttle = NativeLibrary.TryGetExport(lib, "nvmlDeviceGetCurrentClocksThrottleReasons", out var r) ? (delegate* unmanaged<IntPtr, ulong*, int>)r : null;
                    _power = NativeLibrary.TryGetExport(lib, "nvmlDeviceGetPowerUsage", out var p) ? (delegate* unmanaged<IntPtr, uint*, int>)p : null;
                    _lib = lib;
                    return true;
                }
                catch (EntryPointNotFoundException)
                {
                    NativeLibrary.Free(lib);
                }
            }
        return false;
    }
}
