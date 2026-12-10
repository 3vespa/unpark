using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Unpark.Core.Backup;
using Unpark.Core.Debloat;
using Unpark.Core.Diagnostics;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// Modifications déconseillées signalées par UserDiag (services DPS, Spooler, RmSvc, SysMain désactivés, MaintenanceDisabled,
/// priorités « Games » du MMCSS, WaitToKill, AutoEndTasks, HungAppTimeout) : jamais écrites par un réglage d'Unpark, détectées
/// par le Diagnostic, remises à la valeur de Windows sur demande, et « Tout annuler » remet la valeur d'avant.
/// </summary>
public sealed class WindowsDefaultsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly SettingContext _ctx;
    private readonly FakeServiceConfig _svc = new();
    private readonly ServiceStartRegistry _view; // registre + services, comme Unpark les lit

    private const string Games = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games";
    private const string Desktop = @"Control Panel\Desktop";
    private static RegPath Start(string service) => new(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{service}", "Start");
    private static readonly RegPath Maintenance = new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled");
    private static readonly RegPath ServiceTimeout = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout");

    public WindowsDefaultsTests()
    {
        _ctx = new SettingContext(_reg, new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log), _log);
        _view = new ServiceStartRegistry(_reg, _svc);
        // Clé du service DPS protégée dans le registre (constaté en v1.4.2) : toute écriture directe échoue.
        _reg.FailOn = Start("DPS");
    }
    public void Dispose() => _dir.Dispose();

    /// <summary>Windows neuf : services présents avec leur démarrage d'origine, rien d'autre d'écrit.</summary>
    private void FreshWindows()
    {
        _svc.Start["DPS"] = 2;
        _svc.Start["Spooler"] = 2;
        _svc.Start["SysMain"] = 2;
        _svc.Start["RmSvc"] = 3;
        _reg.Values[new(RegHive.LocalMachine, Games, "GPU Priority")] = RegValue.DWord(8);
        _reg.Values[new(RegHive.LocalMachine, Games, "Priority")] = RegValue.DWord(2);
        _reg.Values[new(RegHive.LocalMachine, Games, "Scheduling Category")] = RegValue.String("Medium");
        _reg.Values[new(RegHive.LocalMachine, Games, "SFIO Priority")] = RegValue.String("Normal");
        _reg.Values[ServiceTimeout] = RegValue.String("5000");
    }

    /// <summary>Ce que l'autre optimiseur a fait d'après UserDiag (21:17 et 22:20).</summary>
    private Dictionary<RegPath, RegValue> OtherOptimizer()
    {
        var changes = new Dictionary<RegPath, RegValue>
        {
            [Start("DPS")] = RegValue.DWord(4),
            [Start("Spooler")] = RegValue.DWord(4),
            [Start("SysMain")] = RegValue.DWord(4),
            [Start("RmSvc")] = RegValue.DWord(4),
            [Maintenance] = RegValue.DWord(1),
            [new(RegHive.LocalMachine, Games, "Priority")] = RegValue.DWord(6),
            [new(RegHive.LocalMachine, Games, "Scheduling Category")] = RegValue.String("High"),
            [new(RegHive.LocalMachine, Games, "SFIO Priority")] = RegValue.String("High"),
            [ServiceTimeout] = RegValue.String("2000"),
            [new(RegHive.CurrentUser, Desktop, "WaitToKillAppTimeout")] = RegValue.String("2000"),
            [new(RegHive.CurrentUser, Desktop, "HungAppTimeout")] = RegValue.String("1000"),
            [new(RegHive.CurrentUser, Desktop, "AutoEndTasks")] = RegValue.String("1"),
        };
        foreach (var (k, v) in changes) if (ServiceStartRegistry.ServiceOf(k) is { } svc) _svc.Start[svc] = (int)v.Number; else _reg.Values[k] = v;
        return changes;
    }

    [Fact]
    public void Windows_neuf_aucune_modification_et_ligne_verte()
    {
        FreshWindows();
        Assert.Empty(WindowsDefaults.Changed(_view));
        var check = Assert.Single(DiagnosticAnalyzer.ForeignChanges(Data([])));
        Assert.Equal(DiagStatus.Green, check.Status);
        Assert.Null(check.Action);
    }

    [Fact]
    public void Service_absent_d_un_Windows_modifie_n_est_pas_signale()
    {
        Assert.Empty(WindowsDefaults.Changed(_view)); // aucun service installé, aucune valeur : rien à remettre
    }

    [Fact]
    public void Les_modifications_de_UserDiag_sont_toutes_detectees_avec_un_bouton()
    {
        FreshWindows();
        OtherOptimizer();
        var changed = WindowsDefaults.Changed(_view);
        Assert.Equal(7, changed.Count);
        var checks = DiagnosticAnalyzer.ForeignChanges(Data(changed.Select(id => new ChangedDefault(id, WindowsDefaults.Find(id)!.Describe(_view))).ToList()));
        Assert.Equal(7, checks.Count);
        Assert.All(checks, c =>
        {
            Assert.Equal(DiagStatus.Orange, c.Status);
            Assert.IsType<RestoreDefaultAction>(c.Action);
            Assert.Contains("pas un réglage d'Unpark", c.Explanation);
        });
        Assert.Contains(checks, c => c.Value.Contains("Priority = 6 (Windows : 2)"));
        Assert.Contains(checks, c => c.Value.Contains("AutoEndTasks = 1 (Windows : (absente))"));
    }

    [Fact]
    public void Remettre_par_defaut_puis_Tout_annuler_remet_exactement_les_valeurs_d_avant()
    {
        FreshWindows();
        var before = OtherOptimizer();
        var settings = WindowsDefaults.Create(_ctx, _svc);
        var engine = new SettingsEngine(_ctx, settings, () => DateTime.MinValue);

        foreach (var s in settings) Assert.True(engine.Apply(s).Success, s.Name);
        Assert.Empty(WindowsDefaults.Changed(_view));
        Assert.Equal(2, _svc.Start["DPS"]);
        Assert.Equal(3, _svc.Start["RmSvc"]);
        Assert.Equal(0, _reg.Get(Maintenance)!.Number);
        Assert.Equal("Medium", _reg.Get(new(RegHive.LocalMachine, Games, "Scheduling Category"))!.Text);
        // Valeurs que Windows ne définit pas : supprimées, pas réécrites.
        Assert.Null(_reg.Get(new(RegHive.CurrentUser, Desktop, "AutoEndTasks")));
        Assert.Null(_reg.Get(new(RegHive.CurrentUser, Desktop, "HungAppTimeout")));
        Assert.Null(_reg.Get(new(RegHive.CurrentUser, Desktop, "WaitToKillAppTimeout")));
        Assert.Equal("5000", _reg.Get(ServiceTimeout)!.Text);
        // Valeur déjà saine : ni sauvegardée ni touchée.
        Assert.Equal(8, _reg.Get(new(RegHive.LocalMachine, Games, "GPU Priority"))!.Number);
        Assert.DoesNotContain(_ctx.Backup.Get(WindowsDefaults.IdPrefix + "mmcss-jeux")!.Originals.Keys, k => k.Contains("GPU Priority"));

        Assert.All(engine.RevertEachLine(_ctx.Backup), r => Assert.True(r.Success, r.Message));
        foreach (var (path, value) in before) Assert.True(value.SameAs(_view.Get(path)), $"{path} pas remis");
        Assert.Equal(8, _reg.Get(new(RegHive.LocalMachine, Games, "GPU Priority"))!.Number);
        Assert.False(_ctx.Backup.HasAnyEntry);
    }

    [Fact]
    public void Valeur_absente_avant_redevient_absente_apres_Tout_annuler()
    {
        _reg.Values[Maintenance] = RegValue.DWord(1);
        _reg.Values.Remove(new(RegHive.CurrentUser, Desktop, "AutoEndTasks"));
        var maintenance = WindowsDefaults.Create(_ctx, _svc).Single(s => s.Id == WindowsDefaults.IdPrefix + "maintenance");
        var engine = new SettingsEngine(_ctx, [maintenance], () => DateTime.MinValue);
        Assert.True(engine.Apply(maintenance).Success);
        Assert.True(maintenance.IsApplied());
        engine.RevertEachLine(_ctx.Backup);
        Assert.Equal(1, _reg.Get(Maintenance)!.Number);
    }

    [Fact]
    public void Ecriture_refusee_par_Windows_erreur_claire_et_rien_de_garde()
    {
        FreshWindows();
        _svc.Start["Spooler"] = 4;
        _svc.IgnoreChanges.Add("Spooler"); // le gestionnaire de services accepte l'appel mais rien ne change
        var spooler = WindowsDefaults.Create(_ctx, _svc).Single(s => s.Id == WindowsDefaults.IdPrefix + "service-spooler");
        var result = new SettingsEngine(_ctx, [spooler], () => DateTime.MinValue).Apply(spooler);
        Assert.False(result.Success);
        Assert.Contains("Rien n'a été modifié", result.Message);
    }

    [Fact]
    public void Service_a_cle_protegee_DPS_change_par_le_gestionnaire_de_services_jamais_par_le_registre()
    {
        FreshWindows();
        _svc.Start["DPS"] = 4;
        var dps = WindowsDefaults.Create(_ctx, _svc).Single(s => s.Id == WindowsDefaults.IdPrefix + "service-dps");
        var engine = new SettingsEngine(_ctx, [dps], () => DateTime.MinValue);
        var result = engine.Apply(dps);
        Assert.True(result.Success, result.Message);
        Assert.Equal(2, _svc.Start["DPS"]);
        Assert.Equal([("DPS", 2)], _svc.Changes);
        Assert.Null(_reg.Get(Start("DPS"))); // rien d'écrit dans le registre
        // Même clé de sauvegarde qu'en v1.4.2 : « Tout annuler » remet « désactivé » par le gestionnaire de services.
        Assert.Contains(@"reg:HKLM\SYSTEM\CurrentControlSet\Services\DPS\Start", _ctx.Backup.Get(dps.Id)!.Originals.Keys);
        Assert.All(engine.RevertEachLine(_ctx.Backup), r => Assert.True(r.Success, r.Message));
        Assert.Equal(4, _svc.Start["DPS"]);
        Assert.Null(_reg.Get(Start("DPS")));
    }

    [Fact]
    public void Sauvegarde_de_la_v1_4_2_annulee_par_le_gestionnaire_de_services()
    {
        _svc.Start["SysMain"] = 2;
        _ctx.Backup.RecordOriginal(WindowsDefaults.IdPrefix + "service-sysmain", "Valeur de Windows : SysMain", Start("SysMain").BackupKey, BackupValue.Of(RegValue.DWord(4)));
        var engine = new SettingsEngine(_ctx, WindowsDefaults.Create(_ctx, _svc), () => DateTime.MinValue);
        Assert.All(engine.RevertEachLine(_ctx.Backup), r => Assert.True(r.Success, r.Message));
        Assert.Equal(4, _svc.Start["SysMain"]);
    }

    [Fact]
    public void Type_de_demarrage_inattendu_refuse_avant_tout_appel()
    {
        _svc.Start["DPS"] = 2;
        Assert.Throws<InvalidOperationException>(() => _view.Set(Start("DPS"), RegValue.DWord(0)));
        Assert.Throws<InvalidOperationException>(() => _view.Delete(Start("DPS")));
        Assert.Empty(_svc.Changes);
    }

    [Fact]
    public void Un_service_n_est_jamais_desactive_ni_mis_en_manuel_s_il_est_automatique_dans_Windows()
    {
        var services = WindowsDefaults.Definitions.SelectMany(d => d.Values).Where(v => v.Path.Key.Contains(@"\Services\")).ToList();
        Assert.Equal(5, services.Count); // DPS, Spooler, SysMain, RmSvc, WSearch (v1.4.5)
        Assert.All(services, v => Assert.InRange(v.Default!.Number, 2, 3));
    }

    [Fact]
    public void Aucun_autre_code_d_Unpark_n_ecrit_ces_valeurs()
    {
        var pattern = new Regex(@"\b(DPS|Spooler|RmSvc|SysMain|WSearch)\b|MaintenanceDisabled|Tasks\\\\Games|SystemProfile|WaitToKill|AutoEndTasks|HungAppTimeout|EnablePrefetcher|SvcHostSplit", RegexOptions.IgnoreCase);
        var offenders = new[] { "Unpark", "Unpark.Core" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(Src(), p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            // v1.6.0 (règle 3 du 10/12/2026) : le mode Maximal peut désactiver le Spouleur (sans imprimante) et SysMain (option orange),
            // sur un choix explicite, par le gestionnaire de services ; le Diagnostic affiche alors « appliqué par le mode Maximal ».
            .Where(f => Path.GetFileName(f) is not ("WindowsDefaults.cs" or "MaximalSettings.cs" or "MaximalMode.cs") && pattern.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Obtenir_de_l_aide_n_est_plus_proposee_par_le_Debloat()
    {
        Assert.Equal(AppPolicy.Never, AppCatalog.PolicyOf("Microsoft.GetHelp"));
    }

    private static WindowsData Data(IReadOnlyList<ChangedDefault> changed) =>
        new("Unpark", true, null, null, 0, null, [], false, 0, ChangedDefaults: changed);

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    // ---------- v1.4.5 : Prefetch, Windows Search, et réglages sans effet mesurable ----------

    private static readonly RegPath Prefetch = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher");
    private static readonly RegPath Throttling = new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex");
    private static readonly RegPath SvcHost = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB");
    private const string Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    private static RegPath Nic(string guid, string name) => new(RegHive.LocalMachine, $@"{Interfaces}\{guid}", name);

    private void FreshWindowsV145()
    {
        FreshWindows();
        _svc.Start["WSearch"] = 2;
        _reg.Values[Prefetch] = RegValue.DWord(3);
        _reg.Values[Throttling] = RegValue.DWord(10);
        _reg.Values[SvcHost] = RegValue.DWord(WindowsDefaults.SvcHostSplitWindows);
        _reg.Values[Nic("{A}", "EnableDHCP")] = RegValue.DWord(1); // valeurs normales d'une carte réseau
        _reg.Values[Nic("{B}", "EnableDHCP")] = RegValue.DWord(1);
    }

    [Fact]
    public void Windows_neuf_v145_rien_de_signale()
    {
        FreshWindowsV145();
        Assert.Empty(WindowsDefaults.Changed(_view));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Windows_Search_en_manuel_ou_desactive_et_Prefetch_coupe_en_orange(int start)
    {
        FreshWindowsV145();
        _svc.Start["WSearch"] = start;
        _reg.Values[Prefetch] = RegValue.DWord(0);
        var changed = WindowsDefaults.Changed(_view);
        Assert.Equal(["defaut-windows.service-wsearch", "defaut-windows.prefetch"], changed);
        var checks = DiagnosticAnalyzer.ForeignChanges(Data(changed.Select(id => new ChangedDefault(id, WindowsDefaults.Find(id)!.Describe(_view))).ToList()));
        Assert.All(checks, c => Assert.Equal(DiagStatus.Orange, c.Status));
        Assert.Contains(checks, c => c.Value.StartsWith(start == 3 ? "En manuel" : "Désactivé"));

        var settings = WindowsDefaults.Create(_ctx, _svc);
        var engine = new SettingsEngine(_ctx, settings, () => DateTime.MinValue);
        foreach (var id in changed) Assert.True(engine.Apply(settings.Single(s => s.Id == id)).Success, id);
        Assert.Equal(2, _svc.Start["WSearch"]); // par le gestionnaire de services
        Assert.Equal(3, _reg.Get(Prefetch)!.Number);
        Assert.All(engine.RevertEachLine(_ctx.Backup), r => Assert.True(r.Success));
        Assert.Equal(start, _svc.Start["WSearch"]);
        Assert.Equal(0, _reg.Get(Prefetch)!.Number);
    }

    [Fact]
    public void Nagle_Network_Throttling_et_SvcHost_en_simple_information_grise_avec_bouton()
    {
        FreshWindowsV145();
        _reg.Values[Nic("{A}", "TcpAckFrequency")] = RegValue.DWord(1);
        _reg.Values[Nic("{A}", "TCPNoDelay")] = RegValue.DWord(1);
        _reg.Values[Throttling] = RegValue.DWord(unchecked((int)0xFFFFFFFF));
        _reg.Values[SvcHost] = RegValue.DWord(33554432);
        var before = _reg.Values.ToDictionary(kv => kv.Key, kv => kv.Value);

        var changed = WindowsDefaults.Changed(_view);
        Assert.Equal(["defaut-windows.nagle", "defaut-windows.network-throttling", "defaut-windows.svchost-split"], changed);
        var checks = DiagnosticAnalyzer.ForeignChanges(Data(changed.Select(id => new ChangedDefault(id, WindowsDefaults.Find(id)!.Describe(_view))).ToList()));
        // Ligne verte (aucun problème) + trois lignes grises avec « Remettre par défaut ».
        Assert.Equal(DiagStatus.Green, checks[0].Status);
        Assert.All(checks.Skip(1), c =>
        {
            Assert.Equal(DiagStatus.Info, c.Status);
            Assert.IsType<RestoreDefaultAction>(c.Action);
            Assert.Contains("sans effet mesurable, modifié par un autre outil", c.Explanation);
        });
        Assert.Contains(checks, c => c.Value == "2 valeur(s) ajoutée(s) sur les cartes réseau (Windows : absentes)");

        var settings = WindowsDefaults.Create(_ctx, _svc);
        var engine = new SettingsEngine(_ctx, settings, () => DateTime.MinValue);
        foreach (var id in changed) Assert.True(engine.Apply(settings.Single(s => s.Id == id)).Success, id);
        Assert.Null(_reg.Get(Nic("{A}", "TcpAckFrequency"))); // supprimées : Windows ne les définit pas
        Assert.Null(_reg.Get(Nic("{A}", "TCPNoDelay")));
        Assert.Equal(10, _reg.Get(Throttling)!.Number);
        Assert.Equal(WindowsDefaults.SvcHostSplitWindows, _reg.Get(SvcHost)!.Number);
        Assert.Empty(WindowsDefaults.Changed(_view));

        Assert.All(engine.RevertEachLine(_ctx.Backup), r => Assert.True(r.Success));
        Assert.Equal(before.OrderBy(k => k.Key.ToString()), _reg.Values.OrderBy(k => k.Key.ToString()));
    }
}

/// <summary>Faux gestionnaire de services : types de démarrage par nom (absent = service inexistant).</summary>
public sealed class FakeServiceConfig : IServiceConfigApi
{
    public Dictionary<string, int> Start { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> IgnoreChanges { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string, int)> Changes { get; } = [];
    public int? GetStartType(string service) => Start.TryGetValue(service, out var v) ? v : null;
    public void SetStartType(string service, int startType)
    {
        if (!Start.ContainsKey(service)) throw new InvalidOperationException($"Le service {service} n'existe pas sur ce PC.");
        Changes.Add((service, startType));
        if (!IgnoreChanges.Contains(service)) Start[service] = startType;
    }

}
