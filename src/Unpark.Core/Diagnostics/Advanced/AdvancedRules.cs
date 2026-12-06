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
        "Le diagnostic avancé fait tout le diagnostic rapide, puis charge le processeur (environ 1 minute) et la RAM (environ 1 minute), " +
        "avec des calculs vérifiés, et surveille les erreurs matérielles signalées par Windows (WHEA). Ton PC peut ralentir et ses ventilateurs " +
        "tourner plus fort : c'est normal. Les tests de la carte graphique et du SSD arriveront dans les prochaines pré-versions.\n\n" +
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

    /// <summary>Composants testés sous charge, dans l'ordre d'affichage (avant les erreurs WHEA).</summary>
    public static IReadOnlyList<AdvancedComponent> LoadComponents { get; } =
        [AdvancedComponent.Processor, AdvancedComponent.Memory, AdvancedComponent.Graphics, AdvancedComponent.Storage];

    public static ComponentResult NotYetAvailable(AdvancedComponent c) =>
        new(c, DiagStatus.Info, "Bientôt", "Ce test sous charge arrive dans une prochaine pré-version d'Unpark.");

    /// <summary>Étape prévue mais pas faite : test arrêté avant ou pendant.</summary>
    public static ComponentResult NotTested(AdvancedComponent c) =>
        new(c, DiagStatus.Info, "Non testé", "Le test a été arrêté avant la fin de cette étape : relance le diagnostic avancé pour la mesurer.");

    public static ComponentResult Failed(AdvancedComponent c, string message) =>
        new(c, DiagStatus.Info, "Test impossible", $"Ce test n'a pas pu se faire ({message}). Relance le diagnostic avancé ; si ça se reproduit, envoie le journal d'Unpark sur Discord.");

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

    /// <summary>
    /// Résultats d'un test : un par composant, dans l'ordre d'affichage. Composant mesuré : son résultat ; étape prévue mais pas faite
    /// (<paramref name="planned"/>) : « Non testé » ; pas encore d'étape : « Bientôt ».
    /// </summary>
    public static IReadOnlyList<ComponentResult> Results(IReadOnlyDictionary<AdvancedComponent, ComponentResult> measured,
        IReadOnlyCollection<AdvancedComponent> planned, int? wheaCount, TimeSpan duration) =>
        [.. LoadComponents.Select(c => measured.TryGetValue(c, out var r) ? r : planned.Contains(c) ? NotTested(c) : NotYetAvailable(c)),
         HardwareErrors(wheaCount, duration)];

    public static IReadOnlyList<ComponentResult> Results(int? wheaCount, TimeSpan duration) =>
        Results(new Dictionary<AdvancedComponent, ComponentResult>(), [], wheaCount, duration);

    // ---------- Processeur ----------

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static string Ghz(double mhz) => (mhz / 1000).ToString("0.0", Fr) + " GHz";
    private static string Points(double score) => Math.Round(score).ToString("N0", Fr);
    private static DiagStatus Worst(DiagStatus a, DiagStatus b) => Rank(a) >= Rank(b) ? a : b;
    private static int Rank(DiagStatus s) => s switch { DiagStatus.Red => 3, DiagStatus.Orange => 2, DiagStatus.Green => 1, _ => 0 };

    /// <summary>Bridage signalé par Windows : « % Performance Limit » moyen sous ce seuil.</summary>
    public const double LimitFrom = 90;

    /// <summary>
    /// Verdict du processeur : erreurs de calcul (rouge), fréquence tous cœurs comparée à la fréquence de base (seuils 90 % / 75 %),
    /// bridage signalé par Windows (orange au moins). La comparaison au boost prévu par la fiche technique viendra avec la table de référence.
    /// </summary>
    public static ComponentResult Processor(CpuMeasures m)
    {
        var errors = m.Single.Errors + m.Multi.Errors;
        var status = DiagStatus.Green;
        var parts = new List<string>();
        if (errors > 0)
        {
            status = DiagStatus.Red;
            parts.Add($"{errors} erreur{(errors > 1 ? "s" : "")} de calcul pendant la charge : le processeur est instable. Causes fréquentes : overclock ou undervolt " +
                      "(Curve Optimizer, offset de tension) trop poussé, refroidissement insuffisant ou alimentation. Remets les réglages d'usine du processeur " +
                      "dans le BIOS et relance le test.");
        }
        else
        {
            parts.Add($"Aucune erreur de calcul ({Points(m.Single.Units + m.Multi.Units)} calculs vérifiés).");
        }

        if (m.BaseMhz is > 0 && m.MultiMhz is > 0)
        {
            var ratio = m.MultiMhz.Value / m.BaseMhz.Value;
            var single = m.SingleMhz is > 0 ? $"{Ghz(m.SingleMhz.Value)} sur 1 cœur, " : "";
            parts.Add($"Fréquence sous charge : {single}{Ghz(m.MultiMhz.Value)} sur tous les cœurs (base {Ghz(m.BaseMhz.Value)}).");
            var freq = RatioStatus(ratio);
            if (freq != DiagStatus.Green)
                parts.Add($"Sous charge, ton processeur n'atteint que {Math.Round(ratio * 100)} % de sa fréquence de base : chauffe, limite de puissance, " +
                          "mode d'alimentation économique (portable : branche-le et choisis « Meilleures performances ») ou réglage du BIOS possible.");
            status = Worst(status, freq);
        }
        else
        {
            parts.Add("Fréquence non disponible : les compteurs de Windows n'ont pas pu être lus.");
        }

        var limited = m.PerformanceLimit is < LimitFrom;
        var firmware = m.FirmwareThrottling is > 0;
        if (limited || firmware)
        {
            status = Worst(status, DiagStatus.Orange);
            var why = limited ? $"Windows indique que le processeur était bridé pendant la charge (limite moyenne {Math.Round(m.PerformanceLimit!.Value)} %)" :
                "Windows indique que le microprogramme a limité la vitesse du processeur pendant la charge";
            parts.Add($"{why} : souvent la chauffe (pâte thermique, ventilateur, poussière) ou une limite de puissance.");
        }

        return new(AdvancedComponent.Processor, status, $"1 cœur : {Points(m.Single.Score)} pts · tous les cœurs : {Points(m.Multi.Score)} pts",
            string.Join(" ", parts), m.Multi.Score);
    }

    // ---------- RAM ----------

    /// <summary>
    /// Part du maximum théorique qu'une lecture vectorielle sur tous les cœurs atteint sur un PC en bonne santé (environ 80 à 90 %) :
    /// c'est le débit « prévu », auquel on applique les seuils 90 % / 75 %.
    /// </summary>
    public const double ReadEfficiency = 0.80;

    /// <summary>Ryzen avec DDR5 : la lecture d'un seul bloc de cœurs (CCD) est limitée par l'Infinity Fabric, vers 60 Go/s, quelle que soit la RAM.</summary>
    public const double AmdDdr5FabricGBps = 60;

    /// <summary>Débit de lecture prévu (Go/s) et texte du maximum théorique, ou null si la RAM est inconnue ou soudée (LPDDR : canaux non lisibles).</summary>
    public static (double Expected, string Theory)? ExpectedReadGBps(RamData? ram, string? cpuManufacturer)
    {
        var modules = ram?.Modules.Where(x => x.CapacityBytes > 0).ToList() ?? [];
        if (modules.Count == 0) return null;
        var type = modules[0].SmbiosType;
        if (type is 29 or 30 or 35) return null; // LPDDR3, LPDDR4, LPDDR5 : soudée, nombre de canaux inconnu
        var mts = modules.Max(x => x.ConfiguredMts > 0 ? x.ConfiguredMts : x.RatedMts);
        if (mts <= 0) return null;
        var channels = modules.Count >= 2 ? 2 : 1;
        var theory = channels * mts * 8 / 1000.0;
        var expected = theory * ReadEfficiency;
        if (type == 34 && (cpuManufacturer?.Contains("AMD", StringComparison.OrdinalIgnoreCase) == true))
            expected = Math.Min(expected, AmdDdr5FabricGBps);
        return (expected, $"maximum théorique {theory.ToString("0.0", Fr)} Go/s : {channels} {(channels > 1 ? "canaux" : "canal")} à {mts} MT/s");
    }

    public static ComponentResult Memory(MemoryMeasures m, RamData? ram, string? cpuManufacturer)
    {
        var status = DiagStatus.Green;
        var parts = new List<string>();
        var modules = ram?.Modules.Count(x => x.CapacityBytes > 0) ?? 0;

        if (m.Errors > 0)
        {
            status = DiagStatus.Red;
            parts.Add($"{m.Errors} erreur{(m.Errors > 1 ? "s" : "")} dans la mémoire testée : barrette défectueuse ou profil XMP / EXPO instable. " +
                      "Désactive XMP / EXPO dans le BIOS et relance le test ; si les erreurs restent, lance le Diagnostic de mémoire Windows " +
                      "(Démarrer → « mdsched »), qui teste toute la RAM au redémarrage.");
        }
        else if (m.TestedBytes > 0)
        {
            parts.Add($"Aucune erreur sur {Gb(m.TestedBytes)} de mémoire libre testés ({m.Passes} passe{(m.Passes > 1 ? "s" : "")}). " +
                      "Seule la mémoire libre est testée : pour toute la RAM, utilise le Diagnostic de mémoire Windows.");
        }
        else
        {
            parts.Add("Test de la mémoire libre impossible : pas assez de mémoire libre. Ferme des programmes et relance.");
        }

        if (m.ReadGBps is > 0)
        {
            var read = m.ReadGBps.Value;
            if (ExpectedReadGBps(ram, cpuManufacturer) is var (expected, theory))
            {
                var ratio = read / expected;
                var bw = RatioStatus(ratio);
                parts.Add($"Débit de lecture : {read.ToString("0.0", Fr)} Go/s pour {expected.ToString("0", Fr)} Go/s prévus ({Math.Round(ratio * 100)} % ; {theory}).");
                if (bw != DiagStatus.Green)
                    parts.Add(modules >= 2 && ratio < OrangeFrom
                        ? $"C'est à peu près le débit d'un seul canal alors que tu as {modules} barrettes : vérifie qu'elles sont dans les emplacements conseillés " +
                          "par le manuel de la carte mère (souvent A2 et B2), et que le profil XMP / EXPO est activé."
                        : "Débit plus bas que prévu : profil XMP / EXPO désactivé, programmes en arrière-plan pendant le test, ou mode d'alimentation économique.");
                status = Worst(status, bw);
            }
            else
            {
                parts.Add($"Débit de lecture : {read.ToString("0.0", Fr)} Go/s (RAM soudée ou non reconnue : pas de comparaison).");
            }
            if (modules == 1) parts.Add("Une seule barrette : simple canal (voir la ligne « Double canal » du diagnostic rapide).");
        }
        if (m.LatencyNs is > 0) parts.Add($"Latence ≈ {Math.Round(m.LatencyNs.Value)} ns (indicatif).");

        var value = string.Join(" · ", new[]
        {
            m.ReadGBps is > 0 ? $"{m.ReadGBps.Value.ToString("0.0", Fr)} Go/s" : null,
            m.LatencyNs is > 0 ? $"{Math.Round(m.LatencyNs.Value)} ns" : null,
            m.TestedBytes > 0 ? $"{Gb(m.TestedBytes)} testés, {m.Errors} erreur{(m.Errors > 1 ? "s" : "")}" : null,
        }.Where(x => x is not null));
        return new(AdvancedComponent.Memory, status, value.Length > 0 ? value : "Non mesuré", string.Join(" ", parts), m.ReadGBps);
    }

    private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.#", Fr) + " Go";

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
