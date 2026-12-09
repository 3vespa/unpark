using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Durées relevées pour une routine DPC ou ISR (adresse dans le noyau).</summary>
public sealed class RoutineStats
{
    public bool Isr;
    public double MaxUs;
    public double TotalUs;
    public long Count;
}

/// <summary>Pilote chargé dans le noyau : adresse de début, taille, nom du fichier (« nvlddmkm.sys »).</summary>
public sealed record KernelModule(ulong Base, ulong Size, string Name);

/// <summary>Un pilote dans le résultat : pire durée d'une routine, temps total, nombre d'exécutions.</summary>
public sealed record DriverLatency(string Driver, double MaxUs, double TotalMs, long Count, bool Isr);

/// <summary>
/// Mesure de latence DPC/ISR (diagnostic avancé) : durée des routines de pilotes exécutées en priorité haute.
/// <paramref name="Busy"/> : une autre application (LatencyMon, WPR, xperf…) utilise déjà la session du noyau, rien n'a été mesuré.
/// </summary>
public sealed record LatencyMeasures(double Seconds, long Events, long Lost, double MaxDpcUs, double MaxIsrUs, IReadOnlyList<DriverLatency> Drivers,
    bool Busy = false, string? Error = null)
{
    public DriverLatency? Worst => Drivers.MaxBy(d => d.MaxUs);
}

/// <summary>Regroupement par pilote (pur, testé sous Linux).</summary>
public static class DpcLatency
{
    /// <summary>Durée de la mesure.</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(30);

    public static LatencyMeasures Summarize(IReadOnlyDictionary<ulong, RoutineStats> routines, IReadOnlyList<KernelModule> modules,
        double seconds, long events, long lost)
    {
        var sorted = modules.Where(m => m.Size > 0).OrderBy(m => m.Base).ToArray();
        string Owner(ulong address)
        {
            int lo = 0, hi = sorted.Length - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                var m = sorted[mid];
                if (address < m.Base) hi = mid - 1;
                else if (address >= m.Base + m.Size) lo = mid + 1;
                else return m.Name;
            }
            return "pilote non identifié";
        }
        var drivers = routines
            .GroupBy(r => (Name: Owner(r.Key), r.Value.Isr))
            .Select(g => new DriverLatency(g.Key.Name, g.Max(x => x.Value.MaxUs), g.Sum(x => x.Value.TotalUs) / 1000, g.Sum(x => x.Value.Count), g.Key.Isr))
            .OrderByDescending(d => d.MaxUs)
            .ToList();
        return new LatencyMeasures(seconds, events, lost,
            drivers.Where(d => !d.Isr).Select(d => d.MaxUs).DefaultIfEmpty(0).Max(),
            drivers.Where(d => d.Isr).Select(d => d.MaxUs).DefaultIfEmpty(0).Max(),
            drivers);
    }

    /// <summary>Ajoute une exécution (appelé pour chaque événement DPC ou ISR).</summary>
    public static void Add(Dictionary<ulong, RoutineStats> routines, ulong routine, double us, bool isr)
    {
        if (us < 0 || us > 1_000_000) return; // horodatage incohérent
        if (!routines.TryGetValue(routine, out var s)) routines[routine] = s = new RoutineStats { Isr = isr };
        s.Count++;
        s.TotalUs += us;
        if (us > s.MaxUs) s.MaxUs = us;
    }
}

/// <summary>
/// Session ETW du noyau (« NT Kernel Logger ») en temps réel, avec les événements DPC, ISR et chargement de pilotes : la méthode de
/// LatencyMon et de WPR, une API documentée de Windows. Aucun pilote n'est installé, aucun processus n'est ouvert ni lu.
/// Si la session est déjà prise par un autre outil, rien n'est fait (et sa session n'est jamais arrêtée).
/// </summary>
[SupportedOSPlatform("windows")]
public static class EtwDpcTrace
{
    private const string KernelLoggerName = "NT Kernel Logger";
    private static readonly Guid SystemTraceControlGuid = new("9e814aad-3204-11d2-9a82-006008a86939");
    private static readonly Guid PerfInfoGuid = new("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
    private static readonly Guid ImageLoadGuid = new("2cb15d1d-5fc1-11d2-abe1-00a0c911f518");

    private const uint FlagProcess = 0x1, FlagImageLoad = 0x4, FlagDpc = 0x20, FlagInterrupt = 0x40;
    private const uint RealTimeMode = 0x100;
    private const uint WnodeFlagTracedGuid = 0x20000;
    private const uint ControlStop = 1;
    private const uint ProcessTraceModeRealTime = 0x100, ProcessTraceModeRawTimestamp = 0x1000, ProcessTraceModeEventRecord = 0x10000000;
    private const int ErrorAlreadyExists = 183;
    private const ushort HeaderFlag32Bit = 0x20;

    public static LatencyMeasures Measure(TimeSpan duration, CancellationToken stop)
    {
        var propsSize = Marshal.SizeOf<EventTraceProperties>();
        var total = propsSize + 2048;
        var buffer = Marshal.AllocHGlobal(total);
        var routines = new Dictionary<ulong, RoutineStats>();
        var modules = new List<KernelModule>();
        var counter = new long[1];
        IntPtr loggerName = IntPtr.Zero, logfile = IntPtr.Zero;
        try
        {
            Fill(buffer, total, propsSize);
            var status = StartTraceW(out var session, KernelLoggerName, buffer);
            if (status == ErrorAlreadyExists)
                return new LatencyMeasures(0, 0, 0, 0, 0, [], Busy: true);
            if (status != 0) throw new InvalidOperationException($"session ETW du noyau refusée par Windows (code {status})");

            var watch = Stopwatch.StartNew();
            EventRecordCallback callback = record =>
            {
                try { OnEvent(record, routines, modules, counter); }
                catch { /* un événement illisible ne doit pas arrêter la mesure */ }
            };
            // Structure et nom gardés en mémoire non déplaçable jusqu'à CloseTrace (Windows y écrit pendant la lecture).
            loggerName = Marshal.StringToHGlobalUni(KernelLoggerName);
            logfile = Marshal.AllocHGlobal(Marshal.SizeOf<EventTraceLogfile>());
            Marshal.StructureToPtr(new EventTraceLogfile
            {
                LoggerName = loggerName,
                ProcessTraceMode = ProcessTraceModeRealTime | ProcessTraceModeEventRecord | ProcessTraceModeRawTimestamp,
                EventRecordCallback = Marshal.GetFunctionPointerForDelegate(callback),
                LogfileHeader = new TraceLogfileHeader { TimeZone = new TimeZoneInformation { StandardName = "", DaylightName = "" } },
            }, logfile, false);
            var handle = OpenTraceW(logfile);
            if (handle == ulong.MaxValue)
            {
                var error = Marshal.GetLastWin32Error();
                Stop(buffer, total, propsSize);
                throw new InvalidOperationException($"lecture de la session ETW impossible (code {error})");
            }
            var reader = new Thread(() => ProcessTrace([handle], 1, IntPtr.Zero, IntPtr.Zero)) { IsBackground = true, Name = "Unpark DPC" };
            reader.Start();
            long lost;
            try { stop.WaitHandle.WaitOne(duration); }
            finally
            {
                // Toujours arrêtée, même sur « Arrêter » ou une erreur : la session du noyau ne reste jamais ouverte.
                lost = Stop(buffer, total, propsSize);
                reader.Join(TimeSpan.FromSeconds(10));
                CloseTrace(handle);
                GC.KeepAlive(callback);
                watch.Stop();
            }
            stop.ThrowIfCancellationRequested();
            lock (routines)
                return DpcLatency.Summarize(routines, modules.Count > 0 ? modules : DeviceDrivers(), watch.Elapsed.TotalSeconds, Interlocked.Read(ref counter[0]), lost);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            if (logfile != IntPtr.Zero) Marshal.FreeHGlobal(logfile);
            if (loggerName != IntPtr.Zero) Marshal.FreeHGlobal(loggerName);
        }
    }

    private static unsafe void OnEvent(IntPtr record, Dictionary<ulong, RoutineStats> routines, List<KernelModule> modules, long[] events)
    {
        var r = (byte*)record;
        var flags = *(ushort*)(r + 4);
        var timestamp = *(long*)(r + 16);
        var provider = *(Guid*)(r + 24);
        var opcode = r[45];
        var userDataLength = *(ushort*)(r + 86);
        var data = *(byte**)(r + 96);
        var ptr = (flags & HeaderFlag32Bit) != 0 ? 4 : 8;
        ulong Ptr(int offset) => ptr == 8 ? *(ulong*)(data + offset) : *(uint*)(data + offset);

        if (provider == PerfInfoGuid)
        {
            // 66 : DPC en thread, 68 : DPC, 69 : DPC de minuterie ; 67 : ISR. Champs : InitialTime (8 octets), Routine (pointeur).
            var isr = opcode == 67;
            if (opcode is not (66 or 67 or 68 or 69) || userDataLength < 8 + ptr) return;
            var initial = *(long*)data;
            var us = (timestamp - initial) * 1_000_000.0 / Stopwatch.Frequency;
            lock (routines) DpcLatency.Add(routines, Ptr(8), us, isr);
            Interlocked.Increment(ref events[0]);
        }
        else if (provider == ImageLoadGuid && opcode is 3 or 10)
        {
            // Image : ImageBase, ImageSize (pointeurs), ProcessId… ; les pilotes du noyau sont dans le processus 0.
            var pid = *(uint*)(data + 2 * ptr);
            var nameOffset = 3 * ptr + 32; // ImageBase, ImageSize, 4 × 4 octets, DefaultBase, Reserved1 à 4
            if (pid != 0 || userDataLength <= nameOffset) return;
            var path = new string((char*)(data + nameOffset), 0, (userDataLength - nameOffset) / 2).TrimEnd('\0');
            var name = Path.GetFileName(path.Split('\0')[0]);
            lock (routines) modules.Add(new KernelModule(Ptr(0), Ptr(ptr), name));
        }
    }

    /// <summary>Repli : liste des pilotes de Windows (adresses parfois masquées : alors « pilote non identifié »).</summary>
    private static IReadOnlyList<KernelModule> DeviceDrivers()
    {
        var bases = new IntPtr[1024];
        if (!EnumDeviceDrivers(bases, (uint)(bases.Length * IntPtr.Size), out var needed)) return [];
        var list = new List<(ulong Base, string Name)>();
        var sb = new char[260];
        for (var i = 0; i < Math.Min(bases.Length, (int)(needed / IntPtr.Size)); i++)
        {
            if (bases[i] == IntPtr.Zero) continue;
            var len = GetDeviceDriverBaseNameW(bases[i], sb, sb.Length);
            if (len > 0) list.Add(((ulong)bases[i], new string(sb, 0, (int)len)));
        }
        var sorted = list.OrderBy(x => x.Base).ToList();
        // Taille inconnue : jusqu'au pilote suivant.
        return sorted.Select((x, i) => new KernelModule(x.Base, i + 1 < sorted.Count ? sorted[i + 1].Base - x.Base : 0x1000000, x.Name)).ToList();
    }

    private static unsafe void Fill(IntPtr buffer, int total, int propsSize)
    {
        new Span<byte>((void*)buffer, total).Clear();
        var p = new EventTraceProperties
        {
            Wnode = new WnodeHeader { BufferSize = (uint)total, Guid = SystemTraceControlGuid, ClientContext = 1, Flags = WnodeFlagTracedGuid },
            BufferSize = 64,
            MinimumBuffers = 16,
            MaximumBuffers = 64,
            LogFileMode = RealTimeMode,
            FlushTimer = 1,
            EnableFlags = FlagProcess | FlagImageLoad | FlagDpc | FlagInterrupt,
            LoggerNameOffset = (uint)propsSize,
        };
        Marshal.StructureToPtr(p, buffer, false);
    }

    /// <summary>Arrête la session ; renvoie le nombre d'événements perdus (tampons pleins).</summary>
    private static long Stop(IntPtr buffer, int total, int propsSize)
    {
        Fill(buffer, total, propsSize);
        if (ControlTraceW(0, KernelLoggerName, buffer, ControlStop) != 0) return 0;
        var p = Marshal.PtrToStructure<EventTraceProperties>(buffer);
        return p.EventsLost + p.RealTimeBuffersLost;
    }

    // ---------- API ETW ----------

    private delegate void EventRecordCallback(IntPtr eventRecord);

    [StructLayout(LayoutKind.Sequential)]
    private struct WnodeHeader
    {
        public uint BufferSize, ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTraceProperties
    {
        public WnodeHeader Wnode;
        public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset, LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EventTraceLogfile
    {
        public IntPtr LogFileName;
        public IntPtr LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        public EventTrace CurrentEvent;
        public TraceLogfileHeader LogfileHeader;
        public IntPtr BufferCallback;
        public uint BufferSize, Filled, EventsLost;
        public IntPtr EventRecordCallback;
        public uint IsKernelTrace;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTrace
    {
        public EventTraceHeader Header;
        public uint InstanceId, ParentInstanceId;
        public Guid ParentGuid;
        public IntPtr MofData;
        public uint MofLength, ClientContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTraceHeader
    {
        public ushort Size, FieldTypeFlags;
        public uint Version, ThreadId, ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public ulong ProcessorTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TraceLogfileHeader
    {
        public uint BufferSize, Version, ProviderVersion, NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution, MaximumFileSize, LogFileMode, BuffersWritten;
        public Guid LogInstanceGuid;
        public IntPtr LoggerName, LogFileName;
        public TimeZoneInformation TimeZone;
        public long BootTime, PerfFreq, StartTime;
        public uint ReservedFlags, BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TimeZoneInformation
    {
        public int Bias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string StandardName;
        public SystemTime StandardDate;
        public int StandardBias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DaylightName;
        public SystemTime DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int ControlTraceW(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ulong OpenTraceW(IntPtr logfile);

    [DllImport("advapi32.dll")]
    private static extern int ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll")]
    private static extern int CloseTrace(ulong traceHandle);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EnumDeviceDrivers([Out] IntPtr[] imageBases, uint cb, out uint needed);

    [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDeviceDriverBaseNameW(IntPtr imageBase, [Out] char[] baseName, int size);
}
