using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Unpark.Core.Bilan;
using Unpark.Core.Diagnostics;
using Unpark.Core.Modes;
using Unpark.Core.Network;
using Unpark.Core.Registry;
using Unpark.Core.Tray;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.8.0 : Mon PC (pilotes, BIOS, liens officiels, « Tout corriger »), alertes une fois par jour, icône près de l'horloge.
/// Unpark n'installe, ne télécharge et ne redistribue jamais aucun pilote ni BIOS : les lignes ouvrent seulement une page officielle.
/// </summary>
public sealed class V180MyPcTests
{
    private static readonly DateTime Now = new(2026, 12, 30);
    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    private static BoardData Board(string manufacturer, string product, string cpu = "AuthenticAMD", string cpuName = "AMD Ryzen 7 7800X3D",
        string system = "System manufacturer", string model = "System Product Name") => new(manufacturer, product, system, model, cpu, cpuName);

    // ---------- Liens officiels ----------

    [Theory]
    [InlineData("https://www.nvidia.com/fr-fr/drivers/", true)]
    [InlineData("https://www.asus.com/supportonly/rog%20strix%20b650-a/helpdesk_bios/", true)]
    [InlineData("http://www.asus.com/fr/support/", false)]          // pas https
    [InlineData("https://asus.com.evil.example/", false)]           // autre domaine
    [InlineData("https://user@www.msi.com/support", false)]         // identifiant dans l'adresse
    [InlineData("https://www.msi.com:8443/support", false)]         // autre port
    [InlineData("https://www.driverpack.io/", false)]               // site de pilotes non officiel
    [InlineData(null, false)]
    public void Seulement_les_sites_officiels_de_la_liste(string? url, bool official) => Assert.Equal(official, OfficialPages.IsOfficial(url));

    [Fact]
    public void Toutes_les_adresses_produites_sont_officielles()
    {
        var urls = new List<string>
        {
            OfficialPages.NvidiaDrivers, OfficialPages.AmdDrivers, OfficialPages.IntelDrivers, OfficialPages.Realtek25G,
            OfficialPages.AsusSupport, OfficialPages.MsiSupport, OfficialPages.GigabyteSupport, OfficialPages.AsrockSupport,
            OfficialPages.DellSupport, OfficialPages.HpSupport, OfficialPages.LenovoSupport, OfficialPages.AcerSupport,
        };
        foreach (var b in new[]
                 {
                     Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A GAMING WIFI"), Board("Micro-Star International Co., Ltd.", "MAG B550 TOMAHAWK (MS-7C91)"),
                     Board("ASRock", "B650M Pro RS"), Board("ASRock", "Z790 Steel Legend WiFi", "GenuineIntel", "Intel(R) Core(TM) i7-14700K"),
                     Board("Gigabyte Technology Co., Ltd.", "B550 AORUS ELITE"), Board("Dell Inc.", "0XYZ12", system: "Dell Inc.", model: "XPS 8960"),
                 })
            urls.Add(OfficialPages.Board(b, false)!.Url);
        foreach (var name in new[] { "NVIDIA GeForce RTX 4070", "AMD Radeon RX 470", "Intel(R) Arc(TM) A770 Graphics" })
            urls.Add(OfficialPages.Gpu(name)!.Url);
        Assert.All(urls, u => Assert.True(OfficialPages.IsOfficial(u), u));
    }

    [Fact]
    public void Lien_direct_vers_le_modele_si_l_adresse_est_previsible()
    {
        var asus = OfficialPages.Board(Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A GAMING WIFI"), false)!;
        Assert.Equal(OfficialPageKind.Model, asus.Kind);
        Assert.Equal("https://www.asus.com/supportonly/rog%20strix%20b650-a%20gaming%20wifi/helpdesk_bios/", asus.Url);
        var msi = OfficialPages.Board(Board("Micro-Star International Co., Ltd.", "MAG B550 TOMAHAWK (MS-7C91)"), false)!;
        Assert.Equal("https://www.msi.com/Motherboard/MAG-B550-TOMAHAWK/support", msi.Url);
        Assert.Equal("https://www.asrock.com/mb/AMD/B650M%20Pro%20RS/index.asp", OfficialPages.Board(Board("ASRock", "B650M Pro RS"), false)!.Url);
        Assert.Equal("https://www.asrock.com/mb/Intel/Z790%20Steel%20Legend%20WiFi/index.asp",
            OfficialPages.Board(Board("ASRock", "Z790 Steel Legend WiFi", "GenuineIntel", "Intel(R) Core(TM) i7-14700K"), false)!.Url);
    }

    [Fact]
    public void Sinon_recherche_ou_page_support_de_la_marque()
    {
        // Portable ASUS : recherche support avec le modèle du PC pré-rempli.
        var laptop = OfficialPages.Board(Board("ASUSTeK COMPUTER INC.", "G614JV", system: "ASUSTeK COMPUTER INC.", model: "ROG Strix G16 G614JV"), true)!;
        Assert.Equal(OfficialPageKind.Search, laptop.Kind);
        Assert.Equal("https://www.asus.com/fr/searchresult?searchType=support&searchKey=ROG%20Strix%20G16%20G614JV", laptop.Url);
        // Gigabyte : l'adresse dépend de la révision de la carte, donc page support de la marque.
        var gigabyte = OfficialPages.Board(Board("Gigabyte Technology Co., Ltd.", "B550 AORUS ELITE"), false)!;
        Assert.Equal((OfficialPageKind.BrandHome, OfficialPages.GigabyteSupport), (gigabyte.Kind, gigabyte.Url));
        // Carte MSI d'un fabricant de PC (« MS-7C91 » seul) : page support MSI.
        Assert.Equal(OfficialPages.MsiSupport, OfficialPages.Board(Board("Micro-Star International Co., Ltd.", "MS-7C91"), false)!.Url);
        // Modèle de remplissage : page support de la marque.
        Assert.Equal(OfficialPages.AsusSupport, OfficialPages.Board(Board("ASUSTeK COMPUTER INC.", "To be filled by O.E.M."), false)!.Url);
        // Marque inconnue : aucun lien.
        Assert.Null(OfficialPages.Board(Board("Biostar Group", "B650MT"), false));
    }

    [Fact]
    public void Carte_mere_non_reconnue_donne_non_reconnu_et_page_de_la_marque()
    {
        var c = DriverChecks.Board(Board("Gigabyte Technology Co., Ltd.", "B550 AORUS ELITE"), false);
        Assert.Contains("B550 AORUS ELITE", c.Value);
        Assert.Equal(OfficialPages.GigabyteSupport, Assert.Single(c.Links).Uri);
        var unknown = DriverChecks.Board(Board("Biostar Group", "B650MT"), false);
        Assert.Contains(DriverChecks.NotRecognized, unknown.Value);
        Assert.Empty(unknown.Links);
    }

    [Fact]
    public void Cartes_reseau_Intel_Killer_Realtek_25G_sinon_la_page_de_la_carte_mere()
    {
        var machine = new OfficialPage("ASUS", OfficialPages.AsusSupport, OfficialPageKind.BrandHome);
        Assert.Equal(OfficialPages.IntelDrivers, OfficialPages.Network("Intel(R) Wi-Fi 6E AX211 160MHz", machine)!.Url);
        Assert.Equal(OfficialPages.IntelDrivers, OfficialPages.Network("Killer(R) Wi-Fi 6E AX1675x 160MHz Wireless Network Adapter", machine)!.Url);
        Assert.Equal(OfficialPages.Realtek25G, OfficialPages.Network("Realtek Gaming 2.5GbE Family Controller", machine)!.Url);
        Assert.Same(machine, OfficialPages.Network("Realtek PCIe GbE Family Controller", machine));
        Assert.Same(machine, OfficialPages.Network("MediaTek Wi-Fi 6E MT7922 (RZ616) 160MHz Wireless LAN Card", machine));
    }

    // ---------- Retouches après le test du 30/12 : Gigabyte, page de secours, AMD Chipset Software, lignes « rien à faire » ----------

    [Theory]
    [InlineData("1.0", "10")]
    [InlineData("1.1", "11")]
    [InlineData("1.2", "12")]
    [InlineData("1.x", "1x")]
    [InlineData("Rev 1.0", "10")]
    [InlineData("x.x", null)]
    [InlineData("Default string", null)]
    [InlineData("", null)]
    public void Revision_Gigabyte_lue_dans_Windows_sans_deviner(string version, string? expected) => Assert.Equal(expected, OfficialPages.GigabyteRevision(version));

    [Fact]
    public void Gigabyte_lien_direct_avec_la_revision_sinon_page_support()
    {
        BoardData G(string product, string version) => Board("Gigabyte Technology Co., Ltd.", product) with { BoardVersion = version };
        var v2 = OfficialPages.Board(G("A520M DS3H V2", "1.2"), false)!;
        Assert.Equal((OfficialPageKind.Model, "https://www.gigabyte.com/Motherboard/A520M-DS3H-V2-rev-12/support"), (v2.Kind, v2.Url));
        Assert.Equal("https://www.gigabyte.com/Motherboard/A520M-DS3H-rev-1x/support", OfficialPages.Board(G("A520M DS3H", "1.x"), false)!.Url);
        Assert.Equal("https://www.gigabyte.com/Motherboard/Z390-AORUS-PRO-rev-10/support", OfficialPages.Board(G("Z390 AORUS PRO-CF", "1.0"), false)!.Url);
        // Révision illisible : page support Gigabyte, et l'explication dit où trouver la révision.
        Assert.Equal(OfficialPages.GigabyteSupport, OfficialPages.Board(G("A520M DS3H V2", "x.x"), false)!.Url);
        Assert.Contains("révision", DriverChecks.Board(G("A520M DS3H V2", "x.x"), false).Explanation);
        Assert.True(OfficialPages.IsOfficial(v2.Url));
    }

    [Fact]
    public void Page_du_modele_toujours_avec_une_page_de_secours()
    {
        var asus = OfficialPages.BoardPages(Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A GAMING WIFI"), false);
        Assert.Equal([OfficialPageKind.Model, OfficialPageKind.Search], asus.Select(p => p.Kind));
        Assert.Equal("https://www.asus.com/fr/searchresult?searchType=support&searchKey=ROG%20STRIX%20B650-A%20GAMING%20WIFI", asus[1].Url);
        Assert.Equal("Recherche support ASUS", asus[1].ButtonText);
        Assert.Equal(OfficialPages.MsiSupport, OfficialPages.BoardPages(Board("Micro-Star International Co., Ltd.", "MAG B550 TOMAHAWK (MS-7C91)"), false)[1].Url);
        Assert.Equal(OfficialPages.AsrockSupport, OfficialPages.BoardPages(Board("ASRock", "B650M Pro RS"), false)[1].Url);
        var gigabyte = OfficialPages.BoardPages(Board("Gigabyte Technology Co., Ltd.", "B550 AORUS ELITE") with { BoardVersion = "1.0" }, false);
        Assert.Equal(OfficialPages.GigabyteSupport, gigabyte[1].Url);
        // Pas de page du modèle : une seule page, pas de doublon.
        Assert.Single(OfficialPages.BoardPages(Board("Gigabyte Technology Co., Ltd.", "B550 AORUS ELITE"), false));
        Assert.All(new[] { asus, gigabyte }.SelectMany(p => p), p => Assert.True(OfficialPages.IsOfficial(p.Url), p.Url));
        Assert.Equal(2, DriverChecks.Board(Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A"), false).Links.Count);
    }

    [Fact]
    public void Chipset_AMD_version_du_paquet_AMD_Chipset_Software_sinon_seulement_la_date()
    {
        var b = Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A");
        var date = Now.AddMonths(-3);
        DeviceDriver D(string name, string version, DateTime d) => new(name, version, d, "Advanced Micro Devices, Inc.", @"PCI\VEN_1022&DEV_790B");
        var drivers = new[] { D("AMD SMBus", "5.12.0.38", date.AddMonths(-20)), D("AMD GPIO Controller", "2.2.0.130", date) };
        var withPackage = DriverChecks.Chipset(drivers, b, false, Now, new Unpark.Core.Hardware.AmdChipsetData(true, "6.10.17.152", false));
        Assert.Equal("AMD Chipset Software 6.10.17.152", withPackage.Value);
        Assert.Equal(BilanStatus.Ok, withPackage.Status);
        Assert.DoesNotContain("2.2.0.130", withPackage.Value); // jamais la version d'un sous-pilote
        foreach (var package in new Unpark.Core.Hardware.AmdChipsetData?[] { null, new(false, null, false), new(true, null, false), new(true, " ", false) })
            Assert.Equal($"Pilotes AMD du {date:dd/MM/yyyy}", DriverChecks.Chipset(drivers, b, false, Now, package).Value);
        // Intel : inchangé (version du pilote le plus récent).
        var intel = Board("ASUSTeK COMPUTER INC.", "PRIME Z790-P", "GenuineIntel", "Intel(R) Core(TM) i7-14700K");
        Assert.StartsWith("Version 10.1.1.2 du ", DriverChecks.Chipset([new DeviceDriver("Intel SMBus", "10.1.1.2", date, "INTEL", @"PCI\VEN_8086&DEV_7A23")], intel, false, Now).Value);
    }

    [Fact]
    public void Lignes_info_rien_a_faire_rangees_avec_les_points_OK()
    {
        var hags = BilanAnalyzer.Hags(HagsState.Off, [new GpuData("NVIDIA GeForce GTX 1660 SUPER", "1", Now, null, false)]);
        Assert.Equal(BilanStatus.Info, hags.Status);
        Assert.True(MyPcRules.IsOkRow(hags));
        Assert.True(MyPcRules.IsOkRow(DriverChecks.Board(Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A"), false)));
        Assert.True(MyPcRules.IsOkRow(BilanAnalyzer.GamesOnHdd([], [])));
        // ℹ️ avec une action possible : restent en haut.
        Assert.False(MyPcRules.IsOkRow(BilanAnalyzer.Hags(HagsState.NotSet, [new GpuData("NVIDIA GeForce RTX 4070", "1", Now, null, false)])));
        Assert.False(MyPcRules.IsOkRow(BilanAnalyzer.Vrr(false)));
        Assert.False(MyPcRules.IsOkRow(MyPcRules.RemovedApps([("Paint 3D", "ms-windows-store://pdp/?PFN=x")])!));
    }

    // ---------- Lignes pilotes et BIOS ----------

    private static DeviceDriver Amd(DateTime? date, string provider = "Advanced Micro Devices, Inc.") =>
        new("AMD SMBus", "5.12.0.38", date, provider, @"PCI\VEN_1022&DEV_790B");

    [Fact]
    public void Chipset_AMD_recent_ancien_de_base_ou_absent()
    {
        var b = Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A");
        var ok = DriverChecks.Chipset([Amd(Now.AddMonths(-3))], b, false, Now);
        Assert.Equal(BilanStatus.Ok, ok.Status);
        Assert.Equal("Pilote chipset (AMD)", ok.Title);
        Assert.Equal(OfficialPages.AmdDrivers, Assert.Single(ok.Links).Uri);
        // Plus d'alerte d'âge : AMD garde d'anciennes dates de pilotes dans ses nouveaux paquets (cas réel : 8.11.26.148, pilotes du 09/09/2025).
        var real = DriverChecks.Chipset([Amd(new DateTime(2025, 9, 9))], b, false, Now, new Unpark.Core.Hardware.AmdChipsetData(true, "8.11.26.148", false));
        Assert.Equal((BilanStatus.Ok, "AMD Chipset Software 8.11.26.148"), (real.Status, real.Value));
        Assert.Equal(OfficialPages.AmdDrivers, Assert.Single(real.Links).Uri);
        Assert.Equal(BilanStatus.Ok, DriverChecks.Chipset([Amd(Now.AddYears(-4))], b, false, Now).Status);
        Assert.Null(real.NotifyKey);
        var basic = DriverChecks.Chipset([Amd(Now.AddYears(-6), "(Standard system devices)")], b, false, Now);
        Assert.Equal((BilanStatus.Bad, DriverChecks.BaseDriverText), (basic.Status, basic.Value));
        var none = DriverChecks.Chipset([], b, false, Now);
        Assert.Equal((BilanStatus.Bad, DriverChecks.NoDriverText), (none.Status, none.Value));
        Assert.All(new[] { basic, none }, c => Assert.Contains(DriverChecks.NoInstallNote, c.Explanation));
    }

    [Fact]
    public void Chipset_Intel_garde_la_date_la_plus_recente_et_ignore_les_dates_de_1968()
    {
        Assert.Equal(BilanStatus.Ok, DriverChecks.Chipset([new DeviceDriver("Intel(R) SMBus", "10.1.1.2", Now.AddYears(-5), "INTEL", @"PCI\VEN_8086&DEV_7A23")],
            Board("ASUSTeK COMPUTER INC.", "PRIME Z790-P", "GenuineIntel", "Intel(R) Core(TM) i7-14700K"), false, Now).Status); // pas d'alerte d'âge
        var b = Board("ASUSTeK COMPUTER INC.", "PRIME Z790-P", "GenuineIntel", "Intel(R) Core(TM) i7-14700K");
        DeviceDriver I(DateTime d) => new("Intel(R) SMBus", "10.1.1.2", d, "INTEL", @"PCI\VEN_8086&DEV_7A23");
        var c = DriverChecks.Chipset([I(new DateTime(1968, 7, 18)), I(Now.AddMonths(-20)), I(Now.AddMonths(-2))], b, false, Now);
        Assert.Equal(BilanStatus.Ok, c.Status);
        Assert.Equal("Pilote chipset (Intel)", c.Title);
        Assert.Equal(OfficialPages.IntelDrivers, Assert.Single(c.Links).Uri);
    }

    [Fact]
    public void Portable_conseille_le_site_du_fabricant_du_PC()
    {
        var b = Board("ASUSTeK COMPUTER INC.", "G614JV", system: "ASUSTeK COMPUTER INC.", model: "ROG Strix G16 G614JV");
        var c = DriverChecks.Chipset([Amd(Now.AddMonths(-14))], b, true, Now);
        Assert.Contains(DriverChecks.LaptopAdvice, c.Explanation);
        Assert.Equal(OfficialPageKind.Search, OfficialPages.Board(b, true)!.Kind);
        Assert.StartsWith("https://www.asus.com/fr/searchresult", Assert.Single(c.Links).Uri);
    }

    [Fact]
    public void Carte_reseau_ethernet_et_wifi_chacune_sa_ligne()
    {
        NetAdapterInfo A(string desc, NetKind kind, DateTime? date, string version = "1.0") => new(desc, desc, Guid.NewGuid().ToString(), 1, kind, true, true, 0, date, version);
        var checks = DriverChecks.Network(
        [
            A("Realtek Gaming 2.5GbE Family Controller", NetKind.Ethernet, Now.AddMonths(-2)),
            A("Intel(R) Wi-Fi 6E AX210 160MHz", NetKind.Wifi, Now.AddMonths(-18)),
            A("Hyper-V Virtual Ethernet Adapter", NetKind.Ethernet, Now) with { Physical = false },
        ], Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A"), false, Now);
        Assert.Equal(2, checks.Count);
        Assert.Equal(("Carte réseau (Ethernet)", BilanStatus.Ok), (checks[0].Title, checks[0].Status));
        Assert.Equal(("Carte réseau (Wi-Fi)", BilanStatus.Warn), (checks[1].Title, checks[1].Status));
        var none = Assert.Single(DriverChecks.Network([A("Intel(R) Ethernet I225-V", NetKind.Ethernet, null, "")], null, false, Now));
        Assert.Equal(BilanStatus.Bad, none.Status);
        Assert.Contains(DriverChecks.NoDriverText, none.Value);
    }

    [Fact]
    public void BIOS_deux_ans_avertissement_et_redemarrer_dans_le_BIOS_sur_PC_fixe()
    {
        var b = Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A");
        var recent = DriverChecks.Bios(new BiosData("3024", Now.AddMonths(-20), "American Megatrends Inc."), b, false, Now);
        Assert.Equal(BilanStatus.Ok, recent.Status);
        Assert.Equal("Version 3024 du " + Now.AddMonths(-20).ToString("dd/MM/yyyy"), recent.Value);
        var old = DriverChecks.Bios(new BiosData("1820", Now.AddMonths(-30), "American Megatrends Inc."), b, false, Now);
        Assert.Equal(BilanStatus.Warn, old.Status);
        Assert.Equal("Mets à jour depuis le BIOS ou l'outil du fabricant, ne coupe jamais le courant pendant. Utile surtout pour la stabilité et la compatibilité (Ryzen notamment).",
            DriverChecks.BiosWarning);
        Assert.All(new[] { recent, old }, c =>
        {
            Assert.Contains(DriverChecks.BiosWarning, c.Explanation);
            Assert.Equal([BilanLinkKind.WebPage, BilanLinkKind.WebPage, BilanLinkKind.Bios], c.Links.Select(l => l.Kind)); // page du modèle, recherche, BIOS
        });
        // Portable : pas de redémarrage dans le BIOS depuis Unpark (outil du fabricant).
        Assert.DoesNotContain(DriverChecks.Bios(new BiosData("1", Now, "AMI"), b, true, Now).Links, l => l.Kind == BilanLinkKind.Bios);
    }

    [Fact]
    public void Pilotes_systeme_lus_dans_le_registre_en_lecture_seule()
    {
        var reg = new FakeRegistry();
        void Add(string sub, string name, string value) => reg.Values[new RegPath(RegHive.LocalMachine, $@"{SystemDrivers.ClassKey}\{sub}", name)] = RegValue.String(value);
        Add("0000", "DriverDesc", "AMD GPIO Controller"); Add("0000", "DriverVersion", "2.2.0.130"); Add("0000", "DriverDate", "3-14-2024");
        Add("0000", "ProviderName", "Advanced Micro Devices, Inc."); Add("0000", "MatchingDeviceId", @"ACPI\AMDI0030");
        Add("0001", "DriverDesc", "Sans identifiant");
        Add("Properties", "MatchingDeviceId", "x");
        var d = Assert.Single(SystemDrivers.Read(reg));
        Assert.Equal(("AMD GPIO Controller", "2.2.0.130", new DateTime(2024, 3, 14)), (d.Name, d.Version, d.Date!.Value));
        Assert.Equal(new DateTime(2006, 6, 21), SystemDrivers.ParseDate("06/21/2006"));
        Assert.Null(SystemDrivers.ParseDate("21/06/2006"));
        var source = Read("Unpark.Core", "Bilan", "SystemDrivers.cs");
        Assert.DoesNotMatch(@"\.Set\(|\.Delete\(", source);
    }

    [Fact]
    public void Aucun_telechargement_ni_installation_de_pilote()
    {
        foreach (var f in new[] { ("Unpark.Core", "Bilan", "DriverChecks.cs"), ("Unpark.Core", "Bilan", "OfficialPages.cs"), ("Unpark", "ViewModels", "MyPcViewModel.cs") })
        {
            var text = Read(f.Item1, f.Item2, f.Item3);
            Assert.DoesNotMatch(@"HttpClient|WebClient|DownloadFile|pnputil|Add-Driver|DriverStore|\.inf\b|msiexec", text);
        }
        // Les pages web s'ouvrent seulement si l'adresse est dans la liste officielle.
        Assert.Contains("case BilanLinkKind.WebPage when OfficialPages.IsOfficial(link.Uri):", Read("Unpark", "ViewModels", "MyPcViewModel.cs"));
    }

    // ---------- « Tout corriger » ----------

    [Fact]
    public void Tout_corriger_sans_confidentialite_ni_applis_Microsoft()
    {
        var entries = new[] { SettingTheme.Games, SettingTheme.Power, SettingTheme.Privacy, SettingTheme.MicrosoftApps, SettingTheme.KeepActive }
            .Select(t => new CatalogEntry(new Dummy("x." + t), t, Recommended: true, null)).ToList();
        var fixAll = HealthyMode.FixAll(entries).ToList();
        var healthy = HealthyMode.Select(entries).ToList();
        Assert.NotEmpty(fixAll);
        Assert.DoesNotContain(fixAll, e => e.Theme is SettingTheme.Privacy or SettingTheme.MicrosoftApps);
        Assert.All(fixAll, e => Assert.Contains(e, healthy));
        Assert.Equal([SettingTheme.Games, SettingTheme.Power], fixAll.Select(e => e.Theme));
    }

    private sealed class Dummy(string id) : Unpark.Core.Settings.ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => id;
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }

    [Fact]
    public void Valeurs_de_Windows_proposees_mais_decochees_dans_Tout_corriger()
    {
        Assert.True(MyPcRules.CheckedByDefault(new SettingFix("power.mode", false)));
        Assert.False(MyPcRules.CheckedByDefault(new DefaultFix("defaut-windows.service.Spooler")));
        Assert.True(MyPcRules.IsSafeForFixAll(new LegacyFix("gaming.searchindex")));
        Assert.False(MyPcRules.IsSafeForFixAll(null));
        var line = Assert.Single(MyPcRules.Defaults([new Unpark.Core.Bilan.ChangedDefault("defaut-windows.service.Spooler", "Spouleur d'impression", "Coupé : plus aucune impression.")]));
        Assert.Equal(BilanStatus.Warn, line.Status);
        Assert.Equal("defaut:defaut-windows.service.Spooler", line.NotifyKey);
    }

    // ---------- Alertes : nouveaux problèmes seulement, une fois par jour ----------

    private static BilanCheck Problem(string key, BilanStatus status = BilanStatus.Warn) => new("Écran", status, "60 Hz, maximum 144 Hz", "") { NotifyKey = key };
    private static readonly NotifyState Fresh = new([], null, null);

    [Fact]
    public void Alerte_seulement_pour_un_vrai_probleme_nouveau()
    {
        var d = MyPcNotify.Decide([Problem("ecran:1"), new BilanCheck("Info", BilanStatus.Info, "", "") { NotifyKey = "x" }, Problem("ok", BilanStatus.Ok)], Fresh, Now);
        Assert.Equal("Ton écran est repassé à 60 Hz.", d.Message);
        Assert.Equal(["ecran:1"], d.State.SeenKeys);
        // Le lendemain, même problème : pas de nouvelle alerte.
        var next = MyPcNotify.Decide([Problem("ecran:1")], d.State, Now.AddDays(1));
        Assert.Null(next.Message);
        // Une ligne sans clé d'alerte (orange ordinaire) ne déclenche jamais rien.
        Assert.Null(MyPcNotify.Decide([new BilanCheck("Applis lourdes", BilanStatus.Warn, "", "")], Fresh, Now).Message);
    }

    [Fact]
    public void Au_plus_une_alerte_par_jour_et_le_probleme_attend_son_tour()
    {
        var first = MyPcNotify.Decide([Problem("xmp")], Fresh, Now);
        Assert.NotNull(first.Message);
        var sameDay = MyPcNotify.Decide([Problem("xmp"), Problem("espace")], first.State, Now.AddHours(5));
        Assert.Null(sameDay.Message);
        Assert.DoesNotContain("espace", sameDay.State.SeenKeys); // pas oublié : annoncé plus tard
        var tomorrow = MyPcNotify.Decide([Problem("xmp"), Problem("espace")], sameDay.State, Now.AddHours(25));
        Assert.Equal("Le disque de Windows est presque plein.", tomorrow.Message);
        Assert.False(MyPcNotify.CheckDue(tomorrow.State, Now.AddHours(30)));
        Assert.True(MyPcNotify.CheckDue(tomorrow.State, Now.AddHours(49)));
    }

    [Fact]
    public void Probleme_corrige_puis_revenu_est_annonce_a_nouveau()
    {
        var first = MyPcNotify.Decide([Problem("ecran:1")], Fresh, Now);
        var fixedState = MyPcNotify.Decide([], first.State, Now.AddDays(1)).State;
        Assert.Empty(fixedState.SeenKeys);
        Assert.NotNull(MyPcNotify.Decide([Problem("ecran:1")], fixedState, Now.AddDays(2)).Message);
    }

    [Fact]
    public void Pas_de_verification_pendant_un_jeu_et_rien_n_est_ouvert()
    {
        var tray = Read("Unpark", "Services", "TrayIcon.cs");
        Assert.Contains("RunningGames.Match(", tray);
        Assert.True(tray.IndexOf("RunningGames.Match(", StringComparison.Ordinal) < tray.IndexOf("MyPcScan.RunAsync(", StringComparison.Ordinal));
        Assert.DoesNotMatch(@"OpenProcess|\.MainModule|\.Modules\b|TotalProcessorTime|\.Kill\(", tray);
        Assert.Contains("S.Preferences.Notifications", tray);
    }

    // ---------- Icône près de l'horloge ----------

    [Fact]
    public void Tache_a_l_ouverture_de_session_droits_les_plus_eleves_sans_mot_de_passe()
    {
        var xml = TrayAutostart.TaskXml(@"C:\Program Files\Unpark & Co\Unpark.exe", "S-1-5-21-1-2-3-1001");
        var doc = XDocument.Parse(xml[xml.IndexOf('<', 1)..]);
        XNamespace t = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("S-1-5-21-1-2-3-1001", doc.Descendants(t + "LogonTrigger").Single().Element(t + "UserId")!.Value);
        Assert.Equal("InteractiveToken", doc.Descendants(t + "LogonType").Single().Value);
        Assert.Equal("HighestAvailable", doc.Descendants(t + "RunLevel").Single().Value);
        Assert.Equal("\"C:\\Program Files\\Unpark & Co\\Unpark.exe\"", doc.Descendants(t + "Command").Single().Value);
        Assert.Equal("--icone", doc.Descendants(t + "Arguments").Single().Value);
        Assert.Equal(@"\Unpark\Icone", TrayAutostart.TaskPath);
    }

    [Fact]
    public void Icone_desactivee_par_defaut_question_Non_merci_par_defaut_et_retiree_a_la_desinstallation()
    {
        Assert.Null(new Unpark.Core.Preferences().TrayIcon);
        var control = Read("Unpark", "Services", "TrayControl.cs");
        Assert.Contains("new DialogButton(\"Non merci\", DialogChoice.No, IsPrimary: true, IsCancel: true)", control);
        Assert.Contains("environ 50 Mo de RAM en fond", control);
        Assert.Contains("if (S.Preferences.TrayIcon is not null) return;", control);
        var nsi = File.ReadAllText(Path.Combine(Src(), "..", "installer", "unpark.nsi"));
        Assert.True(nsi.IndexOf("--retirer-icone", StringComparison.Ordinal) is > 0 and var i && i < nsi.IndexOf("Call un.WaitUnparkClosed", StringComparison.Ordinal));
        // Une seule instance : après la mise à jour (qui attend la fermeture de l'ancienne version).
        var app = Read("Unpark", "App.xaml.cs");
        Assert.True(app.IndexOf("UpdateFlow.RunAtStartup", StringComparison.Ordinal) < app.IndexOf("SingleInstance.TryAcquire", StringComparison.Ordinal));
    }
}
