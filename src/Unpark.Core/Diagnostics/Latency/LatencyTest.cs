using System.Globalization;

namespace Unpark.Core.Diagnostics.Latency;

// Test de latence du Diagnostic (v1.6.4) : 30 s au repos, trois parties, une note simple chacune.
// Lecture seule : traces ETW de Windows (aucun pilote noyau), minuteur d'Unpark lui-même, ouvertures de connexion vers des serveurs publics.

public enum LatencyGrade { Excellent, Correct, Review, NotMeasured }

/// <summary>
/// Retard de réveil d'un programme : un minuteur haute précision de 1 ms est armé en boucle pendant la mesure, et on relève de combien
/// le réveil arrive en retard (99e centile et pire cas). Résolution du minuteur de Windows lue en information (Unpark ne la change pas).
/// </summary>
/// <param name="CurrentResolutionMs">Résolution actuelle du minuteur de Windows (NtQueryTimerResolution), en ms.</param>
/// <param name="CoarsestResolutionMs">Résolution par défaut, la plus grossière (souvent 15,6 ms).</param>
public sealed record TimerLatency(int Samples, double P99Ms, double MaxMs, double? CurrentResolutionMs = null, double? CoarsestResolutionMs = null);

/// <summary>Série d'ouvertures de connexion vers un serveur (une par seconde) : moyenne, gigue, pertes.</summary>
public sealed record RegionSeries(string Label, int Sent, int Received, double? AverageMs, double? JitterMs)
{
    public double LossPercent => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
}

/// <summary>Résultat brut du test. Chaque partie peut manquer (null = non mesurée).</summary>
/// <param name="Background">Programmes gênants laissés ouverts (« Continuer quand même ») : résultat moins fiable.</param>
public sealed record LatencyTestResult(LatencyMeasures? Drivers, TimerLatency? Timer, IReadOnlyList<RegionSeries>? Regions, IReadOnlyList<string>? Background = null);

/// <summary>Une partie notée : « Pilotes », « Système », « Connexion ».</summary>
public sealed record LatencyPart(string Title, LatencyGrade Grade, string Value, string Explanation);

/// <summary>Notes et textes du Test de latence (fonctions pures, testées).</summary>
public static class LatencyRules
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(30);

    public const string DriversTitle = "Pilotes (DPC/ISR)";
    /// <summary>Ce que le test mesure, et ce qu'il ne mesure pas (v1.7.0).</summary>
    public const string Scope = "Ce test repère un pilote qui cause des saccades : il ne mesure pas ta latence en jeu.";
    public const string SystemTitle = "Système (réveil des programmes)";
    public const string NetworkTitle = "Connexion (serveurs de jeu)";

    // Seuils (affichés à l'utilisateur).
    public const double DriverExcellentUs = 500, DriverCorrectUs = 1000;
    public const double TimerExcellentMs = 0.5, TimerCorrectMs = 2;
    public const double PingExcellentMs = 30, PingCorrectMs = 60;
    public const double JitterExcellentMs = 5, JitterCorrectMs = 15;
    public const double LossCorrectPercent = 1;

    /// <summary>Texte affiché pendant les 30 s de mesure, avec le compte à rebours.</summary>
    public const string DontTouch = "Ne touche pas au PC pendant 30 secondes";
    public const string BackgroundWarning = "Mesuré avec des programmes en arrière-plan, résultat moins fiable.";

    /// <summary>Serveurs mesurés par la partie « Connexion ».</summary>
    public static IReadOnlyList<string> Regions { get; } = ["Paris", "Francfort", "Londres"];

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static string GradeText(LatencyGrade g) => g switch
    {
        LatencyGrade.Excellent => "Excellente",
        LatencyGrade.Correct => "Correcte",
        LatencyGrade.Review => "À regarder",
        _ => "Non mesurée",
    };

    public static IReadOnlyList<LatencyPart> Grade(LatencyTestResult r)
    {
        var parts = new List<LatencyPart> { Drivers(r.Drivers), Timer(r.Timer), Network(r.Regions) };
        if (r.Background is { Count: > 0 } bg)
            parts = parts.Select(p => p.Grade == LatencyGrade.NotMeasured ? p
                : p with { Explanation = $"{BackgroundWarning} ({string.Join(", ", bg)}) " + p.Explanation }).ToList();
        return parts;
    }

    // ---------- Pilotes ----------

    public static LatencyPart Drivers(LatencyMeasures? m)
    {
        const string thresholds = "Repères : moins de 500 µs = parfait pour jouer ; 500 à 1 000 µs = correct ; au-delà, le son peut grésiller et le jeu avoir des micro-saccades.";
        if (m is null) return new(DriversTitle, LatencyGrade.NotMeasured, "Non mesurée", "La mesure des pilotes n'a pas pu se faire.");
        if (m.Busy)
            return new(DriversTitle, LatencyGrade.NotMeasured, "Non mesurée",
                "Une autre application (LatencyMon, WPR, xperf…) utilise déjà la mesure du noyau de Windows. Ferme-la, puis relance le test.");
        if (m.Error is { } error) return new(DriversTitle, LatencyGrade.NotMeasured, "Non mesurée", $"La mesure n'a pas pu démarrer : {error}");
        if (m.Events == 0 || m.Worst is not { } worst)
            return new(DriversTitle, LatencyGrade.NotMeasured, "Non mesurée", "Windows n'a envoyé aucune mesure. Relance le test.");

        var max = Math.Max(m.MaxDpcUs, m.MaxIsrUs);
        var value = $"{Us(max)} au pire ({worst.Driver})";
        var lost = m.Lost > 0 ? $" {m.Lost} mesure(s) perdue(s) : le résultat peut être un peu sous-estimé." : "";
        var grade = max < DriverExcellentUs ? LatencyGrade.Excellent : max <= DriverCorrectUs ? LatencyGrade.Correct : LatencyGrade.Review;
        var text = grade switch
        {
            LatencyGrade.Excellent => "Les pilotes rendent la main très vite.",
            LatencyGrade.Correct => $"Correct pour jouer. Le plus lent est {worst.Driver}.",
            _ => $"Le pilote {worst.Driver} a bloqué un cœur pendant {Us(worst.MaxUs)} d'un coup. {DriverAdvice(worst.Driver)}",
        };
        return new(DriversTitle, grade, value, $"{text} {thresholds}{lost} {Scope}");
    }

    public static string Us(double us) => us >= 1000 ? (us / 1000).ToString("0.0#", Fr) + " ms" : Math.Round(us).ToString("0", Fr) + " µs";

    private static string Ms(double ms) => ms.ToString(ms < 10 ? "0.0#" : "0", Fr) + " ms";

    /// <summary>Conseil selon le pilote le plus lent.</summary>
    public static string DriverAdvice(string driver)
    {
        var d = driver.ToLowerInvariant();
        bool Any(params string[] names) => names.Any(n => d.StartsWith(n, StringComparison.Ordinal));
        if (Any("nvlddmkm")) return "C'est le pilote de la carte graphique NVIDIA : installe la dernière version (installation propre).";
        if (Any("amdkmdag", "atikmdag", "amdkmpfd")) return "C'est le pilote de la carte graphique AMD : installe la dernière version d'AMD Software.";
        if (Any("igdkmd", "igdkmdn", "igdkmdnd")) return "C'est le pilote graphique Intel : installe la dernière version depuis le site d'Intel.";
        if (Any("dxgkrnl")) return "C'est la couche graphique de Windows : mets à jour le pilote de la carte graphique.";
        if (Any("ndis", "tcpip", "netwtw", "netwaw", "rt640", "rtwlan", "rtux", "e1d", "e2f", "killer", "athw", "mrvl", "bcmwl"))
            return "C'est le réseau (Wi-Fi ou Ethernet) : mets à jour le pilote de la carte réseau depuis le site de la carte mère ou du fabricant, et joue en câble si possible.";
        if (Any("storport", "stornvme", "storahci", "iastor", "nvme", "amdsata", "amdxata", "rcraid"))
            return "C'est le stockage : mets à jour le pilote du contrôleur (chipset) et le firmware du SSD.";
        if (Any("acpi", "intelppm", "amdppm", "processr"))
            return "C'est la gestion d'énergie (ACPI) : mets à jour le BIOS et le pilote chipset ; si ça continue, désactive les économies d'énergie de la carte mère dans le BIOS.";
        if (Any("usbxhci", "usbport", "usbhub", "ucx01000", "hidusb", "hidclass"))
            return "C'est l'USB : débranche un à un les périphériques USB (casque, hub, manette…) pour trouver le coupable, et mets à jour le pilote chipset.";
        if (Any("hdaudbus", "portcls", "ksthunk", "rtkvhd", "nvhda", "atihdw"))
            return "C'est l'audio : mets à jour le pilote audio (Realtek sur le site de la carte mère), ou essaie un autre périphérique audio.";
        if (Any("wdf01000"))
            return "C'est la base commune des pilotes de Windows (Wdf01000.sys) : le vrai coupable est un pilote qui s'en sert. Mets à jour le pilote chipset et ceux des périphériques USB.";
        if (Any("ntoskrnl", "hal.dll"))
            return "C'est le noyau de Windows lui-même : souvent une conséquence de la gestion d'énergie. Mets à jour le BIOS et le pilote chipset.";
        if (d == "pilote non identifié")
            return "Windows n'a pas donné le nom du pilote : mets à jour en priorité les pilotes de la carte graphique, du réseau et du chipset.";
        return "Mets à jour le pilote de ce périphérique depuis le site de son fabricant (ou de la carte mère).";
    }

    // ---------- Système ----------

    public static LatencyPart Timer(TimerLatency? t)
    {
        const string thresholds = "Repères : retard de réveil sous 0,5 ms (99 % des fois) = excellent ; jusqu'à 2 ms = correct ; au-delà, le PC répond en retard par moments.";
        if (t is null || t.Samples < 100) return new(SystemTitle, LatencyGrade.NotMeasured, "Non mesurée", "La mesure du minuteur n'a pas pu se faire.");
        var grade = t.P99Ms < TimerExcellentMs ? LatencyGrade.Excellent : t.P99Ms <= TimerCorrectMs ? LatencyGrade.Correct : LatencyGrade.Review;
        var resolution = t.CurrentResolutionMs is { } cur ? $" · minuteur de Windows à {Ms(cur)}" : "";
        var value = $"réveil en retard de {Ms(t.P99Ms)} (99 %), {Ms(t.MaxMs)} au pire{resolution}";
        var text = grade switch
        {
            LatencyGrade.Excellent => "Windows réveille les programmes à l'heure.",
            LatencyGrade.Correct => "Windows réveille les programmes avec un petit retard, sans effet notable en jeu.",
            _ => "Windows réveille les programmes en retard par moments : souvent un programme en fond, la gestion d'énergie ou un pilote (voir la partie Pilotes).",
        };
        var info = t.CurrentResolutionMs is { } c && t.CoarsestResolutionMs is { } coarse && c < coarse - 0.5
            ? $" La résolution du minuteur ({Ms(c)}) a été demandée par un programme ouvert (jeu, navigateur, lecteur) : c'est normal, Unpark n'y touche pas."
            : "";
        return new(SystemTitle, grade, value, $"{text} {thresholds}{info}");
    }

    // ---------- Connexion ----------

    public static LatencyPart Network(IReadOnlyList<RegionSeries>? regions)
    {
        const string thresholds = "Repères : ping sous 30 ms, gigue sous 5 ms et aucune perte = excellent ; jusqu'à 60 ms, 15 ms et 1 % = correct.";
        var measured = regions?.Where(r => r.Received > 0 && r.AverageMs is not null).ToList() ?? [];
        if (regions is null || regions.Count == 0)
            return new(NetworkTitle, LatencyGrade.NotMeasured, "Non mesurée", "La mesure de la connexion n'a pas pu se faire.");
        if (measured.Count == 0)
            return new(NetworkTitle, LatencyGrade.Review, "Aucune réponse",
                "Aucun serveur de jeu n'a répondu : pas de connexion Internet, ou un pare-feu bloque les connexions.");

        var best = measured.MinBy(r => r.AverageMs)!;
        var ping = best.AverageMs!.Value;
        var jitter = best.JitterMs ?? 0;
        var loss = best.LossPercent;
        LatencyGrade G(double v, double ok, double fair) => v < ok ? LatencyGrade.Excellent : v <= fair ? LatencyGrade.Correct : LatencyGrade.Review;
        var lossGrade = loss == 0 ? LatencyGrade.Excellent : loss <= LossCorrectPercent ? LatencyGrade.Correct : LatencyGrade.Review;
        var grade = new[] { G(ping, PingExcellentMs, PingCorrectMs), G(jitter, JitterExcellentMs, JitterCorrectMs), lossGrade }.Max();

        // Chaque serveur avec sa gigue et ses pertes (la note se fait sur le meilleur).
        var value = string.Join(" · ", measured.Select(r =>
            $"{r.Label} {Ms(r.AverageMs!.Value)} (gigue {Ms(r.JitterMs ?? 0)}, pertes {r.LossPercent.ToString("0.#", Fr)} %)"));
        var silent = (regions ?? []).Where(r => r.AverageMs is null).Select(r => $"{r.Label} sans réponse").ToList();
        if (silent.Count > 0) value += " · " + string.Join(" · ", silent);
        var text = grade switch
        {
            LatencyGrade.Excellent => $"Connexion rapide et stable vers {best.Label}.",
            LatencyGrade.Correct => $"Connexion correcte vers {best.Label}.",
            _ => loss > LossCorrectPercent
                ? "Des connexions se perdent : téléportations et coupures en jeu. Essaie en câble Ethernet ; si ça continue, contacte ton fournisseur."
                : jitter > JitterCorrectMs
                    ? "Le temps de réponse varie beaucoup : souvent le Wi-Fi ou un téléchargement en cours."
                    : "Temps de réponse élevé vers les serveurs européens : vérifie qu'aucun téléchargement ne tourne, et préfère un câble au Wi-Fi.",
        };
        return new(NetworkTitle, grade, value,
            $"{text} {thresholds} Mesure : une ouverture de connexion par seconde pendant 30 s (les serveurs de jeu ne répondent pas au ping classique).");
    }

    /// <summary>Moyenne et gigue (écart moyen entre deux mesures consécutives) d'une série de temps en ms.</summary>
    public static (double? Average, double? Jitter) Stats(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0) return (null, null);
        var jitter = samples.Count < 2 ? 0 : samples.Zip(samples.Skip(1), (a, b) => Math.Abs(b - a)).Average();
        return (samples.Average(), jitter);
    }

    /// <summary>99e centile et pire cas d'une série de retards (ms).</summary>
    public static (double P99, double Max) Percentiles(IReadOnlyList<double> lateMs)
    {
        if (lateMs.Count == 0) return (0, 0);
        var sorted = lateMs.Order().ToArray();
        var index = (int)Math.Ceiling(0.99 * sorted.Length) - 1;
        return (sorted[Math.Clamp(index, 0, sorted.Length - 1)], sorted[^1]);
    }
}
