using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Idle;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une partie de la fenêtre « Avant de jouer » : Connexion, Mémoire, Processeur ou Disque.</summary>
public sealed record BeforeGamingSection(string Title, IReadOnlyList<IdleBlockerViewModel> Items)
{
    public bool IsEmpty => Items.Count == 0;
}

/// <summary>
/// « Avant de jouer » (bouton du Bilan) : en environ 4 secondes, ce qui tourne et peut gêner la partie. LECTURE SEULE : rien n'est fermé
/// sans un clic sur « Fermer » (fermeture polie, comme ✕) ; « Mettre en pause » ouvre seulement la page officielle.
/// Réutilise la vérification du repos du Diagnostic (IdleCheck, mode Avant de jouer).
/// </summary>
public sealed partial class BeforeGamingViewModel : ObservableObject
{
    private static AppServices S => AppServices.Current;
    /// <summary>« Windows utilise la RAM libre comme cache, c'est normal » (sous la RAM libre).</summary>
    public string MemoryNote => IdleCheck.RamCacheNote;
    private IReadOnlyCollection<string>? _libraryExes;

    public ObservableCollection<BeforeGamingSection> Sections { get; } = [];
    public ObservableCollection<IdleBlockerViewModel> Games { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecheckCommand))]
    private bool _isChecking;

    [ObservableProperty] private string _title = "Vérification… (environ 4 secondes)";
    [ObservableProperty] private string? _memoryText;
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private bool _hasResult;

    public string FooterText =>
        "Rien n'est fermé sans ton clic. Windows, l'antivirus, l'anti-triche, les pilotes, Discord et tes logiciels RGB ne sont jamais proposés.";

    private bool CanRecheck() => !IsChecking;

    [RelayCommand(CanExecute = nameof(CanRecheck))]
    public async Task RecheckAsync()
    {
        if (IsChecking) return;
        IsChecking = true;
        Title = "Vérification… (environ 4 secondes)";
        try
        {
            var (sample, blockers) = await Task.Run(() =>
            {
                _libraryExes ??= RunningGames.ScanLibraries(S.Registry, TimeSpan.FromSeconds(3));
                var s = WindowsIdleSampler.Sample(S.Registry, _libraryExes, log: S.Log.Info, calm: false);
                return (s, IdleCheck.Find(s, IdleMode.BeforeGaming));
            });
            Show(sample, blockers);
        }
        catch (Exception e)
        {
            S.Log.Error("Avant de jouer : vérification impossible", e);
            Title = "La vérification n'a pas pu se faire";
            MemoryText = e.Message;
        }
        finally { IsChecking = false; }
    }

    private void Show(IdleSample sample, IReadOnlyList<IdleBlocker> blockers)
    {
        MemoryText = IdleCheck.MemoryText(sample);
        Title = IdleCheck.BeforeGamingSummary(blockers);
        IsReady = blockers.All(b => b.Kind == IdleKind.Game);
        Games.Clear();
        foreach (var g in blockers.Where(b => b.Category == IdleCategory.Game)) Games.Add(new IdleBlockerViewModel(g));
        Sections.Clear();
        foreach (var (category, title) in new[]
                 {
                     (IdleCategory.Network, "Connexion"), (IdleCategory.Memory, "Mémoire"),
                     (IdleCategory.Processor, "Processeur"), (IdleCategory.Disk, "Disque"),
                 })
            Sections.Add(new BeforeGamingSection(title, blockers.Where(b => b.Category == category).Select(b => new IdleBlockerViewModel(b)).ToList()));
        HasResult = true;
        S.Log.Info($"Avant de jouer : {Title}" + (blockers.Count > 0 ? " — " + string.Join(" ; ", blockers.Select(b => b.Label)) : "") +
                   (MemoryText is null ? "" : $" ({MemoryText})"));
    }
}
