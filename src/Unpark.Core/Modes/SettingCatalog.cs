using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Privacy;
using Unpark.Core.Settings;

namespace Unpark.Core.Modes;

/// <summary>Thèmes de la page Réglages (une carte chacun). Démarrage et Nettoyage sont des outils, pas des réglages : voir la page.</summary>
public enum SettingTheme { Games, Power, KeepActive, Privacy, MicrosoftApps, WindowsServices }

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
        SettingTheme.Games => "Jeux",
        SettingTheme.Power => "Alimentation",
        SettingTheme.KeepActive => "Garder actif",
        SettingTheme.Privacy => "Confidentialité",
        SettingTheme.MicrosoftApps => "Applis Microsoft",
        _ => "Services Windows",
    };

    public static string Summary(SettingTheme t) => t switch
    {
        SettingTheme.Games => "Mode Jeu, Game Bar, carte graphique, souris, réseau.",
        SettingTheme.Power => "Plan Équilibré et mode « Meilleures performances » de Windows, arrêt complet.",
        SettingTheme.KeepActive => "Carte réseau et périphériques USB jamais mis en veille par Windows. Aucun gain de FPS ni de ping : ça évite seulement de rares coupures.",
        SettingTheme.Privacy => "Ce que Windows collecte, publicités, suggestions. C'est de la vie privée : aucun effet sur les FPS.",
        SettingTheme.MicrosoftApps => "Widgets, Edge en arrière-plan, Copilot… Désactiver sans désinstaller : stratégies officielles, rien n'est retiré.",
        _ => "Remet à la valeur de Windows les services changés par un autre outil. Unpark n'en désactive aucun.",
    };

    /// <summary>Icône (Segoe MDL2 Assets) de chaque carte.</summary>
    public static string Icon(SettingTheme t) => t switch
    {
        SettingTheme.Games => "\uE7FC",
        SettingTheme.Power => "\uE945",
        SettingTheme.KeepActive => "\uE7E8",
        SettingTheme.Privacy => "\uE72E",
        SettingTheme.MicrosoftApps => "\uE71D",
        _ => "\uE912",
    };

    /// <summary>Réglages Gaming jamais cochés d'office : confort, selon le PC, ou compromis.</summary>
    private static readonly HashSet<string> OptionalGaming =
    [
        GamingSettings.HagsId, GamingSettings.MouseId, NetworkSettings.WifiRoamingId,
        NetworkSettings.DeliveryOptimizationId, TrueShutdownSetting.SettingId, MaximalSettings.EndTaskId,
    ];

    /// <summary>Note des réglages « Garder actif » sur un portable (décochés par défaut).</summary>
    public const string KeepActiveLaptopNote = "Décoché sur portable : un peu plus de consommation sur batterie.";

    /// <summary>Identifiant de la tâche de télémétrie (v1.7.0 : retirée, gardée seulement pour annuler).</summary>
    public const string TelemetryTasksId = "privacy.tasks.telemetry";

    /// <summary>
    /// v1.7.0 (nouvelle ligne « Ton PC bien réglé, rien d'autre ») : réglages retirés, jamais proposés, gardés seulement pour que
    /// « Tout annuler » et la carte « Anciens réglages d'Unpark » les remettent comme avant. Les identifiants restent les clés de backup.json.
    /// <list type="bullet">
    /// <item>Intégrité de la mémoire désactivée : risqué (sécurité, Vanguard), gain non constant.</item>
    /// <item>Dossiers de jeux exclus de l'indexation, tâches de télémétrie : effet faible ou non prouvé.</item>
    /// <item>Effets visuels « performances » (retirés en v1.5.0) et tout l'ancien mode Maximal (<c>maximal.*</c>), sauf « Fin de tâche ».</item>
    /// </list>
    /// </summary>
    public static bool IsRetired(string id) =>
        id is GamingSettings.MemoryIntegrityId or GameFoldersIndexingSetting.SettingId or TelemetryTasksId
            or GamingSettings.VisualFxId or UnparkPowerPlan.SettingId or DeviceForm.PortablePlanId
        || (id.StartsWith(MaximalMode.IdPrefix, StringComparison.Ordinal) && id != MaximalSettings.EndTaskId);

    /// <summary>
    /// Réglages présentés par Unpark (page Réglages, mode Recommandé). Seul le plan d'alimentation adapté au PC (<paramref name="recommendedPowerId"/>)
    /// est recommandé ; HAGS seulement si <paramref name="hagsRecommended"/> (RTX 40/50). Écartés : les réglages retirés gardés seulement pour
    /// « Tout annuler » (<see cref="IsRetired"/>, mode dynamique), l'Optimisation planifiée (réparation du Diagnostic, jamais un réglage à cocher) et tout identifiant inconnu.
    /// </summary>
    /// <param name="device">
    /// Forme du PC : les réglages d'alimentation qui ne le concernent pas (plan d'un autre type de PC, Mode frais sur un PC fixe) sont écartés
    /// de la page Réglages et du mode Recommandé (<see cref="DeviceForm.NotConcerned"/>). « Tout annuler » les défait toujours.
    /// </param>
    public static IReadOnlyList<CatalogEntry> Build(IEnumerable<ISetting> settings, string? recommendedPowerId, bool hagsRecommended, DeviceForm? device = null) =>
        settings.Select(s => Describe(s, recommendedPowerId, hagsRecommended, device)).OfType<CatalogEntry>().ToList();

    public static CatalogEntry? Describe(ISetting s, string? recommendedPowerId, bool hagsRecommended, DeviceForm? device = null)
    {
        if (IsRetired(s.Id)) return null;
        if (device?.NotConcerned(s.Id) is not null) return null;
        if (s.Id == MaximalSettings.EndTaskId) return new(s, SettingTheme.Games, false, GamingNote(s.Id));
        // « Garder actif » (v1.7.0) : cochés par défaut dans Réglages manuels, sauf sur portable (batterie) ; jamais dans le mode Recommandé.
        if (s.Id is NetworkSettings.NicPowerSavingId or UsbAlwaysOnSetting.SettingId)
            return new(s, SettingTheme.KeepActive, device?.IsLaptop != true, device?.IsLaptop == true ? KeepActiveLaptopNote : null);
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
        MaximalSettings.EndTaskId => "Optionnel : du confort pour fermer un jeu ou un programme bloqué, aucun effet sur les FPS.",
        NetworkSettings.WifiRoamingId => "Optionnel : seulement si ton PC reste au même endroit et capte bien le 5 GHz.",
        NetworkSettings.DeliveryOptimizationId => DeliveryOptimizationSetting.ManagedNote,
        _ => null,
    };
}

/// <summary>
/// Mode Recommandé : tout ce qu'Unpark recommande, en un clic, et rien d'autre. Depuis la v1.7.0, c'est le seul mode (le mode Maximal est
/// retiré). 100 % annulable par « Tout annuler » : seulement des réglages du moteur (sauvegardés, relus) ; aucune désinstallation, aucun
/// nettoyage de fichiers, aucun service, jamais une valeur « Remettre par défaut » (choix explicite) ni un réglage retiré.
/// </summary>
public static class HealthyMode
{
    /// <summary>Réglages qui ne sont jamais dans le mode Recommandé, même s'ils étaient un jour marqués recommandés.</summary>
    public static readonly IReadOnlySet<string> NeverIncluded = new HashSet<string> { GamingSettings.MemoryIntegrityId };

    public static IReadOnlyList<CatalogEntry> Select(IEnumerable<CatalogEntry> entries) =>
        entries.Where(e => e.Recommended && e.Theme is not (SettingTheme.WindowsServices or SettingTheme.KeepActive) && !NeverIncluded.Contains(e.Setting.Id)
                           && !SettingCatalog.IsRetired(e.Setting.Id)).ToList();

    /// <summary>
    /// v1.8.0 : réglages que « Tout corriger » de Mon PC peut appliquer : ceux du mode Recommandé SANS la confidentialité ni les applis Microsoft
    /// (choix de l'utilisateur du 30/12/2026 : ce ne sont pas des problèmes du PC ; ils restent dans Avancé).
    /// </summary>
    public static IReadOnlyList<CatalogEntry> FixAll(IEnumerable<CatalogEntry> entries) =>
        Select(entries).Where(e => e.Theme is not (SettingTheme.Privacy or SettingTheme.MicrosoftApps)).ToList();
}
