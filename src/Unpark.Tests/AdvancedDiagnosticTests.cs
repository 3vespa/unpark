using System.Runtime.CompilerServices;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;

namespace Unpark.Tests;

/// <summary>Diagnostic avancé, étape 1 : vérifications avant de lancer, arrêts, erreurs WHEA pendant le test, historique.</summary>
public class AdvancedDiagnosticTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly MemoryLog _log = new();
    private static readonly DateTime T0 = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);

    public void Dispose() => _dir.Dispose();

    // ---------- Avant de lancer ----------

    [Fact]
    public void Refuse_si_un_jeu_est_ouvert_en_le_nommant()
    {
        var reason = AdvancedRules.RefusalReason(isLaptop: false, onAc: true, ["VALORANT-Win64-Shipping"]);
        Assert.NotNull(reason);
        Assert.Contains("ce jeu", reason);
        Assert.Contains("VALORANT-Win64-Shipping", reason);
        Assert.Contains("ces jeux", AdvancedRules.RefusalReason(false, true, ["cs2", "dota2"]));
    }

    [Fact]
    public void Portable_obligatoirement_sur_secteur_PC_fixe_jamais_bloque()
    {
        Assert.Equal(AdvancedRules.PlugInText, AdvancedRules.RefusalReason(isLaptop: true, onAc: false, []));
        Assert.Null(AdvancedRules.RefusalReason(isLaptop: true, onAc: true, []));
        Assert.Null(AdvancedRules.RefusalReason(isLaptop: false, onAc: false, [])); // PC fixe : l'état « secteur » ne compte pas
    }

    [Fact]
    public void Message_avant_lancement_demande_de_ne_pas_utiliser_le_PC_et_de_fermer_les_jeux()
    {
        Assert.StartsWith("N'utilisez pas votre PC pendant le test et fermez vos jeux.", AdvancedRules.BeforeStartText);
        Assert.Contains("Arrêter", AdvancedRules.BeforeStartText);
        Assert.Contains("aucune donnée n'est envoyée sans ton accord", AdvancedRules.BeforeStartText);
    }

    // ---------- Jeux ouverts (noms seulement) ----------

    [Fact]
    public void Jeux_connus_reconnus_meme_hors_bibliotheque()
    {
        Assert.Equal(["cs2", "VALORANT-Win64-Shipping"], RunningGames.Match(["explorer", "VALORANT-Win64-Shipping", "cs2", "Discord", "cs2"], []));
    }

    [Fact]
    public void Exe_des_bibliotheques_reconnus_sans_lanceurs_outils_ni_anti_triche()
    {
        string[] library = ["HollowKnight", "UnityCrashHandler64", "UE4PrereqSetup_x64", "EasyAntiCheat_EOS_Setup", "steam", "Battle.net",
                            "RiotClientServices", "vgc", "BEService", "unins000", "GameLauncher"];
        string[] running = ["HollowKnight", "UnityCrashHandler64", "steam", "Battle.net", "RiotClientServices", "vgc", "BEService", "GameLauncher", "Unpark"];
        Assert.Equal(["HollowKnight"], RunningGames.Match(running, library));
    }

    [Fact]
    public void Anti_triche_jamais_pris_pour_un_jeu()
    {
        foreach (var n in new[] { "vgc", "vgtray", "EasyAntiCheat", "BEService", "BEDaisy", "FACEIT", "FACEITService" })
            Assert.False(RunningGames.LooksLikeGame(n));
    }

    [Fact]
    public void Steam_cherche_seulement_dans_steamapps_common()
    {
        Assert.Equal(Path.Combine(@"D:\SteamLibrary", "steamapps", "common"), RunningGames.ScanRoot(new GameFolder("Steam", @"D:\SteamLibrary")));
        Assert.Equal(@"C:\Riot Games\VALORANT\live", RunningGames.ScanRoot(new GameFolder("Riot Games", @"C:\Riot Games\VALORANT\live")));
    }

    [Fact]
    public void Detection_des_jeux_n_ouvre_aucun_processus()
    {
        var src = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "RunningGames.cs"));
        foreach (var forbidden in new[] { "GetProcessById", "MainModule", "OpenProcess", ".Modules", "QueryFullProcessImageName", ".Handle", "StartTime" })
            Assert.DoesNotContain(forbidden, src);
    }

    // ---------- Seuils ----------

    [Theory]
    [InlineData(1.05, DiagStatus.Green)]
    [InlineData(0.90, DiagStatus.Green)]
    [InlineData(0.8999, DiagStatus.Orange)]
    [InlineData(0.75, DiagStatus.Orange)]
    [InlineData(0.7499, DiagStatus.Red)]
    [InlineData(0.60, DiagStatus.Red)]
    public void Vert_a_90_pourcent_orange_a_75_rouge_en_dessous(double ratio, DiagStatus expected) =>
        Assert.Equal(expected, AdvancedRules.RatioStatus(ratio));

    // ---------- WHEA pendant le test ----------

    [Fact]
    public void Requete_WHEA_depuis_le_debut_du_test_en_UTC()
    {
        Assert.Equal("*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[@SystemTime>='2026-12-06T09:00:00.000Z']]]",
            AdvancedRules.WheaXPathSince(T0));
    }

    [Fact]
    public void WHEA_aucune_vert_une_ou_plus_rouge_illisible_info()
    {
        var none = AdvancedRules.HardwareErrors(0, TimeSpan.FromMinutes(5));
        Assert.Equal(DiagStatus.Green, none.Status);
        Assert.Contains("5 min", none.Explanation);
        var two = AdvancedRules.HardwareErrors(2, TimeSpan.FromSeconds(45));
        Assert.Equal(DiagStatus.Red, two.Status);
        Assert.Equal("2 erreurs", two.Value);
        Assert.Contains("45 s", two.Explanation);
        Assert.Equal("1 erreur", AdvancedRules.HardwareErrors(1, TimeSpan.FromMinutes(1)).Value);
        Assert.Equal(DiagStatus.Info, AdvancedRules.HardwareErrors(null, TimeSpan.FromMinutes(1)).Status);
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(44.6, "45 s")]
    [InlineData(300, "5 min")]
    [InlineData(320, "5 min 20 s")]
    public void Durees_lisibles(double seconds, string expected) =>
        Assert.Equal(expected, AdvancedRules.DurationText(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Un_resultat_par_composant_tests_sous_charge_annonces_bientot()
    {
        var results = AdvancedRules.Results(0, TimeSpan.FromMinutes(1));
        Assert.Equal([AdvancedComponent.Processor, AdvancedComponent.Memory, AdvancedComponent.Graphics, AdvancedComponent.Storage, AdvancedComponent.Latency, AdvancedComponent.HardwareErrors],
            results.Select(r => r.Component));
        Assert.All(results.Take(5), r => Assert.Equal(DiagStatus.Info, r.Status));
    }

    // ---------- Déroulement : fin normale, Arrêter, sécurités ----------

    private static DiagnosticData Quick() => new(
        new DateTime(2026, 12, 6, 10, 0, 0), "Windows 11", null, [], [new GpuData("NVIDIA GeForce GTX 1660 SUPER", "1", null, null, false)],
        null, [], [], [], null, null, null, null);

    private AdvancedDiagnosticRunner Runner(Func<IProgress<string>, CancellationToken, Task<DiagnosticData>> quick, int? whea = 0,
        IReadOnlyList<Func<string?>>? checks = null, List<DateTime>? wheaAsked = null)
    {
        var clock = T0;
        return new AdvancedDiagnosticRunner(quick, since => { wheaAsked?.Add(since); return whea; }, checks ?? [], _log,
            () => { var now = clock; clock = clock.AddSeconds(50); return now; }, TimeSpan.FromMilliseconds(10));
    }

    private static readonly IProgress<string> NoProgress = new Progress<string>();

    [Fact]
    public async Task Fin_normale_diagnostic_rapide_garde_et_WHEA_lu_depuis_le_debut()
    {
        var asked = new List<DateTime>();
        var outcome = await Runner((_, _) => Task.FromResult(Quick()), whea: 0, wheaAsked: asked).RunAsync("Ryzen 5 5600X", NoProgress, CancellationToken.None);
        Assert.True(outcome.Run.Completed);
        Assert.Null(outcome.Run.StopReason);
        Assert.NotNull(outcome.Quick);
        Assert.Equal([T0], asked);
        Assert.Equal("Ryzen 5 5600X", outcome.Run.Cpu);
        Assert.Equal("NVIDIA GeForce GTX 1660 SUPER", outcome.Run.Gpu);
        Assert.Equal(DiagStatus.Green, outcome.Run.Results.Single(r => r.Component == AdvancedComponent.HardwareErrors).Status);
    }

    [Fact]
    public async Task Arreter_rend_la_main_tout_de_suite_avec_un_resultat_partiel()
    {
        using var stop = new CancellationTokenSource();
        var neverEnds = new TaskCompletionSource<DiagnosticData>(); // lecture de Windows qui ne s'arrête pas d'elle-même
        var run = Runner((_, _) => { stop.Cancel(); return neverEnds.Task; }, whea: 1).RunAsync("", NoProgress, stop.Token);
        var outcome = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(outcome.Run.Completed);
        Assert.Equal(AdvancedRules.StoppedByUser, outcome.Run.StopReason);
        Assert.Null(outcome.Quick); // diagnostic rapide incomplet : pas affiché
        Assert.Equal(DiagStatus.Red, outcome.Run.Results.Single(r => r.Component == AdvancedComponent.HardwareErrors).Status); // WHEA lu quand même
    }

    [Fact]
    public async Task Securite_declenchee_arrete_le_test_avec_sa_raison()
    {
        var unplugged = false;
        var outcome = await Runner(async (_, ct) =>
            {
                unplugged = true;
                await Task.Delay(Timeout.Infinite, ct);
                return Quick();
            }, checks: [() => unplugged ? AdvancedRules.StoppedUnplugged : null])
            .RunAsync("", NoProgress, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(outcome.Run.Completed);
        Assert.Equal(AdvancedRules.StoppedUnplugged, outcome.Run.StopReason);
    }

    [Fact]
    public async Task Securite_illisible_ignoree_et_journal_WHEA_illisible_donne_non_disponible()
    {
        var outcome = await Runner((_, _) => Task.FromResult(Quick()), whea: null, checks: [() => throw new InvalidOperationException("WMI")])
            .RunAsync("", NoProgress, CancellationToken.None);
        Assert.True(outcome.Run.Completed);
        Assert.Equal(DiagStatus.Info, outcome.Run.Results.Single(r => r.Component == AdvancedComponent.HardwareErrors).Status);
        Assert.Contains(_log.Lines, l => l.Contains("sécurité illisible"));
    }

    [Fact]
    public async Task Securite_deja_declenchee_au_depart_le_diagnostic_rapide_ne_commence_pas()
    {
        var started = false;
        var outcome = await Runner((_, _) => { started = true; return Task.FromResult(Quick()); },
            checks: [() => AdvancedRules.StoppedGameStarted("cs2")]).RunAsync("", NoProgress, CancellationToken.None);
        Assert.False(started);
        Assert.Equal(AdvancedRules.StoppedGameStarted("cs2"), outcome.Run.StopReason);
    }

    [Fact]
    public async Task Erreur_du_diagnostic_rapide_remonte_et_n_est_pas_prise_pour_un_arret()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Runner((_, _) => throw new InvalidOperationException("panne")).RunAsync("", NoProgress, CancellationToken.None));
    }

    // ---------- Historique ----------

    private static AdvancedRun Run(DateTime start, bool completed, params ComponentResult[] results) =>
        new(start, start.AddMinutes(5), completed, completed ? null : AdvancedRules.StoppedByUser, "CPU", "GPU", results);

    private static ComponentResult Whea(int n) => AdvancedRules.HardwareErrors(n, TimeSpan.FromMinutes(5));

    [Fact]
    public void Historique_enregistre_relu_a_l_identique()
    {
        var store = new AdvancedHistoryStore(Path.Combine(_dir.Path, "diagnostic-avance.json"), _log);
        var run = Run(T0, true, AdvancedRules.NotYetAvailable(AdvancedComponent.Processor), Whea(0));
        store.Add(run);
        var loaded = Assert.Single(store.Load());
        Assert.Equal(run.StartedUtc, loaded.StartedUtc);
        Assert.Equal(run.Results, loaded.Results);
        Assert.Contains("\"HardwareErrors\"", File.ReadAllText(Path.Combine(_dir.Path, "diagnostic-avance.json"))); // énumérations en texte
    }

    [Fact]
    public void Historique_garde_les_20_plus_recents()
    {
        var store = new AdvancedHistoryStore(Path.Combine(_dir.Path, "h.json"), _log);
        for (var i = 0; i < 25; i++) store.Add(Run(T0.AddHours(i), true, Whea(0)));
        var runs = store.Load();
        Assert.Equal(AdvancedHistoryStore.MaxRuns, runs.Count);
        Assert.Equal(T0.AddHours(5), runs[0].StartedUtc);
        Assert.Equal(T0.AddHours(24), runs[^1].StartedUtc);
    }

    [Fact]
    public void Historique_abime_ignore_sans_planter()
    {
        var file = Path.Combine(_dir.Path, "h.json");
        File.WriteAllText(file, "{ pas du json");
        var store = new AdvancedHistoryStore(file, _log);
        Assert.Empty(store.Load());
        Assert.Single(store.Add(Run(T0, true, Whea(0)))); // remplacé au test suivant
        Assert.Contains(_log.Lines, l => l.StartsWith("WARN"));
    }

    [Fact]
    public void Comparaison_avec_le_dernier_test_termine_seulement()
    {
        var old = Run(T0, true, Whea(3));
        var stopped = Run(T0.AddHours(1), false, Whea(0));
        var current = Run(T0.AddHours(2), true, Whea(0));
        var previous = AdvancedRules.PreviousCompleted([old, stopped, current], current);
        Assert.Same(old, previous);
        var text = AdvancedRules.Compare(previous, current.Results[0]);
        Assert.NotNull(text);
        Assert.EndsWith(": 3 erreurs", text);
        Assert.Null(AdvancedRules.PreviousCompleted([current], current));
    }

    [Fact]
    public void Comparaison_par_score_en_pourcentage_et_rien_pour_les_tests_pas_encore_faits()
    {
        var before = Run(T0, true, new ComponentResult(AdvancedComponent.Processor, DiagStatus.Green, "1000 points", "", 1000));
        Assert.EndsWith("(+16 %)", AdvancedRules.Compare(before, new ComponentResult(AdvancedComponent.Processor, DiagStatus.Green, "1160 points", "", 1160))); // au-delà de la variation normale (15 %)
        Assert.EndsWith("(−20 %)", AdvancedRules.Compare(before, new ComponentResult(AdvancedComponent.Processor, DiagStatus.Orange, "800 points", "", 800)));
        Assert.EndsWith("(pareil)", AdvancedRules.Compare(before, new ComponentResult(AdvancedComponent.Processor, DiagStatus.Green, "1010 points", "", 1010)));
        var soon = Run(T0, true, AdvancedRules.NotYetAvailable(AdvancedComponent.Memory));
        Assert.Null(AdvancedRules.Compare(soon, AdvancedRules.NotYetAvailable(AdvancedComponent.Memory)));
    }

    [Fact]
    public void Resume_et_ligne_d_historique_indiquent_un_test_arrete()
    {
        var stopped = Run(T0, false, Whea(0));
        Assert.StartsWith(AdvancedRules.StoppedByUser, AdvancedRules.Summary(stopped));
        Assert.Contains("arrêté", AdvancedRules.HistoryLine(stopped));
        Assert.Contains("5 min", AdvancedRules.HistoryLine(stopped));
        Assert.Contains("[OK] Erreurs matérielles pendant le test : Aucune", AdvancedRules.Report(Run(T0, true, Whea(0))));
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
