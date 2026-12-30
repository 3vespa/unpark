using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Idle;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.7.0 : Unpark règle Windows, il ne l'« optimise » pas. Menus « Réglages recommandés » et « Réglages manuels » ; plus de mot
/// « optimisation / optimiser » dans les textes d'Unpark (appli, site, installateur), sauf les noms officiels de Windows et la page
/// « Ce qu'Unpark ne fait pas » (qui parle des optimiseurs des autres). Textes du document de Frosseur : Test de latence et RAM libre.
/// </summary>
public sealed class V170WordingTests
{
    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    /// <summary>Noms officiels de Windows ou d'un pilote, gardés tels quels pour que l'utilisateur les retrouve.</summary>
    private static readonly string[] WindowsNames =
    [
        "Optimiser les lecteurs", "Optimisation de la distribution", "Optimisation de distribution", "Optimisations pour les jeux",
        "optimisations des jeux en fenêtre", "optimisation planifiée", "Optimisation planifiée", "Optimisé AMD", "Performance Optimizer",
    ];

    [Fact]
    public void Menus_de_la_v1_8_0_Mon_PC_Avant_de_jouer_J_ai_un_probleme()
    {
        // v1.8.0 : trois écrans, puis « Avancé » et « Paramètres » plus petits en bas du menu.
        var menu = Read("src", "Unpark", "ViewModels", "MainViewModel.cs");
        Assert.Contains("Page<MyPcViewModel>(\"Mon PC\"", menu);
        Assert.Contains("Page<BeforeGamingViewModel>(\"Avant de jouer\"", menu);
        Assert.Contains("Page<ProblemViewModel>(\"J'ai un problème\"", menu);
        Assert.Contains("Page<TweaksViewModel>(\"Avancé\", \"\\uE9E9\", secondary: true)", menu);
        Assert.Contains("Page<HomeViewModel>(\"Paramètres\", \"\\uE713\", secondary: true)", menu);
        foreach (var gone in new[] { "(\"Optimiser\"", "\"Réglages recommandés\"", "\"Réglages manuels\"", "\"Bilan\"", "\"Rapports\"" })
            Assert.DoesNotContain(gone, menu);
        Assert.Contains("Text=\"Avancé\"", Read("src", "Unpark", "Views", "TweaksView.xaml"));
    }


    [Fact]
    public void Plus_d_optimisation_dans_les_textes_d_Unpark_sauf_noms_de_Windows()
    {
        var files = new[] { "src/Unpark", "src/Unpark.Core" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root(), d), "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".xaml"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.EndsWith("NotDone.cs"))
            .Concat(Directory.EnumerateFiles(Path.Combine(Root(), "site"), "*.html", SearchOption.AllDirectories).Where(f => !f.EndsWith("ne-fait-pas.html")))
            .Append(Path.Combine(Root(), "installer", "unpark.nsi"));
        var bad = new List<string>();
        foreach (var file in files)
        {
            foreach (var (line, n) in File.ReadLines(file).Select((l, i) => (l, i + 1)))
            {
                var t = line.TrimStart();
                if (t.StartsWith("//") || t.StartsWith("<!--") || t.StartsWith("*")) continue;
                // Seulement les textes (chaînes C#, attributs XAML, texte HTML) : les noms de classes (OptimizeView…) ne sont pas lus par l'utilisateur.
                var text = file.EndsWith(".cs") ? string.Join(" ", Regex.Matches(line, "\"[^\"]*\"").Select(m => m.Value)) : line;
                foreach (var w in WindowsNames) text = text.Replace(w, "", StringComparison.Ordinal);
                if (Regex.IsMatch(text, @"(?i)\boptimi(s|z)(e|er|ation|ations|é|eur|eurs)\b"))
                    bad.Add($"{Path.GetRelativePath(Root(), file)}:{n}: {t}");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Installateur_et_proprietes_de_l_exe_sans_optimisation()
    {
        var nsi = Read("installer", "unpark.nsi");
        Assert.Contains("ton PC bien réglé", nsi);
        Assert.DoesNotMatch("(?i)optimis", nsi);
        Assert.Contains("<Description>Ton PC bien réglé</Description>", Read("src", "Directory.Build.props"));
        Assert.DoesNotMatch("(?i)optimis", Read("src", "Directory.Build.props"));
    }

    [Fact]
    public void Test_de_latence_ne_mesure_pas_la_latence_en_jeu()
    {
        Assert.Equal("Ce test repère un pilote qui cause des saccades : il ne mesure pas ta latence en jeu.", LatencyRules.Scope);
        var m = new LatencyMeasures(30, 5000, 0, 300, 100, [new("nvlddmkm.sys", 300, 12, 5000, false)]);
        Assert.EndsWith(LatencyRules.Scope, LatencyRules.Drivers(m).Explanation);
        Assert.Contains("il ne mesure pas ta latence en jeu", Read("src", "Unpark", "Views", "DiagnosticView.xaml"));
        Assert.Contains("il ne mesure pas ta latence en jeu", Read("site", "index.html"));
        Assert.DoesNotContain("vérifie avec le Test de latence", Read("scripts", "guides.py"));
    }

    [Fact]
    public void Avant_de_jouer_RAM_libre_cache_de_Windows_normal()
    {
        Assert.Contains("Windows utilise la RAM libre comme cache, c'est normal", IdleCheck.RamCacheNote);
        Assert.Contains("MemoryNote", Read("src", "Unpark", "Views", "BeforeGamingView.xaml"));
        Assert.Contains("Windows utilise la RAM libre comme cache, c'est normal", Read("site", "index.html"));
    }
}
