using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Privacy;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.7.0, nouvelle ligne « Ton PC bien réglé, rien d'autre » : le mode Maximal est retiré, seul le mode Recommandé reste. Les réglages
/// retirés ne sont plus jamais appliqués, mais « Tout annuler », la page Optimiser et le Diagnostic savent toujours les remettre comme avant.
/// </summary>
public sealed class V170RecommendedOnlyTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakeServiceConfig _svc = new();
    private readonly FakePower _power = new();
    private readonly BackupStore _backup;

    public V170RecommendedOnlyTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();

    private SettingContext Ctx => new(_reg, _backup, _log);
    private IReadOnlyList<ISetting> OldMaximal() => MaximalSettings.Create(Ctx, _svc, _power, _power, MaximalEnvironment.Desktop);
    private SettingsEngine Engine(IEnumerable<ISetting> settings) => new(Ctx, settings, () => DateTime.UtcNow.AddHours(-1));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    private sealed class Dummy(string id) : ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => "Description de " + id;
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }

    // ---------- Ce qui est retiré ----------

    [Theory]
    [InlineData(GamingSettings.MemoryIntegrityId)]
    [InlineData(GameFoldersIndexingSetting.SettingId)]
    [InlineData(SettingCatalog.TelemetryTasksId)]
    [InlineData(GamingSettings.VisualFxId)]
    [InlineData(MaximalSettings.DiagTrackId)]
    [InlineData(MaximalSettings.SysMainId)]
    [InlineData(MaximalSettings.WSearchId)]
    [InlineData(MaximalSettings.ReservedStorageId)]
    [InlineData(MaximalSettings.NvmeId)]
    [InlineData(MaximalSettings.UsbSuspendId)]
    [InlineData(MaximalSettings.BraveId)]
    public void Reglage_retire_jamais_propose_ni_dans_le_mode_Recommande(string id)
    {
        Assert.True(SettingCatalog.IsRetired(id));
        Assert.Null(SettingCatalog.Describe(new Dummy(id), UnparkPowerPlan.SettingId, hagsRecommended: true));
        Assert.Empty(HealthyMode.Select([new CatalogEntry(new Dummy(id), SettingTheme.Games, true, null)]));
        Assert.NotNull(RetiredSettings.Reason(id));
    }

    [Fact]
    public void Tous_les_elements_de_l_ancien_Maximal_sont_retires_sauf_Fin_de_tache_en_option()
    {
        var old = OldMaximal();
        Assert.All(old.Where(s => s.Id != MaximalSettings.EndTaskId), s => Assert.True(SettingCatalog.IsRetired(s.Id), s.Id));
        Assert.False(SettingCatalog.IsRetired(MaximalSettings.EndTaskId));
        var endTask = SettingCatalog.Describe(old.Single(s => s.Id == MaximalSettings.EndTaskId), UnparkPowerPlan.SettingId, false)!;
        Assert.Equal(SettingTheme.Games, endTask.Theme);
        Assert.False(endTask.Recommended); // option décochée
        Assert.Contains("aucun effet sur les FPS", endTask.Note);
        Assert.Equal("maximal.endtask", MaximalSettings.EndTaskId); // clé de sauvegarde : ne jamais la renommer
    }

    [Fact]
    public void Un_reglage_retire_n_est_jamais_applique_par_le_moteur()
    {
        var diagTrack = OldMaximal().Single(s => s.Id == MaximalSettings.DiagTrackId);
        _svc.Start["DiagTrack"] = 2;
        var result = Engine([diagTrack]).Apply(diagTrack);
        Assert.False(result.Success);
        Assert.Contains("n'est plus proposé par Unpark", result.Message);
        Assert.Empty(_svc.Changes);
        Assert.Null(_backup.Get(MaximalSettings.DiagTrackId));
    }

    // ---------- Ce qu'une ancienne version a appliqué : toujours remis comme avant ----------

    [Fact]
    public void Tout_annuler_remet_les_services_de_l_ancien_Maximal_comme_avant()
    {
        // Comme la v1.6.6 : DiagTrack désactivé, TrkWks en manuel, SysMain désactivé (sauvegarde puis écriture).
        _svc.Start["DiagTrack"] = 2;
        _svc.Start["TrkWks"] = 2;
        _svc.Start["SysMain"] = 2;
        var old = OldMaximal();
        foreach (var id in new[] { MaximalSettings.DiagTrackId, MaximalSettings.TrkWksId, MaximalSettings.SysMainId }) old.Single(s => s.Id == id).Apply();
        Assert.Equal(4, _svc.Start["DiagTrack"]);
        Assert.NotNull(_backup.Get(MaximalSettings.SysMainId));

        // La v1.7.0 les liste dans « Anciens réglages d'Unpark ».
        var legacy = RetiredSettings.Applied(old, id => _backup.Get(id) is not null);
        Assert.Equal([MaximalSettings.DiagTrackId, MaximalSettings.SysMainId, MaximalSettings.TrkWksId], legacy.Select(l => l.Id).Order());
        Assert.All(legacy, l => Assert.Contains("ancien mode Maximal", l.Reason));

        Assert.All(Engine(old).RevertAll(), r => Assert.True(r.Success, r.Message));
        Assert.Equal(2, _svc.Start["DiagTrack"]);
        Assert.Equal(2, _svc.Start["TrkWks"]);
        Assert.Equal(2, _svc.Start["SysMain"]);
        Assert.Empty(RetiredSettings.Applied(old, id => _backup.Get(id) is not null));
    }

    [Fact]
    public void Remettre_comme_avant_un_seul_ancien_reglage_de_registre()
    {
        var brave = new RegPath(RegHive.LocalMachine, MaximalSettings.BravePolicies, "BraveRewardsDisabled");
        var home = new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo");
        _reg.Values[home] = RegValue.DWord(2);
        var old = OldMaximal();
        var homeGallery = old.Single(s => s.Id == MaximalSettings.HomeGalleryId);
        homeGallery.Apply();
        Assert.Equal(1L, _reg.Values[home].Number);

        var result = Engine(old).Revert(homeGallery);
        Assert.True(result.Success, result.Message);
        Assert.Equal(2L, _reg.Values[home].Number); // valeur exacte d'avant
        Assert.False(_reg.Values.ContainsKey(brave));
        Assert.Null(_backup.Get(MaximalSettings.HomeGalleryId));
    }

    [Fact]
    public void Anciens_reglages_affiches_dans_le_Diagnostic_avec_Remettre_comme_avant()
    {
        Assert.Empty(DiagnosticAnalyzer.Legacy(null));
        Assert.Empty(DiagnosticAnalyzer.Legacy([]));
        var checks = DiagnosticAnalyzer.Legacy([new(MaximalSettings.SysMainId, "SysMain (préchargement des applis) désactivé", RetiredSettings.Reason(MaximalSettings.SysMainId))]);
        var c = Assert.Single(checks);
        Assert.Equal(DiagStatus.Orange, c.Status);
        Assert.Equal(MaximalSettings.SysMainId, Assert.IsType<RevertLegacyAction>(c.Action).Id);
        Assert.Contains("Remettre comme avant", c.Explanation);

        var data = new DiagnosticData(DateTime.Now, "Windows 11", null, [], [], null, [], [], [], null, null,
            Legacy: [new(GamingSettings.MemoryIntegrityId, "Intégrité de la mémoire désactivée", RetiredSettings.Reason(GamingSettings.MemoryIntegrityId))]);
        var section = DiagnosticAnalyzer.Analyze(data).Single(s => s.Title == DiagnosticAnalyzer.LegacySectionTitle);
        Assert.Contains("Vanguard", section.Checks[0].Explanation);
        // Aucun ancien réglage : pas de partie dans le Diagnostic.
        Assert.DoesNotContain(DiagnosticAnalyzer.Analyze(data with { Legacy = [] }), s => s.Title == DiagnosticAnalyzer.LegacySectionTitle);

        var vm = Read("Unpark", "ViewModels", "DiagnosticViewModel.cs");
        Assert.Contains("RevertLegacyAction => \"Remettre comme avant\"", vm);
        Assert.Contains("await SafetyFlow.RevertAsync(setting);", vm);
        Assert.Contains("legacy: LegacySettings", Read("Unpark", "Services", "AppServices.cs"));
    }

    // ---------- Interface ----------

    [Fact]
    public void Mon_PC_tout_corriger_anciens_reglages_et_applis_du_Store()
    {
        // v1.8.0 : la page Optimiser est remplacée par Mon PC (« Tout corriger »), « Tout annuler » est dans Paramètres.
        foreach (var gone in new[] { "Views/OptimizeView.xaml", "ViewModels/OptimizeViewModel.cs", "Views/MaximalChoiceDialog.xaml", "Views/OptimizeModesView.xaml",
                     "Views/DebloatView.xaml", "ViewModels/DebloatViewModel.cs", "Services/MaximalFlow.cs" })
            Assert.False(File.Exists(Path.Combine(Src(), "Unpark", gone)), gone);
        Assert.False(File.Exists(Path.Combine(Src(), "Unpark.Core", "Debloat", "AppCatalog.cs")));
        var view = Read("Unpark", "Views", "MyPcView.xaml");
        var vm = Read("Unpark", "ViewModels", "MyPcViewModel.cs");
        Assert.Contains("Content=\"{Binding FixAllText}\"", view);
        Assert.Contains("Command=\"{Binding FixAllCommand}\"", view);
        Assert.Contains("LegacyFix => \"Remettre comme avant\"", vm);
        Assert.Contains("case LegacyFix f when Setting(f.SettingId) is { } x: revert.Add(x);", vm);
        Assert.Contains("BilanLinkKind.Store", Read("Unpark.Core", "Bilan", "MyPcRules.cs"));
        Assert.Contains("Content=\"Tout annuler\" Command=\"{Binding RevertAllCommand}\"", Read("Unpark", "Views", "HomeView.xaml"));
        Assert.Contains("SafetyFlow.RevertAllAsync()", Read("Unpark", "ViewModels", "HomeViewModel.cs"));
        Assert.DoesNotContain("Maximal", Regex.Replace(view, "<!--.*?-->", "", RegexOptions.Singleline));
    }


    [Fact]
    public void Plus_aucune_desinstallation_d_appli_dans_le_code()
    {
        var offenders = new[] { "Unpark", "Unpark.Core" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(Src(), p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"RemovePackageAsync|Remove-AppxPackage|DeprovisionPackage|Remove-AppxProvisionedPackage|winget\s+uninstall"))
            .Select(Path.GetFileName).ToList();
        Assert.Empty(offenders);
        Assert.DoesNotContain(typeof(Unpark.Core.Debloat.IAppxApi).GetMethods(), m => m.Name.Contains("Remove"));
    }

    // ---------- Widgets sur 26H2 ----------

    [Fact]
    public void Widgets_non_disponibles_sur_26H2_au_lieu_d_echouer()
    {
        var def = PrivacySettings.Definitions.Single(d => d.Id == "debloat.widgets");
        Assert.Null(new PrivacyEnvironment(true, true, true, 26200).Missing(def.Requires));
        Assert.Equal(PrivacyEnvironment.WidgetsRefusedText, new PrivacyEnvironment(true, true, true, 26300).Missing(def.Requires));
        Assert.Equal("Réglage de Windows 11 seulement.", new PrivacyEnvironment(false, true, true, 19045).Missing(def.Requires));
        Assert.Contains("Paramètres → Personnalisation → Barre des tâches", PrivacyEnvironment.WidgetsRefusedText);
    }

    // ---------- Ce qu'Unpark ne fait pas ----------

    [Fact]
    public void Ce_qu_Unpark_ne_fait_pas_liste_complete_et_identique_sur_le_site()
    {
        var titles = NotDone.Items.Select(i => i.Title).ToList();
        foreach (var expected in new[] { "services", "SysMain", "applis", "timer resolution", "ISLC", "HPET", "Nagle", "SystemResponsiveness",
                     "temps réel", "FilterKeys", "MSI mode", "Nettoyeurs de registre", "miracles", "NVIDIA", "OS custom", "Intégrité de la mémoire",
                     "C-states dans le BIOS", "« BIOS optimisés »", "gain de ping ou de FPS", "NVMe", "DNS personnalisés" })
            Assert.Contains(titles, t => t.Contains(expected, StringComparison.OrdinalIgnoreCase));
        Assert.All(NotDone.Items, i => Assert.False(string.IsNullOrWhiteSpace(i.Why)));
        Assert.Equal(titles.Count, titles.Distinct().Count());

        // Même liste sur le site (/ne-fait-pas), dans le même ordre.
        var site = System.Net.WebUtility.HtmlDecode(File.ReadAllText(Path.Combine(Src(), "..", "site", "ne-fait-pas.html")));
        var positions = titles.Select(t => site.IndexOf(t, StringComparison.Ordinal)).ToList();
        Assert.All(titles.Zip(positions), p => Assert.True(p.Second >= 0, p.First));
        Assert.Equal(positions.Order(), positions);
        Assert.Contains("Ton PC bien réglé, rien d'autre", site);

        // Texte seulement : ce fichier n'écrit rien et ne lance rien.
        Assert.DoesNotMatch(@"RegPath|RegValue|\.Run\(|Process\.|IRegistry", Read("Unpark.Core", "Modes", "NotDone.cs"));
        Assert.Contains("NotDoneItems", Read("Unpark", "Views", "HomeView.xaml"));
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
