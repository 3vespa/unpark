using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Unpark.Core.Sharing;
using Unpark.Services;

namespace Unpark.Views;

/// <summary>« Mes rapports en ligne » : liste locale des envois, avec suppression par le code gardé chiffré sur ce PC.</summary>
public partial class SharedReportsDialog : Window
{
    public SharedReportsDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
    }
}
