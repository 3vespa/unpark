using System.Text.Json;
using Unpark.Core.Diagnostics;
using Unpark.Core.Network;
using Unpark.Core.Sharing;
using Unpark.Core.SystemInfo;

namespace Unpark.Tests;

/// <summary>Partage du rapport : seulement les champs prévus, et rien qui identifie la personne (nom du PC, utilisateur, IP, chemins).</summary>
public class ShareReportTests
{
    private static readonly ShareScrubber Scrubber = new("DESKTOP-JEAN42", "jeandupont");

    [Theory]
    [InlineData(@"Dossier C:\Users\jeandupont\Games\Steam indexé.", "Dossier [masqué].")]           // les mots après un chemin partent aussi
    [InlineData(@"Dossier C:\Users\Jean Dupont\Jeux : indexé", "Dossier [masqué] : indexé")]            // espace dans le nom : retiré quand même
    [InlineData(@"C:\Jeux\Steam — 120 Go", "[masqué] — 120 Go")]
    [InlineData(@"Jeux dans D:\SteamLibrary\steamapps\common", "Jeux dans [masqué]")]
    [InlineData(@"Partage \\NAS-MAISON\jeux\Valorant ici, rien", "Partage [masqué], rien")]
    [InlineData(@"Cache %LOCALAPPDATA%\NVIDIA\DXCache plein", "Cache [masqué] plein")]
    [InlineData("Box 192.168.1.254 : 2 ms, IP 86.245.12.7", "Box [masqué] : 2 ms, IP [masqué]")]
    [InlineData("Passerelle fe80::1%12 et 2a01:cb00:12:3400::1", "Passerelle [masqué] et [masqué]")]
    [InlineData("Carte 3C:7C:3F:12:AB:CD", "Carte [masqué]")]
    [InlineData("Contact jean.dupont@gmail.com", "Contact [masqué]")]
    [InlineData("PC DESKTOP-JEAN42 de JeanDupont", "PC [masqué] de [masqué]")]
    public void Donnees_personnelles_retirees(string input, string expected) => Assert.Equal(expected, Scrubber.Scrub(input));

    // Numéros de version de vrais pilotes : jamais pris pour une adresse IPv4 (bug vu dans un rapport : « pilote [IP] du 06/10/2019 »).
    [Theory]
    [InlineData("Carte graphique : AMD Radeon RX 580 (pilote 27.20.1034.6 du 06/10/2019)")]       // AMD Adrenalin 19.10.1
    [InlineData("Carte graphique : AMD Radeon RX 7800 XT (pilote 31.0.21921.1000)")]               // AMD Adrenalin 24.x
    [InlineData("Carte graphique : NVIDIA GeForce RTX 4070 (pilote 31.0.15.4601)")]               // NVIDIA 546.01
    [InlineData("Carte graphique : Intel(R) UHD Graphics 630 (pilote 26.20.100.7262)")]          // Intel, 2019
    [InlineData("Carte graphique : Intel(R) Arc(TM) A770 (pilote 31.0.101.5186)")]               // Intel Arc
    [InlineData("Pilote chipset AMD : Installé (version 8.11.26.148)")]                         // toutes les parties ≤ 255 : gardé grâce à « version »
    [InlineData("Wi-Fi Intel AX201, pilote : 22.200.0.6 du 12/04/2023")]                         // toutes ≤ 255, après « pilote : »
    [InlineData("Wi-Fi Intel AX201 version 22.250.1.2")]
    [InlineData("Realtek Audio v6.0.9235.1")]
    // Cas réel (rapport 1.6.4, Radeon RX 470, pilote AMD d'octobre 2019) : lignes telles que le Diagnostic les écrit.
    [InlineData("Pilote graphique : AMD Radeon RX 470 Series — pilote 19.30.25.10 du 06/10/2019")]        // 19.10.1, numéro AMD : masqué en 1.6.4
    [InlineData("Pilote graphique : AMD Radeon RX 470 Series — pilote 26.20.13025.10004 du 06/10/2019")]  // 19.10.1, magasin de pilotes (WMI)
    [InlineData("Pilote graphique : AMD Radeon RX 470 Series — pilote 26.20.13025.1004 du 01/10/2019")]   // 19.9.3
    [InlineData("Pilote réseau : Intel(R) Wireless-AC 9560 160MHz — pilote 21.40.5.1 du 06/10/2019")]     // « …Hz — pilote » : masqué en 1.6.4
    [InlineData("Module 10.0.22621.1 chargé")]                                                     // une partie > 255
    [InlineData("Composant 1.2.3.4.5 installé")]                                                   // 5 parties : pas une adresse
    public void Versions_de_pilotes_gardees(string input) => Assert.Equal(input, Scrubber.Scrub(input));

    // Champ « pilote » de la config, filtré seul : un numéro de version seul est gardé (Radeon RX 470 : « (pilote [masqué]) » en 1.6.5).
    [Theory]
    [InlineData("19.30.25.10", "19.30.25.10")]
    [InlineData(" 26.20.13025.10004 ", "26.20.13025.10004")]
    [InlineData("22.200.0.6", "22.200.0.6")]
    [InlineData(@"pilote de C:\Users\Jean", "pilote de [masqué]")]
    [InlineData("box 192.168.1.1", "box [masqué]")]
    public void Champ_pilote_de_la_config(string input, string expected) => Assert.Equal(expected, Scrubber.ScrubVersion(input));

    [Theory]
    [InlineData("Box 192.168.1.254 (pilote 31.0.15.4601)", "Box [masqué] (pilote 31.0.15.4601)")]
    [InlineData("IP publique 86.245.12.7, pilote 22.200.0.6", "IP publique [masqué], pilote 22.200.0.6")]
    [InlineData("Passerelle 10.0.0.138.", "Passerelle [masqué].")]                                // point final de phrase : masquée quand même
    [InlineData("Serveur DNS 192.168.1.1, puis 1.1.1.1", "Serveur DNS [masqué], puis 1.1.1.1")]
    public void Vraies_IP_masquees_a_cote_des_versions(string input, string expected) => Assert.Equal(expected, Scrubber.Scrub(input));

    [Theory]
    [InlineData("Windows 11 Famille 24H2 (build 26100.2605)")]
    [InlineData("Pilote 32.0.15.6094 du 12/11/2025")]
    [InlineData("Test à 16:22:04, ping 12 ms")]
    [InlineData("RTX 4070 SUPER · 2 475 MHz · 1.3.0")]
    [InlineData("jean")] // trop court pour être remplacé ailleurs que comme mot entier
    public void Textes_ordinaires_inchanges(string input) => Assert.Equal(input, new ShareScrubber("DESKTOP-JEAN42", "jeandupont").Scrub(input));

    private static DiagnosticData Data() => new(
        new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc), "Windows 11 Famille 24H2 (build 26100)",
        new RamData([new(8L << 30, 3600, 3600, 26, "DIMM 0", "P0 CHANNEL A", "CMK16GX4M2B3600C18"), new(8L << 30, 3600, 3600, 26, "DIMM 1", "P0 CHANNEL B", "CMK16GX4M2B3600C18")], 16L << 30, 8L << 30),
        [new("LG 27GL850", 2560, 1440, 144, 144, @"\\.\DISPLAY1")],
        [new("NVIDIA GeForce GTX 1660 SUPER", "32.0.15.6094", null, null, false)],
        null,
        [new("CT500P310SSD8", "SSD NVMe", "Healthy", ["C:"])],
        [new("C:", 500_000_000_000, 200_000_000_000)],
        [new("Steam", @"C:\Users\jeandupont\Games\Steam")],
        null,
        new("1.1.1.1", 10, 10, 12, 1, 2, false,
            new NetAdapterInfo("Ethernet de jeandupont", "Realtek PCIe GbE Family Controller", "{GUID-SECRET}", 7, NetKind.Ethernet, true, true, 1_000_000_000, null, "10.1.2.3")),
        new("Micro-Star International Co., Ltd.", "B550-A PRO (MS-7C56)", "MSI", "MS-7C56", "AuthenticAMD"));

    private static IReadOnlyList<DiagSection> Sections() =>
    [
        new("Système", [new("Indexation des jeux", DiagStatus.Orange, @"C:\Users\jeandupont\Games\Steam indexé", "Le dossier de DESKTOP-JEAN42 est indexé.")]),
        new("Réseau", [new("Ping de la box", DiagStatus.Green, "192.168.1.254 : 2 ms", "Bon.")]),
    ];

    [Fact]
    public void Rapport_complet_sans_donnees_personnelles_ni_nom_de_connexion()
    {
        var report = ShareReportBuilder.Build(Data(), Sections(), new CpuInfo("AMD Ryzen 5 5500", 6, 12, 3600), Scrubber, "1.4.0");
        var json = ShareReportBuilder.ToJson(new(new(true, false, false), report));
        foreach (var secret in new[] { "jeandupont", "DESKTOP-JEAN42", "192.168.1.254", @"C:\\Users", "GUID-SECRET", "Ethernet de", "DISPLAY1", "Steam\"" })
            Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
        var c = report.Config;
        Assert.Equal(("AMD Ryzen 5 5500", 6, 12), (c.Cpu, c.CpuCores, c.CpuThreads));
        Assert.Equal(new ShareRam(16, 2, "DDR4", 3600, 3600, true, "Active"), c.Ram);
        Assert.Equal(new ShareDisk("CT500P310SSD8", "SSD NVMe", 500, "Healthy"), Assert.Single(c.Disks));
        Assert.Equal(new ShareNetwork("Realtek PCIe GbE Family Controller", "Ethernet", 1000, null), c.Network);
        Assert.Equal("Micro-Star International Co., Ltd. B550-A PRO (MS-7C56)", c.Board);
        Assert.Equal("[masqué]", report.Quick[0].Checks[0].Value);
        Assert.Equal("Le dossier de [masqué] est indexé.", report.Quick[0].Checks[0].Explanation);
        Assert.Equal("[masqué] : 2 ms", report.Quick[1].Checks[0].Value);
        Assert.Null(report.Advanced); // diagnostic avancé retiré en 1.6.4
        Assert.Contains("\"schema\":1", json);
        Assert.Contains("\"flags\":{\"store\":true,\"stats\":false,\"public\":false}", json);
    }

    [Fact]
    public void Rapport_rapide_seul_et_textes_trop_longs_coupes()
    {
        var longValue = new string('x', 5000);
        var report = ShareReportBuilder.Build(Data(), [new("Système", [new("Ligne", DiagStatus.Info, longValue, longValue)])], null, Scrubber, "1.4.0");
        Assert.Null(report.Advanced);
        Assert.Equal(ShareReportBuilder.MaxValue, report.Quick[0].Checks[0].Value.Length);
        Assert.Equal(ShareReportBuilder.MaxExplanation, report.Quick[0].Checks[0].Explanation!.Length);
        Assert.Null(report.Config.Cpu);
        Assert.DoesNotContain("\"advanced\"", ShareReportBuilder.ToJson(new(new(true, false, false), report)));
    }

    [Fact]
    public void Cases_coherentes_rien_sans_case_et_public_seulement_avec_enregistrement()
    {
        Assert.False(new ShareFlags(false, false, false).Valid);
        Assert.False(new ShareFlags(false, true, true).Valid);
        Assert.True(new ShareFlags(false, true, false).Valid);
        Assert.True(new ShareFlags(true, false, true).Valid);
    }

    [Fact]
    public void Apercu_lisible_identique_au_contenu_envoye()
    {
        var report = ShareReportBuilder.Build(Data(), Sections(), new CpuInfo("AMD Ryzen 5 5500", 6, 12, 3600), Scrubber, "1.4.0");
        var preview = ShareReportBuilder.Preview(report, new(true, true, true));
        Assert.Contains("Processeur : AMD Ryzen 5 5500 (6 cœurs, 12 fils)", preview);
        Assert.Contains("RAM : 16 Go, 2 barrettes DDR4 à 3600 MT/s, double canal, XMP actif", preview);
        Assert.Contains("[!] Indexation des jeux : [masqué]", preview);
        Assert.DoesNotContain("DIAGNOSTIC AVANCÉ", preview);
        Assert.Contains("Liste publique", preview);
        Assert.DoesNotContain("jeandupont", preview, StringComparison.OrdinalIgnoreCase);
        // Le JSON relu donne le même rapport (rien d'ajouté à l'envoi).
        var back = JsonSerializer.Deserialize<ShareRequest>(ShareReportBuilder.ToJson(new(new(true, true, true), report)), ShareReportBuilder.Json)!;
        Assert.Equal(report.Config.Cpu, back.Report.Config.Cpu);
        Assert.Equal(report.Quick.Count, back.Report.Quick.Count);
    }
}
