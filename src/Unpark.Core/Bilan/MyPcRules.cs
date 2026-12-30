using Unpark.Core.Diagnostics;

namespace Unpark.Core.Bilan;

/// <summary>Un réglage recommandé d'Unpark, tel que Mon PC le lit (v1.8.0).</summary>
public sealed record RecommendedState(string Id, string Name, bool Applied, bool RequiresRestart);

/// <summary>Une « Valeur de Windows » changée par un autre outil (ids <c>defaut-windows.*</c>), avec son titre court.</summary>
public sealed record ChangedDefault(string Id, string Title, string Effect);

/// <summary>
/// v1.8.0 : lignes de Mon PC qui viennent des réglages d'Unpark (alimentation, réglages de jeu recommandés, valeurs de Windows changées par
/// un autre outil, anciens réglages d'Unpark, applis retirées par une ancienne version, entretien des lecteurs). Fonctions pures, testées.
/// Rien n'est changé sans un clic ; « Tout corriger » ne prend que les corrections sûres (voir <see cref="IsSafeForFixAll"/>).
/// </summary>
public static class MyPcRules
{
    public const string PowerTitle = "Alimentation";
    public const string RecommendedTitle = "Réglages de jeu de Windows";
    public const string DrivesTitle = "Entretien des lecteurs";
    public const string RemovedAppsTitle = "Applis retirées par une ancienne version";

    /// <summary>Plan Équilibré + mode « Meilleures performances » (power.mode).</summary>
    public static BilanCheck Power(RecommendedState? power, bool? isLaptop)
    {
        if (power is null) return new(PowerTitle, BilanStatus.Unknown, BilanAnalyzer.NotVerifiable, "Le plan d'alimentation n'a pas pu être lu.");
        var plug = isLaptop == true ? " (sur secteur ; sur batterie, Windows garde son mode)" : "";
        return power.Applied
            ? new(PowerTitle, BilanStatus.Ok, "Équilibré + Meilleures performances" + plug,
                "Le réglage que recommande Windows : le processeur monte à fond dès qu'un jeu le demande, et se repose le reste du temps.")
            : new BilanCheck(PowerTitle, BilanStatus.Warn, "Pas en « Meilleures performances »",
                "Windows recommande le plan Équilibré avec le mode « Meilleures performances » sur secteur. « Corriger » l'applique (annulable)." +
                (isLaptop == true ? " Sur batterie, Windows garde son mode." : ""))
            {
                Fix = new SettingFix(power.Id, power.RequiresRestart),
                NotifyKey = "alimentation",
            };
    }

    /// <summary>
    /// Réglages de jeu recommandés qui n'ont pas de ligne à eux (captures en arrière-plan, jeux en fenêtré, raccourcis Maj ×5…) : une seule ligne.
    /// Le Mode Jeu, la planification GPU et l'alimentation ont leur propre ligne.
    /// </summary>
    public static BilanCheck Recommended(IReadOnlyList<RecommendedState> items)
    {
        if (items.Count == 0) return new(RecommendedTitle, BilanStatus.Ok, "Rien à appliquer", "Aucun réglage de jeu à proposer sur ce PC.");
        var missing = items.Where(i => !i.Applied).ToList();
        if (missing.Count == 0)
            return new(RecommendedTitle, BilanStatus.Ok, $"{items.Count} sur {items.Count} en place", string.Join(", ", items.Select(i => i.Name)) + ".");
        return new BilanCheck(RecommendedTitle, BilanStatus.Warn, $"{missing.Count} à appliquer : {string.Join(", ", missing.Select(i => i.Name))}",
            "Des réglages de Windows sûrs et utiles en jeu. « Corriger » les applique (sauvegardés avant, annulables avec « Tout annuler »).")
        {
            Fix = new SettingsFix(missing.Select(i => i.Id).ToList(), missing.Any(i => i.RequiresRestart)),
        };
    }

    /// <summary>Une ligne par valeur de Windows changée par un autre outil, avec « Remettre par défaut ».</summary>
    public static IReadOnlyList<BilanCheck> Defaults(IReadOnlyList<ChangedDefault> changed) =>
        changed.Select(c => new BilanCheck(c.Title, BilanStatus.Warn, "Changé par un autre outil", c.Effect)
        {
            Fix = new DefaultFix(c.Id),
            NotifyKey = "defaut:" + c.Id,
        }).ToList();

    /// <summary>Texte commun des valeurs de Windows (affiché une fois, au-dessus de ces lignes).</summary>
    public static string DefaultsIntro => WindowsDefaults.PageIntro;

    /// <summary>Anciens réglages d'Unpark encore en place : « Remettre comme avant » (valeur exacte d'avant Unpark).</summary>
    public static IReadOnlyList<BilanCheck> Legacy(IReadOnlyList<LegacySettingData> legacy) =>
        legacy.Select(l => new BilanCheck(l.Name, BilanStatus.Warn, "Ancien réglage d'Unpark",
            (l.Reason ?? "Appliqué par une ancienne version d'Unpark, qui ne le propose plus : son effet n'est pas prouvé, ou il est risqué.") +
            " « Corriger » remet la valeur exacte d'avant Unpark.")
        {
            Fix = new LegacyFix(l.Id),
        }).ToList();

    /// <summary>Applis retirées par une ancienne version : une ligne, un bouton Store par appli (rien n'est réinstallé automatiquement).</summary>
    public static BilanCheck? RemovedApps(IReadOnlyList<(string Name, string StoreUrl)> apps) =>
        apps.Count == 0 ? null : new BilanCheck(RemovedAppsTitle, BilanStatus.Info, $"{apps.Count} appli(s)",
            "Une ancienne version d'Unpark les a désinstallées. Pour en remettre une, ouvre sa page dans le Microsoft Store et clique sur « Installer » : " +
            "Unpark ne réinstalle rien tout seul.")
        {
            Links = apps.Take(12).Select(a => new BilanLink(a.Name, BilanLinkKind.Store, a.StoreUrl)).ToList(),
        };

    /// <summary>Optimisation planifiée des lecteurs (Windows la fait chaque semaine) : ligne seulement si un autre outil l'a coupée.</summary>
    public static BilanCheck? Drives(bool? scheduledOn, string settingId) =>
        scheduledOn != false ? null : new BilanCheck(DrivesTitle, BilanStatus.Warn, "Coupé par un autre outil",
            "Windows entretient lui-même tes disques chaque semaine (TRIM des SSD, défragmentation des disques durs). « Remettre par défaut » le réactive.")
        {
            Fix = new DefaultFix(settingId),
            NotifyKey = "defaut:" + settingId,
        };

    /// <summary>
    /// « Tout corriger » : les réglages d'Unpark (cochés), les anciens réglages (cochés) et les valeurs de Windows (DÉCOCHÉES : l'utilisateur les a
    /// peut-être changées exprès). Jamais la fréquence de l'écran (elle a sa propre confirmation de 15 secondes).
    /// </summary>
    public static bool IsSafeForFixAll(BilanFix? fix) => fix is SettingFix or SettingsFix or LegacyFix or DefaultFix;

    public static bool CheckedByDefault(BilanFix fix) => fix is not DefaultFix;

    /// <summary>Ligne rangée dans « X points OK » : ✅, ou ℹ️ qui ne demande rien (sans correction ni action).</summary>
    public static bool IsOkRow(BilanCheck c) =>
        c.Status == BilanStatus.Ok || (c.Status == BilanStatus.Info && c.NothingToDo && c.Fix is null && c.HowTo is null);
}
