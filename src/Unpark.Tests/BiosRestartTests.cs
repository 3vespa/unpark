using System.Text.RegularExpressions;
using Unpark.Core.Power;

namespace Unpark.Tests;

/// <summary>v1.6.3 : bouton « Redémarrer dans le BIOS » (Diagnostic, ligne XMP / EXPO, et Réglages → carte BIOS).</summary>
public class BiosRestartTests
{
    private static string Src([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    [Fact]
    public void Commande_et_textes_exacts()
    {
        Assert.Equal("shutdown.exe", BiosRestart.Exe);
        Assert.Equal("/r /fw /t 0", BiosRestart.Args);
        Assert.Equal("Ton PC va redémarrer directement dans le BIOS. Enregistre ton travail et ferme tes jeux. Continuer ?", BiosRestart.ConfirmText);
        Assert.Equal("Ton PC ne permet pas de redémarrer directement dans le BIOS. Appuie sur Suppr ou F2 au démarrage.", BiosRestart.UnsupportedText);
        Assert.Equal("Redémarrer dans le BIOS", BiosRestart.ButtonText);
    }

    [Theory]
    [InlineData(2, true)]      // UEFI
    [InlineData(1, false)]     // BIOS ancien (Legacy) : message, aucune commande
    [InlineData(null, true)]   // type illisible : on essaie, la commande dira si elle échoue
    [InlineData(0, true)]      // inconnu
    public void Essai_selon_le_micrologiciel(int? type, bool expected) => Assert.Equal(expected, BiosRestart.ShouldTry(type));

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(87, false)]
    [InlineData(null, false)]  // pas fini dans le temps imparti
    public void Succes_seulement_avec_le_code_0(int? code, bool expected) => Assert.Equal(expected, BiosRestart.Succeeded(code));

    [Fact]
    public void Confirmation_avant_la_commande_et_message_en_cas_d_echec()
    {
        var flow = Read("Unpark", "Services", "BiosRestartFlow.cs");
        var confirm = flow.IndexOf("Dialogs.Confirm(BiosRestart.ConfirmText", StringComparison.Ordinal);
        var start = flow.IndexOf("Process.Start(", StringComparison.Ordinal);
        Assert.True(confirm > 0 && start > confirm, "la confirmation doit précéder le lancement");
        Assert.Contains("if (!Dialogs.Confirm(BiosRestart.ConfirmText, danger: true)) return;", flow);
        Assert.Contains("new ProcessStartInfo(BiosRestart.Exe, BiosRestart.Args)", flow);
        Assert.Equal(2, Regex.Matches(flow, @"Dialogs\.Info\(BiosRestart\.UnsupportedText\)").Count);
    }

    [Fact]
    public void Boutons_sur_le_Diagnostic_XMP_et_dans_Mon_PC()
    {
        var diagXaml = Read("Unpark", "Views", "DiagnosticView.xaml");
        Assert.Matches(@"Content=""\{Binding BiosButtonText\}"" Command=""\{Binding RestartToBiosCommand\}""[^>]*\s+Visibility=""\{Binding HasGuide,", diagXaml);
        Assert.Contains("private void RestartToBios() => BiosRestartFlow.Run();", Read("Unpark", "ViewModels", "DiagnosticViewModel.cs"));
        // v1.8.0 : la carte BIOS des Réglages devient le bouton « Redémarrer dans le BIOS » de la ligne BIOS de Mon PC (PC fixe seulement).
        Assert.False(File.Exists(Path.Combine(Src(), "Unpark", "ViewModels", "BiosToolViewModel.cs")));
        Assert.Matches(@"case BilanLinkKind\.Bios:\s*BiosRestartFlow\.Run\(\);", Read("Unpark", "ViewModels", "MyPcViewModel.cs"));
    }
}
