using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Unpark.ViewModels;

namespace Unpark.Views;

public partial class IdleCheckDialog : Window
{
    private readonly IdleCheckViewModel _vm;

    public IdleCheckDialog(IdleCheckViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
    }

    private void OnRecheck(object sender, RoutedEventArgs e) { _vm.Choice = IdleChoice.Recheck; DialogResult = true; }
    private void OnContinue(object sender, RoutedEventArgs e) { _vm.Choice = IdleChoice.Continue; DialogResult = true; }
    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
    }

    private void OnCancel(object sender, RoutedEventArgs e) { _vm.Choice = IdleChoice.Cancel; DialogResult = false; }
}
