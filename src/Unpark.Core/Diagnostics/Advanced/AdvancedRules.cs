using System.Globalization;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Règles du diagnostic avancé, sans aucun accès au PC (testées sous Linux) : vérifications avant de lancer,
/// seuils vert / orange / rouge, erreurs WHEA pendant le test, comparaison avec le test précédent.
/// </summary>
public static class AdvancedRules
{
    // ---------- Avant de lancer ----------

    /// <summary>Message affiché avant le lancement (le test ne démarre qu'après « Lancer »).</summary>
    public const string BeforeStartText =
        "N'utilisez pas votre PC pendant le test et fermez vos jeux.\n\n" +
        "Le diagnostic avancé fait tout le diagnostic rapide, puis surveille les erreurs matérielles signalées par Windows (WHEA). " +
        "Les tests sous charge (processeur, RAM, carte graphique, SSD) arriveront dans les prochaines pré-versions.\n\n" +
        "Tu peux tout arrêter à tout moment avec le bouton « Arrêter ». Rien n'est modifié sur ton PC et rien n'est envoyé sur Internet.";

    public const string PlugInText =
        "Branche ton portable sur secteur avant de lancer le diagnostic avancé.\n\n" +
        "Sur batterie, Windows bride le processeur et la carte graphique : les mesures seraient fausses et la batterie se viderait vite.";

    /// <summary>Raison du refus de lancer, ou null si le test peut démarrer.</summary>
    /// <param name="runningGames">Jeux ouverts (noms de processus), voir RunningGames.</param>
    public static string? RefusalReason(bool isLaptop, bool onAc, IReadOnlyList<string> runningGames)
    {
        if (runningGames.Count > 0)
            return $"Ferme d'abord {(runningGames.Count == 1 ? "ce jeu" : "ces jeux")} : {string.Join(", ", runningGames)}.\n\n" +
                   "Le diagnostic avancé charge le PC : un jeu ouvert fausserait les mesures. Relance le test une fois le jeu fermé.";
        if (isLaptop && !onAc) return PlugInText;
        return null;
    }

    // ---------- Arrêts ----------

    public const string StoppedByUser = "Arrêté par toi.";
    public const string StoppedUnplugged = "Arrêté : le portable a été débranché du secteur.";
    public static string StoppedGameStarted(string game) => $"Arrêté : un jeu a été lancé pendant le test ({game}).";

    // ---------- Seuils (validés : vert ≥ 90 %, orange ≥ 75 %, rouge en dessous) ----------

    public const double GreenFrom = 0.90;
    public const double OrangeFrom = 0.75;

    /// <summary>Couleur d'une mesure comparée à ce qui est prévu (fréquence atteinte / fréquence prévue, débit mesuré / débit de l'interface…).</summary>
    public static DiagStatus RatioStatus(double ratio) =>
        ratio >= GreenFrom ? DiagStatus.Green : ratio >= OrangeFrom ? DiagStatus.Orange : DiagStatus.Red;

    // ---------- Titres ----------

    public static string Title(AdvancedComponent c) => c switch
    {
        AdvancedComponent.Processor => "Processeur sous charge",
        AdvancedComponent.Memory => "RAM sous charge",
        AdvancedComponent.Graphics => "Carte graphique sous charge",
        AdvancedComponent.Storage => "Vitesse du SSD",
        AdvancedComponent.HardwareErrors => "Erreurs matérielles pendant le test",
        _ => c.ToString(),
    };

    /// <summary>Composants dont le test sous charge n'existe pas encore (étapes suivantes).</summary>
    public static IReadOnlyList<AdvancedComponent> Upcoming { get; } =
        [AdvancedComponent.Processor, AdvancedComponent.Memory, AdvancedComponent.Graphics, AdvancedComponent.Storage];

    public static ComponentResult NotYetAvailable(AdvancedComponent c) =>
        new(c, DiagStatus.Info, "Bientôt", "Ce test sous charge arrive dans une prochaine pré-version d'Unpark.");

    // ---------- Erreurs WHEA pendant le test ----------

    /// <summary>Requête du journal Système : erreurs WHEA depuis le début du test (heure UTC, au millième).</summary>
    public static string WheaXPathSince(DateTime startedUtc) =>
        "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[@SystemTime>='" +
        startedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + "']]]";

    /// <param name="count">Erreurs trouvées ; null si le journal n'a pas pu être lu.</param>
    public static ComponentResult HardwareErrors(int? count, TimeSpan duration)
    {
        var during = $"pendant les {DurationText(duration)} du test";
        return count switch
        {
            null => new(AdvancedComponent.HardwareErrors, DiagStatus.Info, "Non disponible",
                "Le journal des erreurs de Windows n'a pas pu être lu. Relance le test ; si ça se reproduit, envoie le journal d'Unpark sur Discord."),
            0 => new(AdvancedComponent.HardwareErrors, DiagStatus.Green, "Aucune",
                $"Aucune erreur matérielle signalée par Windows {during}.", 0),
            _ => new(AdvancedComponent.HardwareErrors, DiagStatus.Red, $"{count} erreur{(count > 1 ? "s" : "")}",
                $"Windows a signalé {count} erreur{(count > 1 ? "s" : "")} matérielle{(count > 1 ? "s" : "")} {during} : processeur, RAM ou carte graphique instable " +
                "(overclock, undervolt ou profil XMP / EXPO trop poussé) ou surchauffe. Remets les réglages d'usine dans le BIOS et relance le test ; " +
                "si ça continue, demande de l'aide sur Discord avec « Copier le rapport ».", -count.Value),
        };
    }

    /// <summary>« 45 s », « 5 min », « 5 min 20 s ».</summary>
    public static string DurationText(TimeSpan d)
    {
        var s = Math.Max(0, (int)Math.Round(d.TotalSeconds));
        if (s < 60) return $"{s} s";
        return s % 60 == 0 ? $"{s / 60} min" : $"{s / 60} min {s % 60} s";
    }

    // ---------- Résultat ----------

    /// <summary>Résultats d'un test : un par composant, dans l'ordre d'affichage.</summary>
    public static IReadOnlyList<ComponentResult> Results(int? wheaCount, TimeSpan duration) =>
        [.. Upcoming.Select(NotYetAvailable), HardwareErrors(wheaCount, duration)];

    public static string Summary(AdvancedRun run)
    {
        var red = run.Results.Count(r => r.Status == DiagStatus.Red);
        var orange = run.Results.Count(r => r.Status == DiagStatus.Orange);
        var verdict = red > 0 ? "Des problèmes ont été trouvés : commence par les points en rouge."
            : orange > 0 ? "Rien de grave, mais quelques points peuvent être améliorés."
            : "Aucun problème trouvé.";
        return run.Completed ? verdict : $"{run.StopReason} Résultat partiel : {verdict}";
    }

    // ---------- Historique : comparaison avant / après ----------

    /// <summary>Dernier test TERMINÉ avant <paramref name="current"/> (un test arrêté ne sert pas de référence).</summary>
    public static AdvancedRun? PreviousCompleted(IReadOnlyList<AdvancedRun> history, AdvancedRun current) =>
        history.Where(r => r.Completed && r.StartedUtc < current.StartedUtc).MaxBy(r => r.StartedUtc);

    /// <summary>
    /// Comparaison d'un composant avec le test précédent, ou null (pas de test précédent, ou composant non mesuré des deux côtés).
    /// Avec un score des deux côtés : écart en pourcentage. Sinon : ancienne valeur si elle a changé.
    /// </summary>
    public static string? Compare(AdvancedRun? previous, ComponentResult current)
    {
        if (previous?.Results.FirstOrDefault(r => r.Component == current.Component) is not { } before) return null;
        if (before.Status == DiagStatus.Info && current.Status == DiagStatus.Info) return null;
        var when = $"Test du {previous.StartedUtc.ToLocalTime():dd/MM à HH:mm}";
        if (before.Score is > 0 && current.Score is > 0)
        {
            var change = (current.Score.Value / before.Score.Value - 1) * 100;
            return Math.Abs(change) < 2
                ? $"{when} : {before.Value} (pareil)"
                : $"{when} : {before.Value} ({(change > 0 ? "+" : "−")}{Math.Abs(change).ToString("0", CultureInfo.InvariantCulture)} %)";
        }
        return before.Value == current.Value && before.Status == current.Status
            ? $"{when} : pareil"
            : $"{when} : {before.Value}";
    }

    /// <summary>Ligne de l'historique : « 06/12/2026 à 10:02 · 5 min · terminé · 0 problème, 1 à vérifier ».</summary>
    public static string HistoryLine(AdvancedRun run)
    {
        var red = run.Results.Count(r => r.Status == DiagStatus.Red);
        var orange = run.Results.Count(r => r.Status == DiagStatus.Orange);
        var state = run.Completed ? "terminé" : "arrêté";
        return $"{run.StartedUtc.ToLocalTime():dd/MM/yyyy à HH:mm} · {DurationText(run.Duration)} · {state} · " +
               $"{red} problème{(red > 1 ? "s" : "")}, {orange} à vérifier";
    }

    /// <summary>Partie « diagnostic avancé » du rapport à copier pour Discord (même présentation que le diagnostic rapide).</summary>
    public static string Report(AdvancedRun run)
    {
        static string Mark(DiagStatus s) => s switch { DiagStatus.Green => "[OK]", DiagStatus.Orange => "[!]", DiagStatus.Red => "[X]", _ => "[i]" };
        var lines = new List<string>
        {
            $"**Diagnostic avancé** — {run.StartedUtc.ToLocalTime():dd/MM/yyyy HH:mm}, {DurationText(run.Duration)}, {(run.Completed ? "terminé" : run.StopReason)}",
            "```",
        };
        foreach (var r in run.Results) lines.Add($"{Mark(r.Status)} {Title(r.Component)} : {r.Value}");
        lines.Add("```");
        return string.Join("\n", lines);
    }
}
