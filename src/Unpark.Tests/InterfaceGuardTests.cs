using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Unpark.Tests;

/// <summary>
/// Garde-fous sur les sources de l'interface (WPF, non compilable sous Linux) : effets coûteux, notifications,
/// échelle de texte et d'espacement, parties du runtime retirées de l'exe.
/// </summary>
public class InterfaceGuardTests
{
    private static string Ui([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "Unpark"));

    private static IEnumerable<string> Files(string pattern) =>
        Directory.EnumerateFiles(Ui(), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Aucun_effet_couteux_ni_fenetre_transparente()
    {
        var offenders = Files("*.xaml")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"AllowsTransparency=""True""|DropShadowEffect|BlurEffect|BitmapEffect"))
            .Select(Path.GetFileName).ToList();
        Assert.Empty(offenders);
    }

    /// <summary>Les seuls succès passés en notification : la liste approuvée. Une erreur ne doit jamais devenir une notification.</summary>
    [Fact]
    public void Notifications_seulement_pour_les_succes_approuves()
    {
        string[] approved =
        [
            // v1.7.0 : plus de boutons de plan Unpark (installer, revenir, supprimer) sur la page Alimentation.
            "Rapport copié", "Résumé copié", "summaryText", "Tout est annulé",
            "result.Message", "Envoi supprimé d'unpark.fr", // v1.8.0 : plus de Nettoyage (« ResultText »)
        ];
        var calls = Files("*.cs")
            .Where(f => !f.EndsWith("Dialogs.cs"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"Dialogs\.Success\((?<arg>[^;]*)\);").Select(m => (File: Path.GetFileName(f), Arg: m.Groups["arg"].Value)))
            .ToList();
        Assert.Equal(approved.Length, calls.Count);
        foreach (var (file, arg) in calls)
        {
            Assert.True(approved.Any(arg.Contains), $"{file} : notification non approuvée : {arg}");
            // « Pas besoin de redémarrer » est un succès ; « Redémarre le PC… » demande une action : fenêtre.
            Assert.DoesNotMatch(@"(?i)échec|impossible|erreur|\{restart\}|redémarre le pc|redémarrage nécessaire", arg);
        }
    }

    [Fact]
    public void Fermeture_pendant_une_operation_attend_et_erreur_fatale_avec_sa_pile()
    {
        // 11/12/2026 : « Dll was not found » à la fermeture après le nettoyage, sans pile dans le journal.
        var window = File.ReadAllText(Path.Combine(Ui(), "MainWindow.xaml.cs"));
        Assert.Contains("if (AppServices.Current.IsBusy)", window); // v1.8.0 : plus d'entretien des lecteurs en fond
        Assert.Contains("e.Cancel = true;", window);
        var app = File.ReadAllText(Path.Combine(Ui(), "App.xaml.cs"));
        Assert.Contains("Détail de l'erreur fatale : {ex}", app);
        Assert.Contains("Détail de l'erreur : {e.Exception}", app);
    }

    [Fact]
    public void Succes_avec_redemarrage_ou_erreurs_restent_des_fenetres()
    {
        var safety = File.ReadAllText(Path.Combine(Ui(), "Services", "SafetyFlow.cs"));
        Assert.Contains("failed.Count == 0 && restart.Length == 0 && skipped.Count == 0) Dialogs.Success(summaryText);", safety);
        Assert.Contains("else if (failed.Count == 0 && skipped.Count == 0) Dialogs.Info(summaryText);", safety);
        Assert.Contains("else Dialogs.Warn(summaryText);", safety);
        Assert.False(File.Exists(Path.Combine(Ui(), "ViewModels", "CleanupViewModel.cs"))); // v1.8.0 : Nettoyage supprimé
    }

    [Fact]
    public void Tailles_de_texte_de_l_echelle_commune()
    {
        int[] scale = [11, 12, 14, 16, 20, 26];
        var odd = Files("*.xaml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"FontSize=""(\d+)""").Select(m => (File: Path.GetFileName(f), Size: int.Parse(m.Groups[1].Value))))
            .Where(x => !scale.Contains(x.Size))
            .Select(x => $"{x.File} : {x.Size}").ToList();
        Assert.Empty(odd);
    }

    [Fact]
    public void Espacements_multiples_de_4_dans_les_pages()
    {
        var views = Files("*.xaml").Where(f => f.Contains($"{Path.DirectorySeparatorChar}Views{Path.DirectorySeparatorChar}") || f.EndsWith("MainWindow.xaml"));
        var odd = views
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\b(?:Margin|Padding)=""([\d,]+)""")
                .SelectMany(m => m.Groups[1].Value.Split(',').Select(int.Parse))
                .Where(v => v > 3 && v % 4 != 0)
                .Select(v => $"{Path.GetFileName(f)} : {v}"))
            .ToList();
        Assert.Empty(odd);
    }

    [Fact]
    public void Icones_Segoe_Fluent_avec_repli_Windows_10()
    {
        var theme = File.ReadAllText(Path.Combine(Ui(), "Themes", "Dark.xaml"));
        Assert.Contains(@"<FontFamily x:Key=""IconFont"">Segoe Fluent Icons, Segoe MDL2 Assets</FontFamily>", theme);
    }

    [Fact]
    public void Identite_d_Unpark_gardee()
    {
        var theme = File.ReadAllText(Path.Combine(Ui(), "Themes", "Dark.xaml"));
        Assert.Contains(@"<Color x:Key=""AccentColor"">#3DDC97</Color>", theme);
        Assert.Contains(@"<Color x:Key=""BgColor"">#0F1115</Color>", theme);
        Assert.Contains(@"x:Key=""LogoTemplate""", theme);
        // Mica seulement derrière le menu : la zone des pages garde le fond sombre.
        var main = File.ReadAllText(Path.Combine(Ui(), "MainWindow.xaml"));
        Assert.Contains(@"<DockPanel Grid.Column=""1"" Background=""{StaticResource BgBrush}"">", main);
    }

    [Fact]
    public void Parties_du_runtime_retirees_de_l_exe_sans_toucher_a_WPF_ni_au_ruban()
    {
        var csproj = File.ReadAllText(Path.Combine(Ui(), "Unpark.csproj"));
        var list = Regex.Match(csproj, @"<UnparkUnusedRuntimeFiles>(.*?)</UnparkUnusedRuntimeFiles>").Groups[1].Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("System.Windows.Forms.dll", list);
        Assert.Contains("WindowsFormsIntegration.dll", list);
        // Jamais ce dont WPF, la mise à jour ou le Debloat ont besoin.
        // Le ruban reste : tous les XAML compilés le citent, et WPF le charge (plantage de la v0.11.0 sans lui).
        foreach (var keep in new[] { "System.Windows.Controls.Ribbon.dll", "System.Windows.Controls.Ribbon.resources.dll", "PresentationFramework.dll", "PresentationCore.dll", "WindowsBase.dll", "System.Xaml.dll",
                                     "System.Drawing.Common.dll", "Microsoft.Windows.SDK.NET.dll", "BouncyCastle.Cryptography.dll", "PresentationUI.dll" })
            Assert.DoesNotContain(keep, list);
        // Pas de code WinForms dans l'appli.
        Assert.DoesNotContain(Files("*.cs"), f => Regex.IsMatch(File.ReadAllText(f), @"System\.Windows\.Forms|System\.Drawing\b"));
        Assert.DoesNotContain("UseWindowsForms", csproj);
    }

    [Fact]
    public void Pages_construites_a_la_demande()
    {
        var main = File.ReadAllText(Path.Combine(Ui(), "ViewModels", "MainViewModel.cs"));
        Assert.DoesNotMatch(@"new (Diagnostic|OneClick|PowerPlan|Gaming|Startup|Cleanup|Debloat|Info)ViewModel\(\)", main);
        Assert.Contains("Page<MyPcViewModel>(", main);
        Assert.Contains("Page<ProblemViewModel>(", main);
    }
}

/// <summary>
/// Bibliothèques citées par les XAML compilés (BAML) : aucune ne doit être retirée de l'exe. Lit les BAML de la dernière
/// compilation s'il y en a (build.sh fait la vérification complète sur l'exe publié, avec scripts/check-baml-assemblies.py).
/// </summary>
public class BamlAssemblyTests
{
    private static string Repo([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [Fact]
    public void Aucune_bibliotheque_citee_par_un_XAML_compile_n_est_retiree_de_l_exe()
    {
        var obj = Path.Combine(Repo(), "src", "Unpark", "obj");
        var bamls = Directory.Exists(obj) ? Directory.EnumerateFiles(obj, "*.baml", SearchOption.AllDirectories).ToList() : [];
        if (bamls.Count == 0) return; // pas encore compilé ici : build.sh vérifie l'exe publié
        var cited = bamls.SelectMany(b => Regex.Matches(File.ReadAllText(b, System.Text.Encoding.Latin1), @"([A-Za-z][\w.]*), Version=\d+\.\d+\.\d+\.\d+")
                .Select(m => m.Groups[1].Value))
            .ToHashSet();
        var csproj = File.ReadAllText(Path.Combine(Repo(), "src", "Unpark", "Unpark.csproj"));
        var removed = Regex.Match(csproj, @"<UnparkUnusedRuntimeFiles>(.*?)</UnparkUnusedRuntimeFiles>").Groups[1].Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Replace(".resources.dll", "").Replace(".dll", "")).ToHashSet();
        Assert.Contains(cited, c => c.EndsWith("PresentationFramework")); // lecture réussie
        // Le nom lu peut être précédé de l'octet de longueur (ex. « aSystem.Windows.Controls.Ribbon ») : on compare la fin.
        var clash = cited.Where(c => removed.Any(r => c == r || c.EndsWith(r) && c.Length == r.Length + 1)).ToList();
        Assert.Empty(clash);
    }

    [Fact]
    public void Le_controle_de_build_sh_detecte_une_bibliotheque_absente()
    {
        var build = File.ReadAllText(Path.Combine(Repo(), "build.sh"));
        Assert.Contains("scripts/check-baml-assemblies.py", build);
        Assert.True(File.Exists(Path.Combine(Repo(), "scripts", "check-baml-assemblies.py")));
    }
}

/// <summary>Icônes de l'interface : aucun carré à la place d'un symbole de police absent.</summary>
public class IconGlyphTests
{
    private static string Ui([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "Unpark"));

    private static string Core([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "Unpark.Core"));

    /// <summary>
    /// Codes vérifiés le 10/12/2026 dans la liste Microsoft de Segoe MDL2 Assets (police livrée avec Windows 10 et 11 ; Segoe
    /// Fluent Icons, sur Windows 11, garde les mêmes codes) : https://learn.microsoft.com/windows/apps/design/style/segoe-ui-symbol-font
    /// </summary>
    private static readonly Dictionary<int, string> Mdl2 = new()
    {
        [0xE713] = "Setting", [0xE71D] = "AllApps", [0xE721] = "Search", [0xE72E] = "Lock", [0xE73E] = "CheckMark",
        [0xE74D] = "Delete", [0xE768] = "Play", [0xE7BA] = "Warning", [0xE7E8] = "PowerButton", [0xE7FC] = "Game",
        [0xE80F] = "Home", [0xE896] = "Download", [0xE8A5] = "Document", [0xE90F] = "Repair", [0xE912] = "Manage", [0xE945] = "LightningBolt",
        [0xE946] = "Info", [0xE950] = "Component", [0xE9CE] = "Unknown", [0xE9D9] = "Diagnostic", [0xE9E9] = "Equalizer", [0xEA39] = "ErrorBadge",
    };

    private static IEnumerable<string> Sources(string root, string pattern) =>
        Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    /// <summary>
    /// Symboles de police (zone privée U+E000–U+F8FF) : chacun est un code vérifié de Segoe MDL2 Assets et s'affiche avec la
    /// police d'icônes. Sinon Windows dessine un carré (bouton « Tous les thèmes » de la v1.5.0, remplacé par une icône dessinée).
    /// </summary>
    [Fact]
    public void Symboles_de_police_seulement_avec_la_police_d_icones_et_presents_dans_MDL2()
    {
        var found = 0;
        foreach (var f in Sources(Ui(), "*.xaml"))
        {
            var text = File.ReadAllText(f);
            Assert.DoesNotMatch(@"[-]", text); // symbole collé tel quel : invisible à la relecture
            foreach (Match m in Regex.Matches(text, @"&#x(?<code>[0-9A-Fa-f]{4});"))
            {
                var code = Convert.ToInt32(m.Groups["code"].Value, 16);
                if (code is < 0xE000 or > 0xF8FF) continue;
                var element = text[text.LastIndexOf('<', m.Index)..(text.IndexOf('>', m.Index) + 1)];
                var where = $"{Path.GetFileName(f)} : U+{code:X4}";
                Assert.True(element.Contains("{StaticResource IconFont}"), $"{where} sans la police d'icônes : {element}");
                Assert.True(Mdl2.ContainsKey(code), $"{where} n'est pas un code vérifié de Segoe MDL2 Assets");
                found++;
            }
        }
        foreach (var f in Sources(Ui(), "*.cs").Concat(Sources(Core(), "*.cs")))
        {
            var text = File.ReadAllText(f);
            Assert.DoesNotMatch(@"[-]", text);
            foreach (Match m in Regex.Matches(text, @"\\u(?<code>[Ee][0-9A-Fa-f]{3}|[Ff][0-8][0-9A-Fa-f]{2})"))
            {
                var code = Convert.ToInt32(m.Groups["code"].Value, 16);
                Assert.True(Mdl2.ContainsKey(code), $"{Path.GetFileName(f)} : U+{code:X4} n'est pas un code vérifié de Segoe MDL2 Assets");
                found++;
            }
        }
        Assert.True(found >= 20, $"{found} symboles trouvés : la recherche ne marche plus");

        // Les trois endroits qui affichent une icône venue du code C# utilisent la police d'icônes.
        Assert.Contains(@"<TextBlock Text=""{Binding Icon}"" FontFamily=""{StaticResource IconFont}""", File.ReadAllText(Path.Combine(Ui(), "MainWindow.xaml")));
        Assert.Contains(@"<TextBlock Text=""{Binding Icon}"" FontFamily=""{StaticResource IconFont}""", File.ReadAllText(Path.Combine(Ui(), "Views", "TweaksView.xaml")));
        Assert.Contains(@"<TextBlock x:Name=""IconGlyph"" FontFamily=""{StaticResource IconFont}""", File.ReadAllText(Path.Combine(Ui(), "Views", "UnparkDialog.xaml")));
        var bound = Sources(Ui(), "*.xaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"<TextBlock[^>]*Text=""\{Binding Icon\}""[^>]*>").Select(m => m.Value)).ToList();
        Assert.Contains(@"Text=""{Binding Icon}"" FontFamily=""{StaticResource IconFont}""", File.ReadAllText(Path.Combine(Ui(), "Views", "ProblemView.xaml"))); // v1.8.0
        Assert.Equal(3, bound.Count);
        Assert.All(bound, e => Assert.Contains("{StaticResource IconFont}", e));
    }

    [Fact]
    public void Bouton_tous_les_themes_avec_icone_dessinee()
    {
        var tweaks = File.ReadAllText(Path.Combine(Ui(), "Views", "TweaksView.xaml"));
        Assert.DoesNotContain("&#xE72B;", tweaks);
        Assert.Contains(@"Data=""{StaticResource ThemesGridGeometry}""", tweaks);
        Assert.Contains(@"<GeometryGroup x:Key=""ThemesGridGeometry""", File.ReadAllText(Path.Combine(Ui(), "Themes", "Dark.xaml")));
    }
}
