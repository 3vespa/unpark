using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Un outil de « J'ai un problème » : Diagnostic ou Réparer Windows (page construite à la première ouverture, puis gardée).</summary>
public sealed partial class ProblemToolViewModel(string key, string title, string summary, string icon, Func<PageViewModel> create) : ObservableObject
{
    public string Key => key;
    public string Title => title;
    public string Summary => summary;
    public string Icon => icon;
    private PageViewModel? _page;
    public PageViewModel Page => _page ??= create();
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// « J'ai un problème » (v1.8.0) : Diagnostic (stabilité, Test de latence, connexion), Réparer Windows (DISM, sfc, chkdsk), copier ou partager
/// le rapport (boutons du Diagnostic), mes rapports en ligne, et le ticket sur le Discord d'Unpark. Rien n'est envoyé sans clic.
/// </summary>
public sealed partial class ProblemViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;
    public const string DiagnosticKey = "diagnostic", RepairKey = "repair";
    public const string DiscordUrl = "https://discord.unpark.fr";

    public ProblemViewModel() : base("J'ai un problème", "\uE90F")
    {
        Tools =
        [
            new(DiagnosticKey, "Diagnostic", "1 minute : stabilité (écrans bleus, plantages), Test de latence et connexion. Lecture seule.", "\uE9D9",
                () => new DiagnosticViewModel()),
            new(RepairKey, "Réparer Windows", "Vérifie et répare les fichiers de Windows et le disque, avec les outils de Windows (DISM, sfc, chkdsk).",
                "\uE90F", () => new RepairViewModel()),
        ];
        Select(Tools[0]);
        S.OpenProblemRequested += Open;
    }

    public IReadOnlyList<ProblemToolViewModel> Tools { get; }

    [ObservableProperty] private ProblemToolViewModel? _current;

    /// <summary>Page de l'outil choisi (Diagnostic ou Réparer Windows).</summary>
    public PageViewModel? CurrentPage => Current?.Page;

    partial void OnCurrentChanged(ProblemToolViewModel? value)
    {
        foreach (var t in Tools) t.IsSelected = ReferenceEquals(t, value);
        OnPropertyChanged(nameof(CurrentPage));
        RepairViewModel.NotifyChanged(); // bandeau « Réparation en cours » : caché quand l'outil est à l'écran
    }

    [RelayCommand]
    private void Select(ProblemToolViewModel tool) => Current = tool;

    public void Open(string key)
    {
        if (Tools.FirstOrDefault(t => t.Key == key) is { } tool) Current = tool;
    }

    [RelayCommand]
    private static void ShowSharedReports() => Dialogs.ShowOwned(new Views.SharedReportsDialog());

    /// <summary>Ticket sur le Discord d'Unpark : ouvert dans le navigateur habituel, par l'Explorateur (sans les droits administrateur).</summary>
    [RelayCommand]
    private static void OpenDiscord()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DiscordUrl}\"") { UseShellExecute = false }); }
        catch (Exception e) { Dialogs.Warn($"Impossible d'ouvrir le navigateur : {e.Message}"); }
    }
}
