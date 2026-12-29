using System.Windows.Controls;

namespace Unpark.Views;

public partial class RepairView : UserControl
{
    public RepairView() => InitializeComponent();

    /// <summary>La console suit le texte qui arrive (comme une vraie console).</summary>
    private void OnConsoleChanged(object sender, TextChangedEventArgs e) => ConsoleScroll.ScrollToEnd();
}
