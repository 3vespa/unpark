using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Unpark.Core.Sharing;
using Unpark.Services;

namespace Unpark.Views;

/// <summary>Fenêtre « Partager le rapport » : aperçu, trois cases (seule la première cochée d'office), puis lien et code gardé localement.</summary>
public partial class ShareDialog : Window
{
    private readonly ShareReport _report;
    private readonly string _summary;
    private string? _link;

    public ShareDialog(ShareReport report, string summary)
    {
        InitializeComponent();
        _report = report;
        _summary = summary;
        OnFlagsChanged(this, new RoutedEventArgs());
        SourceInitialized += (_, _) =>
        {
            Interop.DarkTitleBar.Apply(this);
            Interop.WindowBackdrop.RoundCorners(this);
        };
    }

    private ShareFlags Flags => new(StoreBox.IsChecked == true, StatsBox.IsChecked == true, PublicBox.IsChecked == true && StoreBox.IsChecked == true);

    private void OnFlagsChanged(object sender, RoutedEventArgs e)
    {
        if (PreviewBox is null || PublicBox is null || SendButton is null) return; // pendant InitializeComponent
        PublicBox.IsEnabled = StoreBox.IsChecked == true;
        if (StoreBox.IsChecked != true) PublicBox.IsChecked = false;
        var flags = Flags;
        SendButton.IsEnabled = flags.Valid;
        PreviewBox.Text = ShareReportBuilder.Preview(_report, flags);
    }

    private async void OnSend(object sender, RoutedEventArgs e)
    {
        var flags = Flags;
        if (!flags.Valid) return;
        var s = AppServices.Current;
        SendButton.IsEnabled = false;
        SendButton.Content = "Envoi…";
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            var response = await s.Share.SendAsync(new ShareRequest(flags, _report));
            s.Log.Info($"Rapport envoyé en ligne (lien : {(flags.Store ? "oui" : "non")}, statistiques : {(flags.Stats ? "oui" : "non")}, public : {(flags.Public ? "oui" : "non")})");
            try
            {
                s.SharedReports.Add(response, flags, _summary, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                s.Log.Warn($"Code de suppression non gardé : {ex.Message}");
                Dialogs.Warn($"Envoyé, mais le code de suppression n'a pas pu être gardé sur ce PC ({ex.Message}).\n\n" +
                             $"Note-le pour pouvoir supprimer plus tard :\n{response.Id}\n{response.DeleteCode}");
            }
            ShowResult(response, flags);
        }
        catch (ShareException ex)
        {
            ErrorText.Text = ex.Message + " Rien n'a été enregistré.";
            ErrorText.Visibility = Visibility.Visible;
            SendButton.Content = "Envoyer";
            SendButton.IsEnabled = true;
        }
    }

    private void ShowResult(ShareResponse response, ShareFlags flags)
    {
        _link = response.Url;
        ChoicePanel.Visibility = Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Visible;
        var parts = new List<string>();
        if (response.Url is not null) parts.Add("Rapport enregistré. Voici ton lien (donne-le sur le Discord pour demander de l'aide) :");
        if (flags.Stats) parts.Add(response.Url is null ? "Merci ! Ta config et tes scores sont ajoutés aux statistiques Unpark." : "Ta config et tes scores sont aussi ajoutés aux statistiques.");
        if (response.PublicUrl is not null) parts.Add("Il apparaît aussi dans les derniers rapports publics (sans détails) : unpark.fr/rapports");
        ResultText.Text = string.Join("\n", parts);
        var hasLink = _link is not null;
        LinkBox.Text = _link ?? "";
        LinkBox.Visibility = OpenButton.Visibility = CopyButton.Visibility = hasLink ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (_link is null) return;
        try
        {
            Clipboard.SetText(_link);
            CopyButton.Content = "Lien copié";
        }
        catch (Exception ex)
        {
            Dialogs.Warn($"Copie impossible pour l'instant ({ex.Message}). Sélectionne le lien et fais Ctrl+C.");
        }
    }

    private void OnOpen(object sender, RoutedEventArgs e) => OpenSiteLink(_link);

    /// <summary>Ouvre seulement un lien https://unpark.fr/… (jamais une autre adresse).</summary>
    internal static void OpenSiteLink(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host != ShareClient.DefaultBase.Host) return;
        // Par l'Explorateur : le navigateur ne démarre pas avec les droits administrateur d'Unpark.
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{u}\"") { UseShellExecute = false }); }
        catch (Exception ex) { Dialogs.Warn($"Impossible d'ouvrir le navigateur : {ex.Message}"); }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.TextBox) DragMove();
    }
}
