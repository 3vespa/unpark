using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Unpark.Core.Logging;

namespace Unpark.Core.Network;

/// <summary>
/// Programmes qui utilisent le réseau pendant une mesure : session d'événements de Windows (ETW) en temps réel sur le fournisseur
/// documenté « Microsoft-Windows-Kernel-Network » (octets envoyés et reçus en TCP et UDP, par numéro de processus).
/// LECTURE SEULE : aucun processus n'est ouvert (les noms viennent de la liste des processus), aucun pilote n'est installé,
/// et la session est toujours arrêtée à la fin, même en cas d'erreur. Les processus des anti-triche ne sont jamais listés.
/// </summary>
[SupportedOSPlatform("windows")]
public static unsafe class NetworkUsageMonitor
{
    private const string SessionName = "Unpark-Diagnostic-Reseau";
    private static readonly Guid KernelNetwork = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    // Octets envoyés / reçus par processus, remplis par le rappel d'ETW (une seule mesure à la fois).
    private static ConcurrentDictionary<uint, long>? _bytes;
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Mesure pendant <paramref name="duration"/> ; renvoie les programmes classés par débit, ou une liste vide si la mesure est impossible.</summary>
    public static IReadOnlyList<ProcessNetUsage> Measure(TimeSpan duration, IActionLog log, CancellationToken cancel = default)
    {
        if (!OneAtATime.Wait(0)) return [];
        var bytes = new ConcurrentDictionary<uint, long>();
        _bytes = bytes;
        var nameBuffer = Marshal.StringToHGlobalUni(SessionName);
        var props = AllocProperties();
        var logfile = Marshal.AllocHGlobal(LogfileSize);
        ulong session = 0, trace = InvalidTrace;
        Thread? reader = null;
        var watch = Stopwatch.StartNew();
        try
        {
            var error = StartTraceW(out session, SessionName, props);
            if (error == ErrorAlreadyExists)
            {
                // Session restée d'une mesure interrompue (Unpark fermé brutalement) : on l'arrête, puis on recommence.
                ControlTraceW(0, SessionName, ResetProperties(props), ControlStop);
                error = StartTraceW(out session, SessionName, ResetProperties(props));
            }
            if (error != 0) { log.Warn($"Diagnostic : mesure du réseau par programme impossible (session, code {error})"); return []; }

            var provider = KernelNetwork;
            error = EnableTraceEx2(session, &provider, 1 /* activer */, 5 /* tous niveaux */, 0x30 /* IPv4 + IPv6 */, 0, 0, IntPtr.Zero);
            if (error != 0) { log.Warn($"Diagnostic : mesure du réseau par programme impossible (fournisseur, code {error})"); return []; }

            new Span<byte>((void*)logfile, LogfileSize).Clear();
            Marshal.WriteIntPtr(logfile, 8, nameBuffer);                                  // LoggerName
            Marshal.WriteInt32(logfile, 28, ProcessTraceModeRealTime | ProcessTraceModeEventRecord);
            Marshal.WriteIntPtr(logfile, 424, (IntPtr)(delegate* unmanaged<IntPtr, void>)&OnEvent); // EventRecordCallback
            trace = OpenTraceW(logfile);
            if (trace == InvalidTrace) { log.Warn($"Diagnostic : mesure du réseau par programme impossible (lecture, code {Marshal.GetLastPInvokeError()})"); return []; }

            var handle = trace;
            reader = new Thread(() => { var h = handle; ProcessTrace(&h, 1, IntPtr.Zero, IntPtr.Zero); }) { IsBackground = true, Name = "Unpark ETW réseau" };
            watch.Restart();
            reader.Start();
            cancel.WaitHandle.WaitOne(duration);
        }
        catch (Exception e)
        {
            log.Warn($"Diagnostic : mesure du réseau par programme impossible ({e.Message})");
            return [];
        }
        finally
        {
            // Toujours : arrêt de la session (sinon elle survivrait à Unpark), fin de la lecture, mémoire rendue.
            if (session != 0) ControlTraceW(session, null, ResetProperties(props), ControlStop);
            if (trace != InvalidTrace) CloseTrace(trace);
            reader?.Join(TimeSpan.FromSeconds(5));
            _bytes = null;
            Marshal.FreeHGlobal(props);
            Marshal.FreeHGlobal(logfile);
            Marshal.FreeHGlobal(nameBuffer);
            OneAtATime.Release();
        }

        var seconds = Math.Max(1, watch.Elapsed.TotalSeconds);
        var names = ProcessNames();
        var self = (uint)Environment.ProcessId;
        return bytes
            .Where(kv => kv.Key != self && kv.Key != 0 && names.ContainsKey(kv.Key))
            .GroupBy(kv => names[kv.Key], StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProcessNetUsage(g.Key, g.Sum(kv => kv.Value) / seconds))
            .Where(p => !Unpark.Core.Gaming.AntiCheat.IsAntiCheatProcess(p.Name))
            .OrderByDescending(p => p.BytesPerSecond)
            .ToList();
    }

    /// <summary>Noms des processus (liste du système, sans ouvrir les processus).</summary>
    private static Dictionary<uint, string> ProcessNames()
    {
        var map = new Dictionary<uint, string>();
        foreach (var p in Process.GetProcesses())
            using (p) map[(uint)p.Id] = p.Id == 4 ? "System" : p.ProcessName;
        return map;
    }

    /// <summary>Rappel d'ETW : événements « données envoyées / reçues » (TCP et UDP, IPv4 et IPv6). Charge utile : PID puis taille.</summary>
    [UnmanagedCallersOnly]
    private static void OnEvent(IntPtr record)
    {
        try
        {
            var bytes = _bytes;
            if (bytes is null) return;
            var provider = *(Guid*)(record + 24);
            if (provider != KernelNetwork) return;
            var id = *(ushort*)(record + 40);
            if (id is not (10 or 11 or 26 or 27 or 42 or 43 or 58 or 59)) return;
            var length = *(ushort*)(record + 86);
            var data = *(IntPtr*)(record + 96);
            if (length < 8 || data == IntPtr.Zero) return;
            var pid = *(uint*)data;
            var size = *(uint*)(data + 4);
            bytes.AddOrUpdate(pid, size, (_, v) => v + size);
        }
        catch { /* jamais d'exception dans un rappel natif */ }
    }

    // ---------- EVENT_TRACE_PROPERTIES (120 octets) + nom de la session ----------

    private const int PropertiesSize = 120;
    private const int PropertiesBuffer = PropertiesSize + 2 * 256;
    private const int LogfileSize = 448; // EVENT_TRACE_LOGFILEW, 64 bits

    private static IntPtr AllocProperties() => ResetProperties(Marshal.AllocHGlobal(PropertiesBuffer));

    private static IntPtr ResetProperties(IntPtr p)
    {
        new Span<byte>((void*)p, PropertiesBuffer).Clear();
        Marshal.WriteInt32(p, 0, PropertiesBuffer);          // Wnode.BufferSize
        Marshal.WriteInt32(p, 40, 1);                         // Wnode.ClientContext : horloge QPC
        Marshal.WriteInt32(p, 44, 0x00020000);                // Wnode.Flags : WNODE_FLAG_TRACED_GUID
        Marshal.WriteInt32(p, 48, 64);                        // BufferSize (Ko)
        Marshal.WriteInt32(p, 64, 0x00000100);                // LogFileMode : EVENT_TRACE_REAL_TIME_MODE
        Marshal.WriteInt32(p, 68, 1);                         // FlushTimer : 1 s
        Marshal.WriteInt32(p, 116, PropertiesSize);           // LoggerNameOffset
        return p;
    }

    private const uint ErrorAlreadyExists = 183;
    private const uint ControlStop = 1;
    private const int ProcessTraceModeRealTime = 0x00000100;
    private const int ProcessTraceModeEventRecord = 0x10000000;
    private const ulong InvalidTrace = ulong.MaxValue;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ControlTraceW(ulong sessionHandle, string? sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(ulong traceHandle, Guid* providerId, uint controlCode, byte level,
        ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, IntPtr enableParameters);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern ulong OpenTraceW(IntPtr logfile);

    [DllImport("advapi32.dll")]
    private static extern uint ProcessTrace(ulong* handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong traceHandle);
}
