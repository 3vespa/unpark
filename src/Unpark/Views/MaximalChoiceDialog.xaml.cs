using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Unpark.Views;

/// <summary>
/// « Mode Maximal : choisir et appliquer » : avertissement, liste à cocher par niveau de risque, applis Microsoft à retirer, et en bas,
/// toujours visibles, « Appliquer la sélection (N) » et « Annuler ». Ne fait qu'un choix : l'application reste dans la page (MaximalFlow).
/// </summary>
public partial class MaximalChoiceDialog : Window
{
    public MaximalChoiceDialog(object viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
        Loaded += (_, _) =>
        {
            // Pas plus haute que la fenêtre d'Unpark (ni que l'écran) : les boutons du bas restent visibles.
            var max = Owner is { ActualHeight: > 0 } owner ? owner.ActualHeight - 40 : SystemParameters.WorkArea.Height - 80;
            if (Height > max) Height = Math.Max(MinHeight, max);
        };
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
    }
}
