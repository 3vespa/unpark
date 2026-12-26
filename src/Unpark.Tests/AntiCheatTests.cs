using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Unpark.Core.Backup;
using Unpark.Core.Cleanup;
using Unpark.Core.Debloat;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;
using Unpark.Core.Settings;
using Unpark.Core.Startup;

namespace Unpark.Tests;

/// <summary>
/// Compatibilité anti-triche (Riot Vanguard, FACEIT, Easy Anti-Cheat, BattlEye) : priorité absolue.
/// Comportement des réglages ET garde-fous sur les sources (aucun pilote, aucune commande de sécurité, aucun processus de jeu).
/// </summary>
public class AntiCheatTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;
    private readonly SettingContext _ctx;

    public AntiCheatTests()
    {
        _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
        _ctx = new SettingContext(_reg, _backup, _log);
    }

    public void Dispose() => _dir.Dispose();

    private void InstallVanguard(string service = "vgk") =>
        _reg.Values[new RegPath(RegHive.LocalMachine, RiotVanguard.ServiceKey(service), "ImagePath")] =
            RegValue.ExpandString(@"\??\C:\Program Files\Riot Vanguard\" + service + ".sys");

    private IReadOnlyList<ISetting> AllRegistrySettings(FakeSystemUi ui) =>
        [.. GamingSettings.Create(_ctx, ui, windowsBuild: 26200), .. GamingSettings.Legacy(_ctx, ui)];

    // ---------- 1. Intégrité de la mémoire ----------

    [Theory]
    [InlineData("vgc")]
    [InlineData("vgk")]
    public void Integrite_de_la_memoire_bloquee_si_Riot_Vanguard_est_installe(string service)
    {
        var hvci = GamingSettings.Create(_ctx, new FakeSystemUi(_reg), 26200).Single(s => s.Id == GamingSettings.MemoryIntegrityId);
        _reg.Values[MemoryIntegritySetting.EnabledPath] = RegValue.DWord(1);
        Assert.Null(((IConditionalSetting)hvci).UnavailableReason());

        InstallVanguard(service);
        Assert.Equal(
            "Riot Vanguard peut exiger l'Intégrité de la mémoire. La désactiver peut bloquer le lancement de Valorant (erreur VAN: RESTRICTION).",
            ((IConditionalSetting)hvci).UnavailableReason());

        // Même appelé directement (moteur, 1 clic, ancien bouton…), rien n'est écrit.
        Assert.Throws<InvalidOperationException>(hvci.Apply);
        var result = new SettingsEngine(_ctx, [hvci], () => DateTime.MinValue).Apply(hvci);
        Assert.False(result.Success);
        Assert.Equal(RegValue.DWord(1), _reg.Get(MemoryIntegritySetting.EnabledPath));
        Assert.Null(_backup.Get(hvci.Id));
    }

    [Fact]
    public void Vanguard_installe_apres_coup_Annuler_reactive_toujours_l_Integrite_de_la_memoire()
    {
        var hvci = GamingSettings.Create(_ctx, new FakeSystemUi(_reg), 26200).Single(s => s.Id == GamingSettings.MemoryIntegrityId);
        _reg.Values[MemoryIntegritySetting.EnabledPath] = RegValue.DWord(1);
        hvci.Apply();
        Assert.Equal(RegValue.DWord(0), _reg.Get(MemoryIntegritySetting.EnabledPath));

        InstallVanguard(); // Valorant installé ensuite
        hvci.Revert();
        Assert.Equal(RegValue.DWord(1), _reg.Get(MemoryIntegritySetting.EnabledPath));
    }

    // ---------- 2. Audit : aucun réglage ne touche aux fonctions exigées par les anti-triche ----------

    /// <summary>TPM, Secure Boot, VBS/HVCI, IOMMU/DMA, virtualisation, Defender, signature des pilotes, services et sécurité Windows.</summary>
    private static readonly string[] ProtectedKeys =
    [
        @"SYSTEM\CurrentControlSet\Control\DeviceGuard",
        @"SYSTEM\CurrentControlSet\Control\CI",
        @"SYSTEM\CurrentControlSet\Control\SecureBoot",
        @"SYSTEM\CurrentControlSet\Control\Lsa",
        @"SYSTEM\CurrentControlSet\Control\Session Manager\Kernel",
        @"SYSTEM\CurrentControlSet\Services\",
        @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard",
        @"SOFTWARE\Policies\Microsoft\Windows Defender",
        @"SOFTWARE\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\TPM",
        @"SOFTWARE\Policies\Microsoft\FVE",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
    ];

    private List<string> ProtectedWrites(IEnumerable<RegPath> before) =>
        _reg.Values.Keys.Except(before)
            .Where(p => ProtectedKeys.Any(k => p.Key.StartsWith(k, StringComparison.OrdinalIgnoreCase)))
            .Select(p => p.ToString()).ToList();

    [Fact]
    public void Avec_Vanguard_aucun_reglage_n_ecrit_dans_les_zones_de_securite()
    {
        InstallVanguard();
        var before = _reg.Values.Keys.ToList();
        var ui = new FakeSystemUi(_reg);
        foreach (var s in AllRegistrySettings(ui))
            new SettingsEngine(_ctx, [s], () => DateTime.MinValue).Apply(s); // refus éventuel : résultat en échec, sans planter
        Assert.Empty(ProtectedWrites(before));
    }

    [Fact]
    public void Sans_Vanguard_seule_l_Integrite_de_la_memoire_touche_a_la_securite_et_jamais_dans_le_1_clic()
    {
        var ui = new FakeSystemUi(_reg);
        foreach (var s in AllRegistrySettings(ui).Where(s => s.Id != GamingSettings.MemoryIntegrityId))
        {
            var before = _reg.Values.Keys.ToList();
            new SettingsEngine(_ctx, [s], () => DateTime.MinValue).Apply(s);
            Assert.True(ProtectedWrites(before).Count == 0, $"{s.Name} écrit dans une zone de sécurité");
        }
        // Le 1 clic exclut l'Intégrité de la mémoire (vérifié dans le code de la page).
        Assert.Contains(GamingSettings.MemoryIntegrityId, Unpark.Core.Modes.HealthyMode.NeverIncluded); // jamais dans le mode Recommandé
    }

    // ---------- Démarrage ----------

    [Theory]
    [InlineData("Riot Vanguard", @"""C:\Program Files\Riot Vanguard\vgtray.exe""", "Riot Vanguard")]
    [InlineData("SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe", "Sécurité Windows")]
    [InlineData("FACEIT", @"""C:\Program Files\FACEIT\FACEIT.exe"" --autostart", "FACEIT")]
    [InlineData("EAC Launcher", @"""C:\Program Files (x86)\EasyAntiCheat\EasyAntiCheat.exe""", "Easy Anti-Cheat")]
    [InlineData("BE", @"""C:\Program Files (x86)\Common Files\BattlEye\BEService.exe""", "BattlEye")]
    public void Demarrage_les_anti_triche_et_Securite_Windows_ne_peuvent_pas_etre_desactives(string name, string command, string owner)
    {
        const string run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        _reg.Values[new RegPath(RegHive.LocalMachine, run, name)] = RegValue.String(command);
        var service = new StartupService(_ctx, new FakeTasks(), new StartupFolders("", ""));
        var entry = service.List().Single(e => e.Name == name);
        Assert.Contains(owner, entry.Protection);

        var (disable, _) = service.Toggle(entry, enable: false);
        Assert.NotNull(((IConditionalSetting)disable).UnavailableReason());
        Assert.False(new SettingsEngine(_ctx, [disable], () => DateTime.MinValue).Apply(disable).Success);
        Assert.True(service.List().Single(e => e.Name == name).Enabled);

        // Le réactiver (s'il avait été désactivé ailleurs) reste possible.
        var (enable, _) = service.Toggle(entry, enable: true);
        Assert.Null(((IConditionalSetting)enable).UnavailableReason());
    }

    [Fact]
    public void Demarrage_un_programme_ordinaire_reste_desactivable()
    {
        Assert.Null(AntiCheat.StartupProtection("Discord", @"""C:\Users\x\AppData\Local\Discord\Update.exe"" --processStart Discord.exe"));
        Assert.Null(AntiCheat.StartupProtection("Steam", @"""C:\Steam\steam.exe"" -silent"));
    }

    // ---------- Debloat ----------

    [Fact]
    public void Debloat_jamais_un_jeu_un_anti_triche_ou_une_appli_inconnue()
    {
        var appx = new FakeAppx()
            .Add("RiotGames.Valorant").Add("Microsoft.624F8B84B80", "Forza Horizon 5") // jeu Game Pass : nom inconnu
            .Add("EasyAntiCheat.Service").Add("BethesdaSoftworks.Starfield").Add("Microsoft.SecHealthUI")
            .Add("Microsoft.GamingServices").Add("Microsoft.XboxIdentityProvider").Add("Microsoft.BingNews");
        var service = new DebloatService(appx, _log, Path.Combine(_dir.Path, "debloat.json"));
        Assert.Equal(["Microsoft.BingNews"], service.Candidates().Select(c => c.Package.Name));

        // Double sécurité : même forcé, refusé.
        var forced = appx.Packages.Where(p => p.Name != "Microsoft.BingNews").Select(p => new DebloatCandidate(p, p.Name, AppPolicy.Recommended));
        Assert.All(service.Remove(forced), r => Assert.False(r.Success));
        Assert.Empty(appx.Removed);
    }

    // ---------- 3. Garanties techniques (sources) ----------

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));

    private static IEnumerable<string> AppSources(string pattern) =>
        new[] { "Unpark", "Unpark.Core" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(Src(), p), pattern, SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static List<string> Offenders(string pattern, string glob = "*.cs", params string[] allowedFiles) =>
        AppSources(glob)
            .Where(f => !allowedFiles.Contains(Path.GetFileName(f)))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), pattern, RegexOptions.IgnoreCase))
            .Select(Path.GetFileName).ToList()!;

    [Fact]
    public void Aucun_pilote_noyau_installe_ni_charge()
    {
        // Seule exception : « hiberfil.sys », fichier de veille prolongée de Windows, dont le Diagnostic lit seulement la taille.
        Assert.Empty(Offenders(@"NtLoadDriver|ZwLoadDriver|CreateService[AW]?\b|SERVICE_KERNEL_DRIVER|pnputil|DriverStore|InstallHinfSection|SetupCopyOEMInf|DiInstallDriver|(?<!""hiberfil)\.sys""|\.inf""", "*.cs"));
        // Aucun fichier de pilote dans le dépôt.
        var root = Path.GetFullPath(Path.Combine(Src(), ".."));
        var drivers = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".sys" or ".inf" or ".cat")
            .ToList();
        Assert.Empty(drivers);
    }

    [Fact]
    public void Aucune_commande_qui_touche_a_la_securite_de_Windows()
    {
        Assert.Empty(Offenders(@"bcdedit|testsigning|nointegritychecks|hypervisorlaunchtype|Set-MpPreference|Add-MpPreference|DisableAntiSpyware|DisableRealtimeMonitoring|Disable-WindowsOptionalFeature|Clear-Tpm|Disable-TpmAutoProvisioning|Confirm-SecureBootUEFI|manage-bde|reagentc"));
        // DISM : seulement dans MaximalSettings.cs, et seulement pour le stockage réservé (option orange du mode Maximal, commande documentée).
        Assert.Empty(Offenders(@"\bdism(\.exe)?\b", "*.cs", "MaximalSettings.cs"));
        var maximal = File.ReadAllText(AppSources("*.cs").Single(f => Path.GetFileName(f) == "MaximalSettings.cs"));
        var dismArgs = Regex.Matches(maximal, @"\.Run\(""DISM\.exe"",\s*(\$?""[^""]+""|GetArgs)").Select(m => m.Groups[1].Value).Distinct().Order().ToList();
        Assert.Equal(["$\"/Online /English /Set-ReservedStorageState /State:{state}\"", "GetArgs"], dismArgs);
        Assert.Contains("public const string GetArgs = \"/Online /English /Get-ReservedStorageState\";", maximal);
        // Seuls programmes lancés : powercfg (plan d'alimentation) et DISM (stockage réservé), plus shutdown/explorer côté interface.
        var runs = AppSources("*.cs").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\.Run\(""([^""]+)""").Select(m => m.Groups[1].Value)).Distinct().Order().ToList();
        Assert.Equal(["DISM.exe", "powercfg.exe"], runs);
    }

    [Fact]
    public void Services_seul_Windows_Update_est_mis_en_pause_le_temps_du_nettoyage()
    {
        Assert.Equal(["wuauserv", "bits"], CleanupService.UpdateServices);
        Assert.Empty(Offenders(@"ServiceController", "*.cs", "WindowsCleanupSystem.cs"));
        // Type de démarrage : seulement ServiceConfig.cs (« Remettre par défaut » du Diagnostic, valeur de Windows de services
        // désactivés par un autre optimiseur, voir WindowsDefaultsTests : jamais « désactivé » écrit par Unpark).
        // v1.6.0 : et le mode Maximal (MaximalSettings.cs), sur un choix explicite, par le même gestionnaire de services (ServiceStartRegistry).
        Assert.Empty(Offenders(@"StartType|ChangeServiceConfig|ServiceStartMode", "*.cs", "ServiceConfig.cs", "WindowsDefaults.cs", "MaximalSettings.cs"));
    }

    [Fact]
    public void Jamais_d_acces_aux_processus_ni_aux_fichiers_des_jeux()
    {
        // Pas d'injection, de lecture/écriture mémoire, de crochet, de débogage ni d'arrêt de processus d'autrui.
        // Seule exception : la vérification du repos (WindowsIdleSampler), en « information limitée » et jamais sur un jeu ou un anti-triche.
        Assert.Empty(Offenders(@"OpenProcess|WriteProcessMemory|ReadProcessMemory|VirtualAllocEx|CreateRemoteThread|SetWindowsHookEx|DebugActiveProcess|NtSuspendProcess|SetPriorityClass|PriorityClass\s*=|ProcessorAffinity",
            "*.cs", "WindowsIdleSampler.cs"));
        var idle = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Idle", "WindowsIdleSampler.cs"));
        Assert.DoesNotMatch(@"WriteProcessMemory|ReadProcessMemory|VirtualAllocEx|CreateRemoteThread|TerminateProcess|\.Kill\(|TotalProcessorTime|\.MainModule|\.Modules", idle);
        Assert.Single(Regex.Matches(idle, @"OpenProcess\(ProcessQueryLimitedInformation"));
        Assert.Contains("private const uint ProcessQueryLimitedInformation = 0x1000;", idle);
        // Jeux et anti-triche écartés AVANT l'ouverture.
        var times = idle[idle.IndexOf("Times(HashSet<string> skip", StringComparison.Ordinal)..];
        Assert.True(times.IndexOf("skip.Contains(name) || AntiCheat.IsAntiCheatProcess(name)) continue;", StringComparison.Ordinal)
                    < times.IndexOf("OpenProcess(", StringComparison.Ordinal));
        // « Fermer » : demande de fermeture de la fenêtre (comme ✕), jamais d'arrêt forcé.
        Assert.Contains("p.CloseMainWindow()", idle);
        // Arrêt de processus : seulement les programmes lancés par Unpark lui-même (powercfg, defrag) en cas de délai dépassé.
        Assert.Empty(Offenders(@"\.Kill\(|TerminateProcess", "*.cs", "CommandRunner.cs", "WindowsDiskSystem.cs"));
        // Bibliothèques de jeux : lues seulement pour savoir sur quel disque sont les jeux (aucune écriture, aucune suppression).
        var diag = File.ReadAllText(Path.Combine(Src(), "Unpark.Core", "Diagnostics", "WindowsDiagnostics.cs"));
        Assert.DoesNotMatch(@"File\.(Write|Delete|Move|Copy)|Directory\.(Delete|Move)", diag);
        // Le Diagnostic n'ouvre plus aucun processus (1.6.4) : ni temps processeur, ni module.
        Assert.DoesNotMatch(@"TotalProcessorTime|\.MainModule|\.Modules\b|OpenProcess", diag);
    }

    [Theory]
    [InlineData("vgc", true)]
    [InlineData("vgtray", true)]
    [InlineData("EasyAntiCheat_EOS", true)]
    [InlineData("BEService", true)]
    [InlineData("FACEITService", true)]
    [InlineData("VALORANT-Win64-Shipping", false)]
    [InlineData("Discord", false)]
    public void Processus_des_anti_triche_reconnus(string name, bool antiCheat) => Assert.Equal(antiCheat, AntiCheat.IsAntiCheatProcess(name));

    [Fact]
    public void Nettoyage_seulement_les_dossiers_temporaires_le_cache_Windows_Update_et_la_corbeille()
    {
        var targets = new CleanupService(new FakeCleanupSystem(), _log, new CleanupPaths(@"C:\T", @"C:\W\Temp", @"C:\W\SoftwareDistribution\Download")).Targets;
        Assert.Equal([@"C:\T", @"C:\W\Temp", @"C:\W\SoftwareDistribution\Download", null], targets.Select(t => t.Folder));
    }

    [Fact]
    public void Bibliotheques_autorisees_aucune_ne_contient_de_pilote()
    {
        var packages = new[] { "Unpark", "Unpark.Core" }
            .SelectMany(p => Regex.Matches(File.ReadAllText(Path.Combine(Src(), p, p + ".csproj")), @"PackageReference Include=""([^""]+)""").Select(m => m.Groups[1].Value))
            .Order().ToList();
        Assert.Equal(["BouncyCastle.Cryptography", "CommunityToolkit.Mvvm", "System.Diagnostics.EventLog", "System.Management", "System.ServiceProcess.ServiceController"], packages);
    }
}
