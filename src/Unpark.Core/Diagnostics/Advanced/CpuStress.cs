using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>Résultat d'une charge processeur : unités de calcul faites, erreurs de calcul, durée réelle.</summary>
public sealed record StressResult(long Units, long Errors, TimeSpan Elapsed, int Threads)
{
    /// <summary>Score : unités de calcul par seconde (plus haut = plus rapide). Comparable seulement sur le même PC et la même version d'Unpark.</summary>
    public double Score => Elapsed.TotalSeconds > 0 ? Units / Elapsed.TotalSeconds : 0;
}

/// <summary>
/// Charge processeur avec calculs VÉRIFIÉS : chaque unité de calcul a un résultat connu d'avance (calculé au départ, deux fois, au calme).
/// Un résultat différent = erreur de calcul (processeur instable : overclock, undervolt, chauffe, alimentation).
/// Chaque unité MÉLANGE les deux sortes de calcul, par petites tranches : calcul entier (mélange 64 bits) et calcul à virgule
/// (multiplication de matrices vectorielle, avec FMA quand le processeur l'a, qui charge les unités AVX). Méthode 2 (06/12/2026) : avant,
/// une unité était soit entière soit à virgule ; selon que les deux fils d'un même cœur tombaient sur la même sorte ou non, le score
/// multi-cœur variait d'environ ±7 % d'un test à l'autre. Mélangées finement, les deux fils d'un cœur font toujours le même mélange. Les calculs sont déterministes : même code, même machine → même résultat au bit près
/// (FMA explicite, aucune somme dans un ordre variable).
/// Rien n'est écrit sur le disque ; « Arrêter » est vu entre deux unités (quelques millisecondes).
/// </summary>
public static class CpuStress
{
    private const int Seeds = 16;
    private const int MatrixSize = 64;        // 3 matrices de 32 Ko : dans le cache L2, le calcul ne dépend pas de la RAM
    /// <summary>Tranches par unité : une multiplication de matrices puis un morceau de calcul entier, trois fois.</summary>
    private const int Slices = 3;
    private const int IntegerPerSlice = 66_667;

    /// <summary>Résultats attendus (un par graine), calculés deux fois : s'ils diffèrent déjà, le processeur est instable même au calme.</summary>
    public static ulong[] References(out long errors)
    {
        var a = Enumerable.Range(0, Seeds).Select(Unit).ToArray();
        var b = Enumerable.Range(0, Seeds).Select(Unit).ToArray();
        errors = a.Zip(b).LongCount(p => p.First != p.Second);
        return a;
    }

    /// <summary>
    /// Charge <paramref name="threads"/> fils pendant <paramref name="duration"/> (ou jusqu'à l'arrêt) et vérifie chaque unité.
    /// <paramref name="corrupt"/> : seulement pour les tests (simule une erreur de calcul).
    /// </summary>
    public static StressResult Run(int threads, TimeSpan duration, CancellationToken cancel, Func<ulong, ulong>? corrupt = null)
    {
        var expected = References(out var errors);
        long units = 0;
        var watch = Stopwatch.StartNew();
        var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
        {
            long myUnits = 0, myErrors = 0;
            var seed = t % Seeds;
            while (watch.Elapsed < duration && !cancel.IsCancellationRequested)
            {
                var r = Unit(seed);
                if (corrupt is not null) r = corrupt(r);
                if (r != expected[seed]) myErrors++;
                myUnits++;
                seed = (seed + 1) % Seeds;
            }
            Interlocked.Add(ref units, myUnits);
            Interlocked.Add(ref errors, myErrors);
        })
        {
            IsBackground = true,
            // En dessous de la normale : l'interface (et le bouton « Arrêter ») reste réactive pendant la charge.
            Priority = ThreadPriority.BelowNormal,
            Name = "Unpark charge processeur",
        }).ToList();
        workers.ForEach(w => w.Start());
        workers.ForEach(w => w.Join());
        return new StressResult(units, errors, watch.Elapsed, threads);
    }

    /// <summary>
    /// Une unité de calcul (environ la durée moyenne d'une unité de la méthode 1) : <see cref="Slices"/> fois une multiplication de matrices
    /// suivie de <see cref="IntegerPerSlice"/> tours de calcul entier ; l'empreinte combine les deux.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static ulong Unit(int seed)
    {
        var (a, b, c) = Matrices(seed);
        ulong x = 0x9E3779B97F4A7C15UL ^ (ulong)seed, acc = (ulong)seed;
        for (var slice = 0; slice < Slices; slice++)
        {
            MatrixRound(a, b, c);
            acc = IntegerSlice(ref x, acc, slice * IntegerPerSlice);
        }
        // Empreinte : bits exacts de chaque case, dans un ordre fixe, puis le calcul entier.
        ulong h = 1469598103934665603UL;
        foreach (var v in a) h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(v)) * 1099511628211UL;
        return (h ^ acc) * 1099511628211UL;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong IntegerSlice(ref ulong x, ulong acc, int start)
    {
        for (var i = start; i < start + IntegerPerSlice; i++)
        {
            // splitmix64 : multiplications, décalages et ou-exclusifs 64 bits.
            x += 0x9E3779B97F4A7C15UL;
            var z = x;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            acc = BitOperations.RotateLeft(acc ^ z ^ (z >> 31), 7) + (ulong)i;
        }
        return acc;
    }

    [ThreadStatic] private static double[]? _a, _b, _c;

    /// <summary>
    /// FMA matériel (tous les processeurs de jeu depuis 2013 : Intel Haswell, AMD Ryzen). Sans lui, .NET l'imite en logiciel, cent fois plus lentement :
    /// multiplication puis addition à la place (tout aussi déterministe).
    /// </summary>
    private static readonly bool HardwareFma = System.Runtime.Intrinsics.X86.Fma.IsSupported || System.Runtime.Intrinsics.Arm.AdvSimd.IsSupported;

    /// <summary>Matrices de départ de cette graine (tableaux propres au fil, réutilisés).</summary>
    private static (double[] A, double[] B, double[] C) Matrices(int seed)
    {
        const int n = MatrixSize;
        // Tableaux propres à chaque fil, réutilisés : pas d'allocation pendant la charge (le ramasse-miettes ne fausse pas la mesure).
        var a = _a ??= new double[n * n];
        var b = _b ??= new double[n * n];
        var c = _c ??= new double[n * n];
        ulong s = (ulong)seed * 0x2545F4914F6CDD1DUL + 1;
        for (var i = 0; i < a.Length; i++)
        {
            s ^= s << 13; s ^= s >> 7; s ^= s << 17;
            a[i] = (s >> 11) * (1.0 / (1UL << 53)) - 0.5;
            s ^= s << 13; s ^= s >> 7; s ^= s << 17;
            b[i] = (s >> 11) * (1.0 / (1UL << 53)) - 0.5;
        }
        return (a, b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void MatrixRound(double[] a, double[] b, double[] c)
    {
        const int n = MatrixSize;
        var fma = HardwareFma;
        {
            Array.Clear(c);
            for (var i = 0; i < n; i++)
            {
                // Lignes vues comme des vecteurs (64 est un multiple de toutes les largeurs : 2, 4 ou 8 nombres).
                var cRow = MemoryMarshal.Cast<double, Vector<double>>(c.AsSpan(i * n, n));
                for (var k = 0; k < n; k++)
                {
                    var aik = new Vector<double>(a[i * n + k]);
                    var bRow = MemoryMarshal.Cast<double, Vector<double>>(b.AsSpan(k * n, n));
                    if (fma) for (var v = 0; v < cRow.Length; v++) cRow[v] = Vector.FusedMultiplyAdd(aik, bRow[v], cRow[v]);
                    else for (var v = 0; v < cRow.Length; v++) cRow[v] = aik * bRow[v] + cRow[v];
                }
            }
            // Le résultat devient l'entrée suivante (ramené entre -0,5 et 0,5 pour rester dans les nombres normaux).
            for (var i = 0; i < c.Length; i++) a[i] = c[i] - Math.Round(c[i]);
        }
    }
}
