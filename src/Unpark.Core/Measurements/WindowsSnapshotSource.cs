using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Unpark.Core.Measurements;

/// <summary>Mesure réelle : liste des processus, GlobalMemoryStatusEx, GetSystemTimes. Lecture seule ; aucun processus n'est ouvert.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSnapshotSource : ISnapshotSource
{
    public int ProcessCount()
    {
        var all = Process.GetProcesses();
        foreach (var p in all) p.Dispose();
        return all.Length;
    }

    public (long Used, long Total) Memory()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref s)) throw new InvalidOperationException("Lecture de la mémoire impossible.");
        return ((long)(s.TotalPhys - s.AvailPhys), (long)s.TotalPhys);
    }

    public double CpuPercent(TimeSpan duration, CancellationToken stop)
    {
        if (!GetSystemTimes(out var idle1, out var kernel1, out var user1)) throw new InvalidOperationException("Lecture du processeur impossible.");
        stop.WaitHandle.WaitOne(duration);
        stop.ThrowIfCancellationRequested();
        if (!GetSystemTimes(out var idle2, out var kernel2, out var user2)) throw new InvalidOperationException("Lecture du processeur impossible.");
        var total = (kernel2 - kernel1) + (user2 - user1); // le temps « kernel » inclut le temps d'inactivité
        return total <= 0 ? 0 : 100.0 * (total - (idle2 - idle1)) / total;
    }

    public TimeSpan Uptime() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);
}
