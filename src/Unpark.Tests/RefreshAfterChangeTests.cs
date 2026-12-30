using System.Text.RegularExpressions;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Network;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>
/// v1.2.0 : après chaque application ou annulation, l'affichage relit l'état (section Confidentialité, cartes Gaming, réseau, Vrai arrêt,
/// Gaming en 1 clic, lignes du Diagnostic), sans attendre un redémarrage d'Unpark.
/// </summary>
public class RefreshAfterChangeTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public RefreshAfterChangeTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    [Fact]
    public void Carte_reseau_qui_redemarre_encore_comptee_dans_l_etat()
    {
        const string guid = "{11111111-1111-1111-1111-111111111111}";
        var net = new FakeNetworkApi();
        net.AdapterList.Add(new NetAdapterInfo("Ethernet", "Intel(R) Ethernet", guid, 5, NetKind.Ethernet, true, true, 1_000_000_000, null, ""));
        net.Properties.Add(new NetAdvancedProperty(guid, "Ethernet", "*EEE", "Energy Efficient Ethernet", "Enabled", "1", ["0", "1"], ["Disabled", "Enabled"]));
        var setting = new NicPowerSavingSetting(new SettingContext(_reg, _backup, _log), net);
        setting.Apply();
        // La carte redémarre (« déconnectée » quelques secondes) et Windows a déjà remis l'option : l'état relu doit le voir.
        net.AdapterList[0] = net.AdapterList[0] with { Up = false };
        net.Properties[0] = net.Properties[0] with { RegistryValue = "1", DisplayValue = "Enabled" };
        Assert.False(setting.IsApplied());
    }

    [Fact]
    public void Notification_commune_robuste_et_relue_une_seconde_fois()
    {
        var services = Read("Unpark", "Services", "AppServices.cs");
        Assert.Contains("GetInvocationList()", services); // chaque page prévenue séparément
        Assert.Matches(@"catch \(Exception e\) \{ Log\.Error\(""Mise à jour de l'affichage impossible""", services);
        Assert.Contains("Task.Delay(TimeSpan.FromSeconds(2))", services); // seconde relecture
        Assert.Contains("dispatcher.InvokeAsync(NotifyChanged)", services); // toujours sur le fil de l'interface
    }

    [Fact]
    public void Chaque_page_relit_son_etat_juste_apres_l_operation()
    {
        var card = Read("Unpark", "ViewModels", "SettingItemViewModel.cs");
        Assert.Matches(@"await SafetyFlow\.ApplyAsync\(Setting\);\s*await RefreshAsync\(\);", card);   // Gaming, réseau, Vrai arrêt, indexation
        Assert.Matches(@"await SafetyFlow\.RevertAsync\(Setting\);\s*await RefreshAsync\(\);", card);
        // v1.8.0 : Mon PC relit tout après « Tout corriger », et au prochain affichage après un changement ailleurs.
        var myPc = Read("Unpark", "ViewModels", "MyPcViewModel.cs");
        Assert.Matches(@"await ApplyAsync\(chosen\);\s*await RunAsync\(\);", myPc);
        Assert.Contains("S.StateChanged += () => _stale = true;", myPc);
        var tweaks = Read("Unpark", "ViewModels", "TweaksViewModel.cs");
        Assert.Matches(@"await SafetyFlow\.ApplyManyAsync\([^;]*\);\s*await RefreshAsync\(\);", tweaks);
        Assert.Contains("await Task.WhenAll(_all.Select(i => i.RefreshAsync()));", tweaks);
        foreach (var page in new[] { "MyPcViewModel.cs", "TweaksViewModel.cs", "DiagnosticViewModel.cs" })
            Assert.Contains("S.StateChanged +=", Read("Unpark", "ViewModels", page));
    }

    [Fact]
    public void Diagnostic_relit_les_lignes_des_reglages_sans_refaire_les_mesures()
    {
        var vm = Read("Unpark", "ViewModels", "DiagnosticViewModel.cs");
        Assert.Contains("S.Diagnostics.RefreshSettingsState(current)", vm);
        Assert.Contains("DiagnosticAnalyzer.LiveTitles.Contains", vm);
        Assert.DoesNotContain("LastDiagnostic.Save(fresh)", vm); // la date du résultat reste celle des mesures

        // Toutes les lignes « vivantes » existent bien dans l'analyse, et les réglages d'Unpark y sont tous.
        var analyzer = Read("Unpark.Core", "Diagnostics", "DiagnosticAnalyzer.cs");
        foreach (var title in DiagnosticAnalyzer.LiveTitles)
            Assert.Contains($"\"{title}\"", analyzer);
        foreach (var title in new[] { "Confidentialité", "Arrêt du PC", "Économies d'énergie de la carte réseau", "Envoi des mises à jour à d'autres PC",
                                      "Captures de la Xbox Game Bar", "Optimisations pour les jeux en fenêtré", "Accélération de la souris", "Mode Jeu" })
            Assert.Contains(title, DiagnosticAnalyzer.LiveTitles);
        Assert.DoesNotContain(DiagnosticAnalyzer.BufferbloatTitle, DiagnosticAnalyzer.LiveTitles); // résultat d'un test : jamais écrasé
    }
}
