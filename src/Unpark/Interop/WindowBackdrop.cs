using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Unpark.Core.Ui;

namespace Unpark.Interop;

/// <summary>
/// Style Windows 11 par les attributs DWM documentés : coins arrondis, fond Mica (22H2 et plus).
/// Sans effet sur Windows 10 (les appels échouent sans conséquence) : la fenêtre garde alors son fond uni.
/// </summary>
internal static class WindowBackdrop
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_MAINWINDOW = 2; // Mica

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    /// <summary>Coins arrondis demandés à Windows 11 (déjà le cas des fenêtres normales ; utile pour les fenêtres sans barre de titre).</summary>
    public static void RoundCorners(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var round = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    /// <summary>
    /// Active Mica derrière les zones transparentes de la fenêtre (le menu de gauche et la barre de titre chez Unpark).
    /// À appeler dans SourceInitialized. false = fond uni gardé (Windows 10, contraste élevé, transparence coupée, échec).
    /// </summary>
    public static bool TryMica(Window window)
    {
        try
        {
            if (BackdropPolicy.For(Environment.OSVersion.Version.Build, SystemParameters.HighContrast, TransparencyEnabled()) != Backdrop.Mica)
                return false;
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero || HwndSource.FromHwnd(hwnd)?.CompositionTarget is not { } target) return false;

            var mica = DWMSBT_MAINWINDOW;
            if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int)) != 0) return false;
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(hwnd, ref margins) != 0)
            {
                var none = 1; // DWMSBT_NONE : on revient au fond uni
                _ = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
                return false;
            }
            target.BackgroundColor = Colors.Transparent;
            window.Background = Brushes.Transparent;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Paramètres → Personnalisation → Couleurs → « Effets de transparence » (activé si la valeur est absente).</summary>
    private static bool TransparencyEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int v || v != 0;
        }
        catch { return true; }
    }
}
