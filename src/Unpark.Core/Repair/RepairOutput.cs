namespace Unpark.Core.Repair;

/// <summary>Résultat d'une étape de « Réparer Windows », en langage simple.</summary>
public enum RepairOutcome
{
    /// <summary>Pas encore lancée.</summary>
    Waiting,
    Running,
    /// <summary>Rien trouvé.</summary>
    NothingFound,
    /// <summary>Problèmes trouvés et réparés.</summary>
    Repaired,
    /// <summary>Problèmes trouvés, réparation possible (DISM : image réparable ; chkdsk : erreurs à corriger au redémarrage).</summary>
    NeedsRepair,
    /// <summary>Impossible de réparer (ou de vérifier).</summary>
    Failed,
    /// <summary>Une réparation attend un redémarrage.</summary>
    PendingRestart,
    /// <summary>Pas nécessaire (réparation de l'image quand la vérification n'a rien trouvé).</summary>
    Skipped,
    /// <summary>Pas lancée : arrêt demandé après l'étape précédente.</summary>
    Stopped,
    /// <summary>Sortie illisible : le journal est à copier pour le support.</summary>
    Unknown,
    /// <summary>
    /// v1.8.0 : Windows refuse de lancer le programme sur ce PC (« Accès refusé », vu pour chkdsk.exe même lancé à la main, sans doute
    /// un pilote d'un autre logiciel). Étape ignorée, pas une erreur : la suite et le résumé continuent.
    /// </summary>
    Blocked,
}

/// <summary>
/// Lecture des sorties de DISM (lancé avec /English), de sfc et de chkdsk (français ou anglais, selon Windows). Mots-clés plutôt que
/// phrases entières : les textes varient un peu selon la version de Windows (apostrophes, ponctuation).
/// </summary>
public static class RepairOutput
{
    // ---------- DISM (/English) ----------

    /// <summary>DISM /CheckHealth.</summary>
    public static RepairOutcome CheckHealth(string text, int exitCode)
    {
        var t = ConsoleText.Normalize(text);
        if (t.Contains("no component store corruption detected")) return RepairOutcome.NothingFound;
        if (t.Contains("component store is repairable")) return RepairOutcome.NeedsRepair;
        if (t.Contains("cannot be repaired") || t.Contains("can not be repaired")) return RepairOutcome.Failed;
        if (t.Contains("pending") && t.Contains("restart")) return RepairOutcome.PendingRestart;
        return exitCode == 0 ? RepairOutcome.Unknown : RepairOutcome.Failed;
    }

    /// <summary>DISM /RestoreHealth.</summary>
    public static RepairOutcome RestoreHealth(string text, int exitCode)
    {
        var t = ConsoleText.Normalize(text);
        if (exitCode != 0 || t.Contains("error:") || t.Contains("source files could not be found")) return RepairOutcome.Failed;
        if (t.Contains("restore operation completed successfully")) return RepairOutcome.Repaired;
        if (t.Contains("operation completed successfully")) return RepairOutcome.Repaired;
        return RepairOutcome.Unknown;
    }

    /// <summary>Code d'erreur affiché par DISM (« Error: 0x800f081f »), ou null.</summary>
    public static string? DismError(string text)
    {
        var t = ConsoleText.Normalize(text);
        var i = t.IndexOf("error: ", StringComparison.Ordinal);
        if (i < 0) return null;
        var code = new string(t[(i + 7)..].TakeWhile(c => !char.IsWhiteSpace(c)).ToArray());
        return code.Length > 0 ? code : null;
    }

    // ---------- sfc /scannow (langue de Windows) ----------

    public static RepairOutcome Sfc(string text, int exitCode)
    {
        var t = ConsoleText.Normalize(text);
        // Une réparation attend un redémarrage : sfc ne peut rien faire avant.
        if (t.Contains("repair pending") || t.Contains("réparation du système en attente") || t.Contains("reparation du systeme en attente"))
            return RepairOutcome.PendingRestart;
        if (t.Contains("did not find any integrity violations") || t.Contains("aucune violation d'intégrité") || t.Contains("aucune violation d'integrite"))
            return RepairOutcome.NothingFound;
        if (t.Contains("unable to fix") || (t.Contains("fichiers corrompus") && t.Contains("pas pu")))
            return RepairOutcome.Failed;
        if (t.Contains("successfully repaired") || (t.Contains("fichiers corrompus") && t.Contains("répar")))
            return RepairOutcome.Repaired;
        if (t.Contains("could not perform") || t.Contains("could not start") || t.Contains("n'a pas pu effectuer") || t.Contains("n'a pas pu démarrer")
            || t.Contains("must be an administrator") || t.Contains("devez être un administrateur"))
            return RepairOutcome.Failed;
        return RepairOutcome.Unknown;
    }

    // ---------- chkdsk C: /scan ----------

    /// <summary>
    /// chkdsk /scan, lu par son code de sortie (documenté par Microsoft, indépendant de la langue) : 0 aucune erreur, 1 erreurs trouvées
    /// et corrigées, 2 nettoyage du disque, 3 vérification impossible ou erreurs non corrigées (sans /f). Le texte départage 3.
    /// </summary>
    public static RepairOutcome ChkdskScan(string text, int exitCode)
    {
        var t = ConsoleText.Normalize(text);
        switch (exitCode)
        {
            case 0:
            case 2:
                return RepairOutcome.NothingFound;
            case 1:
                return RepairOutcome.Repaired;
            case 3 when t.Contains("found problems") || t.Contains("trouvé des problèmes") || t.Contains("found errors") || t.Contains("spotfix")
                        || t.Contains("detected errors") || t.Contains("détecté des erreurs") || t.Contains("corruption"):
                return RepairOutcome.NeedsRepair;
            default:
                return RepairOutcome.Failed;
        }
    }

    /// <summary>
    /// Question « (Y/N) » de chkdsk /f (le disque de Windows est utilisé : vérification au prochain redémarrage). Renvoie la lettre « oui »
    /// de la langue de Windows (Y, O, J, S…) lue dans la question elle-même, ou null si la question n'est pas encore affichée.
    /// </summary>
    public static string? ScheduleAnswer(string text)
    {
        var line = ConsoleText.Lines(text).LastOrDefault(l => l.Length > 0) ?? "";
        var close = line.LastIndexOf(')');
        var open = close > 0 ? line.LastIndexOf('(', close) : -1;
        if (open < 0 || close - open != 4 || line[open + 2] != '/') return null;
        var yes = line[open + 1];
        return char.IsLetter(yes) && char.IsLetter(line[open + 3]) ? yes.ToString() : null;
    }

    /// <summary>chkdsk /f a bien programmé la vérification au prochain redémarrage.</summary>
    public static bool Scheduled(string text)
    {
        var t = ConsoleText.Normalize(text);
        // La question elle-même dit « soit vérifié » / « to be checked » : seule la confirmation dit « sera vérifié » / « will be checked ».
        return t.Contains("will be checked the next time") || t.Contains("sera vérifié au prochain") || t.Contains("sera vérifié lors du prochain");
    }
}
