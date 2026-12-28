using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Power;
using Unpark.Core.Settings;

namespace Unpark.Core.Modes;

/// <summary>
/// v1.7.0 : anciens réglages d'Unpark encore en place sur ce PC. Ce sont les réglages retirés (<see cref="SettingCatalog.IsRetired"/> :
/// ancien mode Maximal, Intégrité de la mémoire, carte réseau, indexation, tâches de télémétrie, effets visuels) et les réglages d'un autre
/// type de PC (<see cref="DeviceForm.NotConcerned"/>) qu'une ancienne version a appliqués, tant que leur sauvegarde existe.
/// La page Optimiser et le Diagnostic les affichent avec « Remettre comme avant » ; « Tout annuler » les défait aussi.
/// </summary>
public static class RetiredSettings
{
    /// <summary>Réglages appliqués par Unpark (<paramref name="inBackup"/>) qui ne sont plus proposés, avec la raison.</summary>
    public static IReadOnlyList<LegacySettingData> Applied(IEnumerable<ISetting> settings, Func<string, bool> inBackup, DeviceForm? device = null) =>
        settings
            .Where(s => inBackup(s.Id))
            .Select(s => Reason(s.Id, device) is { } reason ? new LegacySettingData(s.Id, s.Name, reason) : null)
            .OfType<LegacySettingData>()
            .ToList();

    /// <summary>Pourquoi Unpark ne propose plus ce réglage (null : réglage encore proposé).</summary>
    public static string? Reason(string id, DeviceForm? device = null)
    {
        if (device?.NotConcerned(id) is { } notConcerned)
            return $"Ne correspond pas à ce PC ({notConcerned}) : une ancienne version l'a appliqué par erreur.";
        if (!SettingCatalog.IsRetired(id)) return null;
        return id switch
        {
            GamingSettings.MemoryIntegrityId =>
                "Intégrité de la mémoire désactivée par une ancienne version d'Unpark : c'est risqué pour la sécurité, certains anti-triche (Vanguard, FACEIT) " +
                "l'exigent, et le gain en jeu n'est pas constant.",
            NetworkSettings.NicPowerSavingId =>
                "Économies d'énergie de la carte réseau coupées par une ancienne version d'Unpark : aucun gain mesurable sur le ping.",
            GameFoldersIndexingSetting.SettingId or SettingCatalog.TelemetryTasksId =>
                "Appliqué par une ancienne version d'Unpark : effet faible ou non prouvé.",
            UnparkPowerPlan.SettingId or DeviceForm.PortablePlanId =>
                "Plan d'alimentation d'une ancienne version d'Unpark : remplacé par le plan Équilibré et le mode « Meilleures performances » de Windows. " +
                "« Remettre comme avant » le supprime et réactive ton plan d'avant.",
            GamingSettings.VisualFxId or MaximalSettings.VisualFxId =>
                "Effets visuels changés par une ancienne version d'Unpark : aucun effet en jeu.",
            _ when id.StartsWith(MaximalMode.IdPrefix + "service.", StringComparison.Ordinal) || id == MaximalSettings.UpdatersId || id == MaximalSettings.LocationId =>
                "Service Windows changé par l'ancien mode Maximal : aucun gain mesurable en jeu, et des fonctions de Windows peuvent manquer.",
            _ => "Appliqué par l'ancien mode Maximal, retiré en v1.7.0 : son effet en jeu n'est pas prouvé.",
        };
    }

    /// <summary>
    /// Explication des applis désinstallées par une ancienne version (ancien mode Maximal ou page Debloat). Unpark ne les réinstalle jamais
    /// lui-même : le bouton ouvre seulement leur page du Microsoft Store.
    /// </summary>
    public const string RemovedAppsExplanation =
        "Une ancienne version d'Unpark a retiré ces applis. Unpark ne désinstalle plus rien et ne les réinstalle pas à ta place : " +
        "« Ouvrir dans le Store » ouvre la page de l'appli, puis clique sur « Obtenir » si tu la veux. " +
        "Si la page dit que l'appli n'existe plus, Microsoft l'a retirée du Store (c'est le cas de Cortana, Skype, Contacts ou de l'ancien Teams).";

}
