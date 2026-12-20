using System.Runtime.CompilerServices;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.6.2 : page « Optimiser » simplifiée (interface seulement). Interface WPF non exécutable sous Linux : vérifiée dans les sources.
/// </summary>
public class V162OptimizeLayoutTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), "Unpark", .. parts]));

    [Fact]
    public void Carte_Recommande_un_gros_bouton_et_un_petit_lien()
    {
        var modes = Read("Views", "OptimizeModesView.xaml");
        Assert.Contains("Content=\"Appliquer le mode Recommandé\"", modes);
        Assert.Contains("<Hyperlink Command=\"{Binding ToggleListCommand}\"", modes);
        Assert.Contains("{Binding SummaryText}", modes); // ligne d'état « N réglages sur M déjà en place »
    }

    [Fact]
    public void Carte_Maximal_un_seul_bouton_qui_ouvre_le_choix()
    {
        var modes = Read("Views", "OptimizeModesView.xaml");
        Assert.Contains("Content=\"Choisir et appliquer…\"", modes);
        Assert.Contains("{Binding ChooseMaximalCommand}", modes);
        Assert.DoesNotContain("ApplyMaximalCommand", modes);
        var all = Read("Views", "OptimizeView.xaml") + modes + Read("ViewModels", "OptimizeViewModel.cs");
        Assert.DoesNotContain("Choisir les éléments", all);
        Assert.DoesNotContain("ToggleMaximalList", all);
    }

    [Fact]
    public void Fenetre_de_choix_dans_l_ordre_et_rien_applique_avant_le_bouton()
    {
        var dialog = Read("Views", "MaximalChoiceDialog.xaml");
        int At(string s) { var i = dialog.IndexOf(s, StringComparison.Ordinal); Assert.True(i >= 0, s); return i; }
        // Avertissement et point de restauration en haut, liste, applis, boutons du bas (fixes, hors de la zone qui défile).
        Assert.True(At("point de restauration") < At("ItemsSource=\"{Binding MaximalItems}\""));
        Assert.True(At("ItemsSource=\"{Binding MaximalItems}\"") < At("Content=\"{Binding Apps}\""));
        Assert.True(At("DockPanel.Dock=\"Bottom\"") < At("<ScrollViewer"));
        Assert.Contains("Content=\"{Binding ApplySelectionText}\"", dialog);
        Assert.Contains("IsEnabled=\"{Binding HasMaximalSelection}\"", dialog);
        Assert.Contains("Content=\"Annuler\"", dialog);
        var code = Read("Views", "MaximalChoiceDialog.xaml.cs");
        Assert.DoesNotContain("MaximalFlow.", code); // la fenêtre ne fait que choisir : aucune application
        Assert.DoesNotContain("SafetyFlow.", code);
        var vm = Read("ViewModels", "OptimizeViewModel.cs");
        Assert.Contains("if (Dialogs.ChooseMaximal(this))\n        {\n            await ApplyMaximalAsync();", vm);
        Assert.Contains("$\"Appliquer la sélection ({MaximalSelectionCount})\"", vm);
        Assert.Contains("MaximalItems.Count(i => i.IsChosen && i.IsAvailable && !i.AlreadyApplied)", vm);
    }

    [Fact]
    public void Applis_Microsoft_deplacees_dans_le_choix_du_Maximal_avec_leur_etiquette()
    {
        Assert.DoesNotContain("{Binding Apps}", Read("Views", "OptimizeView.xaml"));
        var apps = Read("Views", "DebloatView.xaml");
        Assert.Contains("Applis Microsoft à retirer", apps);
        Assert.Contains("Pas annulable par « Tout annuler »", apps);
        Assert.Contains("Applis retirées par Unpark", apps);
        Assert.Contains("Réinstaller (Store)", apps);
    }

    [Fact]
    public void Applis_cochees_retirees_par_Appliquer_la_selection_a_part_dans_le_recapitulatif()
    {
        var apps = Read("Views", "DebloatView.xaml");
        Assert.DoesNotContain("Retirer la sélection", apps);
        Assert.DoesNotContain("RemoveCommand", apps);
        Assert.Contains("OpenStoreCommand", apps); // « Réinstaller (Store) » reste immédiat
        var vm = Read("ViewModels", "OptimizeViewModel.cs");
        Assert.Contains("+ (_apps?.SelectedApps.Count ?? 0)", vm); // les applis comptent dans (N)
        Assert.Contains("MaximalFlow.ApplyAsync(healthy, chosen, omitted, apps)", vm);
        var flow = Read("Services", "MaximalFlow.cs");
        Assert.Contains("NON ANNULABLE par « Tout annuler » (réinstallation possible depuis le Microsoft Store)", flow);
        Assert.Contains("{AppsHeading} :", flow);
        Assert.Contains("S.Debloat.Remove(apps)", flow);
        // Même confirmation et même point de restauration que le reste : les applis ne sont retirées qu'après eux.
        Assert.True(flow.IndexOf("Dialogs.Confirm(intro", StringComparison.Ordinal) < flow.IndexOf("await RemoveAppsAsync(apps)", StringComparison.Ordinal));
        Assert.True(flow.IndexOf("if (!await RestorePointAsync()) return [];", StringComparison.Ordinal) < flow.IndexOf("await RemoveAppsAsync(apps)", StringComparison.Ordinal));
    }

    [Fact]
    public void Annuler_remet_les_cases_comme_a_l_ouverture()
    {
        var vm = Read("ViewModels", "OptimizeViewModel.cs");
        Assert.Contains("var chosen = MaximalItems.ToDictionary(i => i, i => i.IsChosen);", vm);
        Assert.Contains("foreach (var (item, was) in chosen) item.IsChosen = was;", vm);
        Assert.Contains("Apps.RestoreChecks(apps);", vm);
        var debloat = Read("ViewModels", "DebloatViewModel.cs");
        Assert.Contains("public void RestoreChecks(ChecksAtOpening snap)", debloat);
    }

    [Fact]
    public void Applis_toutes_decochees_au_depart_meme_Recommande()
    {
        var debloat = Read("ViewModels", "DebloatViewModel.cs");
        Assert.Contains("[ObservableProperty] private bool _isChecked;", debloat);
        Assert.DoesNotContain("_isChecked = app.DefaultChecked", debloat);
        Assert.Contains("App.Policy == AppPolicy.Recommended ? \"Recommandé\"", debloat); // l'étiquette reste
    }

    [Fact]
    public void Revenir_en_arriere_reste_sur_la_page_avec_Tout_annuler()
    {
        var view = Read("Views", "OptimizeView.xaml");
        Assert.Contains("Text=\"Revenir en arrière\"", view);
        Assert.Contains("Content=\"Tout annuler\" Command=\"{Binding RevertAllCommand}\"", view);
        Assert.Contains("<v:OptimizeModesView", view); // zone des modes à part (remplacée plus tard sur un PC Park OS)
        Assert.Contains("await SafetyFlow.RevertAllAsync();", Read("ViewModels", "OptimizeViewModel.cs"));
    }

    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
