using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Un relevé des compteurs du processeur (null = compteur illisible).</summary>
/// <param name="NominalMhz">Fréquence de base (« Processor Frequency »).</param>
/// <param name="TotalPerformance">Performance moyenne de tous les cœurs, en % de la base (au-dessus de 100 = boost).</param>
/// <param name="MaxCorePerformance">Performance du cœur le plus rapide, en % de la base.</param>
/// <param name="PerformanceLimit">« % Performance Limit » : 100 = aucun bridage ; en dessous, Windows signale un bridage (chauffe, puissance, alimentation).</param>
public sealed record CpuSample(double? NominalMhz, double? TotalPerformance, double? MaxCorePerformance, double? PerformanceLimit);

/// <summary>
/// Compteurs de performance du processeur (« Processor Information »), lus par l'API PDH de Windows : aucun pilote, aucun droit particulier,
/// aucune bibliothèque. La fréquence réelle = « % Processor Performance » × fréquence de base : contrairement à Win32_Processor.CurrentClockSpeed,
/// elle suit le boost. Les compteurs « taux » demandent deux relevés : le premier Sample() donne des null.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CpuCounters : IDisposable
{
    private const uint FmtDouble = 0x00000200;
    private const uint FmtNoCap100 = 0x00008000; // sans plafond à 100 % : le boost dépasse la base
    private const uint MoreData = 0x800007D2;
    private const int ItemSize = 24;              // PDH_FMT_COUNTERVALUE_ITEM_W en 64 bits : pointeur du nom + valeur (16 octets)

    private readonly IntPtr _query;
    private readonly IntPtr _nominal, _total, _cores, _limit;

    public CpuCounters()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) throw new InvalidOperationException("Compteurs du processeur indisponibles.");
        _nominal = Add(@"\Processor Information(_Total)\Processor Frequency");
        _total = Add(@"\Processor Information(_Total)\% Processor Performance");
        _cores = Add(@"\Processor Information(*)\% Processor Performance");
        _limit = Add(@"\Processor Information(_Total)\% Performance Limit");
        PdhCollectQueryData(_query);
    }

    private IntPtr Add(string path) => PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;

    public CpuSample Sample()
    {
        if (PdhCollectQueryData(_query) != 0) return new(null, null, null, null);
        return new(Value(_nominal), Value(_total), MaxCore(), Value(_limit));
    }

    private static double? Value(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return null;
        if (PdhGetFormattedCounterValue(counter, FmtDouble | FmtNoCap100, out _, out var v) != 0 || v.CStatus > 1) return null;
        return v.DoubleValue;
    }

    /// <summary>Cœur le plus rapide (instances « 0,3 »… ; les totaux « _Total » et « 0,_Total » sont écartés).</summary>
    private double? MaxCore()
    {
        if (_cores == IntPtr.Zero) return null;
        uint size = 0;
        var status = PdhGetFormattedCounterArrayW(_cores, FmtDouble | FmtNoCap100, ref size, out _, IntPtr.Zero);
        if (status != MoreData || size == 0) return null;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(_cores, FmtDouble | FmtNoCap100, ref size, out var count, buffer) != 0) return null;
            double? max = null;
            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * ItemSize;
                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                if (name.Contains("_Total", StringComparison.OrdinalIgnoreCase)) continue;
                if ((uint)Marshal.ReadInt32(item + 8) > 1) continue; // CStatus : valeur invalide
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + 16));
                if (max is null || value > max) max = value;
            }
            return max;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose() => PdhCloseQuery(_query);

    [StructLayout(LayoutKind.Explicit)]
    private struct FmtCounterValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out FmtCounterValue value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
