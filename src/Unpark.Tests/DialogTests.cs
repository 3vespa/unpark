using System.Text.RegularExpressions;
using Unpark.Core.Ui;

namespace Unpark.Tests;

public class DialogTests
{
    [Fact]
    public void Oui_Non_Entree_valide_et_Echap_refuse()
    {
        var b = DialogLayout.For(DialogButtons.YesNo);
        Assert.Equal(["Oui", "Non"], b.Select(x => x.Label));
        Assert.Equal(DialogChoice.Yes, DialogLayout.EnterChoice(DialogButtons.YesNo));
        Assert.Equal(DialogChoice.No, DialogLayout.EscapeChoice(DialogButtons.YesNo));
    }

    [Fact]
    public void Oui_Non_Annuler_Echap_annule_comme_avant()
    {
        // Le point de restauration : Annuler = ne rien modifier. Échap doit donner Annuler, jamais Non (qui continue sans point).
        Assert.Equal(["Oui", "Non", "Annuler"], DialogLayout.For(DialogButtons.YesNoCancel).Select(x => x.Label));
        Assert.Equal(DialogChoice.Yes, DialogLayout.EnterChoice(DialogButtons.YesNoCancel));
        Assert.Equal(DialogChoice.Cancel, DialogLayout.EscapeChoice(DialogButtons.YesNoCancel));
    }

    [Fact]
    public void OK_seul_Entree_et_Echap_ferment()
    {
        var b = Assert.Single(DialogLayout.For(DialogButtons.Ok));
        Assert.Equal("OK", b.Label);
        Assert.True(b.IsPrimary && b.IsCancel);
    }

    [Theory]
    [InlineData(DialogButtons.Ok)]
    [InlineData(DialogButtons.YesNo)]
    [InlineData(DialogButtons.YesNoCancel)]
    public void Un_seul_bouton_principal_et_un_seul_bouton_Echap(DialogButtons buttons)
    {
        var b = DialogLayout.For(buttons);
        Assert.Single(b, x => x.IsPrimary);
        Assert.Single(b, x => x.IsCancel);
    }

    private static string SourceDir([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "Unpark"));

    [Fact]
    public void Plus_aucune_boite_de_dialogue_Windows_sauf_le_dernier_recours_des_erreurs()
    {
        var offenders = Directory.EnumerateFiles(SourceDir(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bMessageBox\b"))
            .Select(Path.GetFileName)
            .ToList();
        // Seule exception autorisée : le message natif quand la fenêtre d'erreur d'Unpark ne peut plus s'afficher.
        Assert.Equal(["App.xaml.cs"], offenders);
        var app = File.ReadAllText(Path.Combine(SourceDir(), "App.xaml.cs"));
        Assert.Single(Regex.Matches(app, @"MessageBox\.Show\("));
        var method = app[app.IndexOf("private static void NativeErrorMessage(", StringComparison.Ordinal)..];
        method = method[..method.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("MessageBox.Show(", method);
    }

    [Fact]
    public void Gestionnaire_d_erreurs_independant_de_l_interface_personnalisee()
    {
        var app = File.ReadAllText(Path.Combine(SourceDir(), "App.xaml.cs"));
        var showError = app[app.IndexOf("private static void ShowError(", StringComparison.Ordinal)..];
        showError = showError[..showError.IndexOf("\n    }", StringComparison.Ordinal)];
        // Fenêtre d'Unpark essayée, repli natif si elle échoue, et jamais une nouvelle fenêtre d'Unpark pendant une erreur.
        Assert.Matches(@"try\s*\{\s*Dialogs\.Error\(message\);\s*\}\s*catch", showError);
        Assert.Contains("NativeErrorMessage(message);", showError);
        Assert.Contains("Interlocked.Exchange(ref _handlingError, 1) == 1", showError);
        // Erreur journalisée AVANT toute tentative d'affichage, et gestionnaires installés avant l'initialisation.
        var handler = app[app.IndexOf("private void OnUnhandledException(", StringComparison.Ordinal)..];
        Assert.True(handler.IndexOf("Log.Error(", StringComparison.Ordinal) < handler.IndexOf("ShowError(", StringComparison.Ordinal));
        Assert.True(app.IndexOf("DispatcherUnhandledException += OnUnhandledException", StringComparison.Ordinal) < app.IndexOf("AppServices.Init()", StringComparison.Ordinal));
        Assert.Contains("AppDomain.CurrentDomain.UnhandledException += OnFatalException", app);
        // Fenêtre principale impossible à ouvrir : message, puis fermeture (pas de processus invisible).
        Assert.Matches(@"var window = new MainWindow\(\);\s*window\.Show\(\);[\s\S]{0,300}?\}\s*catch \(Exception ex\)\s*\{[\s\S]{0,400}?ShowError\([\s\S]{0,300}?Shutdown\(1\);", app);
    }

    [Fact]
    public void Integrite_de_la_memoire_confirmee_avec_le_bouton_rouge()
    {
        var safety = File.ReadAllText(Path.Combine(SourceDir(), "Services", "SafetyFlow.cs"));
        Assert.Contains("Dialogs.Confirm(w.Warning, danger: true)", safety);
    }

    [Fact]
    public void Garder_cette_frequence_tout_sauf_Garder_revient_en_arriere()
    {
        var b = DialogLayout.KeepOrRevert(60);
        Assert.Equal(["Garder", "Revenir à 60 Hz"], b.Select(x => x.Label));
        Assert.Equal(DialogChoice.No, b.Single(x => x.IsPrimary).Choice); // Entrée
        Assert.Equal(DialogChoice.No, b.Single(x => x.IsCancel).Choice);  // Échap, fermeture
        Assert.Equal(15, DialogLayout.KeepDisplaySeconds);
        Assert.Equal("Revenir à 60 Hz (15)", DialogLayout.CountdownLabel("Revenir à 60 Hz", 15));
        Assert.Contains("dans 1 seconde.", DialogLayout.KeepDisplayMessage("Écran 1", 144, 60, 1));
        Assert.Contains("dans 15 secondes.", DialogLayout.KeepDisplayMessage("Écran 1", 144, 60, 15));
    }
}
