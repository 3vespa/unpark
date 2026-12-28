using Unpark.Core.Settings;

namespace Unpark.Core.Power;

/// <summary>
/// Passage à la v1.7.0, au lancement : un PC qui a encore un plan Unpark (Performance ou Portable, installé ou sauvegardé) passe sur le
/// plan Équilibré avec le mode « Meilleures performances » sur secteur, puis les plans Unpark sont supprimés. Tout est noté dans le journal.
///
/// « Tout annuler » remet ensuite le plan d'AVANT Unpark : il est repris de la sauvegarde de l'ancien plan et noté dans celle de
/// <see cref="PowerModeSetting"/>. Sans sauvegarde lisible (fichier perdu), le plan d'avant est Équilibré.
/// Sans effet si aucun plan Unpark n'existe : le passage ne se fait qu'une fois, puis il n'y a plus rien à faire.
/// Sur batterie, le plan passe sur Équilibré, mais le mode « sur secteur » ne peut pas se régler : le mode Recommandé le fera, PC branché.
/// </summary>
public static class PowerPlanMigration
{
    /// <param name="plans">Anciens plans Unpark (Performance, Portable).</param>
    /// <param name="dependents">
    /// Anciens réglages écrits DANS le plan Unpark (options d'alimentation de l'ancien mode Maximal) : leur sauvegarde est oubliée avec le plan
    /// (leur annulation constate que le plan n'existe plus).
    /// </param>
    /// <returns>Ce qui a été fait (journal), ou null s'il n'y avait rien à faire.</returns>
    public static string? Run(SettingContext ctx, IPowerApi power, PowerModeSetting mode, IReadOnlyList<UnparkPowerPlan> plans,
        IEnumerable<ISetting>? dependents = null)
    {
        var old = plans.Where(p => p.IsInstalled() || ctx.Backup.Get(p.Id) is not null).ToList();
        if (old.Count == 0) return null;
        const string tag = "[Passage à la v1.7.0]";
        ctx.Log.Info($"{tag} plans Unpark trouvés : {string.Join(", ", old.Select(p => p.Profile.PlanName))} ; passage au plan Équilibré et au mode « Meilleures performances »");

        // 1. Plan d'avant Unpark, noté AVANT tout changement (« Tout annuler » le remettra).
        var active = power.GetActiveScheme();
        var unparkSchemes = plans.Select(p => p.Profile.Scheme).ToHashSet();
        var previous = old.Select(p => p.PreviousScheme()).FirstOrDefault(g => g is not null)
                       ?? (unparkSchemes.Contains(active) ? PowerSettings.Balanced : active);
        mode.RecordPreviousScheme(previous);
        ctx.Log.Info($"{tag} plan d'avant Unpark : « {power.GetSchemeName(previous) ?? previous.ToString()} » (remis par « Tout annuler »)");

        // 2. Plan Équilibré (sinon le plan d'avant, sinon un autre plan du PC) : un plan Unpark ne peut pas être supprimé s'il est actif.
        if (!mode.ActivateBalanced() && unparkSchemes.Contains(power.GetActiveScheme()))
        {
            var fallback = new[] { previous }.Concat(power.ListSchemes()).FirstOrDefault(g => !unparkSchemes.Contains(g) && g != Guid.Empty &&
                (power.ListSchemes().Contains(g) || power.GetSchemeName(g) is not null));
            if (fallback != Guid.Empty) old[0].ActivateOther(fallback);
        }

        // 3. Suppression des plans Unpark.
        var done = new List<string>();
        foreach (var plan in old)
        {
            if (power.GetActiveScheme() == plan.Profile.Scheme)
            {
                ctx.Log.Warn($"{tag} aucun autre plan sur ce PC : {plan.Profile.PlanName} reste installé (visible dans « Anciens réglages d'Unpark »)");
                continue;
            }
            plan.Retire();
            done.Add(plan.Profile.PlanName);
        }
        foreach (var d in dependents ?? [])
            if (ctx.Backup.Get(d.Id) is not null) d.Revert();

        // 4. Mode « Meilleures performances » sur secteur (seulement PC branché).
        if (mode.UnavailableReason() is not null)
            ctx.Log.Info($"{tag} PC sur batterie : mode « Meilleures performances » pas encore réglé (le mode Recommandé le fera, PC branché)");
        else
        {
            try { mode.Apply(); }
            catch (Exception e) { ctx.Log.Warn($"{tag} mode « Meilleures performances » non réglé : {e.Message}"); }
        }

        var summary = $"{tag} plan actif : « {power.GetSchemeName(power.GetActiveScheme()) ?? power.GetActiveScheme().ToString()} »" +
                      (done.Count > 0 ? $", plans supprimés : {string.Join(", ", done)}" : "");
        ctx.Log.Info(summary);
        return summary;
    }
}
