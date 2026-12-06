using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Résultat brut du test du disque (sans jugement : voir AdvancedRules.Storage).</summary>
/// <param name="WriteStartMBps">Écriture pendant le premier quart du fichier ; <paramref name="WriteEndMBps"/> : pendant le dernier quart
/// (un effondrement en cours de route = cache d'écriture du SSD plein, ou SSD qui chauffe).</param>
public sealed record StorageRun(long FileBytes, double SeqReadMBps, double SeqWriteMBps, double RandomReadIops, double RandomLatencyUs, long Errors,
    double WriteStartMBps = 0, double WriteEndMBps = 0);

/// <summary>
/// Test du disque sur UN fichier temporaire (rien d'autre n'est lu ni écrit) : écriture séquentielle de blocs de 1 Mo (8 à la fois),
/// relecture séquentielle avec vérification, puis lectures de 4 Ko au hasard une à la fois (vérifiées aussi).
/// Sous Windows le fichier est ouvert sans cache (FILE_FLAG_NO_BUFFERING + écriture jusqu'au disque) : on mesure le disque, pas la RAM.
/// Le fichier est supprimé à la fermeture, même en cas d'arrêt ou d'erreur. Testé sous Linux (avec cache).
/// </summary>
public static unsafe class StorageTest
{
    private const int Block = 1 << 20;           // 1 Mo
    private const int Sector = 4096;             // multiple de tous les secteurs courants (512 et 4096)
    private const int Workers = 8;
    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    private static readonly TimeSpan RandomTime = TimeSpan.FromSeconds(4);

    /// <param name="path">Fichier temporaire (créé, puis supprimé).</param>
    /// <param name="unbuffered">Sans cache du système (Windows). Faux pour les tests sous Linux.</param>
    public static StorageRun Run(string path, long fileBytes, bool unbuffered, IProgress<string>? progress, CancellationToken stop)
    {
        fileBytes = Math.Max(Block, fileBytes / Block * Block);
        var blocks = fileBytes / Block;
        // Contenu de référence : 1 Mo pseudo-aléatoire ; chaque secteur de 4 Ko porte en plus le numéro de son bloc (un bloc écrit
        // au mauvais endroit ou abîmé est vu à la relecture).
        var reference = (byte*)NativeMemory.AlignedAlloc(Block, Sector);
        try
        {
            var seed = 0x9E3779B97F4A7C15UL ^ (ulong)Environment.TickCount64;
            for (var i = 0; i < Block / 8; i++) ((ulong*)reference)[i] = SplitMix(ref seed);

            if (File.Exists(path)) File.Delete(path); // reste d'un test interrompu par une coupure
            // Asynchronous indispensable : sur un fichier ouvert en mode synchrone, Windows fait passer les demandes UNE PAR UNE, même envoyées
            // par 8 fils (v1.3.0 du 06/12 : 1 demande à la fois mesurée au lieu de 8, environ 2 500 Mo/s au lieu de 3 500 sur un NVMe en Gen3).
            var options = FileOptions.DeleteOnClose | FileOptions.WriteThrough | FileOptions.Asynchronous | (unbuffered ? NoBuffering : 0);
            using var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, options);
            RandomAccess.SetLength(handle, fileBytes);

            progress?.Report($"SSD, écriture de {fileBytes >> 20} Mo…");
            var finished = new long[blocks]; // heure de fin d'écriture de chaque bloc
            var writeStart = Stopwatch.GetTimestamp();
            var write = Parallel(blocks, stop, (buffer, index) =>
            {
                Fill(buffer, reference, index);
                RandomAccess.Write(handle, new ReadOnlySpan<byte>((void*)buffer, Block), index * Block);
                finished[index] = Stopwatch.GetTimestamp();
                return 0;
            });
            var (writeFirst, writeLast) = Quarters(finished, writeStart);
            progress?.Report($"SSD, relecture de {fileBytes >> 20} Mo…");
            long errors = 0;
            var read = Parallel(blocks, stop, (buffer, index) =>
            {
                ReadExactly(handle, new Span<byte>((void*)buffer, Block), index * Block);
                return Check(buffer, reference, index, Block);
            }, e => Interlocked.Add(ref errors, e));

            progress?.Report("SSD, petits fichiers au hasard…");
            var (iops, latencyUs, randomErrors) = RandomReads(handle, reference, fileBytes, stop);
            var mb = fileBytes / 1e6;
            return new(fileBytes, mb / read.TotalSeconds, mb / write.TotalSeconds, iops, latencyUs, errors + randomErrors, writeFirst, writeLast);
        }
        finally
        {
            NativeMemory.AlignedFree(reference);
        }
    }

    /// <summary>Débit (Mo/s) du premier et du dernier quart des blocs, d'après leurs heures de fin.</summary>
    internal static (double First, double Last) Quarters(long[] finished, long start)
    {
        if (finished.Length < 8) return (0, 0);
        var times = finished.OrderBy(t => t).ToArray();
        var quarter = times.Length / 4;
        var mb = quarter * (double)Block / 1e6;
        double Seconds(long a, long b) => Math.Max(1, b - a) / (double)Stopwatch.Frequency;
        return (mb / Seconds(start, times[quarter - 1]), mb / Seconds(times[^(quarter + 1)], times[^1]));
    }

    /// <summary>Blocs 0..count-1 traités dans l'ordre par <see cref="Workers"/> fils (8 demandes en cours) ; renvoie la durée.</summary>
    private static TimeSpan Parallel(long count, CancellationToken stop, Func<nint, long, long> work, Action<long>? errors = null)
    {
        long next = -1;
        Exception? failure = null;
        var watch = Stopwatch.StartNew();
        var threads = Enumerable.Range(0, Workers).Select(_ => new Thread(() =>
        {
            var buffer = (byte*)NativeMemory.AlignedAlloc(Block, Sector);
            try
            {
                long index;
                while ((index = Interlocked.Increment(ref next)) < count && !stop.IsCancellationRequested)
                {
                    var found = work((nint)buffer, index); // toujours fait (avec « errors?.Invoke(work(…)) », C# sauterait aussi work)
                    errors?.Invoke(found);
                }
            }
            catch (Exception e)
            {
                failure ??= e;
                Interlocked.Exchange(ref next, count); // les autres fils s'arrêtent
            }
            finally
            {
                NativeMemory.AlignedFree(buffer);
            }
        }) { IsBackground = true, Name = "Unpark disque" }).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        stop.ThrowIfCancellationRequested();
        if (failure is not null) throw new IOException($"le disque a refusé une lecture ou une écriture ({failure.Message})", failure);
        return watch.Elapsed;
    }

    private static (double Iops, double LatencyUs, long Errors) RandomReads(SafeFileHandle handle, byte* reference, long fileBytes, CancellationToken stop)
    {
        var buffer = (byte*)NativeMemory.AlignedAlloc(Sector, Sector);
        try
        {
            var sectors = fileBytes / Sector;
            var seed = (ulong)Environment.TickCount64 | 1;
            long count = 0, errors = 0;
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < RandomTime && count < 200_000)
            {
                if ((count & 255) == 0) stop.ThrowIfCancellationRequested();
                var sector = (long)(SplitMix(ref seed) % (ulong)sectors);
                var offset = sector * Sector;
                ReadExactly(handle, new Span<byte>(buffer, Sector), offset);
                var block = offset / Block;
                var inBlock = (int)(offset % Block);
                if (BinaryPrimitives.ReadInt64LittleEndian(new ReadOnlySpan<byte>(buffer, 8)) != block
                    || !new ReadOnlySpan<byte>(buffer + 8, Sector - 8).SequenceEqual(new ReadOnlySpan<byte>(reference + inBlock + 8, Sector - 8)))
                    errors++;
                count++;
            }
            var seconds = watch.Elapsed.TotalSeconds;
            return (count / seconds, seconds * 1e6 / Math.Max(1, count), errors);
        }
        finally
        {
            NativeMemory.AlignedFree(buffer);
        }
    }

    /// <summary>Copie le bloc de référence et marque chaque secteur avec le numéro du bloc.</summary>
    private static void Fill(nint buffer, byte* reference, long index)
    {
        var b = (byte*)buffer;
        Buffer.MemoryCopy(reference, b, Block, Block);
        for (var s = 0; s < Block; s += Sector) BinaryPrimitives.WriteInt64LittleEndian(new Span<byte>(b + s, 8), index);
    }

    /// <summary>1 si le bloc relu diffère de ce qui a été écrit, sinon 0.</summary>
    private static long Check(nint buffer, byte* reference, long index, int length)
    {
        var b = (byte*)buffer;
        for (var s = 0; s < length; s += Sector)
            if (BinaryPrimitives.ReadInt64LittleEndian(new ReadOnlySpan<byte>(b + s, 8)) != index
                || !new ReadOnlySpan<byte>(b + s + 8, Sector - 8).SequenceEqual(new ReadOnlySpan<byte>(reference + s + 8, Sector - 8)))
                return 1;
        return 0;
    }

    private static void ReadExactly(SafeFileHandle handle, Span<byte> buffer, long offset)
    {
        var done = 0;
        while (done < buffer.Length)
        {
            var n = RandomAccess.Read(handle, buffer[done..], offset + done);
            if (n <= 0) throw new IOException("fin de fichier inattendue");
            done += n;
        }
    }

    private static ulong SplitMix(ref ulong state)
    {
        var z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
