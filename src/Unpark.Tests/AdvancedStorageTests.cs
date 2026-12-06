using System.Text;
using System.Text.Json;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;
using Unpark.Core.Logging;

namespace Unpark.Tests;

/// <summary>Étape 4 : SSD, tables de référence, méthode de mesure dans l'historique, programmes en arrière-plan, journal UTF-8 avec BOM.</summary>
public class AdvancedStorageTests
{
    private static readonly DateTime T0 = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
    private static AdvancedRun Run(DateTime start, params ComponentResult[] results) => new(start, start.AddMinutes(5), true, null, "", "", results);
    private static ComponentResult Gpu(double score, int? method) =>
        new(AdvancedComponent.Graphics, DiagStatus.Green, $"{score:0} pts", "", score, method);
    private static ComponentResult Cpu(double score, string? disturbance = null) =>
        new(AdvancedComponent.Processor, DiagStatus.Green, $"{score:0} pts", "", score, null, disturbance);

    // ---------- Méthode de mesure de la carte graphique ----------

    [Fact]
    public void Scores_graphiques_d_avant_et_d_apres_la_nouvelle_methode_jamais_compares()
    {
        var old = Run(T0, Gpu(648, null));                          // ancienne version : pas de méthode enregistrée = méthode 1
        var now = Run(T0.AddHours(1), Gpu(630, AdvancedRules.GpuMethod));
        Assert.Equal(AdvancedRules.NewMethod, AdvancedRules.Compare([old, now], now, now.Results[0]));
        var next = Run(T0.AddHours(2), Gpu(632, AdvancedRules.GpuMethod));
        Assert.Contains("630 pts (pareil)", AdvancedRules.Compare([old, now, next], next, next.Results[0]));
        Assert.Equal(AdvancedRules.FirstTest, AdvancedRules.Compare([now], now, now.Results[0]));
    }

    [Fact]
    public void Le_resultat_graphique_porte_la_nouvelle_methode()
    {
        var r = AdvancedRules.Graphics(new("NVIDIA GeForce GTX 1660 SUPER", 2400, 0, TimeSpan.FromSeconds(60), true, 1927, 2100, 1785, 98, 59, 0));
        Assert.Equal(2, r.Method);
        Assert.Equal(2, AdvancedRules.GpuMethod);
    }

    [Fact]
    public void Historique_des_versions_precedentes_relu_sans_methode_ni_programme_genant()
    {
        var dir = Directory.CreateTempSubdirectory("unpark-hist");
        try
        {
            var file = Path.Combine(dir.FullName, "h.json");
            File.WriteAllText(file, """{"Format":1,"Runs":[{"StartedUtc":"2026-12-06T09:00:00Z","EndedUtc":"2026-12-06T09:05:00Z","Completed":true,"StopReason":null,"Cpu":"","Gpu":"","Results":[{"Component":"Graphics","Status":"Green","Value":"648 pts","Explanation":"","Score":648}]}]}""");
            var store = new AdvancedHistoryStore(file, new MemoryLog());
            var r = Assert.Single(Assert.Single(store.Load()).Results);
            Assert.Equal((null, null), (r.Method, r.Disturbance));
            store.Add(Run(T0.AddHours(1), Gpu(630, 2), Cpu(16000, "Windows Defender (MsMpEng) 18 %")));
            var back = store.Load()[^1].Results;
            Assert.Equal(2, back[0].Method);
            Assert.Equal("Windows Defender (MsMpEng) 18 %", back[1].Disturbance);
        }
        finally { dir.Delete(true); }
    }

    // ---------- Programmes en arrière-plan ----------

    [Fact]
    public void Defender_pendant_la_charge_score_fausse_avec_son_nom()
    {
        var d = AdvancedRules.Disturbance([new("MsMpEng", 17.6), new("explorer", 0.4), new("Idle", 80)]);
        Assert.Equal("Windows Defender (MsMpEng) 18 %", d);
        Assert.Null(AdvancedRules.Disturbance([new("MsMpEng", 2), new("explorer", 1.5), new("Idle", 96)])); // < 5 % : normal
        Assert.Equal("Windows Update (TiWorker, TrustedInstaller) 9 %", AdvancedRules.Disturbance([new("TiWorker", 6), new("TrustedInstaller", 3)]));
        Assert.Equal("Windows Defender (MsMpEng) 4 %, steamservice 3 %", AdvancedRules.Disturbance([new("MsMpEng", 4), new("steamservice", 3), new("a", 0.5)]));
        Assert.StartsWith("plusieurs programmes", AdvancedRules.Disturbance(Enumerable.Range(0, 20).Select(i => new ProcessUsage($"p{i}", 0.5)))!);
    }

    [Fact]
    public void Resultat_fausse_explique_pas_compare_et_pas_reference()
    {
        var r = AdvancedRules.Disturbed(Cpu(12490), "Windows Defender (MsMpEng) 18 %");
        Assert.StartsWith("Score faussé par un programme en arrière-plan (Windows Defender (MsMpEng) 18 %) : relance le test plus tard.", r.Explanation);
        var before = Run(T0, Cpu(16133));
        var disturbed = Run(T0.AddHours(1), r);
        Assert.StartsWith("Pas comparé : score faussé par Windows Defender", AdvancedRules.Compare([before, disturbed], disturbed, r));
        // Le test suivant est comparé au dernier test NON faussé (16 133), pas à 12 490.
        var next = Run(T0.AddHours(2), Cpu(16225));
        Assert.Contains("16133 pts (pareil)", AdvancedRules.Compare([before, disturbed, next], next, next.Results[0]));
        Assert.Equal(AdvancedRules.FirstTest, AdvancedRules.Compare([disturbed], next, next.Results[0]));
    }

    // ---------- Tables de référence ----------

    [Theory]
    [InlineData("Samsung SSD 980 PRO 1TB", "Samsung 980 PRO", 7000)]
    [InlineData("Samsung SSD 980 1TB", "Samsung 980", 3500)]
    [InlineData("Samsung SSD 970 EVO Plus 500GB", "Samsung 970 EVO Plus", 3500)]
    [InlineData("Samsung SSD 870 EVO 1TB", "Samsung 870 EVO", 560)]
    [InlineData("WD_BLACK SN850X 1000GB", "WD_BLACK SN850X", 7300)]
    [InlineData("WDC WDS100T2B0C-00PXH0", "WD Blue SN550", 2400)]
    [InlineData("WD Blue SN570 1TB", "WD Blue SN570", 3500)]
    [InlineData("CT1000P3PSSD8", "Crucial P3 Plus", 5000)]
    [InlineData("CT1000P3SSD8", "Crucial P3", 3500)]
    [InlineData("CT1000MX500SSD1", "Crucial MX500", 560)]
    [InlineData("KINGSTON SNV2S1000G", "Kingston NV2", 3500)]
    [InlineData("KINGSTON SA400S37480G", "Kingston A400", 500)]
    [InlineData("SHGP31-1000GM", "SK hynix Gold P31", 3500)]
    [InlineData("Lexar SSD NM790 2TB", "Lexar NM790", 7400)]
    public void SSD_reconnus_par_nom_commercial_ou_reference(string name, string model, int read)
    {
        var m = SsdReference.Find(name);
        Assert.NotNull(m);
        Assert.Equal((model, read), (m.Name, m.ReadMBps));
    }

    [Theory]
    [InlineData("ST2000DM008-2FR102")]
    [InlineData("Generic SSD 512GB")]
    [InlineData("")]
    [InlineData(null)]
    public void Disques_inconnus_pas_reconnus(string? name) => Assert.Null(SsdReference.Find(name));

    [Fact]
    public void Repere_selon_le_modele_sinon_selon_le_type()
    {
        Assert.Equal(7000 * 0.80, AdvancedRules.ExpectedStorageRead("Samsung SSD 980 PRO 1TB", "SSD NVMe")!.Value.Expected);
        Assert.Equal(560 * 0.90, AdvancedRules.ExpectedStorageRead("CT1000MX500SSD1", "SSD")!.Value.Expected, 3);
        Assert.Equal(1500, AdvancedRules.ExpectedStorageRead("Inconnu", "SSD NVMe")!.Value.Expected);
        Assert.Equal(450, AdvancedRules.ExpectedStorageRead("Inconnu", "SSD")!.Value.Expected);
        Assert.Equal(100, AdvancedRules.ExpectedStorageRead("ST2000DM008", "HDD (disque dur)")!.Value.Expected);
        Assert.Null(AdvancedRules.ExpectedStorageRead("Samsung SSD 980 PRO 1TB", "SSD externe (USB)"));
        Assert.Null(AdvancedRules.ExpectedStorageRead(null, "Type inconnu"));
    }

    [Fact]
    public void Boost_RTX_3050_6_Go_distinct_et_versions_basses_gardees()
    {
        Assert.Equal(1470, GpuReference.BoostMhz("NVIDIA GeForce RTX 3050 6GB"));
        Assert.Equal(1777, GpuReference.BoostMhz("NVIDIA GeForce RTX 3050"));
        Assert.Equal(1590, GpuReference.BoostMhz("NVIDIA GeForce GTX 1650"));
        Assert.Equal(1785, GpuReference.BoostMhz("NVIDIA GeForce GTX 1660 SUPER"));
    }

    // ---------- Verdicts du SSD ----------

    private static StorageMeasures Ssd(double read = 6100, double write = 5200, long errors = 0, string? model = "Samsung SSD 980 PRO 1TB",
        string? media = "SSD NVMe", double? free = 40) =>
        new("C:", model, media, 1L << 30, read, write, 9000, 110, errors, free);

    [Fact]
    public void SSD_rapide_vert_avec_les_mesures()
    {
        var r = AdvancedRules.Storage(Ssd());
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Equal("6 100 Mo/s en lecture · 5 200 Mo/s en écriture".Replace(' ', ' '), r.Value.Replace(' ', ' ').Replace(' ', ' '));
        Assert.Equal(6100, r.Score);
        Assert.Contains("Aucune erreur", r.Explanation);
        Assert.Contains("annoncé à", r.Explanation);
        Assert.Null(r.Method);
    }

    [Fact]
    public void SSD_lent_orange_ou_rouge_avec_les_causes()
    {
        var orange = AdvancedRules.Storage(Ssd(read: 4600));               // 4 600 / 5 600 = 82 %
        Assert.Equal(DiagStatus.Orange, orange.Status);
        Assert.Contains("chipset", orange.Explanation);
        var red = AdvancedRules.Storage(Ssd(read: 2000, free: 5));         // 36 % et disque presque plein
        Assert.Equal(DiagStatus.Red, red.Status);
        Assert.Contains("presque plein (5 % libres)", red.Explanation);
        var sata = AdvancedRules.Storage(Ssd(read: 300, model: "CT1000MX500SSD1", media: "SSD"));
        Assert.DoesNotContain("chipset", sata.Explanation);                 // pas de PCIe pour un SSD SATA
    }

    [Fact]
    public void Donnees_relues_differentes_rouge_et_sauvegarde()
    {
        var r = AdvancedRules.Storage(Ssd(errors: 3));
        Assert.Equal(DiagStatus.Red, r.Status);
        Assert.Contains("Sauvegarde tes fichiers", r.Explanation);
        Assert.Contains("3 erreurs", r.Value);
    }

    [Fact]
    public void Disque_USB_sans_repere_et_place_insuffisante()
    {
        Assert.Equal(DiagStatus.Green, AdvancedRules.Storage(Ssd(read: 90, media: "SSD externe (USB)")).Status);
        var none = AdvancedRules.StorageNoSpace("C:", 3L << 30);
        Assert.Equal(DiagStatus.Info, none.Status);
        Assert.Contains("onglet Nettoyage", none.Explanation);
    }

    // ---------- Test d'entrée/sortie (sous Linux, avec cache) ----------

    [Fact]
    public void Test_disque_ecrit_relit_verifie_et_supprime_le_fichier()
    {
        var dir = Directory.CreateTempSubdirectory("unpark-ssd");
        try
        {
            var file = Path.Combine(dir.FullName, "test-ssd.tmp");
            File.WriteAllText(file, "reste d'un test coupé");
            var r = StorageTest.Run(file, 64L << 20, unbuffered: false, null, CancellationToken.None);
            Assert.Equal(64L << 20, r.FileBytes);
            Assert.Equal(0, r.Errors);
            Assert.True(r.SeqReadMBps > 0 && r.SeqWriteMBps > 0 && r.RandomReadIops > 0 && r.RandomLatencyUs > 0);
            Assert.False(File.Exists(file));                               // supprimé à la fermeture
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Test_disque_arrete_supprime_aussi_le_fichier()
    {
        var dir = Directory.CreateTempSubdirectory("unpark-ssd");
        try
        {
            var file = Path.Combine(dir.FullName, "test-ssd.tmp");
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => StorageTest.Run(file, 64L << 20, false, null, stop.Token));
            Assert.False(File.Exists(file));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Message_avant_lancement_annonce_le_SSD_et_le_fichier_temporaire()
    {
        Assert.Contains("vitesse du SSD", AdvancedRules.BeforeStartText);
        Assert.Contains("1 Go écrit, relu puis supprimé", AdvancedRules.BeforeStartText);
        Assert.DoesNotContain("prochaine pré-version", AdvancedRules.BeforeStartText);
    }

    // ---------- Journal UTF-8 avec BOM ----------

    [Fact]
    public void Journal_neuf_en_UTF8_avec_BOM_et_ancien_journal_complete_une_fois()
    {
        var dir = Directory.CreateTempSubdirectory("unpark-log");
        try
        {
            var now = new DateTime(2026, 12, 6, 10, 0, 0);
            var log = new ActionLog(dir.FullName, () => now);
            log.Info("priorité GPU : -7");
            log.Info("deuxième ligne");
            var bytes = File.ReadAllBytes(log.CurrentFile);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            Assert.Equal(1, CountBom(bytes));
            Assert.Contains("priorité GPU : -7", Encoding.UTF8.GetString(bytes));

            // Journal du jour écrit par l'ancienne version (sans BOM) : BOM ajouté une seule fois, lignes gardées.
            var older = Path.Combine(dir.FullName, "unpark-2026-12-07.log");
            File.WriteAllText(older, "2026-12-07 09:00:00 [INFO] ancienne ligne é\n", new UTF8Encoding(false));
            now = new DateTime(2026, 12, 7, 10, 0, 0);
            var log2 = new ActionLog(dir.FullName, () => now);
            log2.Info("nouvelle ligne");
            log2.Info("encore une");
            var b2 = File.ReadAllBytes(older);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, b2[..3]);
            Assert.Equal(1, CountBom(b2));
            var text = Encoding.UTF8.GetString(b2[3..]);
            Assert.StartsWith("2026-12-07 09:00:00 [INFO] ancienne ligne é", text);
            Assert.Contains("encore une", text);
        }
        finally { dir.Delete(true); }
    }

    private static int CountBom(byte[] b)
    {
        var n = 0;
        for (var i = 0; i + 2 < b.Length; i++) if (b[i] == 0xEF && b[i + 1] == 0xBB && b[i + 2] == 0xBF) n++;
        return n;
    }
}
