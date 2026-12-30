namespace Unpark.Core.Bilan;

/// <summary>Mémoire des notifications (préférences) : problèmes vus à la dernière vérification, et date de la dernière notification.</summary>
public sealed record NotifyState(IReadOnlyList<string> SeenKeys, DateTime? LastNotifiedUtc, DateTime? LastCheckUtc);

/// <summary>Résultat d'une vérification du jour : le texte de la notification (ou null) et la nouvelle mémoire.</summary>
public sealed record NotifyDecision(string? Message, NotifyState State);

/// <summary>
/// v1.8.0 : notification seulement quand un VRAI problème APPARAÎT dans Mon PC (écran repassé sous sa fréquence maximale, XMP / EXPO coupé,
/// pilote graphique absent ou très ancien, alimentation changée, valeur de Windows changée par un autre outil, disque presque plein).
/// Au plus une par jour. Un problème déjà vu à la vérification précédente ne déclenche rien ; s'il disparaît puis revient, il compte de nouveau.
/// Fonction pure, testée.
/// </summary>
public static class MyPcNotify
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromHours(24);

    /// <summary>La vérification du jour est-elle due ? (24 h après la précédente.)</summary>
    public static bool CheckDue(NotifyState state, DateTime nowUtc) => state.LastCheckUtc is not { } last || nowUtc - last >= MinInterval;

    public static NotifyDecision Decide(IReadOnlyList<BilanCheck> checks, NotifyState state, DateTime nowUtc)
    {
        var current = checks.Where(c => c.NotifyKey is not null && c.Status is BilanStatus.Warn or BilanStatus.Bad)
            .GroupBy(c => c.NotifyKey!).Select(g => g.First()).ToList();
        var fresh = current.Where(c => !state.SeenKeys.Contains(c.NotifyKey!)).ToList();
        var canNotify = state.LastNotifiedUtc is not { } last || nowUtc - last >= MinInterval;
        string? message = null;
        if (fresh.Count > 0 && canNotify)
            message = fresh.Count == 1 ? Sentence(fresh[0]) : $"{Sentence(fresh[0])} (+{fresh.Count - 1} autre(s) point(s) dans Mon PC)";
        // Les problèmes nouveaux non annoncés (limite d'une par jour) ne sont pas notés comme vus : ils seront annoncés plus tard.
        var seen = message is not null ? current.Select(c => c.NotifyKey!).ToList()
            : current.Select(c => c.NotifyKey!).Where(k => state.SeenKeys.Contains(k)).ToList();
        return new NotifyDecision(message, new NotifyState(seen, message is not null ? nowUtc : state.LastNotifiedUtc, nowUtc));
    }

    /// <summary>Phrase courte de la notification, d'après la ligne.</summary>
    public static string Sentence(BilanCheck c) => c.NotifyKey switch
    {
        { } k when k.StartsWith("ecran", StringComparison.Ordinal) => $"Ton écran est repassé à {c.Value.Split(',')[0]}.",
        "xmp" => "Ta mémoire ne tourne plus à sa vitesse prévue : XMP / EXPO semble désactivé.",
        "pilote-graphique" => c.Status == BilanStatus.Bad ? "Windows utilise le pilote de base pour ta carte graphique." : "Ton pilote graphique a plus de 2 ans.",
        "alimentation" => "Ton alimentation n'est plus en « Meilleures performances ».",
        "espace" => "Le disque de Windows est presque plein.",
        { } k when k.StartsWith("defaut:", StringComparison.Ordinal) => $"« {c.Title} » a été changé par un autre outil.",
        _ => $"{c.Title} : {c.Value}.",
    };
}
