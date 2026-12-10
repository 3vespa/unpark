using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Diagnostics.Advanced;
using Unpark.Core.Gaming;
using Unpark.Core.Hardware;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>
/// Prochaine version : latence DPC/ISR (diagnostic avancé), taux d'interrogation de la souris, pilote chipset AMD (X3D à deux CCD),
/// optimisations pour les jeux en fenêtré coupées explicitement. La fréquence de l'écran existait déjà (DisplayTests).
/// </summary>
public sealed class V146DiagnosticTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public V146DiagnosticTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);

    // ---------- Pilote chipset AMD ----------

    private static BoardData Board(string cpu) => new("ASUSTeK", "ROG STRIX B650E-F", "", "", "AuthenticAMD", cpu);
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    [Fact]
    public void Chipset_AMD_lu_dans_les_programmes_installes_et_les_services()
    {
        Assert.Equal(new AmdChipsetData(false, null, false), AmdChipset.Read(_reg));
        _reg.Set(new RegPath(RegHive.LocalMachine, $@"{Uninstall}\{{1234}}", "DisplayName"), RegValue.String("AMD Chipset Software"));
        _reg.Set(new RegPath(RegHive.LocalMachine, $@"{Uninstall}\{{1234}}", "DisplayVersion"), RegValue.String("7.01.08.129"));
        _reg.Set(new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\amd3dvcache", "Start"), RegValue.DWord(3));
        Assert.Equal(new AmdChipsetData(true, "7.01.08.129", true), AmdChipset.Read(_reg));
    }

    [Fact]
    public void X3D_a_deux_CCD_sans_pilote_3D_V_Cache_en_rouge_et_seulement_sur_Ryzen_de_bureau()
    {
        var dual = DiagnosticAnalyzer.AmdChipsetCheck(Board("AMD Ryzen 9 7950X3D 16-Core Processor"), new(true, "5.08", false), false).Single();
        Assert.Equal((DiagStatus.Red, "Pilote 3D V-Cache absent (5.08)"), (dual.Status, dual.Value));
        Assert.Contains("Mode Jeu", dual.Explanation);
        Assert.IsType<DriverPageAction>(dual.Action);

        var none = DiagnosticAnalyzer.AmdChipsetCheck(Board("AMD Ryzen 7 7800X3D 8-Core Processor"), new(false, null, false), false).Single();
        Assert.Equal(DiagStatus.Orange, none.Status); // un seul CCD : orange, pas rouge
        Assert.Equal(DiagStatus.Green, DiagnosticAnalyzer.AmdChipsetCheck(Board("AMD Ryzen 9 9950X3D 16-Core Processor"), new(true, null, true), false).Single().Status);

        Assert.Empty(DiagnosticAnalyzer.AmdChipsetCheck(Board("Intel(R) Core(TM) i5-12400F"), new(false, null, false), false));
        Assert.Empty(DiagnosticAnalyzer.AmdChipsetCheck(Board("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics"), new(false, null, false), false));
        Assert.Empty(DiagnosticAnalyzer.AmdChipsetCheck(Board("AMD Ryzen 5 5600X 6-Core Processor"), new(false, null, false), isLaptop: true));
        Assert.True(AmdChipset.IsDesktopRyzen("AMD Ryzen 5 5600G with Radeon Graphics"));
        Assert.False(AmdChipset.IsDualCcdX3D("AMD Ryzen 7 9800X3D 8-Core Processor"));
    }

    // ---------- Souris ----------

    private static long[] Reports(int hz, double seconds, long freq = 10_000_000, double pauseEvery = 0)
    {
        var list = new List<long>();
        long t = 0;
        var step = freq / hz;
        for (var i = 0; i < hz * seconds; i++)
        {
            t += step + (i % 3 == 0 ? step / 10 : -step / 20); // gigue de traitement des messages
            if (pauseEvery > 0 && i > 0 && i % (int)(hz * pauseEvery) == 0) t += freq / 5; // la souris s'arrête 200 ms
            list.Add(t);
        }
        return [.. list];
    }

    [Fact]
    public void Taux_de_la_souris_arrondi_et_info_sous_500_Hz()
    {
        Assert.Equal(1000, MousePolling.Estimate(Reports(1000, 3, pauseEvery: 0.5), 10_000_000).Hz); // pauses ignorées
        Assert.Equal(125, MousePolling.Estimate(Reports(125, 3), 10_000_000).Hz);
        Assert.Equal(8000, MousePolling.Estimate(Reports(8000, 3), 10_000_000).Hz);
        Assert.Null(MousePolling.Estimate(Reports(1000, 0.05), 10_000_000).Hz); // trop peu de mouvements

        Assert.Equal(DiagStatus.Info, DiagnosticAnalyzer.MousePolling(new MousePollingResult(125, 375, 124.6)).Status);
        Assert.Equal(DiagStatus.Green, DiagnosticAnalyzer.MousePolling(new MousePollingResult(1000, 3000, 998)).Status);
        Assert.IsType<MousePollingTestAction>(DiagnosticAnalyzer.MousePollingPending().Action);
        var w = new WindowsData("Équilibré", true, null, null, 0, null, [], false, 0, MouseAcceleration: false);
        Assert.Contains(DiagnosticAnalyzer.GamingWindows(w), c => c.Title == DiagnosticAnalyzer.MousePollingTitle);
    }

    // ---------- Jeux en fenêtré ----------

    [Fact]
    public void Jeux_en_fenetre_coupes_explicitement_orange_avec_bouton_et_Tout_annuler()
    {
        var path = WindowedGamesSetting.ValuePath;
        _reg.Set(path, RegValue.String("VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;"));
        Assert.True(GamingState.WindowedOptimizationsForcedOff(_reg, 22631));
        Assert.False(GamingState.WindowedOptimizationsForcedOff(_reg, 19045)); // Windows 10 : n'existe pas

        var w = new WindowsData("Équilibré", true, null, null, 0, null, [], false, 0, WindowedOptimizations: false, WindowedOptimizationsForcedOff: true);
        var line = DiagnosticAnalyzer.GamingWindows(w).Single(c => c.Title == "Optimisations pour les jeux en fenêtré");
        Assert.Equal(DiagStatus.Orange, line.Status);
        Assert.Equal(WindowsDefaults.WindowedGamesId, Assert.IsType<RestoreDefaultAction>(line.Action).Id);
        // Absente (valeur de Windows) : pas de bouton « Remettre par défaut ».
        Assert.Null(DiagnosticAnalyzer.GamingWindows(w with { WindowedOptimizationsForcedOff = false })
            .Single(c => c.Title == "Optimisations pour les jeux en fenêtré").Action);

        var settings = WindowsDefaults.Create(Ctx, new FakeServiceConfig());
        var engine = new SettingsEngine(Ctx, settings, () => DateTime.UtcNow);
        Assert.True(engine.Apply(settings.Single(s => s.Id == WindowsDefaults.WindowedGamesId)).Success);
        Assert.Equal("VRROptimizeEnable=1;", _reg.Get(path)!.Text); // le choix VRR est gardé
        Assert.All(engine.RevertEachLine(Ctx.Backup), r => Assert.True(r.Success));
        Assert.Equal("VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;", _reg.Get(path)!.Text);
        Assert.DoesNotContain(WindowsDefaults.WindowedGamesId, WindowsDefaults.Changed(_reg)); // pas de ligne en double
    }

    // ---------- Latence DPC/ISR ----------

    private static readonly KernelModule[] Modules =
    [
        new(0xFFFFF80000100000, 0x100000, "ndis.sys"),
        new(0xFFFFF80001000000, 0x2000000, "nvlddmkm.sys"),
        new(0xFFFFF80004000000, 0x80000, "storport.sys"),
    ];

    [Fact]
    public void Latence_regroupee_par_pilote_avec_seuils_et_conseil()
    {
        var routines = new Dictionary<ulong, RoutineStats>();
        DpcLatency.Add(routines, 0xFFFFF80001234560, 2500, isr: false); // NVIDIA
        DpcLatency.Add(routines, 0xFFFFF80001234560, 80, isr: false);
        DpcLatency.Add(routines, 0xFFFFF80000150000, 300, isr: false);  // ndis
        DpcLatency.Add(routines, 0xFFFFF80004001000, 40, isr: true);    // storport ISR
        DpcLatency.Add(routines, 0x1234, 90, isr: false);               // hors module
        DpcLatency.Add(routines, 0xFFFFF80000150000, -5, isr: false);   // horodatage incohérent : ignoré
        var m = DpcLatency.Summarize(routines, Modules, 30, 5, 0);

        Assert.Equal(("nvlddmkm.sys", 2500.0, 2), (m.Worst!.Driver, m.Worst.MaxUs, (int)m.Worst.Count));
        Assert.Equal((2500.0, 40.0), (m.MaxDpcUs, m.MaxIsrUs));
        Assert.Contains(m.Drivers, d => d.Driver == "pilote non identifié");

        var result = AdvancedRules.Latency(m);
        Assert.Equal(DiagStatus.Orange, result.Status);
        Assert.Contains("NVIDIA", result.Explanation);
        Assert.Equal("2,5 ms au pire (nvlddmkm.sys)", result.Value);

        Assert.Equal(DiagStatus.Green, AdvancedRules.Latency(m with { MaxDpcUs = 300, Drivers = [new("ndis.sys", 300, 1, 10, false)] }).Status);
        Assert.Equal(DiagStatus.Red, AdvancedRules.Latency(m with { MaxDpcUs = 5000, Drivers = [new("ACPI.sys", 5000, 9, 3, false)] }).Status);
        Assert.Equal(DiagStatus.Info, AdvancedRules.Latency(new LatencyMeasures(0, 0, 0, 0, 0, [], Busy: true)).Status);
    }

    [Fact]
    public void Latence_dans_le_diagnostic_avance_seulement_jamais_dans_le_rapport_partage()
    {
        Assert.Contains(AdvancedComponent.Latency, AdvancedRules.LoadComponents);
        var stages = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "WindowsLoadStages.cs"));
        Assert.Contains("AdvancedComponent.Latency", stages);
        var quick = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "WindowsDiagnostics.cs"));
        Assert.DoesNotContain("EtwDpcTrace", quick);
        var share = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Sharing", "ShareReportBuilder.cs"));
        Assert.Contains("r.Component != AdvancedComponent.Latency", share); // le site n'accepte pas encore ce composant
        // La session d'un autre outil n'est jamais arrêtée : on n'arrête que si StartTrace a réussi.
        var etw = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "Advanced", "DpcLatency.cs"));
        Assert.True(etw.IndexOf("Busy: true", StringComparison.Ordinal) < etw.IndexOf("Stop(buffer", StringComparison.Ordinal));
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
