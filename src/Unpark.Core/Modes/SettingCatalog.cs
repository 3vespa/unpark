using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Privacy;
using Unpark.Core.Settings;

namespace Unpark.Core.Modes;

/// <summary>Thèmes de la page Réglages (une carte chacun). Démarrage et Nettoyage sont des outils, pas des réglages : voir la page.</summary>
public enum SettingTheme { Games, Power, Privacy, MicrosoftApps, WindowsServices }

/// <summary>Un réglage tel que les pages le présentent : thème, recommandé (mode Recommandé) ou optionnel, remarque affichée sous la description.</summary>
public sealed record CatalogEntry(ISetting Setting, SettingTheme Theme, bool Recommended, string? Note);

/// <summary>
/// Une seule source pour le classement des réglages : la page Réglages (cartes, filtre Recommandé / Optionnel) et le mode Recommandé s'en servent.
/// Avant la v1.5.0, ces choix étaient répétés dans « Gaming en 1 clic », Gaming et Debloat.
/// </summary>
public static class SettingCatalog
{
    public static string Title(SettingTheme t) => t switch
    {
        SettingTheme.Games => "Jeux et performances",
        SettingTheme.Power => "Alimentation",
        SettingTheme.Privacy => "Confidentialité",
        SettingTheme.MicrosoftApps => "Applis Microsoft",
        _ => "Services Windows",
    };

    public static string Summary(SettingTheme t) => t switch
    {
        SettingTheme.Games => "Mode Jeu, Game Bar, carte graphique, souris, réseau.",
        SettingTheme.Power => "Plan d'alimentation, mode de performances, arrêt complet.",
        SettingTheme.Privacy => "Ce que Windows collecte, publicités, suggestions, tâches de télémétrie. C'est de la vie privée : aucun effet sur les FPS.",
        SettingTheme.MicrosoftApps => "Widgets, Edge en arrière-plan, Copilot… Désactiver sans désinstaller : stratégies officielles, rien n'est retiré.",
        _ => "Services de Windows (préchargement des applis, indexation de la recherche, impression…) et réglages système (Prefetch, maintenance automatique, réseau, jeux en fenêtré) " +
             "changés par un autre optimiseur : remis à la valeur de Windows. Unpark ne désactive aucun service ici.",
    };

    /// <summary>Icône (Segoe MDL2 Assets) de chaque carte.</summary>
    public static string Icon(SettingTheme t) => t switch
    {
        SettingTheme.Games => "\uE7FC",
        SettingTheme.Power => "\uE945",
        SettingTheme.Privacy => "\uE72E",
        SettingTheme.MicrosoftApps => "\uE71D",
        _ => "\uE912",
    };

    /// <summary>Réglages Gaming jamais cochés d'office : confort, selon le PC, ou compromis.</summary>
    private static readonly HashSet<string> OptionalGaming =
    [
        GamingSettings.HagsId, GamingSettings.MouseId, GamingSettings.MemoryIntegrityId, NetworkSettings.WifiRoamingId,
        NetworkSettings.DeliveryOptimizationId, GameFoldersIndexingSetting.SettingId, TrueShutdownSetting.SettingId,
    ];

    /// <summary>Réglages d'alimentation : seul celui adapté au PC (<paramref name="recommendedPowerId"/>) est recommandé.</summary>
    /// <param name="hagsRecommended">HAGS recommandé pour cette carte graphique (RTX 40/50).</param>
    /// <summary>
    /// Réglages présentés par Unpark (page Réglages, mode Recommandé). Écartés : les réglages retirés gardés seulement pour « Tout annuler »
    /// (effets visuels, mode dynamique), l'Optimisation planifiée (réparation du Diagnostic, jamais un réglage à cocher) et tout identifiant inconnu.
    /// </summary>
    /// <param name="device">
    /// Forme du PC : les réglages d'alimentation qui ne le concernent pas (plan d'un autre type de PC, Mode frais sur un PC fixe) sont écartés
    /// de la page Réglages, du mode Recommandé et du mode Maximal (<see cref="DeviceForm.NotConcerned"/>). « Tout annuler » les défait toujours.
    /// </param>
    public static IReadOnlyList<CatalogEntry> Build(IEnumerable<ISetting> settings, string? recommendedPowerId, bool hagsRecommended, DeviceForm? device = null) =>
        settings.Select(s => Describe(s, recommendedPowerId, hagsRecommended, device)).OfType<CatalogEntry>().ToList();

    public static CatalogEntry? Describe(ISetting s, string? recommendedPowerId, bool hagsRecommended, DeviceForm? device = null)
    {
        if (s.Id == GamingSettings.VisualFxId) return null;
        if (device?.NotConcerned(s.Id) is not null) return null;
        if (s.Id == Network.NetworkSettings.DeliveryOptimizationId)
            return new(s, SettingTheme.Privacy, false, Network.DeliveryOptimizationSetting.ManagedNote);
        if (s is IPrivacyItem p)
            return new(s, p.Section == PrivacySection.DisableWithoutUninstall ? SettingTheme.MicrosoftApps : SettingTheme.Privacy, p.DefaultChecked, p.Note);
        if (s.Id.StartsWith(Diagnostics.WindowsDefaults.IdPrefix, StringComparison.Ordinal))
            return new(s, SettingTheme.WindowsServices, false, null);
        if (s.Id.StartsWith("power.", StringComparison.Ordinal))
            return new(s, SettingTheme.Power, s.Id == recommendedPowerId,
                s.Id == TrueShutdownSetting.SettingId ? "Optionnel : arrêt complet et démarrage propre, aucun gain de FPS." : null);
        if (!s.Id.StartsWith("gaming.", StringComparison.Ordinal) && !s.Id.StartsWith("network.", StringComparison.Ordinal)) return null;
        var recommended = s.Id == GamingSettings.HagsId ? hagsRecommended : !OptionalGaming.Contains(s.Id);
        return new(s, SettingTheme.Games, recommended, GamingNote(s.Id));
    }

    public static string? GamingNote(string id) => id switch
    {
        GamingSettings.MouseId => "Optionnel : aucun effet sur les FPS, rend seulement la visée constante.",
        GamingSettings.MemoryIntegrityId => "Optionnel : compromis entre sécurité et FPS. Un avertissement s'affiche avant. Jamais dans le mode Recommandé.",
        NetworkSettings.WifiRoamingId => "Optionnel : seulement si ton PC reste au même endroit et capte bien le 5 GHz.",
        NetworkSettings.DeliveryOptimizationId => DeliveryOptimizationSetting.ManagedNote,
        GameFoldersIndexingSetting.SettingId => "Optionnel : effet faible, utile surtout si la Recherche Windows indexe tout le PC.",
        _ => null,
    };
}

/// <summary>
/// Mode Recommandé : tout ce qu'Unpark recommande, en un clic, et rien d'autre. 100 % annulable par « Tout annuler » : seulement des réglages
/// du moteur (sauvegardés, relus) ; aucune désinstallation (applis : mode Maximal), aucun nettoyage de fichiers, jamais l'Intégrité de la
/// mémoire, jamais un service ni une valeur « Remettre par défaut » (ceux-là restent des choix explicites).
/// </summary>
public static class HealthyMode
{
    /// <summary>Réglages qui ne sont jamais dans le mode Recommandé, même s'ils étaient un jour marqués recommandés.</summary>
    public static readonly IReadOnlySet<string> NeverIncluded = new HashSet<string> { GamingSettings.MemoryIntegrityId };

    public static IReadOnlyList<CatalogEntry> Select(IEnumerable<CatalogEntry> entries) =>
        entries.Where(e => e.Recommended && e.Theme != SettingTheme.WindowsServices && !NeverIncluded.Contains(e.Setting.Id)).ToList();
}
