using CommunityToolkit.Mvvm.Input;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Page « Rapports » : rapports envoyés sur unpark.fr (ouvrir, copier, supprimer). L'historique du diagnostic avancé a été retiré en v1.6.4.</summary>
public sealed partial class ReportsViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public ReportsViewModel() : base("Rapports", "") { }

    [RelayCommand]
    private static void OpenDiagnostic() => S.Navigate(typeof(DiagnosticViewModel));
}
