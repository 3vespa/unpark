using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Diagnostics;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>Faux powercfg pour la veille prolongée : /hibernate off|on et /type écrivent dans le faux registre, comme Windows.</summary>
public sealed class FakeHibernateCommands(FakeRegistry reg) : ICommandRunner
{
    public List<string> Calls { get; } = [];
    public bool Fail { get; set; }

    public CommandResult Run(string program, string arguments)
    {
        Calls.Add($"{program} {arguments}");
        if (Fail) return new CommandResult(1, "", "Accès refusé (simulé)");
        switch (arguments)
        {
            case "/hibernate off": reg.Set(TrueShutdownSetting.HibernateEnabled, RegValue.DWord(0)); break;
            case "/hibernate on": reg.Set(TrueShutdownSetting.HibernateEnabled, RegValue.DWord(1)); reg.Set(TrueShutdownSetting.HiberFileType, RegValue.DWord(2)); break;
            case "/hibernate /type reduced": reg.Set(TrueShutdownSetting.HiberFileType, RegValue.DWord(1)); break;
            case "/hibernate /type full": reg.Set(TrueShutdownSetting.HiberFileType, RegValue.DWord(2)); break;
        }
        return new CommandResult(0, "", "");
    }
}

public class TrueShutdownTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;
    private readonly FakePower _power = new();
    private readonly FakeHibernateCommands _cmd;

    public TrueShutdownTests()
    {
        _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
        _cmd = new FakeHibernateCommands(_reg);
        // État par défaut de Windows : veille prolongée et démarrage rapide actifs, fichier réduit.
        _reg.Set(TrueShutdownSetting.HibernateEnabled, RegValue.DWord(1));
        _reg.Set(TrueShutdownSetting.HiberFileType, RegValue.DWord(1));
        _reg.Set(TrueShutdownSetting.FastStartup, RegValue.DWord(1));
    }

    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);
    private TrueShutdownSetting Setting => new(Ctx, _power, _cmd);

    [Fact]
    public void PC_fixe_veille_prolongee_coupee_puis_remise_a_l_identique()
    {
        _power.Battery = false;
        var s = Setting;
        Assert.False(s.IsApplied());
        s.Apply();
        Assert.Equal(["powercfg.exe /hibernate off"], _cmd.Calls);
        Assert.True(s.IsApplied());
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.FastStartup)!.Number); // la case n'est pas touchée : coupée par la veille prolongée

        new SettingsEngine(Ctx, [s], () => DateTime.UtcNow).RevertAll();
        Assert.Equal(["powercfg.exe /hibernate off", "powercfg.exe /hibernate on", "powercfg.exe /hibernate /type reduced"], _cmd.Calls);
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.HibernateEnabled)!.Number);
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.HiberFileType)!.Number); // fichier réduit, comme avant
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.FastStartup)!.Number);
        Assert.Null(_backup.Get(s.Id));
    }

    [Fact]
    public void Portable_seulement_le_demarrage_rapide_et_veille_prolongee_gardee()
    {
        _power.Battery = true;
        var s = Setting;
        Assert.False(s.IsApplied());
        s.Apply();
        Assert.Empty(_cmd.Calls); // jamais /hibernate off sur un portable
        Assert.Equal(0, _reg.Get(TrueShutdownSetting.FastStartup)!.Number);
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.HibernateEnabled)!.Number);
        Assert.True(s.IsApplied());

        s.Revert();
        Assert.Empty(_cmd.Calls);
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.FastStartup)!.Number);
    }

    [Fact]
    public void Deja_desactivee_rien_a_reactiver_et_strategie_respectee()
    {
        _power.Battery = false;
        _reg.Set(TrueShutdownSetting.HibernateEnabled, RegValue.DWord(0));
        var s = Setting;
        Assert.True(s.IsApplied());
        s.Apply();
        s.Revert();
        Assert.DoesNotContain("powercfg.exe /hibernate on", _cmd.Calls); // elle était coupée avant : elle le reste

        _reg.Set(TrueShutdownSetting.FastStartupPolicy, RegValue.DWord(1));
        Assert.NotNull(Setting.UnavailableReason());
        Assert.Throws<InvalidOperationException>(Setting.Apply);
    }

    [Fact]
    public void Refus_de_powercfg_rien_n_est_perdu()
    {
        _power.Battery = false;
        _cmd.Fail = true;
        var result = new SettingsEngine(Ctx, [Setting], () => DateTime.UtcNow).Apply(Setting);
        Assert.False(result.Success);
        Assert.Equal(1, _reg.Get(TrueShutdownSetting.HibernateEnabled)!.Number);
    }

    [Fact]
    public void Explique_honnetement_et_decoche_dans_le_1_clic()
    {
        var d = Setting.Description;
        foreach (var words in new[] { "éteint vraiment", "démarrage suivant repart de zéro", "hiberfil.sys", "Go libérés", "portable", "Aucun gain de FPS" })
            Assert.Contains(words, d);
        var src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
        Assert.False(Classify(TrueShutdownSetting.SettingId).Recommended); // optionnel : jamais dans le mode Recommandé
        Assert.Contains("trueShutdown]", File.ReadAllText(Path.Combine(src, "Unpark", "Services", "AppServices.cs"))); // catalogue Gaming : « Tout annuler »
        Assert.Equal("power.trueshutdown", TrueShutdownSetting.SettingId);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string file = "") => file;

    [Fact]
    public void Diagnostic_indique_l_etat()
    {
        var w = new WindowsData("Équilibré", true, null, null, 3, 2, [], false, 0, Hibernation: true, FastStartup: true, HiberfilBytes: 6L * 1024 * 1024 * 1024);
        var fast = Assert.Single(DiagnosticAnalyzer.Shutdown(w));
        Assert.Equal((DiagStatus.Info, DiagFix.Gaming), (fast.Status, fast.Fix));
        Assert.Equal("Démarrage rapide actif (hiberfil.sys : 6 Go)", fast.Value);
        Assert.Contains("Aucun effet sur les FPS", fast.Explanation);
        var full = Assert.Single(DiagnosticAnalyzer.Shutdown(w with { Hibernation = false, FastStartup = false, HiberfilBytes = null }));
        Assert.Equal((DiagStatus.Green, "Arrêt complet (veille prolongée désactivée)"), (full.Status, full.Value));
        Assert.Empty(DiagnosticAnalyzer.Shutdown(w with { FastStartup = null }));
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
