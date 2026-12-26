using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Unpark.ViewModels;

namespace Unpark.Views;

/// <summary>Fenêtre « Avant de jouer » : la vérification démarre à l'ouverture, « Revérifier » la refait.</summary>
public partial class BeforeGamingDialog : Window
{
    public BeforeGamingDialog(BeforeGamingViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
        Loaded += (_, _) =>
        {
            var max = Owner is { ActualHeight: > 0 } owner ? owner.ActualHeight - 40 : SystemParameters.WorkArea.Height - 80;
            if (Height > max) Height = Math.Max(MinHeight, max);
            _ = vm.RecheckAsync();
        };
    }

    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
    }
}
