using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Unpark.ViewModels;

namespace Unpark.Views;

/// <summary>Fenêtre « Tout corriger » : « Corriger » ferme avec DialogResult = true, Échap ou « Annuler » avec false.</summary>
public partial class FixAllDialog : Window
{
    public FixAllDialog(IReadOnlyList<FixAllItem> items)
    {
        InitializeComponent();
        List.ItemsSource = items;
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button and not CheckBox) DragMove();
    }
}
