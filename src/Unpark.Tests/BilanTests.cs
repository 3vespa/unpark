using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unpark.Core.Logging;
using Unpark.Core.Bilan;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;

namespace Unpark.Tests;

/// <summary>Bilan du PC (v1.6.3) : seuils, « Non vérifiable », limite de temps, applis lourdes, portable.</summary>
public class BilanTests
{
    private static readonly DateTime Now = new(2026, 12, 25);
    private const long Gb = 1024L * 1024 * 1024;

    private static BilanData Empty() => new(null, null, null, null, null, null, null, null, null, null, null, null, null);

    // ---------- Non vérifiable ----------

    [Fact]
    public void Tout_illisible_donne_non_verifiable_partout_et_aucun_point_a_regarder()
    {
        var checks = BilanAnalyzer.Analyze(Empty(), Now);
        // La ligne Alimentation est ajoutée par Mon PC (elle vient du catalogue des réglages), pas par l'analyse.
        Assert.Equal(BilanAnalyzer.Titles.Count - 1, checks.Count);
        Assert.DoesNotContain(checks, c => c.Title == MyPcRules.PowerTitle);
        Assert.All(checks, c =>
        {
            Assert.Equal(BilanStatus.Unknown, c.Status);
            Assert.Equal(BilanAnalyzer.NotVerifiable, c.Value);
            Assert.Null(c.Fix);
        });
        Assert.Equal("Ton PC est bien réglé", BilanAnalyzer.Summary(checks));
        Assert.Equal($"{checks.Count} vérifications impossibles sur ce PC", BilanAnalyzer.UnknownSummary(checks));
    }

    [Fact]
    public void Resume_compte_les_points_a_regarder()
    {
        BilanCheck C(BilanStatus s) => new("x", s, "", "");
        Assert.Equal("1 point à regarder", BilanAnalyzer.Summary([C(BilanStatus.Warn), C(BilanStatus.Ok), C(BilanStatus.Info)]));
        Assert.Equal("3 points à regarder", BilanAnalyzer.Summary([C(BilanStatus.Warn), C(BilanStatus.Warn), C(BilanStatus.Warn), C(BilanStatus.Unknown)]));
        Assert.Null(BilanAnalyzer.UnknownSummary([C(BilanStatus.Ok)]));
        Assert.Equal("1 vérification impossible sur ce PC", BilanAnalyzer.UnknownSummary([C(BilanStatus.Unknown)]));
    }

    [Fact]
    public void Textes_du_bilan_apres_le_test_du_25_12()
    {
        Assert.Equal("Ton PC est bien réglé", BilanAnalyzer.Summary(0));
        Assert.Equal("1 point OK", BilanAnalyzer.OkSummary(1));
        Assert.Equal("6 points OK", BilanAnalyzer.OkSummary(6));
        Assert.Equal("Emplacement des jeux", BilanAnalyzer.GamesTitle);
        Assert.StartsWith("Mon PC ne modifie rien sans ton clic.", BilanAnalyzer.FooterText); // v1.8.0
        Assert.Contains("n'installe, ne télécharge et ne redistribue aucun pilote ni BIOS", BilanAnalyzer.FooterText);
        Assert.Contains("« J'ai un problème »", BilanAnalyzer.FooterText);
        Assert.Equal("Ton PC bien réglé", Unpark.Core.AppInfo.Subtitle);
    }

    /// <summary>Les ✅ sont repliés dans « X points OK » ; ⚠️, ℹ️ et « Non vérifiable » restent toujours visibles.</summary>
    [Fact]
    public void Lignes_ok_repliees_les_autres_toujours_visibles() => CheckFolding();

    private static void CheckFolding([CallerFilePath] string file = "")
    {
        var ui = Path.Combine(Path.GetDirectoryName(file)!, "..", "Unpark");
        var view = File.ReadAllText(Path.Combine(ui, "Views", "MyPcView.xaml"));
        Assert.Contains(@"<ItemsControl ItemsSource=""{Binding Rows}"" ItemTemplate=""{StaticResource BilanRow}"" Margin=""0,12,0,0"" />", view);
        Assert.Contains(@"<ItemsControl ItemsSource=""{Binding OkRows}"" ItemTemplate=""{StaticResource BilanRow}""" + "\n" + @"                      Visibility=""{Binding IsOkOpen, Converter={StaticResource BoolToVis}}"" />", view.Replace("\r\n", "\n"));
        Assert.Contains(@"Text=""{Binding FooterText}""", view);
        var vm = File.ReadAllText(Path.Combine(ui, "ViewModels", "MyPcViewModel.cs"));
        Assert.Contains("foreach (var c in checks.Where(MyPcRules.IsOkRow)", vm);
    }

    // ---------- 1. Taux de rafraîchissement ----------

    [Fact]
    public void Ecran_a_60_Hz_sur_144_propose_corriger_avec_la_frequence_maximale()
    {
        var c = Assert.Single(BilanAnalyzer.RefreshRate([new DisplayData("Écran 1", 2560, 1440, 60, 144, @"\\.\DISPLAY1")]));
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Contains("60 Hz", c.Value);
        Assert.Contains("144 Hz", c.Value);
        var fix = Assert.IsType<RefreshRateFix>(c.Fix);
        Assert.Equal(144, fix.Rate.TargetHz);
        Assert.Equal(60, fix.Rate.CurrentHz);
        Assert.Contains("15 secondes", c.Explanation);
    }

    [Fact]
    public void Ecran_au_maximum_est_ok_et_plusieurs_ecrans_ont_chacun_leur_ligne()
    {
        var checks = BilanAnalyzer.RefreshRate(
        [
            new DisplayData("Écran 1", 1920, 1080, 144, 144, @"\\.\DISPLAY1"),
            new DisplayData("Écran 2", 1920, 1080, 59, 60, @"\\.\DISPLAY2"),
        ]);
        Assert.Equal(2, checks.Count);
        Assert.All(checks, c => Assert.Equal(BilanStatus.Ok, c.Status));
        Assert.Contains("Écran 2", checks[1].Title);
    }

    [Fact]
    public void Ecran_sans_nom_windows_donne_comment_faire_et_pas_corriger()
    {
        var c = Assert.Single(BilanAnalyzer.RefreshRate([new DisplayData("Écran", 1920, 1080, 60, 165)]));
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Null(c.Fix);
        Assert.Equal(HowToTarget.WindowsSettings, c.HowTo!.Target);
    }

    [Fact]
    public void Ecran_a_frequence_illisible_est_non_verifiable()
    {
        var c = Assert.Single(BilanAnalyzer.RefreshRate([new DisplayData("Écran", 1920, 1080, 0, 0)]));
        Assert.Equal(BilanStatus.Unknown, c.Status);
    }

    // ---------- 2. RAM ----------

    private static RamData Ram(int rated, int configured, int type = 34, string part = "") =>
        new([new RamModule(16 * Gb, rated, configured, type, "DIMM A2", "BANK 0", part), new RamModule(16 * Gb, rated, configured, type, "DIMM B2", "BANK 1", part)], 32 * Gb, 20 * Gb);

    [Fact]
    public void Ram_sous_sa_vitesse_prevue_renvoie_vers_le_bios()
    {
        var c = BilanAnalyzer.RamSpeed(Ram(6000, 4800), null, isLaptop: false);
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Contains("prévue pour 6000", c.Value);
        Assert.Contains("sans doute", c.Explanation);
        Assert.Null(c.Fix); // impossible depuis Windows
        Assert.Equal(HowToTarget.Bios, c.HowTo!.Target);
        Assert.Equal(Unpark.Core.Power.BiosRestart.ButtonText, c.HowTo.ButtonText);
    }

    [Fact]
    public void Ram_a_la_vitesse_xmp_est_ok()
    {
        var c = BilanAnalyzer.RamSpeed(Ram(6000, 6000), null, isLaptop: false);
        Assert.Equal(BilanStatus.Ok, c.Status);
    }

    [Fact]
    public void Ram_sur_portable_est_une_info_sans_bios()
    {
        var c = BilanAnalyzer.RamSpeed(Ram(4800, 4800), null, isLaptop: true);
        Assert.Equal(BilanStatus.Info, c.Status);
        Assert.Null(c.HowTo);
    }

    [Fact]
    public void Ram_sans_vitesse_ou_sans_type_est_non_verifiable()
    {
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.RamSpeed(Ram(0, 0), null, false).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.RamSpeed(Ram(3200, 3200, type: 0), null, false).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.RamSpeed(new RamData([], 0, 0), null, false).Status);
    }

    // ---------- 3. Pilote graphique ----------

    private static GpuData Gpu(string name, DateTime? date) => new(name, "32.0.15.6636", date, null, false);

    [Fact]
    public void Pilote_de_plus_de_12_mois_sur_pc_fixe_donne_le_lien_officiel()
    {
        Assert.Equal(BilanStatus.Ok, Assert.Single(BilanAnalyzer.Drivers([Gpu("NVIDIA GeForce RTX 4070", Now.AddMonths(-8))], isLaptop: false, Now)).Status);
        var c = Assert.Single(BilanAnalyzer.Drivers([Gpu("NVIDIA GeForce RTX 4070", Now.AddMonths(-14))], isLaptop: false, Now));
        Assert.Equal(BilanStatus.Warn, c.Status);
        var link = Assert.Single(c.Links);
        Assert.Equal(BilanLinkKind.WebPage, link.Kind);
        Assert.Equal(DriverPages.Nvidia, link.Uri);
        Assert.Null(c.NotifyKey); // alerte seulement au-delà de 2 ans
        Assert.Equal("pilote-graphique", Assert.Single(BilanAnalyzer.Drivers([Gpu("NVIDIA GeForce RTX 4070", Now.AddMonths(-30))], false, Now)).NotifyKey);
    }

    [Fact]
    public void Pilote_de_plus_de_12_mois_sur_portable_conseille_le_fabricant_du_PC()
    {
        var c = Assert.Single(BilanAnalyzer.Drivers([Gpu("NVIDIA GeForce RTX 4060 Laptop GPU", Now.AddMonths(-14))], isLaptop: true, Now));
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Contains(DriverChecks.LaptopAdvice, c.Explanation);
    }

    [Fact]
    public void Pilote_recent_est_ok_et_date_illisible_non_verifiable()
    {
        Assert.Equal(BilanStatus.Ok, Assert.Single(BilanAnalyzer.Drivers([Gpu("AMD Radeon RX 7800 XT", Now.AddMonths(-2))], false, Now)).Status);
        Assert.Equal(BilanStatus.Unknown, Assert.Single(BilanAnalyzer.Drivers([Gpu("AMD Radeon RX 7800 XT", null)], false, Now)).Status);
    }

    [Fact]
    public void Pilote_de_base_de_windows_seul_est_a_regarder()
    {
        var c = Assert.Single(BilanAnalyzer.Drivers([Gpu("Microsoft Basic Display Adapter", Now.AddYears(-5))], false, Now));
        Assert.Equal(BilanStatus.Bad, c.Status); // v1.8.0 : ❌
        Assert.Equal(DriverChecks.BaseDriverText, c.Value);
    }

    // ---------- 4. Emplacement des jeux ----------

    private static readonly DiskData Ssd = new("Samsung 990", "SSD NVMe", "Healthy", ["C:"]);
    private static readonly DiskData Hdd = new("WD Blue", "HDD (disque dur)", "Healthy", ["D:"]);

    [Fact]
    public void Bibliotheque_sur_disque_dur_est_signalee()
    {
        var c = BilanAnalyzer.GamesOnHdd([new GameFolder("Steam", @"C:\Program Files (x86)\Steam"), new GameFolder("Steam", @"D:\SteamLibrary")], [Ssd, Hdd]);
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Contains(@"Steam (D:\SteamLibrary)", c.Value);
        Assert.DoesNotContain(@"C:\", c.Value);
        Assert.Contains("Steam : Paramètres → Stockage", c.HowTo!.Steps);
    }

    [Fact]
    public void Jeux_tous_sur_ssd_ok_type_inconnu_non_verifiable_aucune_bibliotheque_info()
    {
        Assert.Equal(BilanStatus.Ok, BilanAnalyzer.GamesOnHdd([new GameFolder("Riot Games", @"C:\Riot Games\VALORANT")], [Ssd]).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.GamesOnHdd([new GameFolder("Epic Games", @"E:\Epic")], [Ssd]).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.GamesOnHdd([new GameFolder("Epic Games", @"C:\Epic")], null).Status);
        Assert.Equal(BilanStatus.Info, BilanAnalyzer.GamesOnHdd([], [Ssd]).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.GamesOnHdd(null, [Ssd]).Status);
    }

    [Fact]
    public void Sans_ssd_le_conseil_est_d_en_ajouter_un()
    {
        var c = BilanAnalyzer.GamesOnHdd([new GameFolder("Battle.net", @"D:\Battle.net")], [Hdd]);
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Contains("pas de SSD", c.HowTo!.Steps);
    }

    // ---------- 5. Espace libre ----------

    [Theory]
    [InlineData(14, BilanStatus.Warn)]
    [InlineData(15, BilanStatus.Ok)]
    [InlineData(40, BilanStatus.Ok)]
    public void Espace_libre_seuil_de_15_pourcent_sur_le_disque_systeme(int freePercent, BilanStatus expected)
    {
        var volumes = new[] { new VolumeData("C:", 100 * Gb, freePercent * Gb), new VolumeData("D:", 100 * Gb, 1 * Gb) };
        var c = BilanAnalyzer.FreeSpace(volumes, "C:");
        Assert.Equal(expected, c.Status);
        Assert.Contains("(C:)", c.Title);
        if (expected == BilanStatus.Warn) { Assert.Equal(HowToTarget.WindowsSettings, c.HowTo!.Target); Assert.Equal("ms-settings:storagesense", c.HowTo.Uri); }
    }

    [Fact]
    public void Espace_libre_illisible_est_non_verifiable()
    {
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.FreeSpace(null, "C:").Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.FreeSpace([new VolumeData("D:", 100 * Gb, 50 * Gb)], "C:").Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.FreeSpace([new VolumeData("C:", 0, 0)], "C:").Status);
    }

    // ---------- 6. Applis au démarrage ----------

    [Fact]
    public void Applis_lourdes_connues_sont_signalees()
    {
        var apps = new[]
        {
            new BilanStartupApp("com.squirrel.Teams.Teams", @"C:\Users\a\AppData\Local\Microsoft\Teams\Update.exe --processStart Teams.exe"),
            new BilanStartupApp("Spotify", @"C:\Users\a\AppData\Roaming\Spotify\Spotify.exe /background"),
            new BilanStartupApp("Adobe Creative Cloud", @"C:\Program Files\Adobe\Adobe Creative Cloud\ACC\Creative Cloud.exe"),
        };
        var c = BilanAnalyzer.Startup(apps);
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Equal("Microsoft Teams, Spotify, Adobe", c.Value);
        Assert.Equal(HowToTarget.WindowsSettings, c.HowTo!.Target); Assert.Equal("ms-settings:startupapps", c.HowTo.Uri);
    }

    [Fact]
    public void Lanceurs_de_jeux_et_discord_ne_sont_jamais_signales()
    {
        var apps = new[]
        {
            new BilanStartupApp("Steam", @"""C:\Program Files (x86)\Steam\steam.exe"" -silent"),
            new BilanStartupApp("Discord", @"C:\Users\a\AppData\Local\Discord\Update.exe --processStart Discord.exe"),
            new BilanStartupApp("Battle.net", @"C:\Program Files (x86)\Battle.net\Battle.net Launcher.exe --autostarted"),
            new BilanStartupApp("EADM", @"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EALauncher.exe"),
            new BilanStartupApp("EpicGamesLauncher", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe -silent"),
            new BilanStartupApp("RiotClient", @"C:\Riot Games\Riot Client\RiotClientServices.exe"),
        };
        var c = BilanAnalyzer.Startup(apps);
        Assert.Equal(BilanStatus.Ok, c.Status);
        Assert.Contains("6 activée(s)", c.Value);
        Assert.All(apps, a => Assert.True(HeavyStartupApps.IsGamerApp(a), a.Name));
    }

    [Fact]
    public void Logiciels_rgb_et_peripheriques_ne_sont_jamais_signales()
    {
        Assert.Empty(HeavyStartupApps.Find([new BilanStartupApp("Razer Synapse", @"C:\Program Files\Razer\Synapse3\Razer Synapse 3.exe")]));
        Assert.Empty(HeavyStartupApps.Find([new BilanStartupApp("LGHUB", @"C:\Program Files\LGHUB\lghub.exe")]));
    }

    [Fact]
    public void Applis_au_demarrage_illisibles_non_verifiable()
    {
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.Startup(null).Status);
    }

    // ---------- 7. Mode Jeu, HAGS, VRR ----------

    [Fact]
    public void Mode_jeu_desactive_propose_corriger_avec_le_reglage_annulable()
    {
        var c = BilanAnalyzer.GameMode(false);
        Assert.Equal(BilanStatus.Warn, c.Status);
        Assert.Equal(GamingSettings.GameModeId, Assert.IsType<SettingFix>(c.Fix).SettingId);
        Assert.Equal(BilanStatus.Ok, BilanAnalyzer.GameMode(true).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.GameMode(null).Status);
    }

    [Fact]
    public void Hags_desactivee_a_regarder_seulement_avec_une_rtx_40_ou_50()
    {
        var rtx = new[] { Gpu("NVIDIA GeForce RTX 4070 SUPER", Now) };
        var gtx = new[] { Gpu("NVIDIA GeForce GTX 1660", Now) };
        var warn = BilanAnalyzer.Hags(HagsState.Off, rtx);
        Assert.Equal(BilanStatus.Warn, warn.Status);
        var fix = Assert.IsType<SettingFix>(warn.Fix);
        Assert.Equal(GamingSettings.HagsId, fix.SettingId);
        Assert.True(fix.RequiresRestart);

        Assert.Equal(BilanStatus.Info, BilanAnalyzer.Hags(HagsState.NotSet, rtx).Status);
        Assert.NotNull(BilanAnalyzer.Hags(HagsState.NotSet, rtx).Fix);
        var other = BilanAnalyzer.Hags(HagsState.Off, gtx);
        Assert.Equal(BilanStatus.Info, other.Status);
        Assert.Null(other.Fix); // effet quasi nul : rien à pousser
        Assert.Equal(BilanStatus.Ok, BilanAnalyzer.Hags(HagsState.On, gtx).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.Hags(null, gtx).Status);
    }

    [Fact]
    public void Vrr_desactivee_est_une_info_sans_corriger()
    {
        var c = BilanAnalyzer.Vrr(false);
        Assert.Equal(BilanStatus.Info, c.Status);
        Assert.Null(c.Fix);
        Assert.Equal("ms-settings:display-advancedgraphics", c.HowTo!.Uri);
        Assert.Equal(BilanStatus.Ok, BilanAnalyzer.Vrr(true).Status);
        Assert.Equal(BilanStatus.Unknown, BilanAnalyzer.Vrr(null).Status);
    }

    // ---------- Lecture : parallèle, limite de temps, erreurs ----------

    private sealed class FakeSource : IBilanSource
    {
        public TimeSpan SlowDisks = TimeSpan.Zero;
        public bool BrokenRam;
        public int Calls;
        public IReadOnlyList<DisplayData> Displays() { Interlocked.Increment(ref Calls); return [new DisplayData("Écran", 1920, 1080, 60, 144, @"\\.\DISPLAY1")]; }
        public RamData Ram() => BrokenRam ? throw new InvalidOperationException("WMI") : BilanTests.Ram(6000, 6000);
        public BoardData Board() => new("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A", "ASUS", "System", "AuthenticAMD", "AMD Ryzen 7 7800X3D");
        public IReadOnlyList<GpuData> Gpus() => [Gpu("NVIDIA GeForce RTX 4070", Now.AddMonths(-1))];
        public IReadOnlyList<DiskData> Disks() { if (SlowDisks > TimeSpan.Zero) Thread.Sleep(SlowDisks); return [Ssd]; }
        public IReadOnlyList<VolumeData> Volumes() => [new VolumeData("C:", 100 * Gb, 50 * Gb)];
        public string SystemDrive() => "C:";
        public IReadOnlyList<GameFolder> Games() => [new GameFolder("Steam", @"C:\Steam")];
        public bool IsLaptop() => false;
        public IReadOnlyList<BilanStartupApp> Startup() => [];
        public bool GameMode() => true;
        public HagsState Hags() => HagsState.On;
        public bool VariableRefreshRate() => true;
        public BiosData Bios() => new("3024", Now.AddMonths(-3), "American Megatrends Inc.");
        public IReadOnlyList<DeviceDriver> SystemDrivers() =>
            [new DeviceDriver("AMD SMBus", "5.12.0.38", Now.AddMonths(-2), "Advanced Micro Devices, Inc.", @"PCI\VEN_1022&DEV_790B")];
        public IReadOnlyList<Unpark.Core.Network.NetAdapterInfo> NetworkAdapters() => [];
        public Unpark.Core.Hardware.AmdChipsetData AmdChipsetPackage() => new(true, "6.10.17.152", false);
    }

    [Fact]
    public async Task Lecture_complete_donne_le_bon_bilan()
    {
        var data = await BilanScanner.ScanAsync(new FakeSource());
        var checks = BilanAnalyzer.Analyze(data, Now);
        Assert.Equal("1 point à regarder", BilanAnalyzer.Summary(checks)); // l'écran à 60 Hz
        Assert.Null(BilanAnalyzer.UnknownSummary(checks));
    }

    [Fact]
    public async Task Lecture_trop_longue_ou_en_erreur_donne_non_verifiable_sans_bloquer_le_reste()
    {
        var log = new SafeLog();
        var source = new FakeSource { SlowDisks = TimeSpan.FromSeconds(3), BrokenRam = true };
        var watch = Stopwatch.StartNew();
        var data = await BilanScanner.ScanAsync(source, log, timeout: TimeSpan.FromMilliseconds(300));
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed}");
        Assert.Null(data.Disks);
        Assert.Null(data.Ram);
        Assert.NotNull(data.Displays);
        var checks = BilanAnalyzer.Analyze(data, Now);
        Assert.Equal(BilanStatus.Unknown, checks.Single(c => c.Title == BilanAnalyzer.RamTitle).Status);
        Assert.Equal(BilanStatus.Unknown, checks.Single(c => c.Title == BilanAnalyzer.GamesTitle).Status);
        Assert.Contains(log.Lines, l => l.Contains("disques") && l.Contains("trop longue"));
        Assert.Contains(log.Lines, l => l.Contains("RAM") && l.Contains("impossible"));
    }

    [Fact]
    public void Limite_de_temps_sous_les_10_secondes()
    {
        Assert.True(BilanScanner.ReadTimeout < TimeSpan.FromSeconds(10));
    }

    // ---------- Lecture seule ----------

    /// <summary>Le Bilan ne fait que lire : aucun appel qui écrit dans le registre, lance un programme ou contacte le réseau.</summary>
    [Fact]
    public void Le_code_du_bilan_ne_fait_que_lire() => CheckReadOnly();

    private static void CheckReadOnly([CallerFilePath] string file = "")
    {
        var dir = Path.Combine(Path.GetDirectoryName(file)!, "..", "Unpark.Core", "Bilan");
        var code = string.Join("\n", Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText));
        foreach (var forbidden in new[] { ".Set(", ".Delete", "Process.Start", "HttpClient", "Ping(", "ReadGpus()", "MeasureNetwork", "Commands.", "ICommandRunner", "OpenProcess" })
            Assert.DoesNotContain(forbidden, code);
    }

    /// <summary>Journal sûr quand les lectures écrivent en même temps.</summary>
    private sealed class SafeLog : IActionLog
    {
        public ConcurrentQueue<string> Lines { get; } = new();
        public void Info(string message) => Lines.Enqueue("INFO " + message);
        public void Warn(string message) => Lines.Enqueue("WARN " + message);
        public void Error(string message, Exception? exception = null) => Lines.Enqueue("ERROR " + message);
    }
}
