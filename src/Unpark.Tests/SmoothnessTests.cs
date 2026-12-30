using System.Text.RegularExpressions;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>Fausse Recherche Windows : dossiers indexés en mémoire, règles d'exclusion notées.</summary>
public sealed class FakeSearchIndex : ISearchIndexApi
{
    public HashSet<string> Indexed { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Excluded { get; } = [];
    public bool Down { get; set; }

    public bool? IsIndexed(string folder) => Down ? null : Indexed.Contains(folder);
    public void Exclude(string folder) { Excluded.Add(folder); Indexed.Remove(folder); }
    public void RemoveExclusion(string folder) { Excluded.Remove(folder); Indexed.Add(folder); }
}

/// <summary>v1.2.0 : fluidité en jeu (Diagnostic et Gaming).</summary>
public class SmoothnessTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public SmoothnessTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);

    private static WindowsData Win(int build = 22631) =>
        new("Équilibré", true, null, null, 3, 2, [], false, 0, WindowsBuild: build);

    // ---------- Bibliothèques de jeux ----------

    [Fact]
    public void Bibliotheques_Riot_editeurs_et_doublons()
    {
        var riot = GameLibraries.ParseRiotInstalls("""{"associated_client":{"C:/Riot Games/VALORANT/live/":"C:/Riot Games/Riot Client/RiotClientServices.exe","D:/Riot Games/League of Legends/":"x"},"rc_default":"y"}""");
        Assert.Equal([@"C:\Riot Games\VALORANT\live", @"D:\Riot Games\League of Legends"], riot);
        Assert.Empty(GameLibraries.ParseRiotInstalls("pas du JSON"));
        Assert.Equal("Battle.net", GameLibraries.LauncherForPublisher("Blizzard Entertainment"));
        Assert.Equal("EA app", GameLibraries.LauncherForPublisher("Electronic Arts"));
        Assert.Equal("Ubisoft Connect", GameLibraries.LauncherForPublisher("Ubisoft"));
        Assert.Equal("Riot Games", GameLibraries.LauncherForPublisher("Riot Games, Inc"));
        Assert.Null(GameLibraries.LauncherForPublisher("Microsoft Corporation"));
        var unique = GameLibraries.Deduplicate([
            new("Riot Games", @"C:\Riot Games\VALORANT\live"), new("Riot Games", @"C:\Riot Games\VALORANT"),
            new("Steam", @"D:\SteamLibrary"), new("Steam", @"d:\steamlibrary\")]);
        Assert.Equal([@"C:\Riot Games\VALORANT", @"D:\SteamLibrary"], unique.Select(g => g.Path).Order());
    }

    [Fact]
    public void Jeux_Riot_ou_Xbox_sur_disque_dur_signales()
    {
        var disks = new[] { new DiskData("WD Blue", "HDD (disque dur)", "Healthy", ["D:"]), new DiskData("Samsung 980", "SSD NVMe", "Healthy", ["C:"]) };
        var checks = DiagnosticAnalyzer.Storage(disks, [], [new("Riot Games", @"D:\Riot Games\VALORANT"), new("Xbox", @"C:\XboxGames")]);
        var hdd = checks.Single(c => c.Title == "Jeux sur disque dur");
        Assert.Contains("Riot Games", hdd.Value);
        Assert.DoesNotContain("Xbox", hdd.Value);
    }

    // ---------- Lectures de Windows ----------

    [Fact]
    public void Etats_lus_dans_le_registre_avec_les_valeurs_par_defaut_de_Windows()
    {
        Assert.False(GamingState.WindowedOptimizations(_reg, 22631));
        Assert.Null(GamingState.WindowedOptimizations(_reg, 19045)); // Windows 10 : n'existe pas
        Assert.False(GamingState.VariableRefreshRate(_reg));
        Assert.True(GamingState.GameBarCaptures(_reg));
        Assert.False(GamingState.GameBarBackgroundRecording(_reg));
        Assert.True(GamingState.MouseAcceleration(_reg));

        _reg.Set(WindowedGamesSetting.ValuePath, RegValue.String("VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;"));
        _reg.Set(GamingState.HistoricalCaptureEnabled, RegValue.DWord(1));
        _reg.Set(GamingState.MouseSpeed, RegValue.String("0"));
        Assert.True(GamingState.WindowedOptimizations(_reg, 22631));
        Assert.True(GamingState.VariableRefreshRate(_reg));
        Assert.True(GamingState.GameBarBackgroundRecording(_reg));
        Assert.False(GamingState.MouseAcceleration(_reg));
        _reg.Set(GamingState.AppCaptureEnabled, RegValue.DWord(0)); // captures coupées (réglage Unpark)
        Assert.False(GamingState.GameBarCaptures(_reg));
        Assert.False(GamingState.GameBarBackgroundRecording(_reg));
    }

    [Fact]
    public void Carte_graphique_choisie_pour_les_jeux_seulement()
    {
        const string key = @"Software\Microsoft\DirectX\UserGpuPreferences";
        _reg.Set(new RegPath(RegHive.CurrentUser, key, @"D:\SteamLibrary\steamapps\common\Game\game.exe"), RegValue.String("GpuPreference=1;"));
        _reg.Set(new RegPath(RegHive.CurrentUser, key, @"C:\Riot Games\VALORANT\live\VALORANT.exe"), RegValue.String("SwapEffectUpgradeEnable=1;GpuPreference=2;"));
        _reg.Set(new RegPath(RegHive.CurrentUser, key, @"C:\Program Files\App\app.exe"), RegValue.String("GpuPreference=1;")); // pas un jeu
        var prefs = GamingState.GameGpuPreferences(_reg, [@"D:\SteamLibrary", @"C:\Riot Games\VALORANT"]);
        Assert.Equal([("game.exe", 1), ("VALORANT.exe", 2)], prefs.Select(p => (p.Exe, p.Preference)).OrderBy(p => p.Preference));

        var gpus = new[] { new GpuData("Intel(R) UHD Graphics", "1", null, null, false), new GpuData("NVIDIA GeForce RTX 4060 Laptop GPU", "1", null, null, false) };
        var laptop = new WindowsData("Équilibré", true, null, null, 3, 2, [], true, 1, GameGpuPreferences: prefs);
        var check = DiagnosticAnalyzer.Gpus(gpus, laptop, DateTime.Now).Single(c => c.Title.StartsWith("Carte utilisée"));
        Assert.Equal(DiagStatus.Orange, check.Status);
        Assert.Contains("game.exe", check.Value);
        Assert.Equal(DiagFix.GraphicsSettings, check.Fix);
        var ok = DiagnosticAnalyzer.Gpus(gpus, laptop with { GameGpuPreferences = [new("VALORANT.exe", 2)] }, DateTime.Now).Single(c => c.Title.StartsWith("Carte utilisée"));
        Assert.Equal(DiagStatus.Green, ok.Status);
    }

    [Fact]
    public void Overlays_reconnus_par_leur_nom_jamais_les_anti_triche()
    {
        var apps = BackgroundApps.Identify(["explorer", "Discord", "obs64", "wallpaper64", "vgc", "EasyAntiCheat", "iCUE", "Discord"]);
        Assert.Equal(["Discord", "OBS Studio", "Wallpaper Engine", "Corsair iCUE"], apps.Select(a => a.Label));
        Assert.Empty(BackgroundApps.Identify(["vgc", "vgtray", "FACEIT", "BEService"]));
    }

    // ---------- Diagnostic ----------

    [Fact]
    public void Diagnostic_ecran_VRR_et_limiteur_de_FPS()
    {
        var checks = DiagnosticAnalyzer.DisplayGaming([new DisplayData("Écran", 1920, 1080, 144, 144)], Win() with { VariableRefreshRate = false });
        var vrr = checks.Single(c => c.Title.StartsWith("Fréquence d'actualisation variable"));
        Assert.Equal(DiagStatus.Info, vrr.Status);
        Assert.Equal(DiagFix.GraphicsSettings, vrr.Fix);
        var limiter = checks.Single(c => c.Title == "Limiteur de FPS (conseil)");
        Assert.Equal("Au choix : illimité, ou 141 FPS avec G-Sync / FreeSync", limiter.Value);
        Assert.Contains("Illimité : la latence la plus basse", limiter.Explanation); // rien d'imposé : les deux options
        Assert.Contains("Reflex", limiter.Explanation);
        Assert.Contains("seulement si tu utilises G-Sync / FreeSync", limiter.Explanation);
        Assert.Contains("ou si tu as des saccades", limiter.Explanation);
        Assert.Equal(DiagStatus.Green, DiagnosticAnalyzer.DisplayGaming([], Win() with { VariableRefreshRate = true }).Single().Status);
    }

    [Fact]
    public void Diagnostic_cache_de_shaders()
    {
        var gb = 1024L * 1024 * 1024;
        var nv = DiagnosticAnalyzer.ShaderCache(new ShaderCacheData("NVIDIA", 3 * gb, "C:", 200 * gb)).Single();
        Assert.Equal("Cache de shaders NVIDIA", nv.Title);
        Assert.Equal("3 Go utilisés sur C: (200 Go libres)", nv.Value);
        Assert.Contains("10 Go", nv.Explanation);
        Assert.Contains("peu de place", DiagnosticAnalyzer.ShaderCache(new ShaderCacheData("NVIDIA", gb, "C:", 5 * gb)).Single().Explanation);
        Assert.Contains("Optimisé AMD", DiagnosticAnalyzer.ShaderCache(new ShaderCacheData("AMD", gb, "C:", null)).Single().Explanation);
        Assert.Empty(DiagnosticAnalyzer.ShaderCache(null));
    }

    [Fact]
    public void Diagnostic_Windows_jeux_en_fenetre_Game_Bar_souris_notifications_overlays_indexation()
    {
        var w = Win() with
        {
            WindowedOptimizations = false, GameBarCaptures = true, GameBarBackgroundRecording = true, MouseAcceleration = true,
            BackgroundApps = [new("Discord", "overlay")], IndexedGameFolders = [@"D:\SteamLibrary"],
        };
        var checks = DiagnosticAnalyzer.GamingWindows(w);
        DiagCheck Row(string t) => checks.Single(c => c.Title == t);
        Assert.Equal((DiagStatus.Orange, DiagFix.Gaming), (Row("Optimisations pour les jeux en fenêtré").Status, Row("Optimisations pour les jeux en fenêtré").Fix));
        Assert.Equal((DiagStatus.Orange, DiagFix.Gaming), (Row("Captures de la Xbox Game Bar").Status, Row("Captures de la Xbox Game Bar").Fix));
        Assert.Equal(DiagFix.Gaming, Row("Accélération de la souris").Fix);
        Assert.Equal(DiagFix.NotificationSettings, Row("Ne pas déranger pendant les jeux").Fix);
        Assert.Equal("Discord", Row("Overlays et programmes en fond").Value);
        Assert.Equal(DiagFix.None, Row("Indexation des dossiers de jeux").Fix); // v1.7.0 : réglage retiré, rien à corriger

        var clean = DiagnosticAnalyzer.GamingWindows(Win(19045) with
        {
            GameBarCaptures = false, GameBarBackgroundRecording = false, MouseAcceleration = false, BackgroundApps = [], IndexedGameFolders = [],
        });
        Assert.All(clean.Where(c => c.Title != DiagnosticAnalyzer.MousePollingTitle), c => Assert.Equal(DiagStatus.Green, c.Status)); // souris : test à la demande
        Assert.DoesNotContain(clean, c => c.Title.StartsWith("Ne pas déranger") || c.Title.StartsWith("Optimisations")); // Windows 10
        Assert.Empty(DiagnosticAnalyzer.GamingWindows(null));
    }

    [Fact]
    public void Ancien_diagnostic_relu_sans_les_nouvelles_donnees()
    {
        var data = new DiagnosticData(DateTime.Now, "Windows 11", null, [new DisplayData("x", 1920, 1080, 144, 144)], [], null, [], [], [], Win(), null);
        var sections = DiagnosticAnalyzer.Analyze(data);
        Assert.Contains(sections.Single(s => s.Title == "Écran").Checks, c => c.Title == "Limiteur de FPS (conseil)");
        Assert.DoesNotContain(sections.SelectMany(s => s.Checks), c => c.Title.StartsWith("Cache de shaders"));
    }

    // ---------- Réglage d'indexation ----------

    [Fact]
    public void Indexation_des_jeux_exclue_puis_remise_et_proposee_seulement_si_utile()
    {
        var index = new FakeSearchIndex();
        var folders = new List<string> { @"D:\SteamLibrary", @"C:\XboxGames" };
        var setting = new GameFoldersIndexingSetting(Ctx, index, () => folders);
        Assert.NotNull(setting.UnavailableReason()); // rien d'indexé : pas proposé
        Assert.True(setting.IsApplied());

        index.Indexed.Add(@"D:\SteamLibrary");
        Assert.Null(setting.UnavailableReason());
        Assert.False(setting.IsApplied());
        setting.Apply();
        Assert.Equal([@"D:\SteamLibrary"], index.Excluded); // seulement le dossier réellement indexé
        Assert.True(setting.IsApplied());
        Assert.Null(setting.UnavailableReason()); // sauvegarde présente : annulable

        new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow).RevertAll();
        Assert.Empty(index.Excluded);
        Assert.Contains(@"D:\SteamLibrary", index.Indexed);
        Assert.Null(_backup.Get(setting.Id));

        index.Down = true; // service de recherche arrêté
        Assert.NotNull(setting.UnavailableReason());
        Assert.Empty(_reg.Values); // jamais d'écriture dans le registre
    }

    [Fact]
    public void Adresse_des_dossiers_pour_l_indexeur()
    {
        Assert.Equal(@"file:///D:\SteamLibrary\", WindowsSearchIndexApi.Url(@"D:\SteamLibrary"));
        Assert.Equal(@"file:///C:\XboxGames\", WindowsSearchIndexApi.Url(@"C:/XboxGames/"));
    }

    // ---------- Garde-fous ----------

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    [Fact]
    public void Pas_de_placebo_ni_de_priorite_forcee_ni_de_resolution_du_minuteur()
    {
        var code = Directory.EnumerateFiles(Path.Combine(Src(), "Unpark.Core"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Src(), "Unpark"), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText).ToList();
        Assert.DoesNotContain(code, c => Regex.IsMatch(c, @"NtSetTimerResolution|timeBeginPeriod|PriorityClass\s*=|\.PriorityBoostEnabled\s*=|IFEO"));
        // Image File Execution Options : seulement lu par Réparer Windows quand chkdsk refuse de démarrer (lecture seule, vérifié par
        // V171RepairTests.Lancement_refuse_reessaye_une_fois_puis_releve_en_lecture_seule), jamais écrit nulle part.
        var withIfeo = Directory.EnumerateFiles(Path.Combine(Src(), "Unpark.Core"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Src(), "Unpark"), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && File.ReadAllText(f).Contains("Image File Execution Options"))
            .Select(Path.GetFileName).ToList();
        Assert.Equal(["ConsoleProcessRunner.cs"], withIfeo);
    }

    [Fact]
    public void Overlays_lus_sans_ouvrir_de_processus()
    {
        var diag = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "WindowsDiagnostics.cs"));
        var part = diag[diag.IndexOf("// Overlays et programmes lourds", StringComparison.Ordinal)..];
        part = part[..part.IndexOf("return new WindowsData", StringComparison.Ordinal)];
        Assert.Contains("p.ProcessName", part);
        Assert.DoesNotMatch(@"MainModule|Modules|\.Handle|OpenProcess|TotalProcessorTime", part);
    }

    [Fact]
    public void Reglage_d_indexation_retire_mais_toujours_dans_Tout_annuler()
    {
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Matches(@"Gaming = \[[^\]]*gameFolders[^\]]*\]", services);
        // v1.7.0 : effet faible, plus proposé ; gardé dans le moteur pour « Tout annuler ».
        Assert.Null(Unpark.Core.Modes.SettingCatalog.Describe(new CatalogStub(GameFoldersIndexingSetting.SettingId), "power.unpark", false));
        Assert.False(Classify(GamingSettings.MouseId).Recommended); // souris optionnelle
        Assert.Equal("gaming.searchindex", GameFoldersIndexingSetting.SettingId); // clé de sauvegarde : ne jamais la renommer
    }

    private static Unpark.Core.Modes.CatalogEntry Classify(string id, bool hags = false) =>
        Unpark.Core.Modes.SettingCatalog.Describe(new CatalogStub(id), "power.unpark", hags)!;

    private sealed class CatalogStub(string id) : Unpark.Core.Settings.ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => "";
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }
}
