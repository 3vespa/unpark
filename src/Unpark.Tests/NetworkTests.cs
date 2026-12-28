using System.Text.RegularExpressions;
using Unpark.Core;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Network;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Tests;

/// <summary>Fausses cartes réseau : propriétés en mémoire, changements notés (un appel = un redémarrage de la carte).</summary>
public sealed class FakeNetworkApi : INetworkApi
{
    public List<NetAdapterInfo> AdapterList { get; } = [];
    public List<NetAdvancedProperty> Properties { get; } = [];
    public WifiLink? Link { get; set; }
    public List<(string Guid, List<(string Keyword, string Value)> Values)> Calls { get; } = [];
    public bool FailSet { get; set; }

    public IReadOnlyList<NetAdapterInfo> Adapters() => AdapterList;
    public IReadOnlyList<NetAdvancedProperty> AdvancedProperties() => Properties;
    public WifiLink? Wifi() => Link;
    public bool? Metered { get; set; }
    public bool? IsMetered() => Metered;

    /// <summary>« Autoriser l'ordinateur à éteindre ce périphérique » par carte (absente = non lisible).</summary>
    public Dictionary<string, bool> TurnOff { get; } = [];
    public List<(string Guid, bool Allow)> TurnOffCalls { get; } = [];
    public IReadOnlyDictionary<string, bool> TurnOffAllowed() => TurnOff;

    public void SetAdvancedProperties(string adapterGuid, IReadOnlyList<(string Keyword, string Value)> values, bool? allowTurnOff = null)
    {
        if (FailSet) throw new InvalidOperationException("Windows a refusé (simulé)");
        Calls.Add((adapterGuid, values.ToList()));
        if (allowTurnOff is bool allow)
        {
            TurnOffCalls.Add((adapterGuid, allow));
            TurnOff[adapterGuid] = allow;
        }
        foreach (var (k, v) in values)
        {
            var i = Properties.FindIndex(p => p.AdapterGuid == adapterGuid && p.Keyword == k);
            if (i >= 0) Properties[i] = Properties[i] with { RegistryValue = v, DisplayValue = Properties[i].DisplayFor(v) };
        }
    }
}

public class NetworkTests : IDisposable
{
    private const string Eth = "{11111111-1111-1111-1111-111111111111}";
    private const string Wifi = "{22222222-2222-2222-2222-222222222222}";
    private const string Vpn = "{33333333-3333-3333-3333-333333333333}";

    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;
    private readonly FakeNetworkApi _net = new();

    public NetworkTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);

    private static NetAdapterInfo Adapter(string guid, NetKind kind, bool up = true, bool physical = true, string name = "Ethernet", string desc = "Intel(R) Ethernet Controller I225-V") =>
        new(name, desc, guid, guid == Eth ? 5 : 7, kind, up, physical, 1_000_000_000, new DateTime(2025, 9, 1), "1.2.3");

    private static NetAdvancedProperty Prop(string guid, string keyword, string display, string value, params (string Value, string Display)[] valid) =>
        new(guid, guid == Eth ? "Ethernet" : "Wi-Fi", keyword, display, valid.FirstOrDefault(v => v.Value == value).Display ?? value, value,
            valid.Select(v => v.Value).ToList(), valid.Select(v => v.Display).ToList());

    private static readonly (string, string)[] OnOffFr = [("0", "Désactivé"), ("1", "Activé")];
    private static readonly (string, string)[] OnOffEn = [("0", "Disabled"), ("1", "Enabled")];

    private void SetUpEthernet()
    {
        _net.AdapterList.Add(Adapter(Eth, NetKind.Ethernet));
        _net.Properties.AddRange(
        [
            Prop(Eth, "*EEE", "Ethernet économe en énergie", "1", OnOffFr),
            Prop(Eth, "EnableGreenEthernet", "Green Ethernet", "1", OnOffEn),
            Prop(Eth, "*WakeOnMagicPacket", "Wake on Magic Packet", "1", OnOffEn),
            Prop(Eth, "*SpeedDuplex", "Speed & Duplex", "0", ("0", "Auto Negotiation"), ("4", "100 Mbps Full Duplex")),
        ]);
    }

    // ---------- Règles ----------

    [Fact]
    public void Economies_d_energie_reconnues_sans_toucher_au_reveil_ni_a_la_vitesse()
    {
        SetUpEthernet();
        var fixes = _net.Properties.Select(p => (p.Keyword, Fix: NetworkRules.PowerSavingFix(p))).Where(x => x.Fix is not null).ToList();
        Assert.Equal([("*EEE", "0"), ("EnableGreenEthernet", "0")], fixes.Select(x => (x.Keyword, x.Fix!)));
        // Réveil par le réseau jamais touché, même quand son nom parle d'économie d'énergie.
        Assert.False(NetworkRules.IsPowerSaving(Prop(Eth, "WolPowerSaving", "Power Saving Mode for Wake on LAN", "1", OnOffEn)));
        Assert.False(NetworkRules.IsPowerSaving(Prop(Eth, "*EEEWake", "Réveil depuis l'économie d'énergie", "1", OnOffFr)));
        // Nom affiché seul (mot-clé maison), en français ou en anglais.
        Assert.True(NetworkRules.IsPowerSaving(Prop(Eth, "RtkEee2", "Energy-Efficient Ethernet", "1", OnOffEn)));
        // Valeurs sans « Désactivé » reconnaissable et pas un simple 0/1 : on ne devine pas.
        Assert.Null(NetworkRules.DisabledValue(Prop(Eth, "PowerSavingMode", "Power Saving Mode", "2", ("1", "Mode A"), ("2", "Mode B"))));
        // Interrupteur 0/1 sans texte : 0 = désactivé.
        Assert.Equal("0", NetworkRules.DisabledValue(Prop(Eth, "*SelectiveSuspend", "Selective suspend", "1", ("0", "0"), ("1", "1"))));
        // Déjà désactivé : rien à faire.
        Assert.Null(NetworkRules.PowerSavingFix(Prop(Eth, "*EEE", "Energy Efficient Ethernet", "0", OnOffEn)));
    }

    [Fact]
    public void WiFi_roaming_au_plus_bas_et_5_GHz_prefere_sauf_en_6_GHz()
    {
        var roam = Prop(Wifi, "RoamAggressiveness", "Roaming Aggressiveness", "2",
            ("0", "1. Lowest"), ("1", "2. Medium-low"), ("2", "3. Medium"), ("3", "4. Medium-High"), ("4", "5. Highest"));
        Assert.Equal("0", NetworkRules.WifiFix(roam, WifiBand.Ghz5));
        Assert.Null(NetworkRules.WifiFix(roam with { RegistryValue = "0" }, WifiBand.Ghz5));
        // Sans texte « Lowest » : plus petite valeur, jamais « Désactivé ».
        var other = Prop(Wifi, "RoamingAggressiveness", "Agressivité de l'itinérance", "3", ("0", "Désactivé"), ("1", "Faible"), ("3", "Moyen"), ("5", "Élevé"));
        Assert.Equal("1", NetworkRules.LowestRoamingValue(other));

        var band = Prop(Wifi, "RoamingPreferredBandType", "Preferred Band", "0", ("0", "1. No Preference"), ("1", "2. Prefer 2.4GHz band"), ("2", "3. Prefer 5GHz band"));
        Assert.Equal("2", NetworkRules.WifiFix(band, WifiBand.Ghz24));
        Assert.Null(NetworkRules.WifiFix(band, WifiBand.Ghz6)); // connecté en 6 GHz : on ne recule pas
        var six = Prop(Wifi, "RoamingPreferredBandType", "Preferred Band", "3", ("0", "1. No Preference"), ("2", "3. Prefer 5GHz band"), ("3", "4. Prefer 6GHz band"));
        Assert.Null(NetworkRules.WifiFix(six, WifiBand.Ghz5)); // préfère déjà le 6 GHz
        Assert.Equal("2", NetworkRules.Prefer5GhzValue(Prop(Wifi, "BandPreference", "Bande préférée", "0", ("0", "Aucune"), ("2", "Préférer la bande 5 GHz"))));
    }

    [Fact]
    public void Bandes_WiFi_et_VPN_reconnus()
    {
        Assert.Equal(WifiBand.Ghz24, NetworkRules.BandFromFrequencyKhz(2_437_000));
        Assert.Equal(WifiBand.Ghz5, NetworkRules.BandFromFrequencyKhz(5_180_000));
        Assert.Equal(WifiBand.Ghz6, NetworkRules.BandFromFrequencyKhz(5_955_000));
        Assert.Equal(WifiBand.Ghz24, NetworkRules.BandFromChannel(6));
        Assert.Equal(WifiBand.Ghz5, NetworkRules.BandFromChannel(36));
        Assert.Equal(-60, NetworkRules.QualityToDbm(80));

        Assert.True(NetworkRules.IsVpn("NordLynx", "NordLynx Tunnel"));
        Assert.True(NetworkRules.IsVpn("Ethernet 3", "WireGuard Tunnel"));
        Assert.True(NetworkRules.IsVpn("ProtonVPN", "TAP-Windows Adapter V9"));
        Assert.False(NetworkRules.IsVpn("Ethernet", "Realtek PCIe GbE Family Controller"));
        Assert.True(NetworkRules.IsVirtual("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter"));
        Assert.False(NetworkRules.IsVirtual("Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz"));
    }

    // ---------- Réglages ----------

    [Fact]
    public void Carte_reseau_economies_coupees_un_seul_redemarrage_puis_annulation_exacte()
    {
        SetUpEthernet();
        var setting = new NicPowerSavingSetting(Ctx, _net);
        Assert.Null(setting.UnavailableReason());
        Assert.False(setting.IsApplied());

        setting.Apply();
        Assert.Single(_net.Calls); // une seule coupure pour la carte
        Assert.Equal([("*EEE", "0"), ("EnableGreenEthernet", "0")], _net.Calls[0].Values);
        Assert.True(setting.IsApplied());
        Assert.Equal("1", _backup.GetOriginal(setting.Id, $"text:nic:{Eth}:*EEE")?.Text);
        Assert.Equal("1", _net.Properties.Single(p => p.Keyword == "*WakeOnMagicPacket").RegistryValue); // jamais touché
        Assert.Empty(_reg.Values); // aucune écriture directe dans le registre

        setting.Revert();
        Assert.Equal([("*EEE", "1"), ("EnableGreenEthernet", "1")], _net.Calls[1].Values.OrderBy(v => v.Keyword, StringComparer.Ordinal));
        Assert.Null(_backup.Get(setting.Id));
        Assert.False(setting.IsApplied());
    }

    [Fact]
    public void Seulement_les_vraies_cartes_connectees()
    {
        SetUpEthernet();
        _net.AdapterList[0] = _net.AdapterList[0] with { Up = false };
        _net.AdapterList.Add(Adapter(Vpn, NetKind.Other, physical: false, name: "NordLynx", desc: "NordLynx Tunnel"));
        _net.Properties.Add(Prop(Vpn, "*EEE", "Energy Efficient Ethernet", "1", OnOffEn));
        var setting = new NicPowerSavingSetting(Ctx, _net);
        Assert.NotNull(setting.UnavailableReason()); // carte débranchée, VPN ignoré
        Assert.True(setting.IsApplied());
        setting.Apply();
        Assert.Empty(_net.Calls);
    }

    [Fact]
    public void Carte_retiree_avant_l_annulation_et_refus_de_Windows()
    {
        SetUpEthernet();
        var setting = new NicPowerSavingSetting(Ctx, _net);
        setting.Apply();
        _net.AdapterList.Clear(); // carte enlevée du PC
        setting.Revert();
        Assert.Null(_backup.Get(setting.Id));
        Assert.Contains(_log.Lines, l => l.StartsWith("WARN") && l.Contains("absente"));

        // Windows refuse : l'application échoue, rien n'est modifié.
        _net.Properties.Clear();
        SetUpEthernet();
        _net.FailSet = true;
        var engine = new SettingsEngine(Ctx, [setting], () => DateTime.UtcNow);
        var result = engine.Apply(setting);
        Assert.False(result.Success);
        Assert.Equal("1", _net.Properties.Single(p => p.Keyword == "*EEE").RegistryValue);
    }

    [Fact]
    public void WiFi_roaming_et_bande_annulables_jamais_sur_l_Ethernet()
    {
        SetUpEthernet();
        _net.AdapterList.Add(Adapter(Wifi, NetKind.Wifi, name: "Wi-Fi", desc: "Intel(R) Wi-Fi 6 AX201 160MHz"));
        _net.Properties.Add(Prop(Wifi, "RoamAggressiveness", "Roaming Aggressiveness", "2", ("0", "1. Lowest"), ("2", "3. Medium"), ("4", "5. Highest")));
        _net.Properties.Add(Prop(Wifi, "RoamingPreferredBandType", "Preferred Band", "0", ("0", "1. No Preference"), ("2", "3. Prefer 5GHz band")));
        _net.Link = new WifiLink(80, -55, WifiBand.Ghz24, 6, 300);
        var setting = new WifiRoamingSetting(Ctx, _net);
        setting.Apply();
        var call = Assert.Single(_net.Calls);
        Assert.Equal(Wifi, call.Guid);
        Assert.Equal([("RoamAggressiveness", "0"), ("RoamingPreferredBandType", "2")], call.Values);
        setting.Revert();
        Assert.Equal("2", _net.Properties.Single(p => p.Keyword == "RoamAggressiveness").RegistryValue);

        // Connecté en 6 GHz : seule l'agressivité du roaming change.
        _net.Calls.Clear();
        _net.Link = new WifiLink(80, -55, WifiBand.Ghz6, 37, 1200);
        setting.Apply();
        Assert.Equal([("RoamAggressiveness", "0")], Assert.Single(_net.Calls).Values);
    }

    [Fact]
    public void Envoi_P2P_par_la_strategie_officielle_annulable_et_jamais_contre_une_organisation()
    {
        var setting = new DeliveryOptimizationSetting(Ctx);
        Assert.False(setting.IsApplied());
        setting.Apply();
        Assert.Equal(0, _reg.Get(DeliveryOptimizationSetting.PolicyPath)!.Number);
        Assert.True(setting.IsApplied());
        setting.Revert();
        Assert.Null(_reg.Get(DeliveryOptimizationSetting.PolicyPath)); // absente avant : supprimée

        _reg.Set(DeliveryOptimizationSetting.PolicyPath, RegValue.DWord(3)); // imposé par une organisation
        Assert.NotNull(setting.UnavailableReason());
        Assert.Throws<InvalidOperationException>(setting.Apply);
        Assert.Equal(3, _reg.Get(DeliveryOptimizationSetting.PolicyPath)!.Number);

        _reg.Set(DeliveryOptimizationSetting.PolicyPath, RegValue.DWord(99));
        Assert.True(setting.IsApplied());
        Assert.Null(setting.UnavailableReason());
    }

    [Fact]
    public void Tout_annuler_remet_les_reglages_reseau()
    {
        SetUpEthernet();
        var settings = NetworkSettings.Create(Ctx, _net);
        var engine = new SettingsEngine(Ctx, settings, () => DateTime.UtcNow);
        foreach (var s in settings) engine.Apply(s);
        Assert.NotNull(_reg.Get(DeliveryOptimizationSetting.PolicyPath));
        Assert.All(engine.RevertAll(), r => Assert.True(r.Success));
        Assert.Null(_reg.Get(DeliveryOptimizationSetting.PolicyPath));
        Assert.Equal("1", _net.Properties.Single(p => p.Keyword == "*EEE").RegistryValue);
        Assert.Empty(_backup.Entries);
    }

    // ---------- Diagnostic ----------

    private static NetworkData Data(NetAdapterInfo? adapter = null, WifiLink? wifi = null) =>
        new("1.1.1.1", 40, 40, 14, 1, 2, adapter?.Kind == NetKind.Wifi, Adapter: adapter, Wifi: wifi);

    private static DiagCheck Row(IReadOnlyList<DiagCheck> checks, string title) => checks.Single(c => c.Title == title);

    [Fact]
    public void Diagnostic_WiFi_signal_bande_et_reglages_de_la_carte()
    {
        var wifi = Adapter(Wifi, NetKind.Wifi, desc: "Intel(R) Wi-Fi 6 AX201");
        var checks = DiagnosticAnalyzer.Network(Data(wifi, new WifiLink(90, -52, WifiBand.Ghz5, 36, 866)) with { WifiTuning = [] });
        Assert.Equal("Wi-Fi 5 GHz — 1 Gb/s", Row(checks, "Type de connexion").Value);
        Assert.Equal(DiagStatus.Green, Row(checks, "Signal Wi-Fi").Status);
        Assert.Equal(DiagStatus.Green, Row(checks, "Bande Wi-Fi").Status);
        Assert.DoesNotContain(checks, c => c.Title == "Réglages Wi-Fi de la carte");

        var weak = DiagnosticAnalyzer.Network(Data(wifi, new WifiLink(40, -74, WifiBand.Ghz24, 6, 72)) with { WifiTuning = ["Roaming Aggressiveness : 3. Medium"] });
        Assert.Equal(DiagStatus.Red, Row(weak, "Signal Wi-Fi").Status);
        Assert.Equal("40 % (-74 dBm)", Row(weak, "Signal Wi-Fi").Value);
        Assert.Equal(DiagStatus.Orange, Row(weak, "Bande Wi-Fi").Status);
        Assert.Equal(DiagFix.Gaming, Row(weak, "Bande Wi-Fi").Fix);
        Assert.Equal(DiagFix.Gaming, Row(weak, "Réglages Wi-Fi de la carte").Fix);
        // Sans dBm : qualité de Windows convertie (60 % ≈ -70 dBm → orange).
        Assert.Equal(DiagStatus.Orange, DiagnosticAnalyzer.Wifi(new WifiLink(60, null, WifiBand.Ghz5, 40, 400))[0].Status);
    }

    [Fact]
    public void Diagnostic_Ethernet_sous_1_Gbs_economies_d_energie_et_pilote_ancien()
    {
        var eth = Adapter(Eth, NetKind.Ethernet) with { LinkSpeedBps = 100_000_000, DriverDate = new DateTime(2021, 1, 10) };
        var checks = DiagnosticAnalyzer.Network(Data(eth) with { PowerSaving = ["Ethernet : Green Ethernet (Enabled)"] }, new DateTime(2026, 12, 1));
        Assert.Equal("Ethernet (câble) — 100 Mb/s", Row(checks, "Type de connexion").Value);
        Assert.Equal(DiagStatus.Orange, Row(checks, "Vitesse de la liaison Ethernet").Status);
        // v1.7.0 : plus de ligne qui pousse à les couper (aucun gain mesurable).
        Assert.DoesNotContain(checks, c => c.Title == "Économies d'énergie de la carte réseau");
        var driver = Row(checks, "Pilote réseau");
        Assert.Equal(DiagStatus.Orange, driver.Status);
        Assert.Equal(DriverPages.Intel, Assert.IsType<DriverPageAction>(driver.Action).Url);

        var fine = DiagnosticAnalyzer.Network(Data(Adapter(Eth, NetKind.Ethernet)) with { PowerSaving = [] }, new DateTime(2026, 12, 1));
        Assert.DoesNotContain(fine, c => c.Title == "Vitesse de la liaison Ethernet");
        Assert.Equal(DiagStatus.Green, Row(fine, "Pilote réseau").Status);
    }

    [Fact]
    public void Diagnostic_envoi_P2P_programmes_VPN_et_serveurs_de_jeu()
    {
        var mb = 1024L * 1024;
        Assert.Equal(DiagStatus.Orange, DiagnosticAnalyzer.DeliveryOptimization(new(null, 3, 2048 * mb)).Status);
        Assert.Contains("2 Go envoyés ce mois-ci", DiagnosticAnalyzer.DeliveryOptimization(new(null, 3, 2048 * mb)).Value);
        Assert.Equal(DiagStatus.Info, DiagnosticAnalyzer.DeliveryOptimization(new(null, null, 0)).Status);
        Assert.Equal(DiagStatus.Green, DiagnosticAnalyzer.DeliveryOptimization(new(0, 3, 0)).Status);
        Assert.Equal(DiagStatus.Green, DiagnosticAnalyzer.DeliveryOptimization(new(null, 0, null)).Status);
        Assert.Equal(DiagFix.None, DiagnosticAnalyzer.DeliveryOptimization(new(3, 3, null)).Fix); // organisation : pas touché

        var programs = DiagnosticAnalyzer.NetworkPrograms([new("steam", 2_000_000), new("chrome", 60_000), new("svchost", 1_000)])!;
        Assert.Equal(DiagStatus.Orange, programs.Status);
        Assert.Equal("steam 16 Mb/s, chrome 480 kb/s", programs.Value);
        Assert.Equal(DiagStatus.Green, DiagnosticAnalyzer.NetworkPrograms([new("svchost", 1_000)])!.Status);
        Assert.Null(DiagnosticAnalyzer.NetworkPrograms(null)); // mesure impossible : pas de ligne

        var vpn = DiagnosticAnalyzer.Virtuals([new("NordLynx", "NordLynx Tunnel", true, true), new("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", false, false)]).ToList();
        Assert.Equal(DiagStatus.Orange, vpn[0].Status);
        Assert.Equal(DiagStatus.Info, vpn[1].Status);
        Assert.Single(DiagnosticAnalyzer.Virtuals([new("Tailscale", "Tailscale Tunnel", true, false)])); // VPN en veille : simple info

        var near = DiagnosticAnalyzer.GameServers([new("Paris", 12.4), new("Francfort", 21), new("Madrid", null)])!;
        Assert.Equal(DiagStatus.Green, near.Status);
        Assert.Equal("Paris 12 ms · Francfort 21 ms · Madrid —", near.Value);
        Assert.Equal(DiagStatus.Red, DiagnosticAnalyzer.GameServers([new("Paris", 95), new("Londres", 110)])!.Status);
        Assert.Equal(DiagStatus.Info, DiagnosticAnalyzer.GameServers([new("Paris", null)])!.Status);
    }

    [Fact]
    public void Bufferbloat_note_et_conseil_QoS_pour_les_box_francaises()
    {
        var good = DiagnosticAnalyzer.Bufferbloat(new BufferbloatResult(12, 25, 30, 900, 600));
        Assert.Equal(DiagStatus.Green, good.Status);
        Assert.StartsWith("+18 ms sous charge", good.Value);
        Assert.DoesNotContain("QoS", good.Explanation);

        var bad = DiagnosticAnalyzer.Bufferbloat(new BufferbloatResult(15, 40, 180, 95, 8));
        Assert.Equal(DiagStatus.Red, bad.Status);
        foreach (var box in new[] { "mafreebox.freebox.fr", "192.168.1.1", "mabbox.bytel.fr", "QoS" }) Assert.Contains(box, bad.Explanation);
        Assert.Equal(DiagStatus.Orange, DiagnosticAnalyzer.Bufferbloat(new BufferbloatResult(15, 70, 40, 300, 100)).Status);
        Assert.Equal(165, new BufferbloatResult(15, 40, 180, 95, 8).WorstIncreaseMs);
        Assert.Equal(DiagStatus.Info, DiagnosticAnalyzer.Bufferbloat(new BufferbloatResult(15, null, null, 0, 0)).Status);
        Assert.Equal(2.5, NetworkLatency.Median([1, 2, 3, 4]));
        Assert.Null(NetworkLatency.Median([]));
    }

    [Fact]
    public async Task Ping_sous_charge_bloque_sur_connexion_limitee_et_avertissement_sur_les_donnees()
    {
        Assert.True(NetworkRules.IsMeteredCost(0x2));      // forfait fixe
        Assert.True(NetworkRules.IsMeteredCost(0x4));      // forfait variable
        Assert.True(NetworkRules.IsMeteredCost(0x40001));  // itinérance
        Assert.False(NetworkRules.IsMeteredCost(0x1));     // illimitée
        Assert.False(NetworkRules.IsMeteredCost(0));       // inconnu
        Assert.NotNull(NetworkLatency.MeteredBlockReason(true));
        Assert.Null(NetworkLatency.MeteredBlockReason(false));
        Assert.Null(NetworkLatency.MeteredBlockReason(null)); // illisible : l'avertissement reste affiché
        Assert.Contains("1 à 2 Go", NetworkLatency.DataWarning);
        Assert.Contains("forfait", NetworkLatency.DataWarning);
        // Refusé dans le test lui-même, avant toute connexion.
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => NetworkLatency.RunBufferbloatAsync("test", true, null));
        Assert.Contains("limitée", e.Message);
        // L'interface vérifie avant d'afficher l'avertissement, puis transmet l'état au test.
        var vm = File.ReadAllText(Path.Combine(Src(), "Unpark", "ViewModels", "DiagnosticViewModel.cs"));
        Assert.True(vm.IndexOf("MeteredBlockReason(metered)", StringComparison.Ordinal) < vm.IndexOf("NetworkLatency.DataWarning", StringComparison.Ordinal));
        Assert.Contains("RunBufferbloatAsync(Unpark.Core.AppInfo.Version, metered, progress)", vm);
    }

    [Fact]
    public void Envoi_P2P_decoche_dans_le_1_clic_avec_l_explication()
    {
        var entry = Classify(NetworkSettings.DeliveryOptimizationId);
        Assert.False(entry.Recommended); // ni dans le mode Recommandé, ni dans « Appliquer les recommandés »
        Assert.Equal(DeliveryOptimizationSetting.ManagedNote, entry.Note);
        Assert.Contains("gérés par votre organisation", DeliveryOptimizationSetting.ManagedNote);
    }

    [Fact]
    public void Lecture_des_envois_P2P_et_debits_en_francais()
    {
        Assert.Equal(1500, DiagnosticParsers.ParseDeliveryOptimizationUpload("""{"DownloadHttpBytes":99,"UploadLanBytes":500,"UploadInternetBytes":1000}"""));
        Assert.Equal(7, DiagnosticParsers.ParseDeliveryOptimizationUpload("""[{"UploadMonthlyInternetBytes":7}]"""));
        Assert.Null(DiagnosticParsers.ParseDeliveryOptimizationUpload("""{"DownloadHttpBytes":99}"""));
        Assert.Null(DiagnosticParsers.ParseDeliveryOptimizationUpload("pas du JSON"));
        Assert.Equal("1 Gb/s", Format.BitRate(1_000_000_000));
        Assert.Equal("2,5 Gb/s", Format.BitRate(2_500_000_000));
        Assert.Equal("100 Mb/s", Format.BitRate(100_000_000));
        Assert.Equal("4,2 Mb/s", Format.BitRate(4_200_000));
    }

    [Fact]
    public void Ancien_diagnostic_relu_et_nouvelles_donnees_gardees()
    {
        var file = Path.Combine(_dir.Path, "diagnostic.json");
        var store = new DiagnosticStore(file, _log);
        var data = new DiagnosticData(DateTime.Now, "Windows 11", null, [], [], null, [], [], [], null,
            Data(Adapter(Eth, NetKind.Ethernet)) with { GameServers = [new("Paris", 12)], TopProcesses = [new("steam", 1)] });
        store.Save(data);
        var back = store.Load()!.Data.Network!;
        Assert.Equal(NetKind.Ethernet, back.Adapter!.Kind);
        Assert.Equal(12, back.GameServers![0].Ms);

        // Fichier d'une version précédente (réseau sans les nouveaux champs) : relu sans erreur.
        File.WriteAllText(file, """{"Format":1,"SavedUtc":"2026-11-30T10:00:00Z","Data":{"Now":"2026-11-30T11:00:00","WindowsVersion":"W","Ram":null,"Displays":[],"Gpus":[],"Stability":null,"Disks":[],"Volumes":[],"GameFolders":[],"Windows":null,"Network":{"Target":"1.1.1.1","Sent":40,"Received":40,"AverageMs":14,"JitterMs":1,"GatewayAverageMs":2,"IsWifi":false}}}""");
        var old = store.Load()!.Data.Network!;
        Assert.Null(old.Adapter);
        Assert.NotEmpty(DiagnosticAnalyzer.Network(old));
    }

    // ---------- Garde-fous ----------

    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    private static IEnumerable<string> Sources(params string[] patterns) =>
        patterns.SelectMany(p => Directory.EnumerateFiles(Src(), p, SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Unpark.Tests{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Aucun_reglage_TCP_placebo_dans_le_code()
    {
        // Seulement dans des commentaires (pour dire qu'on ne les fait pas), jamais dans une chaîne de caractères.
        var placebo = new Regex("\"[^\"\\r\\n]*(TcpAckFrequency|TCPNoDelay|TcpDelAckTicks|NetworkThrottlingIndex|SystemResponsiveness|Tcp1323Opts|DefaultTTL|autotuninglevel|NonBestEffortLimit)[^\"\\r\\n]*\"",
            RegexOptions.IgnoreCase);
        // Seule exception : la détection du Diagnostic (WindowsDefaults.cs), qui signale ces valeurs quand un autre outil les a écrites
        // et propose de les supprimer ou de remettre la valeur de Windows. Aucun réglage d'Unpark ne les écrit.
        // NotDone.cs : texte de « Ce qu'Unpark ne fait pas » (v1.7.0), qui explique pourquoi Unpark ne les fait pas.
        var offenders = Sources("*.cs").Where(f => Path.GetFileName(f) is not ("WindowsDefaults.cs" or "NotDone.cs") && placebo.IsMatch(File.ReadAllText(f))).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Jamais_de_promesse_de_meilleur_hitreg()
    {
        var repo = Path.GetFullPath(Path.Combine(Src(), ".."));
        var files = Sources("*.cs", "*.xaml").Concat([Path.Combine(repo, "README.md"), Path.Combine(repo, "site", "index.html")]);
        var offenders = files.Where(f => Regex.IsMatch(File.ReadAllText(f), @"hit\s*-?\s*reg|enregistrement des (tirs|coups)", RegexOptions.IgnoreCase)).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Reglages_reseau_dans_le_catalogue_Gaming_donc_dans_Tout_annuler()
    {
        var services = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains("NetworkSettings.Create(Context, Network)", services);
        Assert.Matches(@"Gaming = \[\.\. GamingSettings\.Create\([^\]]*\.\. NetworkSettings\.Create", services);
        Assert.Contains(".. Gaming,", services); // le catalogue du moteur (Tout annuler) contient tout le module Gaming
        // Identifiants de sauvegarde : ne jamais les renommer.
        Assert.Equal(["network.nicpowersaving", "network.wifiroaming", "network.deliveryoptimization"],
            NetworkSettings.Create(Ctx, _net).Select(s => s.Id));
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
