using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Unpark.Core.Idle;

/// <summary>
/// Octets reçus par processus pendant quelques secondes, par les traces ETW de Windows (fournisseur Microsoft-Windows-Kernel-Network,
/// événements « TCP/UDP : octets reçus »). LECTURE SEULE, sans pilote, dans une session privée « Unpark Reseau » (jamais la session
/// « NT Kernel Logger », ni celle d'un autre outil). Aucun processus n'est ouvert : l'identifiant du processus vient de l'événement.
/// Null si Windows refuse la session (le débit total reste affiché, avec « source inconnue »).
/// </summary>
[SupportedOSPlatform("windows")]
public static class EtwNetworkTrace
{
    public const string SessionName = "Unpark Reseau";
    private static readonly Guid KernelNetwork = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    /// <summary>Événements « octets reçus » : TCP IPv4 (11), TCP IPv6 (27), UDP IPv4 (43), UDP IPv6 (59). Données : PID (uint32), taille (uint32)…</summary>
    public static IReadOnlySet<ushort> ReceiveEvents { get; } = new HashSet<ushort> { 11, 27, 43, 59 };

    private const ulong KeywordIpv4 = 0x10, KeywordIpv6 = 0x20;
    private const byte LevelInformation = 4;
    private const uint EnableProvider = 1;
    private const uint RealTimeMode = 0x100, WnodeFlagTracedGuid = 0x20000, ControlStop = 1;
    private const uint ProcessTraceModeRealTime = 0x100, ProcessTraceModeEventRecord = 0x10000000;
    private const int ErrorAlreadyExists = 183;

    public static IReadOnlyDictionary<int, long>? Measure(TimeSpan duration, CancellationToken cancel)
    {
        var propsSize = Marshal.SizeOf<EventTraceProperties>();
        var total = propsSize + 512;
        var buffer = Marshal.AllocHGlobal(total);
        var bytes = new Dictionary<int, long>();
        IntPtr loggerName = IntPtr.Zero, logfile = IntPtr.Zero;
        try
        {
            Fill(buffer, total, propsSize);
            var status = StartTraceW(out var session, SessionName, buffer);
            if (status == ErrorAlreadyExists)
            {
                // Seulement NOTRE session (même nom), restée ouverte après un plantage d'Unpark : arrêtée puis recréée.
                Stop(buffer, total, propsSize);
                Fill(buffer, total, propsSize);
                status = StartTraceW(out session, SessionName, buffer);
            }
            if (status != 0) return null;
            try
            {
                var provider = KernelNetwork;
                if (EnableTraceEx2(session, ref provider, EnableProvider, LevelInformation, KeywordIpv4 | KeywordIpv6, 0, 0, IntPtr.Zero) != 0) return null;

                EventRecordCallback callback = record =>
                {
                    try { OnEvent(record, bytes); }
                    catch { /* un événement illisible ne doit pas arrêter la mesure */ }
                };
                loggerName = Marshal.StringToHGlobalUni(SessionName);
                logfile = Marshal.AllocHGlobal(Marshal.SizeOf<EventTraceLogfile>());
                Marshal.StructureToPtr(new EventTraceLogfile
                {
                    LoggerName = loggerName,
                    ProcessTraceMode = ProcessTraceModeRealTime | ProcessTraceModeEventRecord,
                    EventRecordCallback = Marshal.GetFunctionPointerForDelegate(callback),
                    LogfileHeader = new TraceLogfileHeader { TimeZone = new TimeZoneInformation { StandardName = "", DaylightName = "" } },
                }, logfile, false);
                var handle = OpenTraceW(logfile);
                if (handle == ulong.MaxValue) return null;
                var reader = new Thread(() => ProcessTrace([handle], 1, IntPtr.Zero, IntPtr.Zero)) { IsBackground = true, Name = "Unpark réseau" };
                reader.Start();
                try { cancel.WaitHandle.WaitOne(duration); }
                finally
                {
                    Stop(buffer, total, propsSize);
                    reader.Join(TimeSpan.FromSeconds(5));
                    CloseTrace(handle);
                    GC.KeepAlive(callback);
                }
                lock (bytes) return new Dictionary<int, long>(bytes);
            }
            finally
            {
                // Toujours arrêtée, même en cas d'erreur : la session ne reste jamais ouverte.
                Stop(buffer, total, propsSize);
            }
        }
        catch { return null; }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            if (logfile != IntPtr.Zero) Marshal.FreeHGlobal(logfile);
            if (loggerName != IntPtr.Zero) Marshal.FreeHGlobal(loggerName);
        }
    }

    private static unsafe void OnEvent(IntPtr record, Dictionary<int, long> bytes)
    {
        var r = (byte*)record;
        var provider = *(Guid*)(r + 24);
        var id = *(ushort*)(r + 40);
        var userDataLength = *(ushort*)(r + 86);
        var data = *(byte**)(r + 96);
        if (provider != KernelNetwork || !ReceiveEvents.Contains(id) || userDataLength < 8) return;
        var pid = (int)*(uint*)data;
        var size = *(uint*)(data + 4);
        lock (bytes) bytes[pid] = bytes.GetValueOrDefault(pid) + size;
    }

    private static unsafe void Fill(IntPtr buffer, int total, int propsSize)
    {
        new Span<byte>((void*)buffer, total).Clear();
        Marshal.StructureToPtr(new EventTraceProperties
        {
            Wnode = new WnodeHeader { BufferSize = (uint)total, ClientContext = 1, Flags = WnodeFlagTracedGuid },
            BufferSize = 64,
            MinimumBuffers = 8,
            MaximumBuffers = 32,
            LogFileMode = RealTimeMode,
            FlushTimer = 1,
            LoggerNameOffset = (uint)propsSize,
        }, buffer, false);
    }

    private static void Stop(IntPtr buffer, int total, int propsSize)
    {
        Fill(buffer, total, propsSize);
        ControlTraceW(0, SessionName, buffer, ControlStop);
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

    [DllImport("advapi32.dll")]
    private static extern int EnableTraceEx2(ulong sessionHandle, ref Guid providerId, uint controlCode, byte level,
        ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, IntPtr enableParameters);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int ControlTraceW(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ulong OpenTraceW(IntPtr logfile);

    [DllImport("advapi32.dll")]
    private static extern int ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll")]
    private static extern int CloseTrace(ulong traceHandle);
}
