using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;

namespace Unpark.Tests;

/// <summary>Diagnostic avancé, étape 2 : charge processeur vérifiée, tests de la RAM, verdicts, déroulement des étapes.</summary>
public class AdvancedLoadTests
{
    private const long Mb = 1024L * 1024;
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    // ---------- Charge processeur ----------

    [Fact]
    public void Calculs_deterministes_les_resultats_attendus_se_retrouvent_a_l_identique()
    {
        var first = CpuStress.References(out var errors);
        Assert.Equal(0, errors);
        Assert.Equal(first, CpuStress.References(out _));
        Assert.Equal(16, first.Distinct().Count()); // chaque graine a son propre résultat
    }

    [Fact]
    public void Charge_sur_plusieurs_fils_sans_erreur_sur_un_processeur_sain()
    {
        var r = CpuStress.Run(2, Short, CancellationToken.None);
        Assert.True(r.Units > 0);
        Assert.Equal(0, r.Errors);
        Assert.Equal(2, r.Threads);
        Assert.True(r.Score > 0);
    }

    [Fact]
    public void Erreur_de_calcul_detectee()
    {
        var calls = 0;
        var r = CpuStress.Run(1, Short, CancellationToken.None, corrupt: v => Interlocked.Increment(ref calls) == 3 ? v ^ 1 : v);
        Assert.Equal(1, r.Errors);
    }

    [Fact]
    public void Arreter_coupe_la_charge_en_moins_d_une_seconde()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        CpuStress.Run(2, TimeSpan.FromMinutes(1), stop.Token);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed}");
    }

    // ---------- RAM ----------

    [Fact]
    public void Debit_et_latence_mesures()
    {
        Assert.True(MemoryTests.ReadBandwidthGBps(16 * Mb, 2, Short, CancellationToken.None) > 0);
        Assert.InRange(MemoryTests.LatencyNs(8 * Mb, Short, CancellationToken.None), 0.1, 10_000);
    }

    [Fact]
    public void Test_de_la_memoire_libre_sans_erreur_puis_erreur_detectee()
    {
        var ok = MemoryTests.PatternTest(8 * Mb, 1 * Mb, 2, Short, CancellationToken.None);
        Assert.Equal(8 * Mb, ok.TestedBytes);
        Assert.Equal(0, ok.Errors);
        Assert.True(ok.Passes >= 1);

        var flipped = false;
        var bad = MemoryTests.PatternTest(4 * Mb, 1 * Mb, 2, Short, CancellationToken.None, (chunk, size) =>
        {
            if (flipped) return;
            flipped = true;
            unsafe { ((ulong*)chunk)[size / 16] ^= 1UL << 7; } // un bit qui ne tient pas
        });
        Assert.Equal(1, bad.Errors);
    }

    [Fact]
    public void Test_de_la_memoire_arrete_tout_de_suite_et_rien_si_trop_peu_de_memoire()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Equal(0, MemoryTests.PatternTest(8 * Mb, 1 * Mb, 2, TimeSpan.FromMinutes(1), stop.Token).Passes);
        Assert.Equal((0L, 0L, 0), MemoryTests.PatternTest(Mb / 2, 1 * Mb, 2, Short, CancellationToken.None));
    }

    // ---------- Verdict processeur ----------

    private static StressResult Stress(long units, long errors = 0, int threads = 1) => new(units, errors, TimeSpan.FromSeconds(10), threads);

    private static CpuMeasures Cpu(long errors = 0, double? baseMhz = 3700, double? single = 4600, double? multi = 4200, double? limit = 100, int? firmware = 0) =>
        new(Stress(10_000), Stress(80_000, errors, 12), baseMhz, single, multi, limit, firmware);

    [Fact]
    public void Processeur_sain_vert_avec_frequences_et_scores()
    {
        var r = AdvancedRules.Processor(Cpu());
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Equal(8000, r.Score);
        Assert.Contains("1 000 pts", r.Value.Replace(' ', ' ').Replace(' ', ' '));
        Assert.Contains("4,6 GHz sur 1 cœur, 4,2 GHz sur tous les cœurs (base 3,7 GHz)", r.Explanation);
        Assert.Contains("Aucune erreur de calcul", r.Explanation);
    }

    [Fact]
    public void Erreur_de_calcul_rouge()
    {
        var r = AdvancedRules.Processor(Cpu(errors: 2));
        Assert.Equal(DiagStatus.Red, r.Status);
        Assert.Contains("2 erreurs de calcul", r.Explanation);
    }

    [Theory]
    [InlineData(3400, DiagStatus.Green)]   // 92 % de la base
    [InlineData(3000, DiagStatus.Orange)]  // 81 %
    [InlineData(2220, DiagStatus.Red)]     // 60 %
    public void Frequence_tous_coeurs_comparee_a_la_base(double multi, DiagStatus expected)
    {
        var r = AdvancedRules.Processor(Cpu(multi: multi));
        Assert.Equal(expected, r.Status);
        if (expected == DiagStatus.Red) Assert.Contains("n'atteint que 60 %", r.Explanation);
    }

    [Fact]
    public void Bridage_signale_par_Windows_orange()
    {
        Assert.Equal(DiagStatus.Orange, AdvancedRules.Processor(Cpu(limit: 80)).Status);
        Assert.Equal(DiagStatus.Orange, AdvancedRules.Processor(Cpu(firmware: 3)).Status);
        Assert.Equal(DiagStatus.Red, AdvancedRules.Processor(Cpu(errors: 1, limit: 80)).Status); // le plus grave l'emporte
    }

    [Fact]
    public void Compteurs_illisibles_pas_de_verdict_sur_la_frequence()
    {
        var r = AdvancedRules.Processor(Cpu(baseMhz: null, single: null, multi: null, limit: null, firmware: null));
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Contains("Fréquence non disponible", r.Explanation);
    }

    // ---------- Verdict RAM ----------

    private const long Gb = 1024 * Mb;

    private static RamData Ram(int modules, int mts, int smbiosType = 26) =>
        new(Enumerable.Range(0, modules).Select(i => new RamModule(16 * Gb, mts, mts, smbiosType, $"DIMM_{i}", "", "")).ToList(), modules * 16 * Gb, 8 * Gb);

    private static MemoryMeasures Mem(double read, long errors = 0, long tested = 10 * Gb) => new(read, 85, tested, errors, 3);

    [Fact]
    public void DDR4_3200_double_canal_debit_prevu_41_Go_s()
    {
        var expected = AdvancedRules.ExpectedReadGBps(Ram(2, 3200), "AuthenticAMD");
        Assert.NotNull(expected);
        Assert.Equal(51.2 * 0.8, expected.Value.Expected, 3);
        Assert.Contains("2 canaux à 3200 MT/s", expected.Value.Theory);
        Assert.Equal(DiagStatus.Green, AdvancedRules.Memory(Mem(45), Ram(2, 3200), "AuthenticAMD").Status);
    }

    [Fact]
    public void Deux_barrettes_avec_le_debit_d_un_seul_canal_rouge_avec_conseil()
    {
        var r = AdvancedRules.Memory(Mem(22), Ram(2, 3200), "GenuineIntel");
        Assert.Equal(DiagStatus.Red, r.Status);
        Assert.Contains("un seul canal", r.Explanation);
        Assert.Contains("A2 et B2", r.Explanation);
    }

    [Fact]
    public void Ryzen_DDR5_debit_prevu_limite_par_l_Infinity_Fabric()
    {
        Assert.Equal(AdvancedRules.AmdDdr5FabricGBps, AdvancedRules.ExpectedReadGBps(Ram(2, 6000, 34), "AuthenticAMD")!.Value.Expected);
        Assert.Equal(96 * 0.8, AdvancedRules.ExpectedReadGBps(Ram(2, 6000, 34), "GenuineIntel")!.Value.Expected, 3);
        Assert.Equal(DiagStatus.Green, AdvancedRules.Memory(Mem(58), Ram(2, 6000, 34), "AuthenticAMD").Status);
    }

    [Fact]
    public void RAM_soudee_LPDDR_mesuree_sans_comparaison()
    {
        Assert.Null(AdvancedRules.ExpectedReadGBps(Ram(8, 6400, 35), "GenuineIntel"));
        var r = AdvancedRules.Memory(Mem(70), Ram(8, 6400, 35), "GenuineIntel");
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Contains("pas de comparaison", r.Explanation);
    }

    [Fact]
    public void Erreurs_memoire_rouge_et_conseil_mdsched()
    {
        var r = AdvancedRules.Memory(Mem(45, errors: 3), Ram(2, 3200), "GenuineIntel");
        Assert.Equal(DiagStatus.Red, r.Status);
        Assert.Contains("3 erreurs", r.Value);
        Assert.Contains("mdsched", r.Explanation);
        Assert.Contains("pas assez de mémoire libre", AdvancedRules.Memory(Mem(45, tested: 0), Ram(2, 3200), "GenuineIntel").Explanation);
    }

    [Fact]
    public void Une_seule_barrette_comparee_a_un_canal_et_signalee()
    {
        var r = AdvancedRules.Memory(Mem(21), Ram(1, 3200), "GenuineIntel");
        Assert.Equal(DiagStatus.Green, r.Status); // 21 / 20,5 Go/s prévus en simple canal
        Assert.Contains("Une seule barrette", r.Explanation);
    }

    // ---------- Déroulement avec les étapes ----------

    private static DiagnosticData Quick() => new(
        new DateTime(2026, 12, 6, 10, 0, 0), "Windows 11", null, [], [], null, [], [], [], null, null, null, null);

    private static AdvancedDiagnosticRunner Runner(IReadOnlyList<AdvancedStage> stages) =>
        new((_, _) => Task.FromResult(Quick()), _ => 0, [], new MemoryLog(), checkInterval: TimeSpan.FromMilliseconds(10), stages: stages);

    private static ComponentResult Ok(AdvancedComponent c) => new(c, DiagStatus.Green, "mesuré", "", 1);

    [Fact]
    public async Task Etapes_mesurees_dans_l_ordre_les_autres_annoncees_bientot()
    {
        var order = new List<AdvancedComponent>();
        var outcome = await Runner(
        [
            new(AdvancedComponent.Processor, "processeur", (_, _, _) => { order.Add(AdvancedComponent.Processor); return Ok(AdvancedComponent.Processor); }),
            new(AdvancedComponent.Memory, "RAM", (_, _, _) => { order.Add(AdvancedComponent.Memory); return Ok(AdvancedComponent.Memory); }),
        ]).RunAsync("", new Progress<string>(), CancellationToken.None);
        Assert.Equal([AdvancedComponent.Processor, AdvancedComponent.Memory], order);
        Assert.True(outcome.Run.Completed);
        Assert.Equal(["mesuré", "mesuré", "Bientôt", "Bientôt", "Aucune"], outcome.Run.Results.Select(r => r.Value));
    }

    [Fact]
    public async Task Etape_en_echec_n_arrete_pas_les_suivantes()
    {
        var outcome = await Runner(
        [
            new(AdvancedComponent.Processor, "processeur", (_, _, _) => throw new InvalidOperationException("compteurs")),
            new(AdvancedComponent.Memory, "RAM", (_, _, _) => Ok(AdvancedComponent.Memory)),
        ]).RunAsync("", new Progress<string>(), CancellationToken.None);
        Assert.True(outcome.Run.Completed);
        Assert.Equal("Test impossible", outcome.Run.Results[0].Value);
        Assert.Contains("compteurs", outcome.Run.Results[0].Explanation);
        Assert.Equal("mesuré", outcome.Run.Results[1].Value);
    }

    [Fact]
    public async Task Arret_pendant_une_etape_mesure_incomplete_ecartee_diagnostic_rapide_garde()
    {
        using var stop = new CancellationTokenSource();
        var memoryRan = false;
        var outcome = await Runner(
        [
            new(AdvancedComponent.Processor, "processeur", (_, _, ct) => { stop.Cancel(); CpuStress.Run(1, TimeSpan.FromMinutes(1), ct); return Ok(AdvancedComponent.Processor); }),
            new(AdvancedComponent.Memory, "RAM", (_, _, _) => { memoryRan = true; return Ok(AdvancedComponent.Memory); }),
        ]).RunAsync("", new Progress<string>(), stop.Token).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(outcome.Run.Completed);
        Assert.False(memoryRan);
        Assert.Equal(["Non testé", "Non testé", "Bientôt", "Bientôt"], outcome.Run.Results.Take(4).Select(r => r.Value));
        Assert.NotNull(outcome.Quick); // le diagnostic rapide était fini : il reste affiché
    }

    [Fact]
    public void Message_avant_lancement_annonce_la_charge_processeur_et_RAM()
    {
        Assert.Contains("charge le processeur", AdvancedRules.BeforeStartText);
        Assert.Contains("ventilateurs", AdvancedRules.BeforeStartText);
    }
}
