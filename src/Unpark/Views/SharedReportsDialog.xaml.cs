using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Unpark.Core.Sharing;
using Unpark.Services;

namespace Unpark.Views;

/// <summary>« Mes rapports en ligne » : liste locale des envois, avec suppression par le code gardé chiffré sur ce PC.</summary>
public partial class SharedReportsDialog : Window
{
    public sealed record Item(SharedReport Report)
    {
        public bool HasLink => Report.Url is not null;
        public string Title => $"Envoyé le {Report.SentUtc.ToLocalTime():dd/MM/yyyy à HH:mm} · {Report.Summary}";
        public string Details => string.Join(" · ", new[]
        {
            Report.Url is null ? null : "lien privé",
            Report.PublicUrl is null ? null : "liste publique",
            Report.Stats ? "statistiques" : null,
        }.Where(x => x is not null));
    }

    public SharedReportsDialog()
    {
        InitializeComponent();
        Reload();
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
    }

    private void Reload()
    {
        var items = AppServices.Current.SharedReports.Load().Select(r => new Item(r)).ToList();
        List.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Item? ItemOf(object sender) => (sender as FrameworkElement)?.Tag as Item;

    private void OnOpen(object sender, RoutedEventArgs e) => ShareDialog.OpenSiteLink(ItemOf(sender)?.Report.Url);

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender)?.Report.Url is not { } url) return;
        try
        {
            Clipboard.SetText(url);
            if (sender is Button b) b.Content = "Lien copié";
        }
        catch (Exception ex)
        {
            Dialogs.Warn($"Copie impossible pour l'instant ({ex.Message}).");
        }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        if (!Dialogs.Confirm("Supprimer cet envoi d'unpark.fr ?\n\nLe lien ne marchera plus, et la version publique et les statistiques de cet envoi seront effacées. C'est définitif.", danger: true))
            return;
        var s = AppServices.Current;
        var button = sender as Button;
        if (button is not null) { button.IsEnabled = false; button.Content = "Suppression…"; }
        try
        {
            string code;
            try { code = s.SharedReports.DeleteCode(item.Report); }
            catch (Exception ex)
            {
                s.Log.Warn($"Code de suppression illisible : {ex.Message}");
                Dialogs.Warn("Le code de suppression ne peut pas être relu sur ce compte Windows. Demande la suppression sur le Discord d'Unpark avec le lien du rapport.");
                return;
            }
            await s.Share.DeleteAsync(item.Report.Id, code);
            s.SharedReports.Remove(item.Report.Id);
            s.Log.Info("Rapport en ligne supprimé");
            Dialogs.Success("Envoi supprimé d'unpark.fr.");
            Reload();
        }
        catch (ShareException ex)
        {
            Dialogs.Warn($"Suppression impossible : {ex.Message}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Dialogs.Warn($"Supprimé en ligne, mais la liste locale n'a pas pu être mise à jour ({ex.Message}).");
            Reload();
        }
        finally
        {
            if (button is not null && button.IsLoaded) { button.IsEnabled = true; button.Content = "Supprimer"; }
        }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
    }
}
