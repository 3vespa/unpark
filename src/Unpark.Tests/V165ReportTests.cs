using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Network;
using Unpark.Core.Sharing;
using Unpark.Core.SystemInfo;

namespace Unpark.Tests;

/// <summary>v1.6.5 : rapport complet (copier et partager), anonymisé avec « [masqué] ».</summary>
public class V165ReportTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 20, 14, 0, DateTimeKind.Utc);

    // Fausses infos sensibles, glissées partout où un texte du Diagnostic pourrait les reprendre.
    private const string User = "jeandupont", Pc = "DESKTOP-JEAN42", Serial = "S4EWNX0R123456K", BoardSerial = "07D1234_N91E567890",
        Uuid = "4C4C4544-0042-3510-8051-B7C04F4E3332", Ssid = "Livebox-A1B2", Profile = "Wifi de Jean", Sid = "S-1-5-21-3623811015-3361044348-30300820-1013",
        Key = "VK7JG-NPHTM-C97JM-9MPGT-3V66T", Email = "jean.dupont@gmail.com", Ip = "86.245.12.7", LocalIp = "192.168.1.42", Ipv6 = "2a01:cb00:12:3400::1",
        Mac = "3C:7C:3F:12:AB:CD", Path = @"C:\Users\jeandupont\AppData\Local\Temp\x.dmp";

    private static readonly string[] Sensitive = [User, Pc, Serial, BoardSerial, Uuid, Ssid, Profile, Sid, Key, Email, Ip, LocalIp, Ipv6, Mac, @"C:\Users", "AppData"];

    private static ShareScrubber Scrubber() => new(Pc, User, [Serial, BoardSerial, Uuid, Ssid, Profile, "To be filled by O.E.M.", "Default string"]);

    private static DiagnosticData Data(LatencyTestResult? latency = null, IReadOnlyList<AppCrash>? crashes = null) => new(
        Now, "Windows 11 Famille 25H2 (build 26200.7462)",
        new RamData([new(16L << 30, 6000, 6000, 34, "DIMM 0", "P0 CHANNEL A", "CMK32GX5M2B6000C30"), new(16L << 30, 6000, 6000, 34, "DIMM 1", "P0 CHANNEL B", "CMK32GX5M2B6000C30")], 32L << 30, 20L << 30),
        [new("MSI MAG 275QF", 2560, 1440, 180, 200, @"\\.\DISPLAY1")],
        [new("NVIDIA GeForce GTX 1660 SUPER", "32.0.15.6614", null, null, false)],
        new StabilityData(0, null, 0, null, 2, Now.AddDays(-5), crashes ?? [new("VALORANT-Win64-Shipping.exe", 3, Now.AddDays(-1))]),
        [new("Samsung SSD 980 PRO 1TB", "SSD NVMe", "Healthy", ["C:"])],
        [new("C:", 1_000_000_000_000, 400_000_000_000)],
        [new("Steam", @"C:\Users\jeandupont\Games\Steam")],
        null,
        new("1.1.1.1", 10, 10, 12, 1, 2, true,
            new NetAdapterInfo($"Wi-Fi de {User}", "Intel(R) Wi-Fi 6E AX210 160MHz", "{GUID-SECRET}", 7, NetKind.Wifi, true, true, 1_201_000_000, null, LocalIp)),
        new("Micro-Star International Co., Ltd.", "MAG B650 TOMAHAWK WIFI (MS-7D75)", "MSI", "MS-7D75", "AuthenticAMD"),
        Latency: latency);

    private static IReadOnlyList<DiagSection> Leaky() =>
    [
        new("Stabilité", [new("Écrans bleus", DiagStatus.Red, "2, dernier le 22/12/2026", $"Vidage dans {Path} sur {Pc} ({User}).")]),
        new("Windows", [
            new("Compte", DiagStatus.Orange, $"SID {Sid}, clé {Key}", $"Contact {Email}."),
            new("Disque", DiagStatus.Info, $"Numéro {Serial} · carte {BoardSerial} · UUID {Uuid}", "Rien."),
            new("Réseau", DiagStatus.Orange, $"{Ssid} ({Profile}) · box {LocalIp} · IP {Ip} / {Ipv6} · borne {Mac}", "Signal moyen."),
        ]),
    ];

    private static ShareReport Build(IReadOnlyList<DiagSection> sections, DiagnosticData? data = null) =>
        ShareReportBuilder.Build(data ?? Data(), sections, new CpuInfo("AMD Ryzen 7 7800X3D", 8, 16, 4200), Scrubber(), "1.6.5");

    [Fact]
    public void Aucune_info_sensible_ne_sort_ni_du_texte_copie_ni_du_partage_ni_de_l_apercu()
    {
        var sections = DiagnosticAnalyzer.Analyze(Data()).Concat(Leaky()).ToList();
        var report = Build(sections);
        var outputs = new Dictionary<string, string>
        {
            ["texte copié"] = ShareReportBuilder.ToText(report),
            ["JSON envoyé"] = ShareReportBuilder.ToJson(new(new(true, true, true), report)),
            ["aperçu"] = ShareReportBuilder.Preview(report, new(true, true, true)),
        };
        foreach (var (name, text) in outputs)
        {
            foreach (var secret in Sensitive)
                Assert.False(text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{name} contient « {secret} »");
            Assert.DoesNotContain("{GUID-SECRET}", text);
        }
        var copied = outputs["texte copié"];
        Assert.Contains("[masqué]", copied);
        Assert.Contains("SID [masqué], clé [masqué]", copied);
        Assert.Contains("Numéro [masqué] · carte [masqué] · UUID [masqué]", copied);
        Assert.Contains("[masqué] ([masqué]) · box [masqué] · IP [masqué] / [masqué] · borne [masqué]", copied);
        // Infos utiles gardées.
        Assert.Contains("Samsung SSD 980 PRO 1TB", copied);
        Assert.Contains("Intel(R) Wi-Fi 6E AX210", copied);
    }

    [Theory]
    [InlineData("Default string")]                       // valeur de remplissage du fabricant : pas un numéro de série
    [InlineData("To be filled by O.E.M.")]
    [InlineData("Windows 11 Famille 25H2 (build 26200.7462)")]
    [InlineData("{2a01b2c3-1111-2222-3333-444455556666} plan d'alimentation")] // GUID d'un plan : pas sensible
    public void Textes_ordinaires_et_valeurs_de_remplissage_inchanges(string text) => Assert.Equal(text, Scrubber().Scrub(text));

    [Fact]
    public void Texte_copie_complet_config_version_et_explications_des_points_a_regarder()
    {
        var text = ShareReportBuilder.ToText(Build(DiagnosticAnalyzer.Analyze(Data())));
        Assert.StartsWith("**Rapport Unpark 1.6.5**", text);
        Assert.Contains("Processeur : AMD Ryzen 7 7800X3D (8 cœurs, 16 fils)", text);
        Assert.Contains("Carte graphique : NVIDIA GeForce GTX 1660 SUPER (pilote 32.0.15.6614)", text);
        Assert.Contains("RAM : 32 Go, 2 barrettes DDR5 à 6000 MT/s, double canal", text);
        Assert.Contains("Carte mère / PC : Micro-Star International Co., Ltd. MAG B650 TOMAHAWK WIFI (MS-7D75)", text);
        Assert.Contains("Windows : Windows 11 Famille 25H2 (build 26200.7462)", text);
        Assert.Contains("[X] Écrans bleus : 2, dernier le", text);
        Assert.Contains("    → Windows a planté (écran bleu)", text); // explication d'un point rouge
        Assert.DoesNotContain("→ Aucun écran bleu", text);           // pas d'explication pour un point vert
        Assert.Contains("Plantages d'applis : 3 · VALORANT-Win64-Shipping (3)", text);
        Assert.Contains("Ping (1.1.1.1)", text);           // serveur public : gardé
        Assert.DoesNotContain("Voir le Bilan", text);      // liens de l'écran : retirés
        Assert.DoesNotContain("UserDiag", text);
    }

    [Fact]
    public void Tests_a_la_demande_absents_tant_qu_ils_n_ont_pas_ete_lances()
    {
        var pending = new[] { new DiagSection("Réseau", [DiagnosticAnalyzer.BufferbloatPending()]), new("Souris", [DiagnosticAnalyzer.MousePollingPending()]) };
        var text = ShareReportBuilder.ToText(Build(pending));
        Assert.DoesNotContain("Pas encore testé", text);
        Assert.DoesNotContain("== Souris ==", text); // partie vide : retirée

        var done = new[]
        {
            new DiagSection("Réseau", [DiagnosticAnalyzer.Bufferbloat(new(15, 27, 21, 912, 645, 3.2, 0))]),
            new DiagSection("Souris", [DiagnosticAnalyzer.MousePolling(new(1000, 3000, 998))]),
        };
        var tested = ShareReportBuilder.ToText(Build(done));
        Assert.Contains("[OK] Ping sous charge (bufferbloat) : +12 ms sous charge (repos 15 ms, téléchargement 27 ms, envoi 21 ms) — gigue 3,2 ms, pertes 0 % — débit ≈ 912 / 645 Mb/s", tested);
        Assert.Contains("[OK] Taux d'interrogation de la souris : 1000 Hz", tested);
    }

    [Fact]
    public void Gigue_et_pertes_sous_charge_calculees_sur_les_pings_deja_faits()
    {
        // Téléchargement : 4 envoyés, 4 reçus, écarts 10/10/10 → gigue 10 ; envoi : 4 envoyés, 3 reçus, écarts 2/2 → gigue 2.
        var (jitter, loss) = NetworkLatency.LoadQuality([([20, 30, 20, 30], 4), ([20, 22, 20], 4)]);
        Assert.Equal(10, jitter);
        Assert.Equal(12.5, loss);
        Assert.Equal((null, null), NetworkLatency.LoadQuality([([], 0), ([], 0)]));
        Assert.Equal((null, 100.0), NetworkLatency.LoadQuality([([], 5)])); // aucune réponse : 100 % de pertes, gigue inconnue
        // Ancien résultat sans gigue ni pertes : rien d'inventé.
        Assert.DoesNotContain("gigue", DiagnosticAnalyzer.Bufferbloat(new(15, 27, 21, 912, 645)).Value);
    }

    [Fact]
    public void Test_de_latence_complet_par_serveur_et_conditions_de_mesure()
    {
        var latency = new LatencyTestResult(
            new LatencyMeasures(30, 50_000, 0, 212, 40, [new("dxgkrnl.sys", 212, 5, 1000, false)]),
            new TimerLatency(30_000, 0.8, 3.1, 1, 15.625),
            [new("Paris", 30, 30, 14, 1.1), new("Francfort", 30, 30, 22, 1.4), new("Londres", 30, 29, 19, 2.0)],
            ["Google Chrome", "Steam"]);
        var text = ShareReportBuilder.ToText(Build(DiagnosticAnalyzer.Analyze(Data(latency))));
        Assert.Contains("[!] Conditions de mesure : programmes en arrière-plan (Google Chrome, Steam), résultat moins fiable", text);
        Assert.Contains("Pilotes (DPC/ISR) : Excellente — 212 µs au pire (dxgkrnl.sys)", text);
        Assert.Contains("réveil en retard de 0,8 ms (99 %), 3,1 ms au pire · minuteur de Windows à 1,0 ms", text);
        Assert.Contains("Paris 14 ms (gigue 1,1 ms, pertes 0 %) · Francfort 22 ms (gigue 1,4 ms, pertes 0 %) · Londres 19 ms (gigue 2,0 ms, pertes 3,3 %)", text);

        // Un serveur muet est cité ; sans programmes en arrière-plan, pas de ligne « Conditions ».
        var quiet = LatencyRules.Network([new("Paris", 30, 30, 14, 1.1), new("Londres", 30, 0, null, null)]);
        Assert.EndsWith("· Londres sans réponse", quiet.Value);
        Assert.DoesNotContain("Conditions de mesure", ShareReportBuilder.ToText(Build(DiagnosticAnalyzer.Analyze(Data(latency with { Background = null })))));
    }

    [Fact]
    public void Stabilite_detaillee_toutes_les_applis_qui_plantent()
    {
        var crashes = Enumerable.Range(1, 12).Select(i => new AppCrash($"appli{i}.exe", i, Now)).ToList();
        var text = ShareReportBuilder.ToText(Build(DiagnosticAnalyzer.Analyze(Data(crashes: crashes)), Data(crashes: crashes)));
        Assert.Contains("Plantages d'applis : 78 · appli12 (12), appli11 (11), appli10 (10), appli9 (9), appli8 (8), appli7 (7), appli6 (6), appli5 (5), appli4 (4), appli3 (3), et 2 autre(s)", text);
    }

    // v1.6.6 : cas réel (Radeon RX 470, Adrenalin 19.10.1, numéro AMD 19.30.25.10) : en 1.6.5, « Carte graphique : … (pilote [masqué]) ».
    [Fact]
    public void Pilote_RX470_visible_dans_la_config()
    {
        var data = Data() with { Gpus = [new("AMD Radeon RX 470 Series", "19.30.25.10", new DateTime(2019, 10, 6), null, false)] };
        var report = Build(DiagnosticAnalyzer.Analyze(data), data);
        Assert.Equal("19.30.25.10", report.Config.Gpus[0].Driver);
        var text = ShareReportBuilder.ToText(report);
        Assert.Contains("Carte graphique : AMD Radeon RX 470 Series (pilote 19.30.25.10)", text);
        Assert.DoesNotContain("pilote [masqué]", text);
        Assert.DoesNotContain(LocalIp, text);
    }
}
