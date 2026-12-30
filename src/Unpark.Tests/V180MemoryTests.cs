using System.Runtime.CompilerServices;
using Unpark.Core.Tray;
using Xunit;

namespace Unpark.Tests;

/// <summary>v1.8.0 : mémoire en fond (icône près de l'horloge) — fenêtre détruite, réglages du runtime, aucun vidage forcé.</summary>
public class V180MemoryTests
{
    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    [Fact]
    public void Exe_non_compresse_et_ramasse_miettes_poste_de_travail()
    {
        var csproj = Read("Unpark", "Unpark.csproj");
        Assert.Contains("<EnableCompressionInSingleFile>false</EnableCompressionInSingleFile>", csproj);
        Assert.Contains("<ServerGarbageCollection>false</ServerGarbageCollection>", csproj);
        Assert.Contains("<ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>", csproj);
        Assert.Contains("System.GC.ConserveMemory", csproj);
    }

    [Fact]
    public void Aucun_vidage_force_de_la_memoire_nulle_part()
    {
        foreach (var project in new[] { "Unpark", "Unpark.Core" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Src(), project), "*.cs", SearchOption.AllDirectories)
                         .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            {
                var code = File.ReadAllText(file);
                // Ni appel ni import (les commentaires qui expliquent pourquoi on ne le fait pas restent permis).
                foreach (var api in new[] { "EmptyWorkingSet", "SetProcessWorkingSetSize", "SetProcessWorkingSetSizeEx" })
                {
                    Assert.DoesNotContain(api + "(", code);
                    Assert.DoesNotContain($"EntryPoint = \"{api}\"", code);
                }
                Assert.DoesNotContain("MaxWorkingSet", code);
                Assert.DoesNotContain("MinWorkingSet", code);
            }
    }

    [Fact]
    public void Fenetre_detruite_en_mode_icone_et_recreee_au_clic()
    {
        var window = Read("Unpark", "MainWindow.xaml.cs");
        Assert.DoesNotContain("Hide();", window);                 // plus de fenêtre simplement cachée
        Assert.Contains("App.ReleaseUi(this)", window);

        var app = Read("Unpark", "App.xaml.cs");
        foreach (var step in new[] { "(window.DataContext as IDisposable)?.Dispose();", "window.DataContext = null;",
                     "Current.MainWindow = null;", "AppServices.Current.DetachUi();", "Toasts.Items.Clear();", "AfterUiReleased()" })
            Assert.Contains(step, app);
        Assert.Contains("app.MainWindow is not MainWindow { IsLoaded: true } window", app); // recréée si elle a été détruite

        var services = Read("Unpark", "Services", "AppServices.cs");
        foreach (var ev in new[] { "NavigateRequested", "OpenProblemRequested", "OpenTweaksRequested", "StateChanged", "BusyChanged", "BusyStopChanged" })
            Assert.Contains($"{ev} = null;", services);

        var main = Read("Unpark", "ViewModels", "MainViewModel.cs");
        Assert.Contains("RepairViewModel.RunningChanged -= RefreshRepairBanner;", main);
        Assert.Contains("UpdateBannerViewModel.Shared", main);    // la vérification des mises à jour ne se refait pas à chaque réouverture
    }

    [Fact]
    public void Un_seul_passage_du_ramasse_miettes_apres_la_fermeture_et_memoire_notee()
    {
        var tray = Read("Unpark", "Services", "TrayIcon.cs");
        Assert.Equal(1, tray.Split("GC.Collect(").Length - 1);
        Assert.Contains("DispatcherPriority.ApplicationIdle", tray);
        Assert.Contains("GetCurrentProcess()", tray);             // seulement son propre processus
        Assert.Contains("PrivateMemorySize64", tray);
        Assert.Contains("WorkingSet64", tray);
    }

    [Fact]
    public void Ligne_du_journal_en_Mo_avec_objectif()
    {
        var ok = MemoryText.Line("test", 42L * 1024 * 1024, 60L * 1024 * 1024, 8L * 1024 * 1024);
        Assert.Equal("Mémoire (test) : privée 42,0 Mo, active 60,0 Mo, dont objets .NET 8,0 Mo", ok);
        var over = MemoryText.Line("test", 150L * 1024 * 1024, 160L * 1024 * 1024, 30L * 1024 * 1024);
        Assert.EndsWith("(au-dessus de l'objectif de 50 Mo)", over);
    }
}
