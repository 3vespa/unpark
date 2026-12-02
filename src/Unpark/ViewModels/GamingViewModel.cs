using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Gaming;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Page « Gaming » : Mode Jeu, HAGS, Game DVR, souris, Intégrité de la mémoire, et réglages réseau (carte, Wi-Fi, envoi P2P).</summary>
public sealed partial class GamingViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public GamingViewModel() : base("Gaming", "")
    {
        foreach (var setting in S.Gaming)
            Items.Add(new SettingItemViewModel(setting, setting.Id switch
            {
                GamingSettings.MouseId => "Optionnel : confort de visée, pas de gain de performances.",
                GamingSettings.MemoryIntegrityId => "Optionnel : compromis entre sécurité et FPS. Un avertissement s'affiche avant.",
                Unpark.Core.Network.NetworkSettings.WifiRoamingId => "Optionnel : seulement si ton PC reste au même endroit et capte bien le 5 GHz.",
                Unpark.Core.Network.NetworkSettings.DeliveryOptimizationId => Unpark.Core.Network.DeliveryOptimizationSetting.ManagedNote,
                GameFoldersIndexingSetting.SettingId => "Optionnel : effet faible, utile surtout si la Recherche Windows indexe tout le PC.",
                Unpark.Core.Power.TrueShutdownSetting.SettingId => "Optionnel : arrêt complet et démarrage propre, aucun gain de FPS.",
                _ => null,
            }));
        S.StateChanged += () => { foreach (var item in Items) item.Refresh(); };
        _ = LoadHagsAdviceAsync();
    }

    private bool _hagsRecommended;

    private async Task LoadHagsAdviceAsync()
    {
        var advice = await S.HagsAdviceAsync();
        _hagsRecommended = advice.Recommended;
        Items.Single(i => i.Setting.Id == GamingSettings.HagsId).Note = advice.Note;
    }

    public ObservableCollection<SettingItemViewModel> Items { get; }  = [];

    /// <summary>
    /// Réglages recommandés : Mode Jeu, enregistrement en arrière-plan, jeux en fenêtre (si disponible),
    /// HAGS seulement sur RTX 40/50, économies d'énergie de la carte réseau (si disponible). Jamais la souris (confort), le Wi-Fi
    /// (selon le PC), l'envoi P2P (mention « géré par votre organisation » dans Paramètres) ni l'Intégrité de la mémoire (sécurité).
    /// </summary>
    [RelayCommand]
    private async Task ApplyAllAsync()
    {
        var hags = _hagsRecommended;
        // États lus hors du fil de l'interface (registre, WMI) : l'interface ne se fige pas au clic.
        var todo = await Task.Run(() => S.Gaming
            .Where(s => s.Id is GamingSettings.GameModeId or GamingSettings.GameDvrId or GamingSettings.WindowedGamesId
                            or Unpark.Core.Network.NetworkSettings.NicPowerSavingId
                        || (s.Id == GamingSettings.HagsId && hags))
            .Where(s => s is not IConditionalSetting c || c.UnavailableReason() is null)
            .Where(s => !s.IsApplied())
            .ToList());
        await SafetyFlow.ApplyManyAsync(todo);
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
    }
}
