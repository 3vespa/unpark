using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Unpark.Core;
using Unpark.Core.Logging;
using Unpark.Core.Ui;
using Unpark.ViewModels;
using Unpark.Views;

namespace Unpark.Services;

/// <summary>
/// « Unpark.exe --selftest[=rapport.txt] » : test de démarrage réel, sur Windows. Charge tous les styles et modèles du thème,
/// la fenêtre de confirmation (tous ses boutons), la fenêtre principale et CHAQUE page, avec de vraies fenêtres affichées
/// hors de l'écran et sans être activées. Détecte une bibliothèque manquante ou un XAML invalide avant de publier
/// (cas de la v0.11.0). Ne modifie rien : les pages ne font que leurs lectures habituelles. Code de sortie 0 = tout est bon.
/// </summary>
public static class SelfTest
{
    private static readonly Size WindowSize = new(1100, 720);

    public static int Run(string? reportPath)
    {
        var lines = new List<string> { $"Auto-test {AppInfo.Name} {AppInfo.DisplayVersion} — {DateTime.Now:yyyy-MM-dd HH:mm:ss}" };
        var failures = 0;

        void Check(string name, Action test)
        {
            try
            {
                test();
                lines.Add($"OK     {name}");
            }
            catch (Exception e)
            {
                failures++;
                lines.Add($"ÉCHEC  {name} : {ActionLog.Describe(e)}");
            }
        }

        // 1. Styles et modèles du thème (les modèles ne sont lus qu'à leur première utilisation : on les applique tous).
        foreach (var (key, style) in Styles(Application.Current.Resources))
            Check($"Style {key}", () => Apply(style));

        // 2. Fenêtre de confirmation : tous les jeux de boutons, bouton rouge, compte à rebours.
        foreach (var buttons in Enum.GetValues<DialogButtons>())
            foreach (var danger in new[] { false, true })
                Check($"Fenêtre de confirmation {buttons}{(danger ? " (rouge)" : "")}",
                    () => ShowOffscreen(new UnparkDialog("Auto-test d'Unpark.\n\nLigne 2.", DialogKind.Question, buttons, danger)));
        Check("Fenêtre « Garder cette fréquence ? »", () =>
        {
            var dialog = new UnparkDialog(DialogLayout.KeepDisplayMessage("Écran", 144, 60, 15), DialogKind.Question, DialogLayout.KeepOrRevert(60), false);
            ShowOffscreen(dialog);
        });

        // 3. Fenêtre principale puis chaque page, comme un utilisateur qui parcourt le menu, et une notification.
        Check("Fenêtre principale", () =>
        {
            var window = new MainWindow();
            try
            {
                Prepare(window);
                window.Show();
                Settle(window);
                var vm = (MainViewModel)window.DataContext;
                foreach (var page in vm.Pages)
                {
                    try
                    {
                        vm.SelectedPage = page;
                        Settle(window);
                        lines.Add($"OK     Page {page.Title}");
                    }
                    catch (Exception e)
                    {
                        failures++;
                        lines.Add($"ÉCHEC  Page {page.Title} : {ActionLog.Describe(e)}");
                    }
                }
                Toasts.Items.Add(new ToastItem(0, "Auto-test : notification.", TimeSpan.FromSeconds(1)));
                Settle(window);
                Toasts.Items.Clear();
            }
            finally
            {
                window.Close();
            }
        });

        lines.Add(failures == 0 ? "Résultat : tout est bon." : $"Résultat : {failures} échec(s).");
        var text = string.Join(Environment.NewLine, lines);
        AppServices.Current.Log.Info($"Auto-test : {(failures == 0 ? "tout est bon" : $"{failures} échec(s)")}");
        try
        {
            var path = reportPath ?? Path.Combine(Path.GetTempPath(), "unpark-selftest.txt");
            File.WriteAllText(path, text + Environment.NewLine, new System.Text.UTF8Encoding(true));
        }
        catch (Exception e)
        {
            AppServices.Current.Log.Error("Auto-test : rapport non écrit", e);
        }
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Tous les styles des ressources de l'appli, dictionnaires fusionnés compris.</summary>
    private static IEnumerable<(string Key, Style Style)> Styles(ResourceDictionary dictionary)
    {
        foreach (var key in dictionary.Keys)
            if (dictionary[key] is Style style)
                yield return (key is Type t ? $"implicite {t.Name}" : key.ToString() ?? "?", style);
        foreach (var merged in dictionary.MergedDictionaries)
            foreach (var item in Styles(merged))
                yield return item;
    }

    /// <summary>Crée un contrôle du type visé par le style, lui applique le style et son modèle, puis le mesure.</summary>
    private static void Apply(Style style)
    {
        var type = style.TargetType;
        if (type.IsAbstract || !typeof(FrameworkElement).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) is null) return;
        var element = (FrameworkElement)Activator.CreateInstance(type)!;
        if (element is ContentControl content) content.Content = "Auto-test";
        element.Style = style;
        element.ApplyTemplate();
        element.Measure(new Size(300, 300));
        element.Arrange(new Rect(0, 0, 300, 300));
    }

    private static void Prepare(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -32000;
        window.Top = -32000;
        window.Width = WindowSize.Width;
        window.Height = WindowSize.Height;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Owner = null;
    }

    private static void ShowOffscreen(Window window)
    {
        Prepare(window);
        try
        {
            window.Show();
            Settle(window);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Mise en page et rendu terminés (les modèles des éléments visibles sont alors appliqués).</summary>
    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
