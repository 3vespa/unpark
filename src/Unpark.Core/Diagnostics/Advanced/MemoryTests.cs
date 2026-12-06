using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Débit de lecture de la RAM (Go/s), latence (ns), et test de la mémoire libre.</summary>
public sealed record MemoryMeasures(double? ReadGBps, double? LatencyNs, long TestedBytes, long Errors, int Passes);

/// <summary>
/// Tests de la RAM, en mémoire hors du ramasse-miettes (libérée à la fin, même en cas d'arrêt). Rien n'est écrit sur le disque.
/// Les tailles sont choisies par l'appelant : sur le PC, bien plus grandes que le cache du processeur ; dans les tests, petites.
/// </summary>
public static unsafe class MemoryTests
{
    /// <summary>
    /// Débit de lecture : chaque fil lit en boucle sa part d'un grand bloc (somme vectorielle, 4 accumulateurs), pendant <paramref name="duration"/>.
    /// La lecture seule atteint presque le maximum de la RAM (contrairement à la copie, limitée par l'écriture sur certains processeurs).
    /// </summary>
    public static double ReadBandwidthGBps(long bytes, int threads, TimeSpan duration, CancellationToken cancel)
    {
        var size = (nuint)(bytes / 4096 * 4096);
        var block = (byte*)NativeMemory.AlignedAlloc(size, 4096);
        try
        {
            Fill(block, (long)size); // pages réellement attribuées avant la mesure
            long totalBytes = 0;
            var slice = (long)size / threads / 256 * 256;
            var watch = Stopwatch.StartNew();
            var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
            {
                var start = (Vector<long>*)(block + t * slice);
                var count = slice / sizeof(Vector<long>);
                long read = 0;
                Vector<long> s0 = default, s1 = default, s2 = default, s3 = default;
                while (watch.Elapsed < duration && !cancel.IsCancellationRequested)
                {
                    for (long i = 0; i + 4 <= count; i += 4)
                    {
                        s0 += start[i]; s1 += start[i + 1]; s2 += start[i + 2]; s3 += start[i + 3];
                    }
                    read += count * sizeof(Vector<long>);
                }
                GC.KeepAlive((s0 + s1 + s2 + s3)[0]);
                Interlocked.Add(ref totalBytes, read);
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Unpark débit RAM" }).ToList();
            workers.ForEach(w => w.Start());
            workers.ForEach(w => w.Join());
            return totalBytes / watch.Elapsed.TotalSeconds / 1e9;
        }
        finally
        {
            NativeMemory.AlignedFree(block);
        }
    }

    /// <summary>
    /// Latence : lecture en chaîne dans un grand bloc, une ligne de cache (64 octets) par saut, dans un ordre aléatoire qui passe
    /// une seule fois par chaque ligne (algorithme de Sattolo). Chaque lecture attend la précédente : on mesure le temps d'accès.
    /// Approximation : sans grandes pages, les défauts de TLB s'ajoutent (valeur un peu plus haute qu'avec AIDA64).
    /// </summary>
    public static double LatencyNs(long bytes, TimeSpan duration, CancellationToken cancel, int seed = 12345)
    {
        const int line = 64;
        var lines = (int)Math.Min(bytes / line, int.MaxValue);
        var block = (byte*)NativeMemory.AlignedAlloc((nuint)lines * line, 4096);
        try
        {
            var order = new int[lines];
            for (var i = 0; i < lines; i++) order[i] = i;
            var rng = new Random(seed);
            for (var i = lines - 1; i > 0; i--)
            {
                var j = rng.Next(i); // Sattolo : un seul cycle qui passe par toutes les lignes
                (order[i], order[j]) = (order[j], order[i]);
            }
            for (var i = 0; i < lines; i++) *(long*)(block + (long)i * line) = (long)order[i] * line;
            order = null!;

            long offset = 0, steps = 0;
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < duration && !cancel.IsCancellationRequested)
            {
                for (var k = 0; k < 100_000; k++) offset = *(long*)(block + offset);
                steps += 100_000;
            }
            GC.KeepAlive(offset);
            return watch.Elapsed.TotalMilliseconds * 1e6 / steps;
        }
        finally
        {
            NativeMemory.AlignedFree(block);
        }
    }

    /// <summary>
    /// Test de la mémoire libre : réserve jusqu'à <paramref name="targetBytes"/> par morceaux (s'arrête plus tôt si Windows refuse),
    /// puis, à chaque passe, écrit un motif qui dépend de l'adresse et de la passe (inversé une passe sur deux), et le relit.
    /// Toute valeur relue différente est une erreur. Limite honnête : seule la mémoire que Windows donne à Unpark est testée,
    /// pas celle déjà utilisée par Windows et les autres programmes.
    /// </summary>
    /// <param name="corrupt">Seulement pour les tests : appelé entre l'écriture et la relecture (simule une barrette défectueuse).</param>
    public static (long TestedBytes, long Errors, int Passes) PatternTest(long targetBytes, long chunkBytes, int threads, TimeSpan duration,
        CancellationToken cancel, Action<IntPtr, long>? corrupt = null)
    {
        var chunks = new List<IntPtr>();
        var watch = Stopwatch.StartNew();
        try
        {
            for (long reserved = 0; reserved + chunkBytes <= targetBytes && !cancel.IsCancellationRequested; reserved += chunkBytes)
            {
                void* p;
                try { p = NativeMemory.AlignedAlloc((nuint)chunkBytes, 4096); }
                catch (OutOfMemoryException) { break; }
                chunks.Add((IntPtr)p);
            }
            if (chunks.Count == 0) return (0, 0, 0);

            long errors = 0;
            var passes = 0;
            var words = chunkBytes / sizeof(ulong);
            while (watch.Elapsed < duration && !cancel.IsCancellationRequested)
            {
                var pattern = 0xA5A5_5A5A_0F0F_F0F0UL * (ulong)(passes + 1);
                var invert = passes % 2 == 1 ? ulong.MaxValue : 0UL;
                // Écriture de tout, puis relecture de tout : les données restent en RAM le temps d'écrire les autres morceaux.
                Parallel.For(0, chunks.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, c =>
                {
                    var w = (ulong*)chunks[c];
                    var bas = (ulong)c * (ulong)words;
                    for (long i = 0; i < words; i++) w[i] = (((bas + (ulong)i) * 0x9E3779B97F4A7C15UL) ^ pattern) ^ invert;
                });
                if (cancel.IsCancellationRequested) break;
                if (corrupt is not null) foreach (var c in chunks) corrupt(c, chunkBytes);
                Parallel.For(0, chunks.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, c =>
                {
                    var w = (ulong*)chunks[c];
                    var bas = (ulong)c * (ulong)words;
                    long bad = 0;
                    for (long i = 0; i < words; i++)
                        if (w[i] != ((((bas + (ulong)i) * 0x9E3779B97F4A7C15UL) ^ pattern) ^ invert)) bad++;
                    if (bad > 0) Interlocked.Add(ref errors, bad);
                });
                if (cancel.IsCancellationRequested) break;
                passes++;
            }
            return ((long)chunks.Count * chunkBytes, errors, passes);
        }
        finally
        {
            foreach (var c in chunks) NativeMemory.AlignedFree((void*)c);
        }
    }

    private static void Fill(byte* block, long size)
    {
        for (long i = 0; i < size; i += 8) *(long*)(block + i) = i;
    }
}
