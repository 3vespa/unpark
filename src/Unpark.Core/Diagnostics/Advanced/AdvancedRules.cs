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
        "Le diagnostic avancé fait tout le diagnostic rapide, puis charge le processeur (environ 1 minute), la RAM (environ 1 minute) " +
        "et la carte graphique (environ 1 minute), avec des calculs vérifiés, mesure la vitesse du SSD de Windows (environ 30 secondes, " +
        "avec un fichier temporaire de 1 Go écrit, relu puis supprimé) et surveille les erreurs matérielles signalées par Windows (WHEA). " +
        "Ton PC peut ralentir et ses ventilateurs tourner plus fort : c'est normal. " +
        "Pendant le test de la carte graphique, ton écran peut ralentir, c'est normal. " +
        "Le test s'arrête tout seul si la carte graphique devient trop chaude. " +
        "Pour avoir la température exacte du processeur, lance HWiNFO avec « Shared Memory Support » activé avant le test (facultatif).\n\n" +
        "Tu peux tout arrêter à tout moment avec le bouton « Arrêter ». Rien n'est modifié sur ton PC et aucune donnée n'est envoyée sans ton accord.";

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
    public static string StoppedGpuHot(int temperature, int limit) =>
        $"Arrêté : la carte graphique a atteint {temperature} °C (limite de sécurité : {limit} °C). Vérifie ses ventilateurs et l'aération du boîtier.";

    /// <summary>Température de la carte graphique qui arrête tout : 5 °C sous le seuil où elle commence à se ralentir, sinon 90 °C.</summary>
    public static int GpuTemperatureLimit(int? slowdownC) => slowdownC is > 60 and < 120 ? slowdownC.Value - 5 : 90;

    /// <summary>Raison d'arrêter si la carte graphique est trop chaude, sinon null.</summary>
    public static string? GpuTooHot(int? temperatureC, int limit) =>
        temperatureC is { } t && t >= limit ? StoppedGpuHot(t, limit) : null;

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
        AdvancedComponent.Latency => "Latence des pilotes (DPC/ISR)",
        _ => c.ToString(),
    };

    /// <summary>Composants testés sous charge, dans l'ordre d'affichage (avant les erreurs WHEA).</summary>
    public static IReadOnlyList<AdvancedComponent> LoadComponents { get; } =
        [AdvancedComponent.Processor, AdvancedComponent.Memory, AdvancedComponent.Graphics, AdvancedComponent.Storage, AdvancedComponent.Latency];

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
    public static ComponentResult HardwareErrors(int? count, TimeSpan duration, XmpState xmp = XmpState.Unknown)
    {
        var settings = xmp is XmpState.Inactive or XmpState.PlatformLimited ? "(overclock ou undervolt trop poussé)" : "(overclock, undervolt ou profil XMP / EXPO trop poussé)";
        var during = $"pendant les {DurationText(duration)} du test";
        return count switch
        {
            null => new(AdvancedComponent.HardwareErrors, DiagStatus.Info, "Non disponible",
                "Le journal des erreurs de Windows n'a pas pu être lu. Relance le test ; si ça se reproduit, envoie le journal d'Unpark sur Discord."),
            0 => new(AdvancedComponent.HardwareErrors, DiagStatus.Green, "Aucune",
                $"Aucune erreur matérielle signalée par Windows {during}.", 0),
            _ => new(AdvancedComponent.HardwareErrors, DiagStatus.Red, $"{count} erreur{(count > 1 ? "s" : "")}",
                $"Windows a signalé {count} erreur{(count > 1 ? "s" : "")} matérielle{(count > 1 ? "s" : "")} {during} : processeur, RAM ou carte graphique instable " +
                $"{settings} ou surchauffe. Remets les réglages d'usine dans le BIOS et relance le test ; " +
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
        IReadOnlyCollection<AdvancedComponent> planned, int? wheaCount, TimeSpan duration, XmpState xmp = XmpState.Unknown) =>
        [.. LoadComponents.Select(c => measured.TryGetValue(c, out var r) ? r : planned.Contains(c) ? NotTested(c) : NotYetAvailable(c)),
         HardwareErrors(wheaCount, duration, xmp)];

    public static IReadOnlyList<ComponentResult> Results(int? wheaCount, TimeSpan duration) =>
        Results(new Dictionary<AdvancedComponent, ComponentResult>(), [], wheaCount, duration);

    // ---------- Latence DPC/ISR ----------

    /// <summary>Pire durée d'une routine de pilote : orange à partir de ce seuil (µs), rouge à partir de <see cref="LatencyRedUs"/>.</summary>
    public const double LatencyOrangeUs = 1000;
    public const double LatencyRedUs = 4000;

    /// <summary>
    /// Verdict de la latence des pilotes : pire durée d'une routine DPC ou ISR pendant 30 s au repos, et le pilote qui la cause.
    /// Une routine longue bloque un cœur en priorité haute : son qui grésille, micro-saccades, entrées en retard.
    /// </summary>
    public static ComponentResult Latency(LatencyMeasures m)
    {
        const AdvancedComponent c = AdvancedComponent.Latency;
        if (m.Busy)
            return new(c, DiagStatus.Info, "Non mesurée",
                "Une autre application (LatencyMon, WPR, xperf…) utilise déjà la mesure du noyau de Windows. Ferme-la, puis relance le diagnostic avancé.");
        if (m.Events == 0 || m.Worst is not { } worst)
            return new(c, DiagStatus.Info, "Non mesurée", "Windows n'a envoyé aucune mesure. Relance le diagnostic avancé.");
        var max = Math.Max(m.MaxDpcUs, m.MaxIsrUs);
        var value = $"{Us(max)} au pire ({worst.Driver})";
        var top = string.Join(", ", m.Drivers.Take(3).Select(d => $"{d.Driver} {Us(d.MaxUs)}{(d.Isr ? " (ISR)" : "")}"));
        var lost = m.Lost > 0 ? $" {m.Lost} mesure(s) perdue(s) : le résultat peut être un peu sous-estimé." : "";
        if (max < LatencyOrangeUs)
            return new(c, DiagStatus.Green, value,
                $"Les pilotes rendent la main vite : aucune routine n'a dépassé {Us(LatencyOrangeUs)} en {m.Seconds:0} s. Les plus longues : {top}.{lost}");
        var status = max >= LatencyRedUs ? DiagStatus.Red : DiagStatus.Orange;
        return new(c, status, value,
            $"Le pilote {worst.Driver} a bloqué un cœur pendant {Us(worst.MaxUs)} d'un coup. Au-delà de {Us(LatencyOrangeUs)}, le son peut grésiller " +
            $"et le jeu avoir des micro-saccades. {DriverAdvice(worst.Driver)} Les plus longues : {top}.{lost}");
    }

    private static string Us(double us) => us >= 1000 ? (us / 1000).ToString("0.0#", Fr) + " ms" : Math.Round(us).ToString("0", Fr) + " µs";

    /// <summary>Conseil selon le pilote le plus lent.</summary>
    public static string DriverAdvice(string driver)
    {
        var d = driver.ToLowerInvariant();
        bool Any(params string[] names) => names.Any(n => d.StartsWith(n, StringComparison.Ordinal));
        if (Any("nvlddmkm")) return "C'est le pilote de la carte graphique NVIDIA : installe la dernière version (installation propre).";
        if (Any("amdkmdag", "atikmdag", "amdkmpfd")) return "C'est le pilote de la carte graphique AMD : installe la dernière version d'AMD Software.";
        if (Any("igdkmd", "igdkmdn", "igdkmdnd")) return "C'est le pilote graphique Intel : installe la dernière version depuis le site d'Intel.";
        if (Any("dxgkrnl")) return "C'est la couche graphique de Windows : mets à jour le pilote de la carte graphique.";
        if (Any("ndis", "tcpip", "netwtw", "netwaw", "rt640", "rtwlan", "rtux", "e1d", "e2f", "killer", "athw", "mrvl", "bcmwl", "rtkvhd"))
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

        var (tempText, tempStatus) = CpuTemperatureText(m.Temperature, m.CpuName);
        parts.Add(tempText);
        status = Worst(status, tempStatus);
        var degrees = m.Temperature is { Exact: true } t ? $" · {Math.Round(t.Celsius)} °C" : "";
        return new(AdvancedComponent.Processor, status, $"1 cœur : {Points(m.Single.Score)} pts · tous les cœurs : {Points(m.Multi.Score)} pts{degrees}",
            string.Join(" ", parts), m.Multi.Score, CpuMethod);
    }

    public const string HwinfoHint =
        "Pour la température exacte du processeur, lance HWiNFO (gratuit, hwinfo.com) en mode « Sensors-only », active « Shared Memory Support » " +
        "dans ses paramètres, puis relance le test : Unpark lira ses capteurs (rien n'est installé par Unpark).";

    /// <summary>
    /// Ligne « température » du processeur et sa couleur : orange seulement avec une température EXACTE (HWiNFO) à 5 °C ou moins de la limite,
    /// sauf pour les processeurs conçus pour l'atteindre (expliqué). Zone ACPI : indicatif, jamais orange.
    /// </summary>
    public static (string Text, DiagStatus Status) CpuTemperatureText(CpuTemperature? t, string? cpuName)
    {
        if (t is null) return ($"Température du processeur non disponible : Windows ne la donne pas sans outil. {HwinfoHint}", DiagStatus.Green);
        var c = Math.Round(t.Celsius);
        if (!t.Exact)
            return ($"Température approximative : {c} °C au maximum ({t.Source} : souvent la carte mère, pas le processeur lui-même). {HwinfoHint}", DiagStatus.Green);
        var (limit, reaches) = CpuReference.TemperatureLimit(cpuName);
        var text = $"Température : {c} °C au maximum pendant la charge ({t.Source} ; limite du processeur : {limit} °C).";
        if (c < limit - 5) return (text, DiagStatus.Green);
        if (reaches)
            return (text + " C'est normal pour ce processeur : il accélère jusqu'à sa limite de température. S'il était bridé, c'est indiqué plus haut.", DiagStatus.Green);
        return (text + " C'est chaud : dépoussière le ventirad et le boîtier, vérifie qu'il est bien fixé et que ses ventilateurs tournent, " +
                "et change la pâte thermique si elle a plus de 3 ans.", DiagStatus.Orange);
    }

    /// <summary>Arrêt de sécurité : processeur à 5 °C ou plus AU-DESSUS de sa limite (ne devrait jamais arriver : il se bride avant). HWiNFO seulement.</summary>
    public static string? CpuTooHot(CpuTemperature? t, string? cpuName)
    {
        if (t is not { Exact: true }) return null;
        var (limit, _) = CpuReference.TemperatureLimit(cpuName);
        return t.Celsius >= limit + 5
            ? $"Arrêté : le processeur a atteint {Math.Round(t.Celsius)} °C (limite : {limit} °C). Vérifie son ventirad avant de relancer le test."
            : null;
    }

    // ---------- Carte graphique ----------

    /// <summary>Utilisation moyenne sous laquelle on signale que la charge n'a pas occupé la carte.</summary>
    public const double BusyFrom = 70;

    /// <summary>
    /// Verdict de la carte graphique : erreurs de calcul (rouge), fréquence atteinte comparée au boost prévu (seuils 90 % / 75 %),
    /// ralentissement matériel (rouge : alimentation ou surchauffe), bridage par la chauffe (orange). La limite de puissance atteinte
    /// sous charge maximale est normale (GPU Boost) : seulement expliquée.
    /// </summary>
    public static ComponentResult Graphics(GpuMeasures m)
    {
        var status = DiagStatus.Green;
        var parts = new List<string>();
        if (m.Errors > 0)
        {
            status = DiagStatus.Red;
            parts.Add($"{Points(m.Errors)} erreur{(m.Errors > 1 ? "s" : "")} de calcul sur la carte graphique : elle est instable. Causes fréquentes : overclock " +
                      "(MSI Afterburner…) trop poussé, mémoire vidéo instable, chauffe ou alimentation. Remets les fréquences d'usine et relance le test.");
        }
        else
        {
            parts.Add($"Aucune erreur de calcul ({Points(m.Dispatches)} lancements vérifiés sur {m.Adapter}).");
        }

        if (!m.Sensors)
        {
            parts.Add("Fréquence et température non disponibles pour cette carte : les capteurs AMD et Intel arriveront dans une prochaine version.");
        }
        else
        {
            if (m.ClockMhz is > 0 && m.RatedBoostMhz is > 0)
            {
                var ratio = m.ClockMhz.Value / m.RatedBoostMhz.Value;
                parts.Add($"Fréquence sous charge : {Points(m.ClockMhz.Value)} MHz pour {Points(m.RatedBoostMhz.Value)} MHz prévus ({Math.Round(ratio * 100)} %).");
                var freq = RatioStatus(ratio);
                if (freq != DiagStatus.Green)
                    parts.Add($"Ta carte graphique n'atteint que {Math.Round(ratio * 100)} % de sa fréquence prévue : pilote, alimentation ou chauffe possible.");
                status = Worst(status, freq);
            }
            else if (m.ClockMhz is > 0)
            {
                var max = m.CardMaxMhz is > 0 ? $" (maximum de la carte : {Points(m.CardMaxMhz.Value)} MHz)" : "";
                parts.Add($"Fréquence sous charge : {Points(m.ClockMhz.Value)} MHz{max} ; fréquence prévue inconnue pour ce modèle, pas de comparaison.");
            }
            if (m.MaxTemperatureC is { } t) parts.Add($"Température maximale : {t} °C.");
            if (m.UtilizationPercent is < BusyFrom)
                parts.Add($"La charge n'a occupé la carte qu'à {Math.Round(m.UtilizationPercent.Value)} % en moyenne : un programme a peut-être gêné le test.");

            var r = m.ThrottleReasons;
            if ((r & (NvmlGpuBits.HwSlowdown | NvmlGpuBits.HwPowerBrake)) != 0)
            {
                status = Worst(status, DiagStatus.Red);
                parts.Add("La carte s'est ralentie d'elle-même (ralentissement matériel) : alimentation insuffisante, câble d'alimentation PCIe mal branché ou surchauffe.");
            }
            else if ((r & (NvmlGpuBits.SwThermal | NvmlGpuBits.HwThermal)) != 0)
            {
                status = Worst(status, DiagStatus.Orange);
                parts.Add("La carte a été bridée par la chauffe : nettoie ses ventilateurs et vérifie l'aération du boîtier.");
            }
            if ((r & NvmlGpuBits.SwPowerCap) != 0)
                parts.Add("Limite de puissance atteinte : c'est normal sous une charge maximale.");
        }

        var value = string.Join(" · ", new[]
        {
            $"{Points(m.Score)} pts",
            m.ClockMhz is > 0 ? $"{Points(m.ClockMhz.Value)} MHz" : null,
            m.MaxTemperatureC is { } temp ? $"{temp} °C" : null,
        }.Where(x => x is not null));
        return new(AdvancedComponent.Graphics, status, value, string.Join(" ", parts), m.Score, GpuMethod);
    }

    // ---------- RAM ----------

    /// <summary>
    /// Débit « prévu » selon la génération de la plateforme (fabricant du processeur + type de RAM), en part du maximum théorique,
    /// avec un plafond éventuel. Les seuils 90 % / 75 % s'appliquent à ce débit prévu.
    /// Pourquoi par génération : les Ryzen lisent la RAM à travers l'Infinity Fabric (un bloc de cœurs ne dépasse pas ce que le Fabric transporte),
    /// les Intel par leur anneau ; la DDR5 a plus de latence. Notre test (lecture vectorielle C#, sans grandes pages) atteint environ 75 à 80 %
    /// de ce qu'atteint AIDA64.
    /// Calibrage : Ryzen + DDR4 mesuré sur un vrai PC (Ryzen 5 5500, DDR4-3600 double canal, XMP actif : 38,4 Go/s, soit 67 % du théorique) ;
    /// les autres sont estimés à partir des écarts habituels entre plateformes et seront ajustés avec les rapports reçus.
    /// Un PC sain doit être vert ; deux barrettes sur un seul canal (moitié du débit) doivent rester rouges.
    /// </summary>
    public static (double Efficiency, double? CapGBps, string Platform) ReadProfile(string? cpuManufacturer, int smbiosType)
    {
        var amd = cpuManufacturer?.Contains("AMD", StringComparison.OrdinalIgnoreCase) == true;
        var intel = cpuManufacturer?.Contains("Intel", StringComparison.OrdinalIgnoreCase) == true;
        return (amd, intel, smbiosType) switch
        {
            (true, _, 26) => (0.62, null, "Ryzen avec DDR4"),
            // Ryzen 7000 / 9000 : un bloc de cœurs lit au plus ~62 Go/s avec AIDA64 (Fabric), soit ~45 Go/s avec ce test, quelle que soit la DDR5.
            (true, _, 34) => (0.62, 45, "Ryzen avec DDR5"),
            (_, true, 26) => (0.68, null, "Intel avec DDR4"),
            (_, true, 34) => (0.62, null, "Intel avec DDR5"),
            _ => (0.60, null, "plateforme non reconnue"),
        };
    }

    /// <summary>Débit de lecture prévu (Go/s) et texte d'explication, ou null si la RAM est inconnue ou soudée (LPDDR : canaux non lisibles).</summary>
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
        var (efficiency, cap, platform) = ReadProfile(cpuManufacturer, type);
        var expected = theory * efficiency;
        if (cap is { } c) expected = Math.Min(expected, c);
        return (expected, $"repère pour un {platform}, maximum théorique {theory.ToString("0.0", Fr)} Go/s : {channels} {(channels > 1 ? "canaux" : "canal")} à {mts} MT/s");
    }

    public static ComponentResult Memory(MemoryMeasures m, RamData? ram, string? cpuManufacturer, BoardData? board = null)
    {
        var status = DiagStatus.Green;
        var parts = new List<string>();
        var modules = ram?.Modules.Count(x => x.CapacityBytes > 0) ?? 0;
        // Ne jamais conseiller d'activer un XMP que le diagnostic voit déjà actif (ni de désactiver un XMP inactif).
        var xmp = DiagnosticAnalyzer.Xmp(ram?.Modules, board);

        if (m.Errors > 0)
        {
            status = DiagStatus.Red;
            var first = xmp is XmpState.Inactive or XmpState.PlatformLimited
                ? "barrette défectueuse ou mal enfoncée. Éteins le PC, renfonce les barrettes et relance le test"
                : "barrette défectueuse ou profil XMP / EXPO instable. Désactive XMP / EXPO dans le BIOS et relance le test";
            parts.Add($"{m.Errors} erreur{(m.Errors > 1 ? "s" : "")} dans la mémoire testée : {first} ; si les erreurs restent, lance le Diagnostic de mémoire Windows " +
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
                    parts.Add(LowBandwidthAdvice(modules, ratio, xmp));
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

    /// <summary>Causes d'un débit bas, sans jamais proposer « XMP désactivé » quand le diagnostic voit l'XMP actif.</summary>
    internal static string LowBandwidthAdvice(int modules, double ratio, XmpState xmp)
    {
        if (modules >= 2 && ratio < OrangeFrom)
            return $"C'est à peu près le débit d'un seul canal alors que tu as {modules} barrettes : vérifie qu'elles sont dans les emplacements conseillés " +
                   "par le manuel de la carte mère (souvent A2 et B2)" + (xmp == XmpState.Inactive ? ", et active le profil XMP / EXPO." : ".");
        var causes = new List<string>();
        if (xmp == XmpState.Inactive) causes.Add("profil XMP / EXPO désactivé (voir la ligne « Vitesse (XMP / EXPO) »)");
        causes.Add("programmes en arrière-plan pendant le test");
        causes.Add("mode d'alimentation économique");
        if (xmp == XmpState.Active) causes.Add("timings de la RAM très lâches");
        return $"Débit plus bas que prévu : {string.Join(", ", causes.Take(causes.Count - 1))} ou {causes[^1]}.";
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

    // ---------- SSD ----------

    /// <summary>Taille du fichier temporaire du test du SSD.</summary>
    public const long StorageFileBytes = 1L << 30;

    /// <summary>Place libre à garder en plus du fichier de test : sinon le test n'est pas fait.</summary>
    public const long StorageSpareBytes = 5L << 30;

    public static ComponentResult StorageNoSpace(string drive, long freeBytes) =>
        new(AdvancedComponent.Storage, DiagStatus.Info, "Non testé",
            $"Pas assez de place sur {drive} ({Gb(freeBytes)} libres) : le test a besoin d'environ {Gb(StorageFileBytes + StorageSpareBytes)} libres. " +
            "Libère de la place (onglet Nettoyage) et relance le diagnostic avancé.");

    private static string MBps(double v) => Math.Round(v).ToString("N0", Fr) + " Mo/s";

    /// <summary>Méthode de mesure du SSD. 1 : demandes passées une par une par Windows (v1.3.0 du 06/12, commit e13001f) ; 2 : 8 demandes à la fois.</summary>
    public const int StorageMethod = 2;

    private static readonly int[] LaneMBps = [0, 250, 500, 985, 1969, 3938, 7877]; // débit utile d'une ligne PCIe, par génération

    /// <summary>Débit maximal réaliste d'un lien PCIe (95 % du débit utile ; recalé le 06/12 : 3 654 Mo/s mesurés en Gen3 x4).</summary>
    public static double LinkMBps(int gen, int width) => gen is >= 1 and <= 6 && width > 0 ? LaneMBps[gen] * width * 0.95 : double.PositiveInfinity;

    /// <summary>
    /// Part de la vitesse annoncée (plafonnée par le lien) prévue pour notre mesure. NVMe recalé le 06/12/2026 sur un vrai PC : Unpark 3 654 Mo/s,
    /// CrystalDiskMark SEQ1M Q8T1 3 522 Mo/s (même méthode, 8 demandes de 1 Mo) : on atteint la vitesse annoncée ; 0,90 garde une marge.
    /// </summary>
    public const double NvmeEfficiency = 0.90, SataEfficiency = 0.90;

    /// <summary>
    /// Débit de lecture prévu pour notre mesure (Mo/s) et sa source, ou null (disque USB ou de type inconnu : pas de comparaison).
    /// Modèle connu : sa vitesse annoncée, plafonnée par le lien PCIe réel s'il est plus lent, × efficacité ; sinon un repère minimal selon le type.
    /// </summary>
    public static (double Expected, string Source)? ExpectedStorageRead(string? model, string? media, PcieLink? link = null)
    {
        var nvme = media?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true;
        if (media?.Contains("USB", StringComparison.OrdinalIgnoreCase) == true) return null;
        var cap = link is null ? double.PositiveInfinity : LinkMBps(link.Gen, link.Width);
        if (SsdReference.Find(model) is { } known)
        {
            var efficiency = known.Nvme ? NvmeEfficiency : SataEfficiency;
            return known.ReadMBps <= cap
                ? (known.ReadMBps * efficiency, $"{known.Name} annoncé à {MBps(known.ReadMBps)}")
                : (cap * efficiency, $"{known.Name} annoncé à {MBps(known.ReadMBps)}, plafonné à {MBps(cap)} par le lien PCIe Gen{link!.Gen} x{link.Width}");
        }
        if (nvme) return (Math.Min(1500, cap * NvmeEfficiency), "repère minimal d'un SSD NVMe, modèle absent de la table");
        if (media?.StartsWith("SSD", StringComparison.OrdinalIgnoreCase) == true) return (450, "repère d'un SSD SATA, modèle absent de la table");
        if (media?.StartsWith("HDD", StringComparison.OrdinalIgnoreCase) == true) return (100, "repère d'un disque dur");
        return null;
    }

    /// <summary>
    /// Explication du lien PCIe, et s'il est anormal (orange) : seulement quand le maximum de l'EMPLACEMENT a été lu et que le lien est plus lent
    /// que ce que le SSD et l'emplacement gèrent tous les deux. Emplacement inconnu : jamais d'orange, jamais d'affirmation sur ce qu'il gère.
    /// <paramref name="cpu"/> : génération PCIe des lignes du processeur (CpuReference), si connue.
    /// </summary>
    public static (string Text, bool Abnormal) LinkExplanation(PcieLink l, CpuPcie? cpu = null)
    {
        var head = $"Lien PCIe : Gen{l.Gen} x{l.Width} (SSD : Gen{l.SsdMaxGen} x{l.SsdMaxWidth}, " +
                   (l.PortMaxGen is { } pg
                       ? l.PortFromCpu ? $"emplacement relié au processeur : Gen{pg}" : $"emplacement : Gen{pg} x{l.PortMaxWidth}"
                       : "emplacement : non lu") +
                   (cpu is { } c0 ? $", processeur : PCIe {c0.Gen}.0" : "") + ").";
        var parts = new List<string> { head };
        var abnormal = false;
        var cpuCaps = cpu is { } c && c.Gen == l.Gen && l.Gen < l.SsdMaxGen;

        if (l.Gen < l.SsdMaxGen)
        {
            if (cpuCaps)
                parts.Add($"Ton SSD Gen{l.SsdMaxGen} tourne en Gen{l.Gen}, plafonné par le processeur ({cpu!.Name} : PCIe {cpu.Gen}.0) : ce n'est pas un défaut, " +
                          $"il est simplement limité vers {MBps(LinkMBps(l.Gen, l.Width))}. Pour profiter du Gen{l.SsdMaxGen}, il faudrait un processeur qui gère " +
                          $"le PCIe {l.SsdMaxGen}.0 (et un emplacement M.2 relié au processeur).");
            else if (l.PortFromCpu && l.PortMaxGen is { } cpuPort && Math.Min(l.SsdMaxGen, cpuPort) > l.Gen)
                parts.Add($"Ton processeur et ton SSD gèrent le PCIe {Math.Min(l.SsdMaxGen, cpuPort)}.0, mais le lien tourne en Gen{l.Gen} : la carte mère limite " +
                          "peut-être cet emplacement (par exemple B450 ou A520 : PCIe 3.0), ou sa vitesse est forcée dans le BIOS (réglage « PCIe speed » sur Auto).");
            else if (l.PortMaxGen is { } port && Math.Min(l.SsdMaxGen, port) > l.Gen)
            {
                abnormal = true;
                parts.Add($"Le lien tourne en Gen{l.Gen} alors que le SSD et son emplacement gèrent le Gen{Math.Min(l.SsdMaxGen, port)} : vérifie que le SSD est bien " +
                          "enfoncé et vissé, et que la vitesse de l'emplacement n'est pas forcée dans le BIOS (réglage « PCIe speed » ou « M.2 link speed » sur Auto).");
            }
            else if (l.PortMaxGen == l.Gen)
                parts.Add($"Ton SSD Gen{l.SsdMaxGen} tourne en Gen{l.Gen} à cause de l'emplacement M.2, qui ne gère que le PCIe {l.Gen}.0 (souvent un emplacement " +
                          "relié au chipset) : ce n'est pas un défaut. Le manuel de la carte mère indique si un autre emplacement est plus rapide.");
            else if (cpu is { } faster && faster.Gen > l.Gen)
                parts.Add($"Ton processeur gère le PCIe {faster.Gen}.0 : l'emplacement M.2 de ce SSD est probablement relié au chipset, souvent limité au " +
                          $"PCIe {l.Gen}.0. Le manuel de la carte mère indique quel emplacement est relié au processeur.");
            else
                parts.Add($"Ton SSD Gen{l.SsdMaxGen} tourne en Gen{l.Gen} : le processeur ou l'emplacement M.2 ne gère sans doute que le PCIe {l.Gen}.0 " +
                          "(Unpark n'a pas pu le vérifier).");
        }

        if (l.PortMaxWidth is { } pw && !l.PortFromCpu)
        {
            var bestWidth = Math.Min(l.SsdMaxWidth, pw);
            if (l.Width < bestWidth)
            {
                abnormal = true;
                parts.Add($"Le lien n'utilise que {l.Width} ligne{(l.Width > 1 ? "s" : "")} sur {bestWidth} : SSD mal enfoncé, ou emplacement qui partage ses lignes " +
                          "avec un autre (port SATA ou PCIe utilisé, voir le manuel de la carte mère).");
            }
            else if (pw < l.SsdMaxWidth)
                parts.Add($"Cet emplacement M.2 n'a que {pw} ligne{(pw > 1 ? "s" : "")} PCIe (souvent relié au chipset) : un autre emplacement M.2 de la carte mère est peut-être plus rapide.");
        }
        else if (l.Width < l.SsdMaxWidth && l.PortMaxWidth is null)
            parts.Add($"Le lien n'utilise que {l.Width} ligne{(l.Width > 1 ? "s" : "")} sur {l.SsdMaxWidth} : emplacement M.2 à {l.Width} lignes ou SSD mal enfoncé " +
                      "(voir le manuel de la carte mère).");
        return (string.Join(" ", parts), abnormal);
    }

    /// <summary>SSD trop chaud : à partir de 70 °C, ou s'il a pris au moins 15 °C pendant le test en dépassant 60 °C.</summary>
    public const int SsdHotC = 70;

    /// <summary>
    /// État passager qui fausse la vitesse (« SSD à 74 °C », « cache d'écriture saturé… »), ou null. Écriture effondrée : le dernier quart
    /// du fichier s'écrit à moins de la moitié du premier ; SSD QLC dont l'écriture est déjà sous la moitié de la lecture : cache plein dès le début.
    /// </summary>
    public static string? StorageTransient(StorageMeasures m)
    {
        var reasons = new List<string>();
        if (m.TempAfterC is { } after && (after >= SsdHotC || (m.TempBeforeC is { } before && after - before >= 15 && after > 60)))
            reasons.Add($"SSD à {after} °C" + (m.TempBeforeC is { } b && b != after ? $" (contre {b} °C avant le test)" : ""));
        if (m.WriteStartMBps > 0 && m.WriteEndMBps > 0 && m.WriteEndMBps < m.WriteStartMBps * 0.5)
            reasons.Add($"cache d'écriture saturé (écriture tombée de {MBps(m.WriteStartMBps)} à {MBps(m.WriteEndMBps)} pendant le test)");
        else if (SsdReference.Find(m.Model) is { Qlc: true } && m.SeqWriteMBps < m.SeqReadMBps * 0.5)
            reasons.Add($"cache d'écriture probablement saturé dès le début (SSD QLC, écriture à {MBps(m.SeqWriteMBps)})");
        return reasons.Count > 0 ? string.Join(", ", reasons) : null;
    }

    private static string? TemperatureText(StorageMeasures m)
    {
        if (m.TempAfterC is not { } after) return m.TempBeforeC is { } only ? $"Température du SSD : {only} °C avant le test." : null;
        var text = m.TempBeforeC is { } before ? $"Température du SSD : {before} °C avant le test, {after} °C après." : $"Température du SSD : {after} °C après le test.";
        if (after >= SsdHotC)
            text += " C'est chaud pour un SSD : sans dissipateur, il ralentit pour se protéger. Un dissipateur M.2 (souvent fourni avec la carte mère) " +
                    "ou un flux d'air devant l'emplacement aide.";
        return text;
    }

    private static string WriteTrend(StorageMeasures m) =>
        m.WriteStartMBps > 0 && m.WriteEndMBps > 0 && m.WriteEndMBps < m.WriteStartMBps * 0.5
            ? $" (de {MBps(m.WriteStartMBps)} au début à {MBps(m.WriteEndMBps)} à la fin)"
            : "";

    public static ComponentResult Storage(StorageMeasures m)
    {
        var status = DiagStatus.Green;
        var parts = new List<string>();
        var name = m.Model is { Length: > 0 } ? $"{m.Model} ({m.Drive})" : m.Drive;

        if (m.Errors > 0)
        {
            status = DiagStatus.Red;
            parts.Add($"{m.Errors} bloc{(m.Errors > 1 ? "s" : "")} relu{(m.Errors > 1 ? "s" : "")} différent{(m.Errors > 1 ? "s" : "")} de ce qui avait été écrit sur {name} : " +
                      "le disque ou son câble / connecteur abîme des données. Sauvegarde tes fichiers importants dès maintenant, " +
                      "puis regarde la ligne « Santé des disques » du diagnostic rapide.");
        }
        else
        {
            parts.Add($"Aucune erreur : {Gb(m.FileBytes)} écrits puis relus à l'identique sur {name} (fichier temporaire supprimé).");
        }

        if (m.Link is { } link)
        {
            var (text, abnormal) = LinkExplanation(link, CpuReference.PcieGen(m.Cpu));
            parts.Add(text);
            if (abnormal) status = Worst(status, DiagStatus.Orange);
        }
        var transient = StorageTransient(m);
        if (ExpectedStorageRead(m.Model, m.Media, m.Link) is var (expected, source))
        {
            var ratio = m.SeqReadMBps / expected;
            var read = RatioStatus(ratio);
            parts.Add($"Lecture : {MBps(m.SeqReadMBps)} pour {MBps(expected)} prévus ({Math.Round(ratio * 100)} % ; {source}).");
            if (read != DiagStatus.Green && transient is not null)
            {
                // Chauffe ou cache plein : un état passager, pas un défaut. Expliqué en premier, jamais rouge, ni comparé ni gardé comme référence.
                parts.Insert(0, $"SSD chaud ou cache saturé, relance plus tard : {transient}. Laisse le PC au repos une dizaine de minutes puis relance le test.");
                read = DiagStatus.Orange;
            }
            else if (read != DiagStatus.Green)
            {
                var causes = new List<string>();
                if (m.FreePercent is < 10) causes.Add($"disque presque plein ({Math.Round(m.FreePercent.Value)} % libres) : libère de la place");
                if (m.Media?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true && m.Link is null)
                    causes.Add("SSD dans un emplacement M.2 relié au chipset ou limité à 2 lignes PCIe (voir le manuel de la carte mère)");
                causes.Add("SSD qui chauffe (radiateur M.2 absent)");
                causes.Add("programme qui utilisait le disque pendant le test (mise à jour, antivirus, Steam)");
                parts.Add($"Causes possibles : {string.Join(" ; ", causes)}. Relance le test PC au repos pour confirmer.");
            }
            status = Worst(status, read);
        }
        else
        {
            parts.Add($"Lecture : {MBps(m.SeqReadMBps)} (disque {(m.Media ?? "de type inconnu")} : pas de repère).");
        }
        if (TemperatureText(m) is { } temperature) parts.Add(temperature);
        parts.Add($"Écriture : {MBps(m.SeqWriteMBps)}{WriteTrend(m)}. Petits fichiers (4 Ko au hasard) : {Math.Round(m.RandomReadIops).ToString("N0", Fr)} lectures/s, " +
                  $"{Math.Round(m.RandomLatencyUs).ToString("N0", Fr)} µs chacune (indicatif).");

        var value = $"{MBps(m.SeqReadMBps)} en lecture · {MBps(m.SeqWriteMBps)} en écriture" + (m.Errors > 0 ? $" · {m.Errors} erreur{(m.Errors > 1 ? "s" : "")}" : "");
        var result = new ComponentResult(AdvancedComponent.Storage, status, value, string.Join(" ", parts), m.SeqReadMBps, StorageMethod);
        var slow = ExpectedStorageRead(m.Model, m.Media, m.Link) is var (e2, _) && RatioStatus(m.SeqReadMBps / e2) != DiagStatus.Green;
        return slow && transient is not null && m.Errors == 0 ? result with { Disturbance = transient } : result;
    }

    // ---------- Historique : comparaison avant / après ----------

    public const string FirstTest = "Premier test de ce composant : le prochain test sera comparé à celui-ci.";
    public const string NewMethod = "Premier test avec la nouvelle méthode de mesure : les scores d'avant ne sont pas comparables, le prochain test sera comparé à celui-ci.";

    /// <summary>
    /// Méthode de mesure de la carte graphique. 1 : gros lots (jusqu'à la v1.3.0 du 06/12, commit bdd97e3) ; 2 : lots courts et priorité GPU basse
    /// pour que le PC reste fluide (environ 3 % de score en moins à fréquence égale, mesuré sur une GTX 1660 SUPER).
    /// </summary>
    public const int GpuMethod = 2;

    /// <summary>
    /// Méthode de mesure du processeur. 1 : unités entières OU à virgule en alternance (score multi-cœur ±7 % d'un test à l'autre sur un Ryzen 5 5500) ;
    /// 2 : chaque unité mélange finement les deux (06/12/2026). Les scores des deux méthodes n'ont pas la même échelle : jamais comparés.
    /// </summary>
    public const int CpuMethod = 2;

    private static int MethodOf(ComponentResult r) => r.Method ?? 1;

    /// <summary>
    /// Écarts de score (%) : en dessous de Same, « pareil » ; en dessous de Noise, écart affiché mais dit « dans la variation normale ».
    /// Processeur : ±7 % d'un test à l'autre mesurés sur un Ryzen 5 5500 sans programme gênant (16 225, 17 323, 15 111) ; carte graphique : 631 / 629.
    /// </summary>
    public static (double Same, double Noise) Tolerance(AdvancedComponent c) => c switch
    {
        AdvancedComponent.Processor => (3, 15),
        AdvancedComponent.Storage => (3, 10),
        AdvancedComponent.Memory => (2, 5),
        _ => (2, 2),
    };

    /// <summary>Dernier test TERMINÉ avant <paramref name="current"/> (un test arrêté ne sert pas de référence).</summary>
    public static AdvancedRun? PreviousCompleted(IReadOnlyList<AdvancedRun> history, AdvancedRun current) =>
        history.Where(r => r.Completed && r.StartedUtc < current.StartedUtc).MaxBy(r => r.StartedUtc);

    /// <summary>
    /// Comparaison d'un composant avec le dernier test terminé où il a été mesuré avec la même méthode et sans programme gênant, ou null
    /// (rien de mesuré cette fois). <paramref name="history"/> peut contenir <paramref name="run"/> lui-même (ignoré).
    /// </summary>
    public static string? Compare(IReadOnlyList<AdvancedRun> history, AdvancedRun run, ComponentResult current) =>
        Compare(history.Where(r => r.Completed && r.StartedUtc < run.StartedUtc).OrderByDescending(r => r.StartedUtc), current);

    /// <summary>Comparaison avec un seul test précédent (null = aucun).</summary>
    public static string? Compare(AdvancedRun? previous, ComponentResult current) =>
        Compare(previous is null ? [] : [previous], current);

    private static string? Compare(IEnumerable<AdvancedRun> newestFirst, ComponentResult current)
    {
        if (current.Status == DiagStatus.Info) return null; // rien de mesuré cette fois : rien à comparer
        if (current.Disturbance is { } d)
            return current.Component == AdvancedComponent.Storage
                ? $"Pas comparé : vitesse faussée ({d}). Relance le test plus tard, SSD refroidi."
                : $"Pas comparé : score faussé par {d}. Relance le test plus tard, quand ce programme a fini.";
        var measured = newestFirst
            .Select(r => (Run: r, Result: r.Results.FirstOrDefault(x => x.Component == current.Component)))
            .Where(p => p.Result is { Status: not DiagStatus.Info, Disturbance: null })
            .ToList();
        var (previous, before) = measured.FirstOrDefault(p => MethodOf(p.Result!) == MethodOf(current));
        if (previous is null || before is null) return measured.Count > 0 ? NewMethod : FirstTest;

        var when = $"Test du {previous.StartedUtc.ToLocalTime():dd/MM à HH:mm}";
        if (before.Score is > 0 && current.Score is > 0)
        {
            var change = (current.Score.Value / before.Score.Value - 1) * 100;
            var (same, noise) = Tolerance(current.Component);
            var pct = $"{(change > 0 ? "+" : "−")}{Math.Abs(change).ToString("0", CultureInfo.InvariantCulture)} %";
            if (Math.Abs(change) < same) return $"{when} : {before.Value} (pareil)";
            if (Math.Abs(change) < noise) return $"{when} : {before.Value} ({pct}, dans la variation normale de ce test : refais un test pour confirmer)";
            return $"{when} : {before.Value} ({pct})";
        }
        return before.Value == current.Value && before.Status == current.Status
            ? $"{when} : pareil"
            : $"{when} : {before.Value}";
    }

    // ---------- Programmes en arrière-plan pendant la charge du processeur ----------

    /// <summary>Part du processeur prise par les autres programmes à partir de laquelle le score multi-cœur est faussé.</summary>
    public const double DisturbingPercent = 5;

    private static readonly Dictionary<string, string> KnownBackground = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MsMpEng"] = "Windows Defender", ["MpDefenderCoreService"] = "Windows Defender", ["NisSrv"] = "Windows Defender",
        ["TiWorker"] = "Windows Update", ["TrustedInstaller"] = "Windows Update", ["MoUsoCoreWorker"] = "Windows Update",
        ["wuauclt"] = "Windows Update", ["UsoClient"] = "Windows Update",
        ["SearchIndexer"] = "l'indexation Windows", ["SearchProtocolHost"] = "l'indexation Windows", ["SearchFilterHost"] = "l'indexation Windows",
        ["CompatTelRunner"] = "la télémétrie Windows", ["MsCompatTelRunner"] = "la télémétrie Windows",
        ["OneDrive"] = "OneDrive", ["steamwebhelper"] = "Steam", ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox",
    };

    private static readonly HashSet<string> NotAProgram = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System Idle Process", "_Total" };

    /// <summary>
    /// Programme(s) qui ont pris assez de processeur pendant la charge pour fausser le score (« Windows Defender (MsMpEng) 18 % »), ou null.
    /// <paramref name="others"/> : processus autres qu'Unpark, en % de tout le processeur pendant la charge.
    /// </summary>
    public static string? Disturbance(IEnumerable<ProcessUsage> others)
    {
        var list = others.Where(p => !NotAProgram.Contains(p.Name) && p.Percent > 0).ToList();
        if (list.Sum(p => p.Percent) < DisturbingPercent) return null;
        var top = list.GroupBy(p => KnownBackground.GetValueOrDefault(p.Name) ?? p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: KnownBackground.ContainsKey(g.First().Name)
                    ? $"{g.Key} ({string.Join(", ", g.OrderByDescending(p => p.Percent).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase))})"
                    : g.Key,
                Percent: g.Sum(p => p.Percent)))
            .OrderByDescending(p => p.Percent)
            .Where(p => p.Percent >= 1)
            .Take(2)
            .Select(p => $"{p.Name} {Math.Round(p.Percent).ToString("0", CultureInfo.InvariantCulture)} %");
        var text = string.Join(", ", top);
        return text.Length > 0 ? text : $"plusieurs programmes ({Math.Round(list.Sum(p => p.Percent)).ToString("0", CultureInfo.InvariantCulture)} %)";
    }

    /// <summary>Résultat marqué « faussé » : expliqué en premier, ni comparé ni gardé comme référence.</summary>
    public static ComponentResult Disturbed(ComponentResult result, string disturbance) => result with
    {
        Disturbance = disturbance,
        Explanation = $"Score faussé par un programme en arrière-plan ({disturbance}) : relance le test plus tard. {result.Explanation}",
    };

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
