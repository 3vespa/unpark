using System.Runtime.CompilerServices;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;

namespace Unpark.Tests;

/// <summary>Diagnostic avancé, étape 3 : carte graphique (charge DirectX vérifiée, capteurs NVIDIA, sécurité température), et « premier test ».</summary>
public class AdvancedGraphicsTests
{
    // ---------- Fiches de référence ----------

    [Theory]
    [InlineData("NVIDIA GeForce GTX 1660 SUPER", 1785)]
    [InlineData("NVIDIA GeForce GTX 1660 Ti", 1770)]
    [InlineData("NVIDIA GeForce GTX 1660", 1785)]
    [InlineData("NVIDIA GeForce RTX 4070 Ti SUPER", 2610)]
    [InlineData("NVIDIA GeForce RTX 4070 Ti", 2610)]
    [InlineData("NVIDIA GeForce RTX 4070 SUPER", 2475)]
    [InlineData("NVIDIA GeForce RTX 4070", 2475)]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", 1665)]
    [InlineData("NVIDIA GeForce RTX 5090", 2407)]
    public void Boost_prevu_des_cartes_NVIDIA_de_bureau(string name, int boost) => Assert.Equal(boost, GpuReference.BoostMhz(name));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU")]  // portable : dépend de la puissance choisie par le fabricant
    [InlineData("NVIDIA GeForce RTX 2070 with Max-Q Design")]
    [InlineData("AMD Radeon RX 7800 XT")]
    [InlineData("Intel(R) UHD Graphics 620")]
    [InlineData("NVIDIA GeForce GT 1030")]               // absente de la table
    [InlineData(null)]
    public void Pas_de_boost_prevu_hors_table(string? name) => Assert.Null(GpuReference.BoostMhz(name));

    // ---------- Échanges avec le processus de charge ----------

    [Fact]
    public void Protocole_lu_ligne_par_ligne()
    {
        var s = new GpuLoadState(null, 0, 0, TimeSpan.Zero, false, null);
        s = GpuLoadProtocol.Apply(s, GpuLoadProtocol.Adapter("NVIDIA GeForce GTX 1660 SUPER"));
        s = GpuLoadProtocol.Apply(s, GpuLoadProtocol.Progress(120, 0, TimeSpan.FromSeconds(3)));
        Assert.Equal("NVIDIA GeForce GTX 1660 SUPER", s.Adapter);
        Assert.Equal(120, s.Dispatches);
        Assert.False(s.Done);
        s = GpuLoadProtocol.Apply(s, "ligne inconnue");
        s = GpuLoadProtocol.Apply(s, "progress pas des nombres");
        s = GpuLoadProtocol.Apply(s, GpuLoadProtocol.Progress(2400, 3, TimeSpan.FromSeconds(60), done: true));
        Assert.Equal((2400L, 3L, TimeSpan.FromSeconds(60), true), (s.Dispatches, s.Errors, s.Elapsed, s.Done));
        Assert.Equal("DirectX 11 : erreur 0x887A0004", GpuLoadProtocol.Apply(s, GpuLoadProtocol.Error("DirectX 11 : erreur 0x887A0004")).Error);
    }

    [Fact]
    public void Protocole_champs_facultatifs_file_vide_et_taille_des_lots()
    {
        var s = new GpuLoadState(null, 0, 0, TimeSpan.Zero, false, null);
        s = GpuLoadProtocol.Apply(s, GpuLoadProtocol.Progress(500, 0, TimeSpan.FromSeconds(10), starved: 2, batch: 4));
        Assert.Equal((2L, 4), (s.Starved, s.Batch));
        s = GpuLoadProtocol.Apply(s, "progress 600 0 11000");                 // ancien format : valeurs gardées
        Assert.Equal((600L, 2L, 4), (s.Dispatches, s.Starved, s.Batch));
        Assert.Equal(s, GpuLoadProtocol.Apply(s, GpuLoadProtocol.Info("priorité GPU : -7"))); // ligne de journal : rien ne change
    }

    [Fact]
    public void Travail_par_lancement_inchange_les_scores_restent_comparables()
    {
        // Le score compte des lancements par seconde : la quantité de calcul par lancement ne doit pas changer d'une version à l'autre.
        var src = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "GpuLoad.cs"));
        Assert.Contains("private const int Groups = 1024;", src);
        Assert.Contains("#define ITER 128", src);
        Assert.Contains("for (uint k = 0; k < 32; k++) a = mad(a, b, c);", src);
        Assert.Contains("if ((i & 3) == 0)", src);
        Assert.Contains("private const int DataElements = 32 * 1024 * 1024;", src);
        // PC utilisable pendant la charge : lots courts, petite file, priorité GPU la plus basse.
        Assert.Contains("TimeSpan.FromMilliseconds(6)", src);
        Assert.Contains("private const int Depth = 4;", src);
        Assert.Contains("(dxgi, -7)", src);
    }

    [Fact]
    public async Task Rendu_logiciel_seulement_pendant_l_etape_graphique_et_remis_meme_si_arretee()
    {
        var events = new List<AdvancedComponent?>();
        using var stop = new CancellationTokenSource();
        var runner = new AdvancedDiagnosticRunner(
            (_, _) => Task.FromResult(new DiagnosticData(DateTime.Now, "", null, [], [], null, [], [], [], null, null, null, null)),
            _ => 0, [], new MemoryLog(), checkInterval: TimeSpan.FromMilliseconds(10),
            stages:
            [
                new(AdvancedComponent.Processor, "processeur", (_, _, _) => new(AdvancedComponent.Processor, DiagStatus.Green, "ok", "")),
                new(AdvancedComponent.Graphics, "carte graphique", (_, _, ct) => { stop.Cancel(); ct.WaitHandle.WaitOne(); ct.ThrowIfCancellationRequested(); return null!; }),
            ],
            stageChanged: c => { lock (events) events.Add(c); });
        var outcome = await runner.RunAsync("", new Progress<string>(), stop.Token).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(outcome.Run.Completed);
        Assert.Equal([AdvancedComponent.Processor, null, AdvancedComponent.Graphics, null], events);
    }

    [Fact]
    public void Argument_du_processus_de_charge_borne()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), GpuLoadProtocol.ParseArg(["--charge-gpu=60"]));
        Assert.Null(GpuLoadProtocol.ParseArg([]));
        Assert.Null(GpuLoadProtocol.ParseArg(["--charge-gpu=1"]));
        Assert.Null(GpuLoadProtocol.ParseArg(["--charge-gpu=9999"]));
        Assert.Null(GpuLoadProtocol.ParseArg(["--charge-gpu=abc"]));
    }

    [Fact]
    public void Processus_de_charge_traite_avant_tout_le_reste_au_demarrage()
    {
        var app = File.ReadAllText(Path.Combine(Src(), "Unpark", "App.xaml.cs"));
        var hook = app.IndexOf("GpuLoadProtocol.ParseArg", StringComparison.Ordinal);
        Assert.True(hook > 0);
        Assert.True(hook < app.IndexOf("AppServices.Init()", StringComparison.Ordinal)); // ni journal, ni mise à jour, ni fenêtre
        Assert.True(hook < app.IndexOf("DispatcherUnhandledException +=", StringComparison.Ordinal)); // aucune fenêtre d'erreur
    }

    [Fact]
    public void Charge_graphique_sans_pilote_ni_bibliotheque_ajoutee()
    {
        var src = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "GpuLoad.cs"))
                  + File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "NvmlGpu.cs"));
        foreach (var dll in System.Text.RegularExpressions.Regex.Matches(src, @"DllImport\(""([^""]+)""\)").Select(m => m.Groups[1].Value))
            Assert.Contains(dll, new[] { "dxgi.dll", "d3d11.dll", "d3dcompiler_47.dll" }); // fournies par Windows
        Assert.DoesNotContain(".sys", src);
    }

    // ---------- Sécurité température ----------

    [Fact]
    public void Arret_5_degres_sous_le_seuil_de_ralentissement_sinon_90()
    {
        Assert.Equal(88, AdvancedRules.GpuTemperatureLimit(93));
        Assert.Equal(90, AdvancedRules.GpuTemperatureLimit(null));
        Assert.Equal(90, AdvancedRules.GpuTemperatureLimit(0));    // valeur absurde
        Assert.Null(AdvancedRules.GpuTooHot(87, 88));
        Assert.Null(AdvancedRules.GpuTooHot(null, 88));
        var stop = AdvancedRules.GpuTooHot(88, 88);
        Assert.NotNull(stop);
        Assert.Contains("88 °C", stop);
    }

    // ---------- Verdict ----------

    private static GpuMeasures Gpu(long errors = 0, bool sensors = true, double? clock = 1905, int? rated = 1785, double? util = 98, int? temp = 72, ulong reasons = 0) =>
        new("NVIDIA GeForce GTX 1660 SUPER", 2400, errors, TimeSpan.FromSeconds(60), sensors, clock, 2100, rated, util, temp, reasons);

    [Fact]
    public void Carte_saine_verte_au_dessus_du_boost_prevu()
    {
        var r = AdvancedRules.Graphics(Gpu());
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Equal(400, r.Score);
        Assert.Contains("pour 1 785 MHz prévus (107 %)", r.Explanation.Replace(' ', ' ').Replace(' ', ' '));
        Assert.Contains("72 °C", r.Value);
    }

    [Fact]
    public void Exemple_demande_60_pourcent_de_la_frequence_prevue()
    {
        var r = AdvancedRules.Graphics(Gpu(clock: 1071));
        Assert.Equal(DiagStatus.Red, r.Status);
        Assert.Contains("Ta carte graphique n'atteint que 60 % de sa fréquence prévue : pilote, alimentation ou chauffe possible.", r.Explanation);
    }

    [Fact]
    public void Erreurs_de_calcul_rouges()
    {
        var r = AdvancedRules.Graphics(Gpu(errors: 5));
        Assert.Equal(DiagStatus.Red, r.Status);
        Assert.Contains("5 erreurs de calcul", r.Explanation);
    }

    [Fact]
    public void Ralentissement_materiel_rouge_chauffe_orange_limite_de_puissance_normale()
    {
        Assert.Equal(DiagStatus.Red, AdvancedRules.Graphics(Gpu(reasons: NvmlGpuBits.HwSlowdown)).Status);
        Assert.Equal(DiagStatus.Red, AdvancedRules.Graphics(Gpu(reasons: NvmlGpuBits.HwPowerBrake)).Status);
        var hot = AdvancedRules.Graphics(Gpu(reasons: NvmlGpuBits.SwThermal));
        Assert.Equal(DiagStatus.Orange, hot.Status);
        Assert.Contains("chauffe", hot.Explanation);
        var power = AdvancedRules.Graphics(Gpu(reasons: NvmlGpuBits.SwPowerCap));
        Assert.Equal(DiagStatus.Green, power.Status);
        Assert.Contains("normal", power.Explanation);
    }

    [Fact]
    public void Modele_inconnu_frequence_sans_verdict_et_carte_peu_occupee_signalee()
    {
        var r = AdvancedRules.Graphics(Gpu(rated: null, util: 40));
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Contains("pas de comparaison", r.Explanation);
        Assert.Contains("qu'à 40 %", r.Explanation);
    }

    [Fact]
    public void Sans_capteurs_AMD_Intel_seules_les_erreurs_comptent()
    {
        var r = AdvancedRules.Graphics(Gpu(sensors: false, clock: null, rated: null, util: null, temp: null) with { Adapter = "AMD Radeon RX 7800 XT" });
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Contains("non disponibles", r.Explanation);
        Assert.Equal(DiagStatus.Red, AdvancedRules.Graphics(Gpu(errors: 1, sensors: false, clock: null, rated: null)).Status);
    }

    // ---------- Comparaison : « premier test » ----------

    private static AdvancedRun Run(DateTime start, params ComponentResult[] results) => new(start, start.AddMinutes(5), true, null, "", "", results);

    [Fact]
    public void Composant_pas_encore_mesure_la_derniere_fois_premier_test_et_non_bientot()
    {
        var t0 = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
        var before = Run(t0, AdvancedRules.NotYetAvailable(AdvancedComponent.Graphics));
        var now = AdvancedRules.Graphics(Gpu());
        var text = AdvancedRules.Compare(before, now);
        Assert.Equal(AdvancedRules.FirstTest, text);
        Assert.DoesNotContain("Bientôt", text);
        Assert.Equal(AdvancedRules.FirstTest, AdvancedRules.Compare(null, now));                                       // aucun test avant
        Assert.Equal(AdvancedRules.FirstTest, AdvancedRules.Compare(Run(t0, AdvancedRules.NotTested(AdvancedComponent.Graphics)), now));
        Assert.Null(AdvancedRules.Compare(before, AdvancedRules.NotYetAvailable(AdvancedComponent.Storage)));          // rien de mesuré
    }

    [Fact]
    public void Message_avant_lancement_annonce_la_carte_graphique_et_l_arret_si_trop_chaude()
    {
        Assert.Contains("carte graphique (environ 1 minute)", AdvancedRules.BeforeStartText);
        Assert.Contains("Pendant le test de la carte graphique, ton écran peut ralentir, c'est normal.", AdvancedRules.BeforeStartText);
        Assert.Contains("trop chaude", AdvancedRules.BeforeStartText);
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
