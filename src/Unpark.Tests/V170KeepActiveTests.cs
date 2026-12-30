using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Bilan;
using Unpark.Core.Modes;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.7.0 : section « Garder actif » de Réglages manuels. « Carte réseau toujours active » et « Périphériques USB toujours actifs » :
/// cochés par défaut sur PC fixe, décochés sur portable, jamais dans le mode Recommandé, annulables par « Tout annuler ».
/// </summary>
public sealed class V170KeepActiveTests : IDisposable
{
    private const string Eth = "{11111111-1111-1111-1111-111111111111}";
    private static readonly (string, string)[] OnOff = [("1", "Enabled"), ("0", "Disabled")];

    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly FakePower _pc = new();
    private readonly FakeNetworkApi _net = new();
    private readonly BackupStore _backup;

    public V170KeepActiveTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);
    private UsbAlwaysOnSetting Usb() => new(Ctx, _pc, _pc);
    private NicPowerSavingSetting Nic() => new(Ctx, _net);
    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    private void SetUpEthernet(bool turnOffAllowed = true)
    {
        _net.AdapterList.Add(new NetAdapterInfo("Ethernet", "Realtek PCIe GbE Family Controller", Eth, 5, NetKind.Ethernet, true, true,
            1_000_000_000, new DateTime(2025, 9, 1), "1.2.3"));
        foreach (var (k, d) in new[] { ("*EEE", "Energy Efficient Ethernet"), ("EnableGreenEthernet", "Green Ethernet") })
            _net.Properties.Add(new NetAdvancedProperty(Eth, "Ethernet", k, d, "Enabled", "1", OnOff.Select(v => v.Item1).ToList(), OnOff.Select(v => v.Item2).ToList()));
        _net.TurnOff[Eth] = turnOffAllowed;
    }

    private sealed class Dummy(string id) : ISetting
    {
        public string Id => id;
        public string Name => id;
        public string Description => id;
        public bool RequiresRestart => false;
        public bool IsApplied() => false;
        public void Apply() { }
        public void Revert() { }
    }

    // ---------- Catalogue ----------

    [Theory]
    [InlineData(NetworkSettings.NicPowerSavingId)]
    [InlineData(UsbAlwaysOnSetting.SettingId)]
    public void Garder_actif_coche_sur_PC_fixe_decoche_sur_portable_jamais_dans_le_mode_Recommande(string id)
    {
        Assert.False(SettingCatalog.IsRetired(id));
        Assert.Null(RetiredSettings.Reason(id));

        var desktop = SettingCatalog.Describe(new Dummy(id), null, hagsRecommended: true, new DeviceForm(false, false, [], [3], false))!;
        Assert.Equal(SettingTheme.KeepActive, desktop.Theme);
        Assert.True(desktop.Recommended);
        Assert.Null(desktop.Note);

        var laptop = SettingCatalog.Describe(new Dummy(id), null, hagsRecommended: true, new DeviceForm(true, false, [], [10], true))!;
        Assert.Equal(SettingTheme.KeepActive, laptop.Theme);
        Assert.False(laptop.Recommended);
        Assert.Equal(SettingCatalog.KeepActiveLaptopNote, laptop.Note);

        Assert.Empty(HealthyMode.Select([desktop]));
        Assert.Equal("Garder actif", SettingCatalog.Title(SettingTheme.KeepActive));
    }

    [Fact]
    public void Textes_demandes_et_aucun_gain_promis()
    {
        Assert.Equal("Carte réseau toujours active", Nic().Name);
        Assert.StartsWith("Windows ne peut plus mettre ta carte réseau en veille. Aucun gain de FPS ni de ping prouvé, mais ça évite les rares coupures liées à la veille.", Nic().Description);
        Assert.Equal("Périphériques USB toujours actifs", Usb().Name);
        Assert.StartsWith("Évite qu'une souris, un clavier ou un micro se déconnecte. Aucun gain de FPS.", Usb().Description);
        Assert.False(UsbAlwaysOnSetting.SettingId.StartsWith("power.")); // pas filtré avec les plans d'alimentation
    }

    // ---------- Carte réseau ----------

    [Fact]
    public void Carte_reseau_veille_interdite_et_EEE_coupe_puis_annulation_exacte()
    {
        SetUpEthernet();
        var nic = Nic();
        Assert.False(nic.IsApplied());

        var engine = new SettingsEngine(Ctx, [nic], () => DateTime.UtcNow.AddHours(-1));
        Assert.True(engine.Apply(nic).Success);
        Assert.Single(_net.Calls); // une seule coupure de la carte
        Assert.Equal([(Eth, false)], _net.TurnOffCalls);
        Assert.False(_net.TurnOff[Eth]);
        Assert.All(_net.Properties, p => Assert.Equal("0", p.RegistryValue));
        Assert.True(nic.IsApplied());

        engine.RevertAll();
        Assert.True(_net.TurnOff[Eth]);
        Assert.Equal((Eth, true), _net.TurnOffCalls[^1]);
        Assert.All(_net.Properties, p => Assert.Equal("1", p.RegistryValue));
        Assert.Null(_backup.Get(nic.Id));
    }

    [Fact]
    public void Carte_deja_sans_veille_seul_EEE_change_et_l_annulation_ne_touche_pas_la_veille()
    {
        SetUpEthernet(turnOffAllowed: false);
        var nic = Nic();
        nic.Apply();
        Assert.Empty(_net.TurnOffCalls);
        nic.Revert();
        Assert.Empty(_net.TurnOffCalls);
        Assert.False(_net.TurnOff[Eth]);
    }

    [Fact]
    public void Carte_sans_EEE_mais_veille_autorisee_reste_proposee()
    {
        SetUpEthernet();
        _net.Properties.Clear();
        var nic = Nic();
        Assert.Null(nic.UnavailableReason());
        nic.Apply();
        Assert.False(_net.TurnOff[Eth]);
        Assert.True(nic.IsApplied());
        nic.Revert();
        Assert.True(_net.TurnOff[Eth]);
    }

    // ---------- USB ----------

    [Fact]
    public void USB_veille_selective_coupee_sur_le_plan_actif_puis_Tout_annuler_remet_la_valeur()
    {
        var usb = Usb();
        Assert.Null(usb.UnavailableReason());
        Assert.False(usb.IsApplied());

        var engine = new SettingsEngine(Ctx, [usb], () => DateTime.UtcNow.AddHours(-1));
        Assert.True(engine.Apply(usb).Success);
        Assert.Equal(0u, _pc.ReadAc(PowerSettings.Balanced, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend));
        Assert.Equal(5u, _pc.ReadDc(PowerSettings.Balanced, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend)); // batterie : valeur de Windows
        Assert.DoesNotContain(_pc.Commands, c => c.StartsWith("/setdcvalueindex"));
        Assert.Equal(50u, _pc.ReadAc(PowerSettings.HighPerformance, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend)); // autre plan intact
        Assert.True(usb.IsApplied());

        engine.RevertAll();
        Assert.Equal(5u, _pc.ReadAc(PowerSettings.Balanced, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend));
        Assert.Equal(5u, _pc.ReadDc(PowerSettings.Balanced, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend));
        Assert.Null(_backup.Get(usb.Id));
        Assert.Equal(PowerSettings.Balanced, _pc.Active);
    }

    [Fact]
    public void USB_annule_sur_le_bon_plan_meme_si_le_plan_actif_a_change()
    {
        var usb = Usb();
        usb.Apply();
        _pc.Active = PowerSettings.HighPerformance;
        usb.Revert();
        Assert.Equal(5u, _pc.ReadAc(PowerSettings.Balanced, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend));
        Assert.Equal(50u, _pc.ReadAc(PowerSettings.HighPerformance, UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend));
        Assert.Equal(PowerSettings.HighPerformance, _pc.Active);
    }

    [Fact]
    public void USB_plan_sans_le_reglage_indisponible()
    {
        _pc.Schemes[PowerSettings.Balanced].Values.Remove((UsbAlwaysOnSetting.SubUsb, UsbAlwaysOnSetting.SelectiveSuspend));
        Assert.NotNull(Usb().UnavailableReason());
        Assert.Throws<InvalidOperationException>(() => Usb().Apply());
        Assert.Null(_backup.Get(UsbAlwaysOnSetting.SettingId));
    }

    // ---------- « Ce qu'Unpark ne fait pas » et textes ----------

    [Fact]
    public void Ne_fait_pas_parle_du_gain_promis_et_plus_des_reglages_eux_memes()
    {
        var titles = NotDone.Items.Select(i => i.Title).ToList();
        Assert.Contains(titles, t => t.StartsWith("Présenter ces réglages comme un gain de ping ou de FPS"));
        Assert.DoesNotContain(titles, t => t.Contains("Économies d'énergie de la carte réseau"));
        Assert.DoesNotContain(titles, t => t.Contains("Veille USB"));
        Assert.Equal(24, titles.Count);

        var app = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "AppServices.cs"));
        Assert.Contains("new UsbAlwaysOnSetting(", app);
        Assert.Contains("Garder actif", File.ReadAllText(Path.Combine(Src(), "..", "site", "index.html")));
    }

    [Fact]
    public void Cartes_de_Reglages_manuels_noms_et_textes_a_jour()
    {
        Assert.Equal("Jeux", SettingCatalog.Title(SettingTheme.Games));
        Assert.DoesNotContain("télémétrie", SettingCatalog.Summary(SettingTheme.Privacy));
        Assert.Equal("Remet à la valeur de Windows les services changés par un autre outil. Unpark n'en désactive aucun.",
            SettingCatalog.Summary(SettingTheme.WindowsServices));
        // v1.8.0 : la carte BIOS devient la ligne BIOS de Mon PC (bouton « Redémarrer dans le BIOS »).
        Assert.Contains(new BilanLink(BiosRestart.ButtonText, BilanLinkKind.Bios),
            DriverChecks.Bios(new BiosData("1.0", new DateTime(2020, 1, 1), "AMI"), new Unpark.Core.Diagnostics.BoardData("ASUSTeK COMPUTER INC.", "ROG STRIX B650-A", "ASUS", "System", "AuthenticAMD", "AMD Ryzen 7 7800X3D"), false, new DateTime(2026, 12, 30)).Links);
        Assert.Equal("\uE912", SettingCatalog.Icon(SettingTheme.WindowsServices));
    }
}
