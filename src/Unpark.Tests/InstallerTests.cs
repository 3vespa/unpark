using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Unpark.Core.Install;
using Unpark.Core.Registry;
using Unpark.Core.Updates;

namespace Unpark.Tests;

/// <summary>
/// Installateur (v1.0.0) : logique de l'appli (version installée, version affichée) et garde-fous sur installer/unpark.nsi
/// et les scripts. L'assistant NSIS lui-même ne s'exécute que sur Windows : ces tests vérifient le script, pas son exécution.
/// </summary>
public class InstallerTests
{
    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));
    private static string Nsi => Read("installer", "unpark.nsi");

    // ---------- Version installée (appli) ----------

    private static FakeRegistry Installed(string location)
    {
        var reg = new FakeRegistry();
        reg.Values[InstalledCopy.InstallLocation] = RegValue.String(location);
        reg.Values[InstalledCopy.DisplayVersion] = RegValue.String("1.0.0");
        return reg;
    }

    [Theory]
    [InlineData(@"C:\Program Files\Unpark", @"C:\Program Files\Unpark\Unpark.exe", true)]
    [InlineData(@"C:\Program Files\Unpark\", @"c:\program files\unpark\Unpark.exe", true)]  // casse et barre finale ignorées
    [InlineData(@"C:\Program Files\Unpark", @"C:\Users\x\Downloads\Unpark-v1.0.0.exe", false)] // exe portable lancé ailleurs
    [InlineData(@"C:\Program Files\Unpark", null, false)]
    public void Version_installee_reconnue_par_son_dossier(string location, string? exe, bool installed)
    {
        if (!OperatingSystem.IsWindows() && exe is not null)
        {
            // Sous Linux, Path ne comprend pas « C:\… » : on compare la même logique avec des chemins Linux équivalents.
            location = location.Replace(@"C:\", "/c/", StringComparison.OrdinalIgnoreCase).Replace('\\', '/');
            exe = exe.Replace(@"C:\", "/c/", StringComparison.OrdinalIgnoreCase).Replace('\\', '/');
            if (installed) { location = location.ToLowerInvariant(); exe = exe.ToLowerInvariant(); }
        }
        Assert.Equal(installed, InstalledCopy.IsInstalled(Installed(location), exe));
    }

    [Fact]
    public void Sans_installation_rien_n_est_reconnu_ni_ecrit()
    {
        var reg = new FakeRegistry();
        Assert.False(InstalledCopy.IsInstalled(reg, "/c/Program Files/Unpark/Unpark.exe"));
        Assert.False(InstalledCopy.SyncDisplayVersion(reg, "/c/Program Files/Unpark/Unpark.exe", "1.0.1", new MemoryLog()));
        Assert.Empty(reg.Values);
    }

    [Fact]
    public void Apres_une_mise_a_jour_automatique_la_version_affichee_est_corrigee()
    {
        var reg = Installed("/opt/Unpark");
        Assert.True(InstalledCopy.SyncDisplayVersion(reg, "/opt/Unpark/Unpark.exe", "1.0.1", new MemoryLog()));
        Assert.Equal(RegValue.String("1.0.1"), reg.Get(InstalledCopy.DisplayVersion));
        Assert.False(InstalledCopy.SyncDisplayVersion(reg, "/opt/Unpark/Unpark.exe", "1.0.1", new MemoryLog())); // déjà à jour
        // Exe portable lancé ailleurs : la version installée n'est jamais touchée.
        Assert.False(InstalledCopy.SyncDisplayVersion(reg, "/home/x/Unpark-v1.0.2.exe", "1.0.2", new MemoryLog()));
        Assert.Equal(RegValue.String("1.0.1"), reg.Get(InstalledCopy.DisplayVersion));
    }

    // ---------- Mise à jour automatique : l'installateur n'est jamais pris pour une mise à jour ----------

    [Fact]
    public void Release_avec_installateur_la_mise_a_jour_prend_toujours_l_exe()
    {
        var json = """
            { "tag_name": "v1.0.0", "draft": false, "prerelease": false, "assets": [
              { "name": "Unpark-Setup-v1.0.0.exe", "size": 64000000 }, { "name": "Unpark-Setup-v1.0.0.exe.sig", "size": 245 },
              { "name": "Unpark-v1.0.0.exe", "size": 71000000 }, { "name": "Unpark-v1.0.0.exe.sig", "size": 245 } ] }
            """;
        var info = UpdateService.ParseLatestRelease(json, "0.14.0")!;
        Assert.EndsWith("/Unpark-v1.0.0.exe", info.ExeUrl.ToString());
        Assert.EndsWith("/Unpark-v1.0.0.exe.sig", info.SignatureUrl.ToString());
        Assert.Equal(71000000, info.ExeSize);
    }

    [Fact]
    public void Signature_de_l_installateur_refusee_comme_mise_a_jour()
    {
        var signer = new TestSigner();
        var setup = new UpdateManifest("1.0.0", "Unpark-Setup-v1.0.0.exe", 64000000, new string('a', 64));
        Assert.Throws<UpdateRejectedException>(() => UpdateManifest.ParseAndVerify(signer.Sign(setup), signer.PublicKey));
    }

    // ---------- installer/unpark.nsi ----------

    [Fact]
    public void Installateur_droits_admin_registre_64_bits_Program_Files_et_nom_fixe()
    {
        var nsi = Nsi;
        Assert.Contains("RequestExecutionLevel admin", nsi);
        Assert.Contains("Unicode True", nsi);
        Assert.Contains("InstallDir \"$PROGRAMFILES64\\Unpark\"", nsi);
        Assert.Equal(2, Regex.Matches(nsi, @"SetRegView 64").Count); // installateur et désinstalleur
        Assert.DoesNotMatch(@"(?m)^\s*InstallDirRegKey", nsi); // lirait la vue 32 bits : le dossier existant est relu dans .onInit
        Assert.Contains("ReadRegStr $0 HKLM \"${UNINST_KEY}\" \"InstallLocation\"", nsi);
        Assert.Contains("File \"/oname=Unpark.exe\" \"${EXE}\"", nsi);
        Assert.Contains("!insertmacro MUI_LANGUAGE \"French\"", nsi);
        Assert.DoesNotMatch(@"(?im)^\s*!addplugindir|::(?!Create|Show)\w+", nsi.Replace("nsDialogs::Create", "").Replace("nsDialogs::Show", "")); // aucun module tiers
    }

    [Fact]
    public void Applications_installees_meme_cle_que_l_appli_editeur_Unpark_icone_version_desinstalleur()
    {
        var nsi = Nsi;
        var key = Regex.Match(nsi, @"!define UNINST_KEY ""([^""]+)""").Groups[1].Value;
        Assert.Equal(InstalledCopy.UninstallKey, key, ignoreCase: true);
        Assert.Contains("!define PUBLISHER \"Unpark\"", nsi);
        foreach (var value in new[] { "DisplayName", "DisplayIcon", "DisplayVersion", "Publisher", "InstallLocation", "UninstallString",
                                      "QuietUninstallString", "URLInfoAbout", "NoModify", "NoRepair", "EstimatedSize" })
            Assert.Matches($@"WriteReg(Str|DWORD) HKLM ""\$\{{UNINST_KEY\}}"" ""{value}""", nsi);
        Assert.Contains("\"DisplayIcon\" \"$INSTDIR\\Unpark.exe,0\"", nsi);
        Assert.Contains("DeleteRegKey HKLM \"${UNINST_KEY}\"", nsi);
    }

    [Fact]
    public void Assistant_en_francais_avec_les_options_demandees_et_le_logo()
    {
        var nsi = Nsi;
        Assert.Contains("!insertmacro MUI_PAGE_WELCOME", nsi);
        Assert.Contains("!insertmacro MUI_PAGE_DIRECTORY", nsi);
        Assert.Contains("\"Créer un raccourci sur le bureau\"", nsi);
        Assert.Contains("\"Lancer Unpark à la fin\"", nsi);
        Assert.Contains("!insertmacro MUI_PAGE_FINISH", nsi);
        Assert.Contains("CreateShortcut \"$SMPROGRAMS\\Unpark.lnk\"", nsi);
        Assert.Contains("CreateShortcut \"$DESKTOP\\Unpark.lnk\"", nsi);
        Assert.Contains("!define MUI_ICON \"../src/Unpark/Assets/Unpark.ico\"", nsi);
        Assert.Contains("!define MUI_UNICON \"../src/Unpark/Assets/Unpark.ico\"", nsi);
        // Images de l'assistant aux dimensions attendues par NSIS (164×314 et 150×57), BMP 24 bits.
        foreach (var (name, w, h) in new[] { ("welcome.bmp", 164, 314), ("header.bmp", 150, 57) })
        {
            var bmp = File.ReadAllBytes(Path.Combine(Root(), "installer", name));
            Assert.Equal((byte)'B', bmp[0]);
            Assert.Equal(w, BitConverter.ToInt32(bmp, 18));
            Assert.Equal(h, BitConverter.ToInt32(bmp, 22));
            Assert.Equal(24, BitConverter.ToInt16(bmp, 28));
        }
    }

    [Fact]
    public void Desinstalleur_Tout_annuler_puis_donnees_puis_seulement_ses_propres_fichiers()
    {
        var nsi = Nsi;
        var uninstall = nsi[nsi.IndexOf("Section \"Uninstall\"", StringComparison.Ordinal)..];
        var app = Read("src", "Unpark", "App.xaml.cs");
        var arg = Regex.Match(app, @"UninstallRevertArg = ""([^""]+)""").Groups[1].Value;
        Assert.Equal("--tout-annuler", arg);

        var revert = uninstall.IndexOf("Remettre les réglages Windows comme avant Unpark ?", StringComparison.Ordinal);
        var exec = uninstall.IndexOf($"ExecWait '\"$INSTDIR\\Unpark.exe\" {arg}'", StringComparison.Ordinal);
        var data = uninstall.IndexOf("Supprimer aussi tes données Unpark ?", StringComparison.Ordinal);
        var delete = uninstall.IndexOf("Delete \"$INSTDIR\\Unpark.exe\"", StringComparison.Ordinal);
        Assert.True(revert >= 0 && exec > revert && data > exec && delete > data, "ordre : réglages, puis données, puis suppression");
        // Données : « Non » (garder) par défaut ; jamais de suppression récursive en dehors de %AppData%\Unpark.
        Assert.Equal(2, Regex.Matches(uninstall, "MB_DEFBUTTON2").Count);
        Assert.Equal(["RMDir /r \"$APPDATA\\Unpark\""], Regex.Matches(nsi, @"RMDir /r [^\r\n]+").Select(m => m.Value.Trim()));
        Assert.Contains("RMDir \"$INSTDIR\"", uninstall); // dossier supprimé seulement s'il est vide
        // Mode silencieux : ni « Tout annuler » ni suppression des données (choix prudents).
        Assert.Equal(2, Regex.Matches(uninstall, @"\$\{IfNot\} \$\{Silent\}").Count);
    }

    [Fact]
    public void Unpark_ouvert_l_installateur_et_le_desinstalleur_demandent_de_le_fermer()
    {
        var nsi = Nsi;
        Assert.Contains("!insertmacro WaitUnparkClosed \"\"", nsi);
        Assert.Contains("!insertmacro WaitUnparkClosed \"un.\"", nsi);
        Assert.Contains("Call WaitUnparkClosed", nsi);
        Assert.Contains("Call un.WaitUnparkClosed", nsi);
        Assert.Contains("Delete \"$INSTDIR\\Unpark.exe.old\"", nsi); // restes d'une mise à jour automatique
    }

    [Fact]
    public void Installateur_livre_la_licence_et_ne_touche_au_desinstalleur_que_sur_demande()
    {
        var nsi = Nsi;
        Assert.Contains("File \"/oname=LICENSE.txt\" \"..\\LICENSE\"", nsi);
        Assert.Contains("Delete \"$INSTDIR\\LICENSE.txt\"", nsi);
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", Read("LICENSE"));
        Assert.Contains("Version 3, 29 June 2007", Read("LICENSE"));
        // Signature du désinstalleur (GitHub Actions) : chaque !uninstfinalize est sous une option, jamais actif par défaut.
        var hooks = Regex.Matches(nsi, @"(?m)^\s*!ifdef (\w+)\s*\r?\n(?:\s*;[^\n]*\n)*\s*!uninstfinalize ");
        Assert.Equal(2, hooks.Count);
        Assert.Equal(["UNINSTALLER_OUT", "SIGNED_UNINSTALLER"], hooks.Select(m => m.Groups[1].Value));
        Assert.Equal(2, Regex.Matches(nsi, @"(?m)^\s*!uninstfinalize ").Count);
        Assert.Contains("authenticode-same.py\" \"%1\" \"${SIGNED_UNINSTALLER}\" --copy' = 0", nsi);
    }

    [Fact]
    public void Compilation_GitHub_ne_publie_rien_et_ne_signe_que_les_tags_avec_SignPath_configure()
    {
        var wf = Read(".github", "workflows", "build.yml");
        Assert.Contains("./build.sh --ci", wf);
        Assert.Contains("runs-on: ubuntu-24.04", wf); // machines hébergées par GitHub (exigence SignPath)
        Assert.Contains("SIGN: ${{ startsWith(github.ref, 'refs/tags/v') && vars.SIGNPATH_ORGANIZATION_ID != '' }}", wf);
        var code = Regex.Replace(wf, @"(?m)^\s*#.*$", ""); // commentaires retirés
        Assert.DoesNotMatch(@"gh release|softprops|action-gh-release|contents: write", code); // aucune release
        Assert.Equal(2, Regex.Matches(wf, @"uses: signpath/github-action-submit-signing-request@").Count);
        Assert.Equal(2, Regex.Matches(wf, @"(?m)^\s+if: env\.SIGN == 'true'\r?\n\s+uses: signpath/").Count); // jamais sans la condition
        foreach (var name in new[] { "binaires", "installateur" })
            Assert.Contains("product-name=\"Unpark\"", Read(".signpath", "artifact-configurations", $"{name}.xml"));
        var build = Read("build.sh");
        Assert.Contains("-DUNINSTALLER_OUT=\"$ROOT/releases/uninstall.exe\"", build);
    }

    // ---------- Scripts ----------

    [Fact]
    public void Build_et_publication_integrent_et_signent_l_installateur()
    {
        var build = Read("build.sh");
        Assert.Contains("makensis -V2 -WX", build);
        Assert.Contains("SETUP=\"releases/Unpark-Setup-v$VERSION.exe\"", build);
        var prepare = Read("scripts", "prepare-release.sh");
        Assert.Contains("scripts/sign-update.sh \"$SETUP\" \"$VERSION\"", prepare);
        Assert.Contains("scripts/sign-update.sh \"$EXE\" \"$VERSION\"", prepare);
        Assert.Contains("gh release create v$VERSION \"$SETUP\" \"$SETUP_SIG\" \"$EXE\" \"$SIG\"", prepare);
        Assert.Contains("Unpark-Setup-v$VERSION.exe", Read("scripts", "sign-update.sh"));
        // Site : installateur en avant (bouton principal), exe portable en lien secondaire.
        var site = Read("site", "index.html");
        Assert.Matches(@"class=""btn btn-big"" href=""[^""]*Unpark-Setup-v[^""]*"" data-r-href=""setup-url""", site);
        Assert.Contains("data-r-href=\"url\">Version portable (exe seul)</a>", site);
    }
}
