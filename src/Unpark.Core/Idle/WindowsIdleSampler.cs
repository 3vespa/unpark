using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;

namespace Unpark.Core.Idle;

/// <summary>
/// Échantillon de 3 s pour <see cref="IdleCheck"/>, sur un vrai Windows. LECTURE SEULE.
/// Anti-triche : les jeux et les anti-triche ne sont JAMAIS ouverts (même en lecture) : seul leur nom, donné par la liste des processus
/// de Windows, est utilisé. Les autres processus sont ouverts en « information limitée » (temps processeur et chemin du .exe), sans lire
/// leur mémoire.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsIdleSampler
{
    /// <param name="libraryExes">.exe des bibliothèques de jeux déjà lus (sinon lus ici).</param>
    public static IdleSample Sample(IRegistry registry, IReadOnlyCollection<string>? libraryExes = null, TimeSpan? duration = null, CancellationToken cancel = default)
    {
        var exes = libraryExes ?? RunningGames.ScanLibraries(registry, TimeSpan.FromSeconds(3));
        var games = RunningGames.Match(RunningGames.ProcessNames(), exes);
        var skip = new HashSet<string>(games, StringComparer.OrdinalIgnoreCase);
        var self = Environment.ProcessId;

        var before = Times(skip, self);
        var bytesBefore = ReceivedBytes();
        var watch = Stopwatch.StartNew();
        Task.Delay(duration ?? IdleCheck.SampleDuration, cancel).Wait(cancel);
        var after = Times(skip, self);
        var bytesAfter = ReceivedBytes();
        var seconds = watch.Elapsed.TotalSeconds;

        var processes = new List<IdleProcess>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == self || p.Id == 0) continue;
                string name;
                try { name = p.ProcessName; } catch { continue; }
                var closed = skip.Contains(name) || AntiCheat.IsAntiCheatProcess(name);
                double? cpu = null;
                string? path = null;
                if (!closed && before.TryGetValue(p.Id, out var b) && after.TryGetValue(p.Id, out var a))
                {
                    cpu = 100.0 * (a.Cpu - b.Cpu).TotalSeconds / seconds; // % d'un cœur
                    path = a.Path;
                }
                bool hasWindow;
                try { hasWindow = p.MainWindowHandle != IntPtr.Zero; } catch { hasWindow = false; }
                int session;
                try { session = p.SessionId; } catch { session = -1; }
                processes.Add(new IdleProcess(name, p.Id, cpu, hasWindow, path, session == 0));
            }
        }
        double? mbps = bytesBefore is { } x && bytesAfter is { } y && seconds > 0 ? Math.Max(0, (y - x) * 8 / seconds / 1_000_000) : null;
        return new IdleSample(processes, games, mbps, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    /// <summary>Temps processeur et chemin de chaque processus (sauf jeux, anti-triche et Unpark), en information limitée.</summary>
    private static Dictionary<int, (TimeSpan Cpu, string? Path)> Times(HashSet<string> skip, int self)
    {
        var map = new Dictionary<int, (TimeSpan, string?)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                string name;
                try { name = p.ProcessName; } catch { continue; }
                if (p.Id == self || p.Id == 0 || skip.Contains(name) || AntiCheat.IsAntiCheatProcess(name)) continue;
                var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)p.Id);
                if (handle == IntPtr.Zero) continue; // processus protégé : ni temps ni chemin
                try
                {
                    if (!GetProcessTimes(handle, out _, out _, out var kernel, out var user)) continue;
                    var cpu = TimeSpan.FromTicks(kernel + user);
                    var buffer = new StringBuilder(1024);
                    var size = buffer.Capacity;
                    var path = QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
                    map[p.Id] = (cpu, path);
                }
                finally { CloseHandle(handle); }
            }
        }
        return map;
    }

    private static long? ReceivedBytes()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Sum(n => n.GetIPStatistics().BytesReceived);
        }
        catch { return null; }
    }

    /// <summary>
    /// « Fermer » : demande de fermeture de la fenêtre principale (comme un clic sur ✕). Jamais d'arrêt forcé. Refusé si le processus
    /// n'a plus le même nom (identifiant réutilisé) ou n'est pas fermable selon <see cref="IdleCheck.Closable"/>.
    /// </summary>
    public static bool RequestClose(int processId, string expectedName)
    {
        try
        {
            using var p = Process.GetProcessById(processId);
            if (!p.ProcessName.Equals(expectedName, StringComparison.OrdinalIgnoreCase)) return false;
            if (AntiCheat.IsAntiCheatProcess(p.ProcessName)) return false;
            return p.CloseMainWindow();
        }
        catch { return false; }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
