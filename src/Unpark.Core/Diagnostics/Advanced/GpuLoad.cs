using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>État de la charge graphique, tel que l'envoie le processus de charge (une ligne de texte par étape).</summary>
/// <param name="Starved">Fois où la file de la carte s'est vidée avant qu'on la remplisse (carte un instant au repos) : doit rester proche de 0.</param>
/// <param name="Batch">Taille du dernier lot (lancements), pour le journal.</param>
public sealed record GpuLoadState(string? Adapter, long Dispatches, long Errors, TimeSpan Elapsed, bool Done, string? Error, long Starved = 0, int Batch = 0);

/// <summary>
/// Lignes échangées entre Unpark et son processus de charge graphique (« Unpark.exe --charge-gpu=60 ») :
/// « adapter NOM », « progress LANCEMENTS ERREURS MS [AU_REPOS LOT] », « done … », « info TEXTE » (journal), « error MESSAGE ». Testé sous Linux.
/// </summary>
public static class GpuLoadProtocol
{
    public const string Arg = "--charge-gpu";

    public static string Adapter(string name) => "adapter " + name.Replace('\n', ' ').Replace('\r', ' ');
    public static string Progress(long dispatches, long errors, TimeSpan elapsed, bool done = false, long starved = 0, int batch = 0) =>
        string.Create(CultureInfo.InvariantCulture, $"{(done ? "done" : "progress")} {dispatches} {errors} {(long)elapsed.TotalMilliseconds} {starved} {batch}");
    public static string Info(string message) => "info " + message.Replace('\n', ' ').Replace('\r', ' ');
    public static string Error(string message) => "error " + message.Replace('\n', ' ').Replace('\r', ' ');

    /// <summary>État après une ligne reçue (les lignes inconnues sont ignorées).</summary>
    public static GpuLoadState Apply(GpuLoadState state, string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return state;
        var space = line.IndexOf(' ');
        var verb = space < 0 ? line : line[..space];
        var rest = space < 0 ? "" : line[(space + 1)..].Trim();
        switch (verb)
        {
            case "adapter": return state with { Adapter = rest };
            case "error": return state with { Error = rest };
            case "progress" or "done":
                var p = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 3 && long.TryParse(p[0], CultureInfo.InvariantCulture, out var d) && long.TryParse(p[1], CultureInfo.InvariantCulture, out var e)
                    && long.TryParse(p[2], CultureInfo.InvariantCulture, out var ms))
                    return state with
                    {
                        Dispatches = d, Errors = e, Elapsed = TimeSpan.FromMilliseconds(ms), Done = verb == "done",
                        Starved = p.Length >= 4 && long.TryParse(p[3], CultureInfo.InvariantCulture, out var st) ? st : state.Starved,
                        Batch = p.Length >= 5 && int.TryParse(p[4], CultureInfo.InvariantCulture, out var b) ? b : state.Batch,
                    };
                return state;
            default: return state;
        }
    }

    /// <summary>Durée demandée dans « --charge-gpu=60 » (secondes, entre 5 et 300), ou null si l'argument est absent ou invalide.</summary>
    public static TimeSpan? ParseArg(IEnumerable<string> args)
    {
        var arg = args.FirstOrDefault(a => a.StartsWith(Arg + "=", StringComparison.OrdinalIgnoreCase));
        if (arg is null || !int.TryParse(arg[(Arg.Length + 1)..], CultureInfo.InvariantCulture, out var s) || s is < 5 or > 300) return null;
        return TimeSpan.FromSeconds(s);
    }
}

/// <summary>
/// Charge DirectX 11 de la carte graphique (processus séparé, lancé par le diagnostic avancé). Un calcul (« compute shader ») mêle
/// multiplications-additions et lectures aléatoires dans 128 Mo de mémoire vidéo ; chaque fil écrit une empreinte de son calcul.
/// L'empreinte est connue au départ (calculée deux fois, carte froide) puis vérifiée chaque seconde : une différence = erreur de calcul
/// (carte instable : overclock, mémoire vidéo, chauffe, alimentation). Chaque lancement dure quelques millisecondes (loin des 2 s
/// après lesquelles Windows réinitialiserait le pilote). Pour que le PC reste utilisable : lots courts (~6 ms), petite file d'attente
/// (4 lots), priorité GPU la plus basse. Le travail par lancement ne change pas : les scores restent comparables d'une version à l'autre. Aucun pilote, aucune bibliothèque : DirectX et son compilateur sont fournis par Windows.
/// La carte choisie est celle qui a le plus de mémoire vidéo dédiée (la carte de jeu sur un portable à deux cartes).
/// </summary>
[SupportedOSPlatform("windows")]
public static unsafe class GpuLoad
{
    private const int GroupSize = 256;
    // 262 144 fils par lancement : environ 20 ms sur une carte graphique intégrée, une fraction de milliseconde sur une grosse carte
    // (les lancements sont groupés par lots), toujours très loin des 2 s après lesquelles Windows réinitialise le pilote.
    private const int Groups = 1024;
    private const int Threads = GroupSize * Groups;
    private const int DataElements = 32 * 1024 * 1024; // 128 Mo de mémoire vidéo lue au hasard
    /// <summary>
    /// Lots en file d'attente sur la carte graphique : 4 × ~6 ms ≈ 24 ms, plus que les 15,6 ms d'une attente normale de Windows
    /// (Unpark ne change jamais la résolution du minuteur) : la file ne se vide pas pendant qu'on attend.
    /// </summary>
    private const int Depth = 4;
    /// <summary>Durée de calcul visée pour un lot : courte, pour que Windows affiche entre deux lots.</summary>
    private static readonly TimeSpan TargetBatch = TimeSpan.FromMilliseconds(6);
    private const string Shader = """
        #define ITER 128
        StructuredBuffer<uint> Data : register(t0);
        RWStructuredBuffer<uint> Result : register(u0);
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            uint n, stride;
            Data.GetDimensions(n, stride);
            float4 a = float4(id.x * 1e-6, 0.5, 0.25, 0.125);
            const float4 b = float4(0.9999, 1.0001, 0.99995, 1.00005);
            const float4 c = float4(1e-7, -1e-7, 2e-7, -2e-7);
            uint h = id.x * 2654435761u;
            uint idx = id.x;
            [loop] for (uint i = 0; i < ITER; i++)
            {
                [unroll] for (uint k = 0; k < 32; k++) a = mad(a, b, c);
                if ((i & 3) == 0)
                {
                    idx = (idx * 1664525u + 1013904223u) % n;
                    h = (h ^ Data[idx]) * 16777619u;
                }
                a = frac(a) + 0.25;
            }
            Result[id.x] = h ^ asuint(a.x) ^ asuint(a.y) ^ asuint(a.z) ^ asuint(a.w);
        }
        """;

    /// <summary>Lance la charge et écrit son avancement sur <paramref name="output"/>. Code de sortie : 0 terminé, 2 erreur.</summary>
    public static int Run(TimeSpan duration, TextWriter output)
    {
        void Say(string line) { output.WriteLine(line); output.Flush(); }
        var cleanup = new List<IntPtr>();
        try
        {
            var (device, context, adapterName) = CreateDevice(cleanup);
            Say(GpuLoadProtocol.Adapter(adapterName));
            // Priorité GPU la plus basse : le bureau, Unpark et les autres programmes passent avant la charge. Quand le PC ne fait rien d'autre
            // (c'est ce qu'on demande pendant le test), la carte reste occupée à 100 % : score et fréquence ne changent pas.
            Say(LowerGpuPriority(device) is { } priority ? GpuLoadProtocol.Info(priority) : GpuLoadProtocol.Info("priorité GPU : non modifiée"));


            var shader = CreateShader(device, cleanup);
            var data = CreateDataBuffer(device, cleanup);
            var result = CreateBuffer(device, new BufferDesc { ByteWidth = Threads * 4, Usage = 0, BindFlags = 0x80, MiscFlags = 0x40, StructureByteStride = 4 }, null, cleanup);
            var staging = CreateBuffer(device, new BufferDesc { ByteWidth = Threads * 4, Usage = 3, CpuAccessFlags = 0x20000 }, null, cleanup);
            var srvDesc = new SrvDesc { Format = 0, ViewDimension = 1, FirstElement = 0, NumElements = DataElements };
            IntPtr srv, uav;
            Check(((delegate* unmanaged<IntPtr, IntPtr, SrvDesc*, IntPtr*, int>)Vt(device, 7))(device, data, &srvDesc, &srv), "vue des données");
            cleanup.Add(srv);
            var uavDesc = new UavDesc { Format = 0, ViewDimension = 1, FirstElement = 0, NumElements = Threads };
            Check(((delegate* unmanaged<IntPtr, IntPtr, UavDesc*, IntPtr*, int>)Vt(device, 8))(device, result, &uavDesc, &uav), "vue du résultat");
            cleanup.Add(uav);
            var queries = new IntPtr[Depth];
            for (var i = 0; i < Depth; i++)
            {
                var q = new QueryDesc { Query = 0, MiscFlags = 0 }; // D3D11_QUERY_EVENT
                IntPtr query;
                Check(((delegate* unmanaged<IntPtr, QueryDesc*, IntPtr*, int>)Vt(device, 24))(device, &q, &query), "requête");
                queries[i] = query;
                cleanup.Add(query);
            }

            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Vt(context, 69))(context, shader, null, 0);
            ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Vt(context, 67))(context, 0, 1, &srv);
            ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, uint*, void>)Vt(context, 68))(context, 0, 1, &uav, null);

            // Empreintes attendues : deux fois, carte froide. Différentes dès le départ = déjà instable (comptées comme erreurs).
            var reference = DispatchAndRead(context, queries[0], result, staging);
            long errors = Compare(reference, DispatchAndRead(context, queries[0], result, staging));

            long dispatches = 2, starved = 0;
            var batch = 1;
            // Petite file d'attente : au plus Depth lots d'environ TargetBatch chacun. Windows peut glisser l'affichage du bureau entre deux lots ;
            // la carte n'est jamais au repos (quand un lot finit, d'autres attendent déjà).
            var inFlight = new int[Depth];
            void Go(int q) { Submit(context, queries[q], batch); inFlight[q] = batch; }
            void Finish(int q) { Wait(context, queries[q]); dispatches += inFlight[q]; inFlight[q] = 0; }

            var watch = Stopwatch.StartNew();
            var lastCheck = TimeSpan.Zero;
            for (var q = 0; q < Depth; q++) Go(q);
            var head = 0;                                   // lot le plus ancien
            var windowStart = watch.Elapsed;
            var windowDispatches = 0L;
            while (watch.Elapsed < duration)
            {
                // File vide avant même qu'on attende : la carte a pu être au repos un instant (compté pour vérifier que le test reste comparable).
                if (IsDone(context, queries[(head + Depth - 1) % Depth])) starved++;
                var before = dispatches;
                Finish(head);
                windowDispatches += dispatches - before;
                Go(head);
                head = (head + 1) % Depth;

                // Taille des lots d'après le débit mesuré sur ~250 ms (insensible à la précision de l'attente) : ~TargetBatch de calcul par lot.
                var now = watch.Elapsed;
                if (now - windowStart >= TimeSpan.FromMilliseconds(250) && windowDispatches > 0)
                {
                    var perDispatch = (now - windowStart) / windowDispatches;
                    batch = Math.Clamp((int)Math.Round(TargetBatch / perDispatch), 1, 512);
                    windowStart = now;
                    windowDispatches = 0;
                }

                if (now - lastCheck >= TimeSpan.FromSeconds(1))
                {
                    // Vérification une fois par seconde : la file se vide un instant (environ 1 ms par seconde, pas compté comme « au repos »).
                    lastCheck = now;
                    for (var q = 0; q < Depth; q++) Finish((head + q) % Depth);
                    errors += Compare(reference, Read(context, result, staging));
                    Say(GpuLoadProtocol.Progress(dispatches, errors, watch.Elapsed, starved: starved, batch: batch));
                    for (var q = 0; q < Depth; q++) Go((head + q) % Depth);
                    windowStart = watch.Elapsed;
                    windowDispatches = 0;
                }
            }
            for (var q = 0; q < Depth; q++) Finish((head + q) % Depth);
            errors += Compare(reference, Read(context, result, staging));
            Say(GpuLoadProtocol.Progress(dispatches, errors, watch.Elapsed, done: true, starved: starved, batch: batch));
            ((delegate* unmanaged<IntPtr, void>)Vt(context, 110))(context); // ClearState
            return 0;
        }
        catch (Exception e)
        {
            Say(GpuLoadProtocol.Error(e.Message));
            return 2;
        }
        finally
        {
            for (var i = cleanup.Count - 1; i >= 0; i--) Release(cleanup[i]);
        }
    }

    // ---------- Appareil ----------

    private static (IntPtr Device, IntPtr Context, string Adapter) CreateDevice(List<IntPtr> cleanup)
    {
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        Check(CreateDXGIFactory1(&iid, out var factory), "DXGI");
        cleanup.Add(factory);
        IntPtr best = IntPtr.Zero;
        var bestName = "";
        nuint bestMemory = 0;
        for (uint i = 0; ; i++)
        {
            IntPtr adapter;
            var hr = ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Vt(factory, 12))(factory, i, &adapter); // EnumAdapters1
            if (hr != 0) break;                                                                              // DXGI_ERROR_NOT_FOUND : fin
            AdapterDesc1 desc;
            if (((delegate* unmanaged<IntPtr, AdapterDesc1*, int>)Vt(adapter, 10))(adapter, &desc) == 0       // GetDesc1
                && (desc.Flags & 2) == 0                                                                      // pas l'adaptateur logiciel
                && (best == IntPtr.Zero || desc.DedicatedVideoMemory > bestMemory))
            {
                if (best != IntPtr.Zero) Release(best);
                best = adapter;
                bestMemory = desc.DedicatedVideoMemory;
                bestName = new string(desc.Description).TrimEnd('\0').Trim();
                continue;
            }
            Release(adapter);
        }
        if (best == IntPtr.Zero) throw new InvalidOperationException("aucune carte graphique DirectX 11 trouvée");
        cleanup.Add(best);

        var level = 0xb000; // D3D_FEATURE_LEVEL_11_0
        Check(D3D11CreateDevice(best, 0, IntPtr.Zero, 0, &level, 1, 7, out var device, out _, out var context), "DirectX 11");
        cleanup.Add(device);
        cleanup.Add(context);
        return (device, context, bestName);
    }

    private static IntPtr CreateShader(IntPtr device, List<IntPtr> cleanup)
    {
        var source = Encoding.ASCII.GetBytes(Shader);
        IntPtr code, errors;
        int hr;
        fixed (byte* src = source)
        fixed (byte* name = "unpark\0"u8)
        fixed (byte* entry = "main\0"u8)
        fixed (byte* target = "cs_5_0\0"u8)
            hr = D3DCompile(src, (nuint)source.Length, name, null, null, entry, target, 1u << 15, 0, &code, &errors);
        if (hr != 0)
        {
            var message = errors != IntPtr.Zero ? Marshal.PtrToStringAnsi(BlobPointer(errors), (int)BlobSize(errors)) : $"0x{hr:X8}";
            if (errors != IntPtr.Zero) Release(errors);
            throw new InvalidOperationException($"compilation du calcul impossible ({message})");
        }
        if (errors != IntPtr.Zero) Release(errors);
        try
        {
            IntPtr shader;
            Check(((delegate* unmanaged<IntPtr, IntPtr, nuint, IntPtr, IntPtr*, int>)Vt(device, 18))(device, BlobPointer(code), BlobSize(code), IntPtr.Zero, &shader), "calcul");
            cleanup.Add(shader);
            return shader;
        }
        finally
        {
            Release(code);
        }
    }

    private static IntPtr CreateDataBuffer(IntPtr device, List<IntPtr> cleanup)
    {
        var bytes = (nuint)DataElements * 4;
        var init = (uint*)NativeMemory.Alloc(bytes);
        try
        {
            uint x = 2463534242;
            for (var i = 0; i < DataElements; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; init[i] = x; }
            var sub = new SubresourceData { SysMem = (IntPtr)init };
            return CreateBuffer(device, new BufferDesc { ByteWidth = (uint)bytes, Usage = 0, BindFlags = 0x8, MiscFlags = 0x40, StructureByteStride = 4 }, &sub, cleanup);
        }
        finally
        {
            NativeMemory.Free(init);
        }
    }

    private static IntPtr CreateBuffer(IntPtr device, BufferDesc desc, SubresourceData* init, List<IntPtr> cleanup)
    {
        IntPtr buffer;
        Check(((delegate* unmanaged<IntPtr, BufferDesc*, SubresourceData*, IntPtr*, int>)Vt(device, 3))(device, &desc, init, &buffer), "mémoire vidéo");
        cleanup.Add(buffer);
        return buffer;
    }

    // ---------- Lancements ----------

    private static void Submit(IntPtr context, IntPtr query, int count)
    {
        var dispatch = (delegate* unmanaged<IntPtr, uint, uint, uint, void>)Vt(context, 41);
        for (var i = 0; i < count; i++) dispatch(context, Groups, 1, 1);
        ((delegate* unmanaged<IntPtr, IntPtr, void>)Vt(context, 28))(context, query); // End
        ((delegate* unmanaged<IntPtr, void>)Vt(context, 111))(context);              // Flush
    }

    private static void Wait(IntPtr context, IntPtr query)
    {
        var getData = (delegate* unmanaged<IntPtr, IntPtr, void*, uint, uint, int>)Vt(context, 29);
        int done;
        while (true)
        {
            var hr = getData(context, query, &done, 4, 0);
            if (hr == 0) return;                                       // S_OK : fini
            if (hr < 0) throw new InvalidOperationException($"la carte graphique ne répond plus (0x{hr:X8})");
            Thread.Sleep(1);                                           // S_FALSE : pas encore
        }
    }

    /// <summary>Lot déjà fini ? (sans forcer l'envoi des commandes : D3D11_ASYNC_GETDATA_DONOTFLUSH)</summary>
    private static bool IsDone(IntPtr context, IntPtr query)
    {
        int done;
        return ((delegate* unmanaged<IntPtr, IntPtr, void*, uint, uint, int>)Vt(context, 29))(context, query, &done, 4, 1) == 0;
    }

    /// <summary>
    /// IDXGIDevice::SetGPUThreadPriority(-7) : priorité GPU la plus basse pour ce processus (de -7 à 7, 0 = normale).
    /// Renvoie le texte à journaliser, ou null si le pilote refuse (le test continue à priorité normale).
    /// </summary>
    private static string? LowerGpuPriority(IntPtr device)
    {
        var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); // IDXGIDevice
        IntPtr dxgi;
        if (((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Vt(device, 0))(device, &iid, &dxgi) < 0) return null; // QueryInterface
        try
        {
            if (((delegate* unmanaged<IntPtr, int, int>)Vt(dxgi, 10))(dxgi, -7) < 0) return null;                     // SetGPUThreadPriority
            int priority;
            return ((delegate* unmanaged<IntPtr, int*, int>)Vt(dxgi, 11))(dxgi, &priority) >= 0                       // GetGPUThreadPriority
                ? $"priorité GPU : {priority}" : "priorité GPU : abaissée";
        }
        finally
        {
            Release(dxgi);
        }
    }

    private static uint[] DispatchAndRead(IntPtr context, IntPtr query, IntPtr result, IntPtr staging)
    {
        Submit(context, query, 1);
        Wait(context, query);
        return Read(context, result, staging);
    }

    private static uint[] Read(IntPtr context, IntPtr result, IntPtr staging)
    {
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Vt(context, 47))(context, staging, result); // CopyResource
        MappedSubresource mapped;
        Check(((delegate* unmanaged<IntPtr, IntPtr, uint, int, uint, MappedSubresource*, int>)Vt(context, 14))(context, staging, 0, 1, 0, &mapped), "lecture du résultat");
        try
        {
            return new ReadOnlySpan<uint>((void*)mapped.Data, Threads).ToArray();
        }
        finally
        {
            ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)Vt(context, 15))(context, staging, 0); // Unmap
        }
    }

    private static long Compare(uint[] expected, uint[] actual)
    {
        long bad = 0;
        for (var i = 0; i < expected.Length; i++) if (expected[i] != actual[i]) bad++;
        return bad;
    }

    // ---------- COM ----------

    private static void* Vt(IntPtr obj, int index) => (*(void***)obj)[index];
    private static void Release(IntPtr obj) { if (obj != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)Vt(obj, 2))(obj); }
    private static IntPtr BlobPointer(IntPtr blob) => ((delegate* unmanaged<IntPtr, IntPtr>)Vt(blob, 3))(blob);
    private static nuint BlobSize(IntPtr blob) => ((delegate* unmanaged<IntPtr, nuint>)Vt(blob, 4))(blob);
    private static void Check(int hr, string what) { if (hr < 0) throw new InvalidOperationException($"{what} : erreur 0x{hr:X8}"); }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDesc { public uint ByteWidth; public int Usage; public uint BindFlags; public uint CpuAccessFlags; public uint MiscFlags; public uint StructureByteStride; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SubresourceData { public IntPtr SysMem; public uint SysMemPitch; public uint SysMemSlicePitch; }

    /// <summary>D3D11_SHADER_RESOURCE_VIEW_DESC (24 octets : format, dimension, union de 16 octets).</summary>
    [StructLayout(LayoutKind.Sequential, Size = 24)]
    private struct SrvDesc { public int Format; public int ViewDimension; public uint FirstElement; public uint NumElements; }

    /// <summary>D3D11_UNORDERED_ACCESS_VIEW_DESC (20 octets : format, dimension, union de 12 octets).</summary>
    [StructLayout(LayoutKind.Sequential, Size = 20)]
    private struct UavDesc { public int Format; public int ViewDimension; public uint FirstElement; public uint NumElements; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryDesc { public int Query; public uint MiscFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MappedSubresource { public IntPtr Data; public uint RowPitch; public uint DepthPitch; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(Guid* riid, out IntPtr factory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, int* featureLevels, uint levels,
        uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(byte* src, nuint size, byte* sourceName, void* defines, void* include, byte* entryPoint, byte* target,
        uint flags1, uint flags2, IntPtr* code, IntPtr* errors);
}
