using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Diagnostics.Advanced;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Page « Rapports » : rapports envoyés sur unpark.fr (ouvrir, copier, supprimer) et historique des diagnostics avancés de ce PC.</summary>
public sealed partial class ReportsViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public ReportsViewModel() : base("Rapports", "")
    {
        _ = LoadHistoryAsync();
    }

    public ObservableCollection<string> History { get; } = [];
    [ObservableProperty] private string _historyText = "Lecture de l'historique…";

    [RelayCommand]
    private async Task LoadHistoryAsync()
    {
        try
        {
            var runs = await Task.Run(S.AdvancedHistory.Load);
            History.Clear();
            foreach (var r in runs.OrderByDescending(r => r.StartedUtc)) History.Add(AdvancedRules.HistoryLine(r));
            HistoryText = runs.Count == 0
                ? "Aucun diagnostic avancé sur ce PC. Lance-le depuis la page Diagnostic : il garde un historique pour comparer avant / après."
                : $"{runs.Count} diagnostic(s) avancé(s) gardé(s) sur ce PC, du plus récent au plus ancien. Le détail du dernier est sur la page Diagnostic.";
        }
        catch (Exception e)
        {
            S.Log.Warn($"Historique du diagnostic avancé illisible : {e.Message}");
            HistoryText = "L'historique des diagnostics avancés n'a pas pu être lu.";
        }
    }

    [RelayCommand]
    private static void OpenDiagnostic() => S.Navigate(typeof(DiagnosticViewModel));
}
