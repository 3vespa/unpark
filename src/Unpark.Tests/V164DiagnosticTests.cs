using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Idle;
using Xunit;

namespace Unpark.Tests;

/// <summary>v1.6.4 : Diagnostic en 1 minute (Stabilité, vérification du repos, Test de latence), sans diagnostic avancé.</summary>
public sealed class V164DiagnosticTests
{
    private const string Win = @"C:\Windows";
    private static int _id = 100;

    private static IdleProcess P(string name, double? cpu = 0, bool window = false, string? path = null, bool service = false) =>
        new(name, _id++, cpu, window, path ?? $@"C:\Program Files\{name}\{name}.exe", service);

    private static IReadOnlyList<IdleBlocker> Find(IEnumerable<IdleProcess> ps, string[]? games = null, double? mbps = 0) =>
        IdleCheck.Find(new IdleSample(ps.ToList(), games ?? [], mbps, Win));

    // ---------- Vérification du repos ----------

    [Fact]
    public void PC_au_repos_rien_a_signaler()
    {
        Assert.Empty(Find([P("Discord", 3, window: true), P("notepad", 0, window: true), P("svchost", 4, path: $@"{Win}\System32\svchost.exe", service: true)]));
        Assert.Equal("Ton PC est au repos", IdleCheck.Summary([]));
    }

    [Fact]
    public void Jeu_ouvert_bloquant_sans_Fermer_ni_Continuer()
    {
        // Le jeu n'est jamais ouvert : son temps processeur et son chemin restent inconnus (null).
        var b = Assert.Single(Find([new IdleProcess("VALORANT-Win64-Shipping", 7, null, true, null, false)], ["VALORANT-Win64-Shipping"]));
        Assert.Equal(IdleKind.Game, b.Kind);
        Assert.True(b.Blocking);
        Assert.False(b.CanClose);
        Assert.Equal("Ferme le jeu, puis relance.", b.Advice);
        Assert.Equal("Un jeu est ouvert : le test ne peut pas se faire", IdleCheck.Summary([b]));
    }

    [Fact]
    public void Fermer_jamais_pour_Windows_un_service_un_processus_sans_fenetre_ou_le_dossier_Windows()
    {
        // Processus de Windows connus, même avec une fenêtre et beaucoup de processeur : information seulement.
        foreach (var name in new[] { "explorer", "dwm", "svchost", "SearchIndexer" })
        {
            var b = Assert.Single(Find([P(name, 80, window: true, path: $@"{Win}\{name}.exe")]));
            Assert.Equal(IdleKind.SystemBusy, b.Kind);
            Assert.False(b.CanClose);
        }
        // Service (session 0) d'un logiciel : pas de « Fermer ».
        Assert.False(Assert.Single(Find([P("SomeAgent", 60, window: true, service: true)])).CanClose);
        // Exe dans le dossier de Windows, nom inconnu : système.
        Assert.False(Assert.Single(Find([P("inconnu", 60, window: true, path: $@"{Win}\System32\inconnu.exe")])).CanClose);
        // Sans fenêtre : information seulement.
        Assert.False(Assert.Single(Find([P("encoder", 60, window: false)])).CanClose);
        // Chemin illisible : information seulement.
        Assert.False(Assert.Single(Find([new IdleProcess("mystere", 1, 60, true, null, false)])).CanClose);
        // Programme normal avec fenêtre : « Fermer » proposé, avec son nom revérifié au clic.
        var hog = Assert.Single(Find([P("HandBrake", 90, window: true)]));
        Assert.Equal((IdleKind.CpuHog, true, "HandBrake"), (hog.Kind, hog.CanClose, hog.CloseName));
    }

    [Fact]
    public void Discord_et_logiciels_RGB_toleres_meme_s_ils_travaillent()
    {
        Assert.Empty(Find([P("Discord", 60, window: true), P("iCUE", 40, window: true), P("LGHUB", 30, window: true)]));
    }

    [Fact]
    public void Navigateur_lourd_VM_mise_a_jour_Defender_et_telechargement()
    {
        var chrome = Enumerable.Range(0, 16).Select(i => P("chrome", 0.2, window: i == 0)).ToList();
        var browser = Assert.Single(Find(chrome));
        Assert.Equal(IdleKind.Browser, browser.Kind);
        Assert.Single(browser.CloseProcessIds); // seulement la fenêtre principale
        Assert.Equal("chrome", browser.CloseName);
        Assert.Empty(Find(Enumerable.Range(0, 5).Select(_ => P("chrome", 0.5)))); // navigateur léger : toléré

        var vm = Assert.Single(Find([P("vmmem", 30, path: null)]));
        Assert.Equal((IdleKind.VirtualMachine, false), (vm.Kind, vm.CanClose));

        Assert.Equal(IdleKind.WindowsUpdate, Assert.Single(Find([P("TiWorker", 1, path: $@"{Win}\WinSxS\TiWorker.exe", service: true)])).Kind);
        Assert.Equal(IdleKind.DefenderScan, Assert.Single(Find([P("MsMpEng", 50, service: true)])).Kind);
        Assert.Empty(Find([P("MsMpEng", 2, service: true)])); // Defender au repos

        var dl = Assert.Single(Find([P("steam", 1, window: true)], mbps: 80));
        Assert.Equal(IdleKind.Download, dl.Kind);
        Assert.Equal("Téléchargement en cours (10 Mo/s) : source inconnue", dl.Label); // traces réseau non lues
        Assert.False(dl.CanClose);
        Assert.Empty(Find([P("steam", 1, window: true)], mbps: 0.5));
    }

    [Fact]
    public void Anti_triche_jamais_signale_ni_fermable()
    {
        Assert.Empty(Find([P("vgc", 50, window: true, service: true), P("EasyAntiCheat_EOS", 50, window: true)]));
    }

    [Fact]
    public void Telechargement_attribue_au_programme_qui_recoit_les_donnees()
    {
        var steam = P("steam", 1, window: true);
        var chrome = P("chrome", 0.2, window: true);
        var svchost = P("svchost", 1, path: $@"{Win}\System32\svchost.exe", service: true);
        var other = P("svchost", 1, path: $@"{Win}\System32\svchost.exe", service: true);
        IdleSample S(Dictionary<int, long> bytes, Dictionary<int, string>? services = null) =>
            new([steam, chrome, svchost, other], [], 34.4, Win, bytes, 3, services);

        // 4,3 Mo/s sur 3 s : 12,9 Mo ; Chrome reçoit un peu (0,1 Mbit/s) : pas nommé.
        var b = Assert.Single(IdleCheck.Find(S(new() { [steam.Id] = 12_900_000, [chrome.Id] = 40_000 })));
        Assert.Equal("Téléchargement en cours (4,3 Mo/s) : Steam (4,3 Mo/s)", b.Label);
        Assert.Contains("pause dans le lanceur", b.Advice);

        // Service de Windows reconnu (Windows Update) ; svchost inconnu : « service de Windows (svchost) ».
        var w = Assert.Single(IdleCheck.Find(S(new() { [svchost.Id] = 9_000_000, [other.Id] = 3_000_000 }, new() { [svchost.Id] = "Windows Update" })));
        Assert.Equal("Téléchargement en cours (4,3 Mo/s) : Windows Update (3 Mo/s), service de Windows (svchost) (1 Mo/s)", w.Label);
        Assert.Contains("Windows télécharge", w.Advice);

        // Processus déjà fermé à la fin de l'échantillon.
        Assert.Contains("programme déjà fermé", Assert.Single(IdleCheck.Find(S(new() { [99999] = 12_000_000 }))).Label);
        // Traces lues mais rien d'assez gros : « source inconnue ».
        Assert.EndsWith(": source inconnue", Assert.Single(IdleCheck.Find(S(new() { [chrome.Id] = 10_000 }))).Label);
    }

    [Fact]
    public void Commandes_lancees_par_Unpark_reconnues_meme_indirectement()
    {
        // 10 = Unpark ; 20 = powershell lancé par Unpark ; 30 = son conhost ; 40 = programme de l'utilisateur ; 4 = System.
        var parents = new Dictionary<int, int> { [10] = 1, [20] = 10, [30] = 20, [40] = 1, [4] = 0, [0] = 0 };
        Assert.Equal([20, 30], IdleCheck.Descendants(parents, 10).Order());
        Assert.Empty(IdleCheck.Descendants(parents, 40));
    }

    [Fact]
    public void Programme_gourmand_avec_le_nom_de_celui_qui_l_a_lance()
    {
        var dxdiag = Assert.Single(Find([new IdleProcess("dxdiag", 1, 56, true, $@"{Win}\System32\dxdiag.exe", false, "steam")]));
        Assert.Equal("Windows travaille en fond (dxdiag, 56 % d'un cœur, lancé par steam)", dxdiag.Label);
        Assert.False(dxdiag.CanClose); // programme du dossier Windows : information seulement
        Assert.Equal("HandBrake (90 % d'un cœur)", Assert.Single(Find([P("HandBrake", 90, window: true) with { Parent = "explorer" }])).Label);
    }

    // ---------- Test de latence ----------

    [Fact]
    public void Seuils_du_minuteur_et_mesure_impossible_jamais_inventee()
    {
        Assert.Equal(LatencyGrade.Excellent, LatencyRules.Timer(new TimerLatency(3000, 0.3, 0.9, 1, 15.6)).Grade);
        Assert.Equal(LatencyGrade.Correct, LatencyRules.Timer(new TimerLatency(3000, 1.5, 3, 1, 15.6)).Grade);
        Assert.Equal(LatencyGrade.Review, LatencyRules.Timer(new TimerLatency(3000, 4, 9, 1, 15.6)).Grade);
        Assert.Equal(LatencyGrade.NotMeasured, LatencyRules.Timer(null).Grade);
        Assert.Equal(LatencyGrade.NotMeasured, LatencyRules.Timer(new TimerLatency(10, 0.1, 0.1, null, null)).Grade);
        Assert.Contains("Unpark n'y touche pas", LatencyRules.Timer(new TimerLatency(3000, 0.3, 0.9, 1, 15.6)).Explanation);
    }

    [Fact]
    public void Connexion_notee_sur_le_meilleur_serveur_pertes_et_gigue()
    {
        RegionSeries R(string label, double avg, double jitter, int received = 30) => new(label, 30, received, avg, jitter);
        Assert.Equal(LatencyGrade.Excellent, LatencyRules.Network([R("Paris", 12, 1), R("Londres", 25, 2)]).Grade);
        Assert.Equal(LatencyGrade.Correct, LatencyRules.Network([R("Paris", 45, 2)]).Grade);
        Assert.Equal(LatencyGrade.Review, LatencyRules.Network([R("Paris", 15, 30)]).Grade);
        var loss = LatencyRules.Network([R("Paris", 15, 1, received: 27)]);
        Assert.Equal(LatencyGrade.Review, loss.Grade);
        Assert.Contains("pertes 10 %", loss.Value);
        Assert.Equal(LatencyGrade.Review, LatencyRules.Network([new("Paris", 30, 0, null, null)]).Grade); // aucune réponse
        Assert.Equal(LatencyGrade.NotMeasured, LatencyRules.Network(null).Grade);
    }

    [Fact]
    public void Moyenne_gigue_et_centile()
    {
        Assert.Equal((20.0, 10.0), LatencyRules.Stats([10, 20, 30]) is var (a, j) ? (a!.Value, j!.Value) : default);
        Assert.Equal((null, null), LatencyRules.Stats([]));
        var late = Enumerable.Range(1, 100).Select(i => i / 100.0).ToList();
        Assert.Equal((0.99, 1.0), LatencyRules.Percentiles(late));
    }

    [Fact]
    public void Programmes_en_fond_mentionnes_sur_chaque_partie_mesuree()
    {
        var parts = LatencyRules.Grade(new LatencyTestResult(null, new TimerLatency(3000, 0.3, 0.9, 1, 15.6), [], ["Google Chrome"]));
        Assert.StartsWith(LatencyRules.BackgroundWarning, parts.Single(p => p.Title == LatencyRules.SystemTitle).Explanation);
        Assert.DoesNotContain(LatencyRules.BackgroundWarning, parts.Single(p => p.Title == LatencyRules.DriversTitle).Explanation); // non mesurée
    }

    [Fact]
    public void Test_de_latence_juste_apres_la_Stabilite()
    {
        var data = new DiagnosticData(DateTime.Now, "Windows 11", null, [], [], new StabilityData(0, null, 0, null, 0, null, [], UnexpectedShutdowns: 0), [], [], [], null, null,
            Latency: new LatencyTestResult(null, new TimerLatency(3000, 0.3, 0.9, 1, 15.6), [new("Paris", 30, 30, 12, 1)], null));
        var sections = DiagnosticAnalyzer.Analyze(data);
        Assert.StartsWith("Stabilité", sections[0].Title);
        var latency = sections[1].Checks;
        Assert.Equal(DiagStatus.Green, latency.Single(c => c.Title == LatencyRules.SystemTitle).Status);
        Assert.StartsWith("Excellente", latency.Single(c => c.Title == LatencyRules.NetworkTitle).Value);
        Assert.Equal(DiagStatus.Info, latency.Single(c => c.Title == LatencyRules.DriversTitle).Status); // non mesurée
    }

    // ---------- Stabilité ----------

    [Fact]
    public void Redemarrages_KernelPower_et_6008_comptes_une_seule_fois()
    {
        var t = new DateTime(2026, 12, 20, 18, 0, 0);
        var merged = StabilityRules.MergeShutdowns([t, t.AddDays(2)], [t.AddMinutes(1), t.AddDays(5)]);
        Assert.Equal([t, t.AddDays(2), t.AddDays(5)], merged);
    }

    [Fact]
    public void Plantages_d_applis_regroupes_jeu_en_orange_isoles_en_info()
    {
        var t = new DateTime(2026, 12, 20);
        var grouped = StabilityRules.GroupCrashes([("chrome.exe", t), ("Chrome.exe", t.AddDays(1)), ("notepad.exe", t), ("", t)]);
        Assert.Equal(("chrome.exe", 2), (grouped[0].App, grouped[0].Count));
        Assert.Equal(2, grouped.Count);

        Assert.Equal(DiagStatus.Info, StabilityRules.AppCrashes(grouped).Status);
        var game = StabilityRules.AppCrashes([new("VALORANT-Win64-Shipping.exe", 1, t)]);
        Assert.Equal(DiagStatus.Orange, game.Status);
        Assert.Contains("Vérifier", game.Explanation);
        Assert.Equal(DiagStatus.Orange, StabilityRules.AppCrashes([new("monappli.exe", 3, t)]).Status);
        Assert.Equal(DiagStatus.Orange, StabilityRules.AppCrashes(Enumerable.Range(0, 5).Select(i => new AppCrash($"a{i}.exe", 1, t)).ToList()).Status);
    }

    [Fact]
    public void Pilote_graphique_qui_redemarre_orange_puis_rouge()
    {
        StabilityData S(int resets) => new(0, null, 0, null, 0, null, [], resets, DateTime.Now, 0);
        Assert.Equal(DiagStatus.Green, StabilityRules.Checks(S(0)).Single(c => c.Title == "Plantages du pilote graphique").Status);
        Assert.Equal(DiagStatus.Orange, StabilityRules.Checks(S(1)).Single(c => c.Title == "Plantages du pilote graphique").Status);
        Assert.Equal(DiagStatus.Red, StabilityRules.Checks(S(3)).Single(c => c.Title == "Plantages du pilote graphique").Status);
    }

    // ---------- Gardes ----------

    [Fact]
    public void Diagnostic_avance_retire_et_aucun_arret_force()
    {
        Assert.False(Directory.Exists(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced")));
        foreach (var file in Directory.GetFiles(Path.Combine(Src(), "Unpark.Core", "Idle"))
                     .Concat(Directory.GetFiles(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Latency")))
                     .Append(Path.Combine(Src(), "Unpark", "ViewModels", "IdleCheckViewModel.cs"))
                     .Append(Path.Combine(Src(), "Unpark", "ViewModels", "DiagnosticViewModel.cs")))
        {
            var code = File.ReadAllText(file);
            Assert.DoesNotMatch(@"\.Kill\(|TerminateProcess|taskkill", code);
        }
        // « Fermer » : seulement au clic (commande), jamais pendant la vérification elle-même.
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "DiagnosticViewModel.cs"));
        Assert.DoesNotContain("RequestClose", vm);
        Assert.Single(Regex.Matches(File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "IdleCheckViewModel.cs")), @"RequestClose\("));
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
