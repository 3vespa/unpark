using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Idle;
using Unpark.Services;

namespace Unpark.ViewModels;

public enum IdleChoice { Cancel, Recheck, Continue }

/// <summary>Une ligne « ce qui gêne » : « Fermer » seulement si IdleCheck l'autorise (jamais un jeu, Windows ou la liste protégée).</summary>
public sealed partial class IdleBlockerViewModel(IdleBlocker blocker) : ObservableObject
{
    public string Label => blocker.Label;
    public string Advice => blocker.Advice;
    public bool CanClose => blocker.CanClose && !Requested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClose), nameof(Status))]
    private bool _requested;
    public string Status => Requested ? "Fermeture demandée : clique sur « Revérifier » quand c'est fermé."
        : PauseOpened ? "Page ouverte : mets en pause, puis clique sur « Revérifier »." : "";

    /// <summary>« Mettre en pause » : ouvre la page officielle (Steam, Windows Update) ; Unpark ne suspend rien lui-même.</summary>
    public bool CanPause => blocker.CanPause;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    private bool _pauseOpened;

    [RelayCommand]
    private void Pause()
    {
        if (blocker.PauseUri is not { } uri || !IdleCheck.PauseUris.Contains(uri)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
            AppServices.Current.Log.Info($"Avant de jouer : page de pause ouverte ({uri})");
            PauseOpened = true;
        }
        catch (Exception e)
        {
            AppServices.Current.Log.Warn($"Avant de jouer : page de pause non ouverte ({uri}) : {e.Message}");
            Dialogs.Warn(uri == IdleCheck.SteamDownloadsUri ? "Steam ne s'est pas ouvert. Ouvre Steam, puis Bibliothèque → Téléchargements."
                : "Windows Update ne s'est pas ouvert. Ouvre Paramètres → Windows Update.");
        }
    }

    /// <summary>Au clic seulement : demande de fermeture de la fenêtre (comme ✕), jamais d'arrêt forcé.</summary>
    [RelayCommand]
    private void Close()
    {
        if (!blocker.CanClose || blocker.CloseName is not { } name) return;
        var asked = blocker.CloseProcessIds.Count(id => Unpark.Core.Idle.WindowsIdleSampler.RequestClose(id, name));
        AppServices.Current.Log.Info($"Fermeture demandée à {name} ({asked} fenêtre(s))");
        Requested = true;
    }
}

/// <summary>Fenêtre « Ton PC n'est pas au repos » : liste, « Fermer », « Revérifier », « Continuer quand même » (sauf jeu ouvert), « Annuler ».</summary>
public sealed partial class IdleCheckViewModel(IReadOnlyList<IdleBlocker> blockers)
{
    public string Title => IdleCheck.Summary(blockers);
    public bool Blocking => blockers.Any(b => b.Blocking);
    public bool CanContinue => !Blocking;
    public string Intro => Blocking
        ? "Unpark ne lance pas la mesure quand un jeu est ouvert (compatibilité anti-triche) et ne touche jamais au jeu lui-même."
        : "Ces programmes fausseraient la mesure. Ferme-les puis « Revérifier », ou continue : le résultat portera la mention « résultat moins fiable ».";
    public ObservableCollection<IdleBlockerViewModel> Items { get; } = new(blockers.Select(b => new IdleBlockerViewModel(b)));
    public IdleChoice Choice { get; set; } = IdleChoice.Cancel;
}
