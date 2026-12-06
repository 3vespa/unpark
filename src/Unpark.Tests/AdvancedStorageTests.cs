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
    [InlineData("CT500P310SSD8", "Crucial P310 500 Go", 6600)]
    [InlineData("CT1000P310SSD8", "Crucial P310", 7100)]
    [InlineData("CT2000P310SSD2", "Crucial P310", 7100)]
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
        Assert.Equal(7000 * 0.90, AdvancedRules.ExpectedStorageRead("Samsung SSD 980 PRO 1TB", "SSD NVMe")!.Value.Expected, 3);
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
        Assert.Equal(AdvancedRules.StorageMethod, r.Method);
    }

    [Fact]
    public void SSD_lent_orange_ou_rouge_avec_les_causes()
    {
        var orange = AdvancedRules.Storage(Ssd(read: 5200));               // 5 200 / 6 300 = 83 %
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

    // ---------- Lien PCIe (cas réel : Crucial P310 Gen4 sur Ryzen 5 5500, PCIe 3.0 ; maximum de l'emplacement non lu) ----------

    private static readonly PcieLink Gen4InGen3Slot = new(3, 4, 4, 4, 3, 4);
    private static readonly PcieLink PortUnknown = new(3, 4, 4, 4, null, null);
    private const string Ryzen5500 = "AMD Ryzen 5 5500                               ";

    [Fact]
    public void Cas_reel_P310_sur_Ryzen_5500_emplacement_non_lu_vert_plafonne_par_le_processeur()
    {
        var m = Ssd(read: 3654, write: 1492, model: "CT500P310SSD8") with { Link = PortUnknown, Cpu = Ryzen5500 };
        var r = AdvancedRules.Storage(m);
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Contains("plafonné par le processeur (Ryzen 5 5500 : PCIe 3.0)", r.Explanation);
        Assert.Contains("emplacement : non lu, processeur : PCIe 3.0", r.Explanation);
        Assert.DoesNotContain("gèrent le Gen4", r.Explanation);                     // jamais d'affirmation sur un emplacement inconnu
        var (expected, source) = AdvancedRules.ExpectedStorageRead("CT500P310SSD8", "SSD NVMe", PortUnknown)!.Value;
        Assert.Equal(985 * 4 * 0.95 * 0.90, expected, 3);                         // ≈ 3 368 Mo/s ; 3 654 mesurés = 108 %
        Assert.Contains("plafonné", source);
    }

    [Fact]
    public void Emplacement_inconnu_jamais_orange_meme_sans_processeur_connu()
    {
        var (text, abnormal) = AdvancedRules.LinkExplanation(PortUnknown);
        Assert.False(abnormal);
        Assert.Contains("n'a pas pu le vérifier", text);
        var narrow = AdvancedRules.LinkExplanation(new(3, 2, 3, 4, null, null));
        Assert.False(narrow.Abnormal);
        Assert.Contains("emplacement M.2 à 2 lignes ou SSD mal enfoncé", narrow.Text);
        // Processeur plus récent que le lien : emplacement probablement relié au chipset, pas orange.
        var chipset = AdvancedRules.LinkExplanation(PortUnknown, CpuReference.PcieGen("AMD Ryzen 7 5800X3D 8-Core Processor"));
        Assert.False(chipset.Abnormal);
        Assert.Contains("probablement relié au chipset", chipset.Text);
        Assert.Equal(DiagStatus.Green, AdvancedRules.Storage(Ssd(model: "CT500P310SSD8", read: 3654) with { Link = PortUnknown }).Status);
    }

    [Fact]
    public void Emplacement_lu_Gen3_explique_sans_orange()
    {
        var (text, abnormal) = AdvancedRules.LinkExplanation(Gen4InGen3Slot);
        Assert.False(abnormal);
        Assert.Contains("à cause de l'emplacement M.2, qui ne gère que le PCIe 3.0", text);
        Assert.Contains("plafonné par le processeur", AdvancedRules.LinkExplanation(Gen4InGen3Slot, CpuReference.PcieGen(Ryzen5500)).Text);
    }

    [Fact]
    public void Lien_plus_lent_que_SSD_et_emplacement_lus_orange()
    {
        var slow = AdvancedRules.LinkExplanation(new(3, 4, 4, 4, 4, 4));
        Assert.True(slow.Abnormal);
        Assert.Contains("bien enfoncé", slow.Text);
        var narrow = AdvancedRules.LinkExplanation(new(4, 2, 4, 4, 4, 4));
        Assert.True(narrow.Abnormal);
        Assert.Contains("que 2 lignes sur 4", narrow.Text);
        var x2Slot = AdvancedRules.LinkExplanation(new(3, 2, 3, 4, 3, 2));
        Assert.False(x2Slot.Abnormal);
        Assert.Contains("n'a que 2 lignes", x2Slot.Text);
        Assert.Equal("Lien PCIe : Gen4 x4 (SSD : Gen4 x4, emplacement : Gen4 x4).", AdvancedRules.LinkExplanation(new(4, 4, 4, 4, 4, 4)).Text);
        Assert.Equal(DiagStatus.Orange, AdvancedRules.Storage(Ssd() with { Link = new(4, 2, 4, 4, 4, 4) }).Status);
    }

    [Theory]
    [InlineData("AMD Ryzen 5 5500                               ", 3, "Ryzen 5 5500")]
    [InlineData("AMD Ryzen 5 5600G with Radeon Graphics", 3, "Ryzen 5 5600G")]
    [InlineData("AMD Ryzen 7 5700G with Radeon Graphics", 3, "Ryzen 7 5700G")]
    [InlineData("AMD Ryzen 7 5700 8-Core Processor", 3, "Ryzen 7 5700")]
    [InlineData("AMD Ryzen 5 5500GT with Radeon Graphics", 3, "Ryzen 5 5500GT")]
    [InlineData("AMD Ryzen 5 5600 6-Core Processor", 4, "Ryzen 5 5600")]
    [InlineData("AMD Ryzen 7 5700X 8-Core Processor", 4, "Ryzen 7 5700X")]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", 4, "Ryzen 7 5800X3D")]
    [InlineData("AMD Ryzen 5 3600 6-Core Processor", 4, "Ryzen 5 3600")]
    [InlineData("AMD Ryzen 5 3400G with Radeon Vega Graphics", 3, "Ryzen 5 3400G")]
    [InlineData("AMD Ryzen 5 2600 Six-Core Processor", 3, "Ryzen 5 2600")]
    [InlineData("AMD Ryzen 5 4600G with Radeon Graphics", 3, "Ryzen 5 4600G")]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 5, "Ryzen 7 7800X3D")]
    [InlineData("AMD Ryzen 7 8700G w/ Radeon 780M Graphics", 4, "Ryzen 7 8700G")]
    [InlineData("AMD Ryzen 9 9950X 16-Core Processor", 5, "Ryzen 9 9950X")]
    [InlineData("Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz", 3, "Core i5-10400F")]
    [InlineData("Intel(R) Core(TM) i7-4790K CPU @ 4.00GHz", 3, "Core i7-4790K")]
    [InlineData("11th Gen Intel(R) Core(TM) i5-11400F @ 2.60GHz", 4, "Core i5-11400F")]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13600KF", 4, "Core i5-13600KF")]
    [InlineData("Intel(R) Core(TM) Ultra 7 265K", 5, "Core Ultra 7 265K")]
    public void Generation_PCIe_du_processeur(string name, int gen, string shortName) =>
        Assert.Equal(new CpuPcie(gen, shortName), CpuReference.PcieGen(name));

    [Theory]
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics")]
    [InlineData("AMD Ryzen 9 7945HX with Radeon Graphics")]
    [InlineData("12th Gen Intel(R) Core(TM) i7-12700H")]
    [InlineData("Intel(R) Core(TM) i5-1135G7 @ 2.40GHz")]
    [InlineData("Intel(R) Core(TM) Ultra 7 155H")]
    [InlineData("AMD Ryzen Threadripper 3970X 32-Core Processor")]
    [InlineData("")]
    public void Processeurs_portables_ou_inconnus_sans_generation(string name) => Assert.Null(CpuReference.PcieGen(name));

    // ---------- Processeur : méthode mixte ----------

    [Fact]
    public void Processeur_methode_mixte_marquee_et_jamais_comparee_a_l_ancienne()
    {
        var m = new CpuMeasures(new(1000, 0, TimeSpan.FromSeconds(20), 1), new(16000, 0, TimeSpan.FromSeconds(45), 12), 3600, 4200, 4200, 100, 0);
        var r = AdvancedRules.Processor(m);
        Assert.Equal(AdvancedRules.CpuMethod, r.Method);
        Assert.Equal(2, AdvancedRules.CpuMethod);
        var old = Run(T0, CpuScore(16225));                                     // méthode 1 (pas de méthode enregistrée)
        var now = Run(T0.AddHours(1), r);
        Assert.Equal(AdvancedRules.NewMethod, AdvancedRules.Compare([old, now], now, r));
    }

    [Fact]
    public void Chaque_unite_melange_calcul_entier_et_a_virgule()
    {
        var src = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "CpuStress.cs"));
        Assert.Contains("MatrixRound(a, b, c);\n            acc = IntegerSlice(", src.Replace("\r\n", "\n"));
        Assert.DoesNotContain("seed % 2 == 0", src);                            // plus d'unités d'une seule sorte
        // Déterministe : même graine, même empreinte ; graines différentes, empreintes différentes.
        var refs = CpuStress.References(out var errors);
        Assert.Equal(0, errors);
        Assert.Equal(refs.Length, refs.Distinct().Count());
    }

    // ---------- Marge « pareil » (score multi-cœur ±7 % d'un test à l'autre) ----------

    private static ComponentResult CpuScore(double s) => new(AdvancedComponent.Processor, DiagStatus.Green, $"{s:0} pts", "", s);

    [Fact]
    public void Ecarts_du_processeur_dans_la_variation_normale_pas_presentes_comme_une_baisse()
    {
        var a = Run(T0, CpuScore(16225));
        var b = Run(T0.AddHours(1), CpuScore(17323));
        var c = Run(T0.AddHours(2), CpuScore(15111));
        Assert.Contains("(+7 %, dans la variation normale de ce test", AdvancedRules.Compare([a, b], b, b.Results[0]));
        Assert.Contains("(−13 %, dans la variation normale de ce test : refais un test pour confirmer)", AdvancedRules.Compare([a, b, c], c, c.Results[0]));
        Assert.Contains("(pareil)", AdvancedRules.Compare([a], Run(T0.AddHours(3), CpuScore(16600)), CpuScore(16600)));
        // La baisse due à Defender (−23 %) reste signalée comme un vrai écart.
        Assert.EndsWith("(−23 %)", AdvancedRules.Compare([Run(T0, CpuScore(16133))], c, CpuScore(12490)));
        // Carte graphique : marge étroite (631 contre 629 = pareil, −3 % = écart).
        var g = Run(T0, Gpu(629, 2));
        Assert.Contains("(pareil)", AdvancedRules.Compare([g], c, Gpu(631, 2)));
        Assert.EndsWith("(−3 %)", AdvancedRules.Compare([g], c, Gpu(610, 2)));
    }

    // ---------- Port du processeur AMD au maximum illisible (cas réel : PCI\VEN_1022&DEV_1634, Ryzen 5 5500) ----------

    [Fact]
    public void Port_AMD_du_processeur_reconnu_par_sa_position()
    {
        Assert.True(WindowsPcie.IsAmdCpuPort(@"PCI\VEN_1022&DEV_1634&SUBSYS_14531022&REV_00\3&2411E6FE&0&0A", @"ACPI\PNP0A08\0"));
        Assert.False(WindowsPcie.IsAmdCpuPort(@"PCI\VEN_1022&DEV_43EA&SUBSYS_33061B21&REV_00\4&1", @"PCI\VEN_1022&DEV_43EE\4&2")); // chipset
        Assert.False(WindowsPcie.IsAmdCpuPort(@"PCI\VEN_8086&DEV_7AB8\3&1", @"ACPI\PNP0A08\0"));                                // Intel : pas de déduction
        Assert.False(WindowsPcie.IsAmdCpuPort(@"PCI\VEN_1022&DEV_1634\3&1", null));
    }

    [Fact]
    public void Maximum_deduit_du_processeur_explique_mais_jamais_orange()
    {
        var mine = new PcieLink(3, 4, 4, 4, 3, null, PortFromCpu: true);
        var r = AdvancedRules.Storage(Ssd(read: 3654, write: 1492, model: "CT500P310SSD8") with { Link = mine, Cpu = Ryzen5500 });
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Contains("emplacement relié au processeur : Gen3", r.Explanation);
        Assert.Contains("plafonné par le processeur (Ryzen 5 5500 : PCIe 3.0)", r.Explanation);
        // Processeur Gen4 (déduit) mais lien Gen3 : peut-être la carte mère (B450), expliqué sans orange.
        var b450 = AdvancedRules.LinkExplanation(new(3, 4, 4, 4, 4, null, PortFromCpu: true), CpuReference.PcieGen("AMD Ryzen 5 5600X 6-Core Processor"));
        Assert.False(b450.Abnormal);
        Assert.Contains("la carte mère limite peut-être cet emplacement", b450.Text);
        Assert.False(AdvancedRules.LinkExplanation(new(3, 2, 3, 4, 3, null, PortFromCpu: true)).Abnormal);
    }

    // ---------- SSD chaud ou cache saturé (cas réel : P310 QLC sans dissipateur, 3e test : 2 893 / 637 Mo/s) ----------

    [Fact]
    public void SSD_QLC_chaud_et_ecriture_effondree_explique_orange_et_pas_compare()
    {
        var m = Ssd(read: 2893, write: 637, model: "CT500P310SSD8") with
        {
            Link = new(3, 4, 4, 4, 3, null, PortFromCpu: true), Cpu = Ryzen5500, TempBeforeC = 58, TempAfterC = 76, WriteStartMBps = 1450, WriteEndMBps = 410,
        };
        var r = AdvancedRules.Storage(m);
        Assert.Equal(DiagStatus.Orange, r.Status);
        Assert.StartsWith("SSD chaud ou cache saturé, relance plus tard : SSD à 76 °C (contre 58 °C avant le test), cache d'écriture saturé", r.Explanation);
        Assert.Contains("dissipateur M.2", r.Explanation);
        Assert.Contains("de 1 450 Mo/s au début à 410 Mo/s à la fin".Replace(" ", ""), r.Explanation.Replace(" ", "").Replace("\u202F", "").Replace("\u00A0", ""));
        Assert.NotNull(r.Disturbance);
        var before = Run(T0, AdvancedRules.Storage(Ssd(read: 3654, model: "CT500P310SSD8") with { Link = new(3, 4, 4, 4, 3, null, true), Cpu = Ryzen5500 }));
        var now = Run(T0.AddHours(1), r);
        Assert.StartsWith("Pas comparé : vitesse faussée", AdvancedRules.Compare([before, now], now, r));
    }

    [Fact]
    public void Cache_QLC_sature_des_le_debut_reconnu_sans_temperature()
    {
        var m = Ssd(read: 2893, write: 637, model: "CT500P310SSD8") with { Link = new(3, 4, 4, 4, 3, null, true), Cpu = Ryzen5500 };
        var t = AdvancedRules.StorageTransient(m);
        Assert.Equal("cache d'écriture probablement saturé dès le début (SSD QLC, écriture à 637 Mo/s)", t?.Replace('\u202F', ' ').Replace('\u00A0', ' '));
        Assert.Contains("SSD chaud ou cache saturé", AdvancedRules.Storage(m).Explanation);
    }

    [Fact]
    public void SSD_rapide_mais_chaud_reste_vert_avec_conseil()
    {
        var r = AdvancedRules.Storage(Ssd() with { TempBeforeC = 50, TempAfterC = 72 });
        Assert.Equal(DiagStatus.Green, r.Status);
        Assert.Null(r.Disturbance);                                                  // vitesse normale : comparée
        Assert.Contains("Température du SSD : 50 °C avant le test, 72 °C après.", r.Explanation);
        Assert.Contains("dissipateur", r.Explanation);
        Assert.Null(AdvancedRules.StorageTransient(Ssd() with { TempBeforeC = 40, TempAfterC = 52, WriteStartMBps = 5000, WriteEndMBps = 4200 }));
    }

    [Fact]
    public void Lent_sans_chauffe_ni_cache_garde_les_causes_habituelles()
    {
        var r = AdvancedRules.Storage(Ssd(read: 5200) with { TempBeforeC = 40, TempAfterC = 48, WriteStartMBps = 5000, WriteEndMBps = 4800 });
        Assert.Equal(DiagStatus.Orange, r.Status);
        Assert.Contains("Causes possibles", r.Explanation);
        Assert.DoesNotContain("cache saturé", r.Explanation);
    }

    [Fact]
    public void Debit_du_premier_et_du_dernier_quart_de_l_ecriture()
    {
        // 8 blocs de 1 Mo : les 2 premiers en 1 s, les 2 derniers en 4 s.
        var f = System.Diagnostics.Stopwatch.Frequency;
        long[] finished = [f / 2, f, 2 * f, 3 * f, 4 * f, 5 * f, 7 * f, 9 * f];
        var (first, last) = StorageTest.Quarters(finished, 0);
        Assert.Equal(2 * 1.048576, first, 3);
        Assert.Equal(2 * 1.048576 / 4, last, 3);
    }

    [Fact]
    public void Valeurs_PCIe_incoherentes_ignorees()
    {
        Assert.Equal(Gen4InGen3Slot, WindowsPcie.Validate(3, 4, 4, 4, 3, 4));
        Assert.Null(WindowsPcie.Validate(null, 4, 4, 4, 3, 4));
        Assert.Null(WindowsPcie.Validate(4, 4, 3, 4, 4, 4));                       // actuel plus rapide que le maximum du SSD
        Assert.Null(WindowsPcie.Validate(3, 3, 4, 4, 4, 4));                       // largeur impossible
        Assert.Equal(new PcieLink(3, 4, 4, 4, null, null), WindowsPcie.Validate(3, 4, 4, 4, 2, 4)); // emplacement incohérent : oublié
    }

    [Fact]
    public void Ancienne_mesure_du_SSD_jamais_comparee_a_la_nouvelle()
    {
        var old = Run(T0, new ComponentResult(AdvancedComponent.Storage, DiagStatus.Green, "2 499 Mo/s", "", 2499));
        var now = Run(T0.AddHours(1), AdvancedRules.Storage(Ssd(read: 3400, model: "CT500P310SSD8") with { Link = Gen4InGen3Slot }));
        Assert.Equal(AdvancedRules.NewMethod, AdvancedRules.Compare([old, now], now, now.Results[0]));
    }

    [Fact]
    public void Fichier_de_test_ouvert_en_asynchrone_pour_8_demandes_a_la_fois()
    {
        var src = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "StorageTest.cs"));
        Assert.Contains("FileOptions.Asynchronous", src);
        Assert.Contains("private const int Workers = 8;", src);
    }

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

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
