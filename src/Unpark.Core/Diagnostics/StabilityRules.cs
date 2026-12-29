using Unpark.Core.Diagnostics.Latency;

namespace Unpark.Core.Diagnostics;

/// <summary>Stabilité du Diagnostic (30 derniers jours) : regroupements et phrases claires (fonctions pures, testées).</summary>
public static class StabilityRules
{
    /// <summary>
    /// Redémarrages inattendus : Kernel-Power 41 (au redémarrage suivant) et EventLog 6008 (« arrêt précédent inattendu ») décrivent souvent
    /// le même arrêt : deux événements à moins de 10 minutes d'écart comptent une seule fois.
    /// </summary>
    public static IReadOnlyList<DateTime> MergeShutdowns(IEnumerable<DateTime> kernelPower41, IEnumerable<DateTime> eventLog6008)
    {
        var merged = new List<DateTime>();
        foreach (var t in kernelPower41.Concat(eventLog6008).Order())
            if (merged.Count == 0 || t - merged[^1] > TimeSpan.FromMinutes(10)) merged.Add(t);
        return merged;
    }

    /// <summary>Plantages regroupés par appli (nom du .exe, sans casse), du plus fréquent au moins fréquent.</summary>
    public static IReadOnlyList<AppCrash> GroupCrashes(IEnumerable<(string App, DateTime? When)> events) =>
        events.Where(e => e.App.Length > 0)
            .GroupBy(e => e.App, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AppCrash(g.First().App, g.Count(), g.Max(e => e.When)))
            .OrderByDescending(c => c.Count).ThenByDescending(c => c.Last)
            .ToList();

    /// <summary>Jeu reconnu par le nom de son .exe (jeux connus, ou .exe trouvés dans les bibliothèques).</summary>
    public static bool IsGame(string exe, IReadOnlyCollection<string>? libraryExes = null)
    {
        var name = Path.GetFileNameWithoutExtension(exe);
        return RunningGames.KnownGames.Any(g => g.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
               libraryExes?.Any(e => Path.GetFileNameWithoutExtension(e).Equals(name, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private static string Last(DateTime? d) => d is { } x ? $", dernier le {x:dd/MM/yyyy}" : "";

    public static IReadOnlyList<DiagCheck> Checks(StabilityData? s)
    {
        if (s is null) return [new("Journal des erreurs", DiagStatus.Info, "Illisible", "L'Observateur d'événements n'a pas pu être lu.")];
        var checks = new List<DiagCheck>
        {
            s.BugChecks > 0
                ? new("Écrans bleus", DiagStatus.Red, $"{s.BugChecks}{Last(s.LastBugCheck)}",
                    "Windows a planté (écran bleu). Causes fréquentes : overclock instable, pilote défectueux, RAM, fichiers de Windows abîmés " +
                    "(« Réparer Windows » les vérifie). Envoie le rapport sur Discord.") { Action = new OpenRepairAction() }
                : new("Écrans bleus", DiagStatus.Green, "Aucun", "Aucun écran bleu."),
            AppCrashes(s.AppCrashes),
            s.GpuDriverResets > 0
                ? new("Plantages du pilote graphique", s.GpuDriverResets >= 3 ? DiagStatus.Red : DiagStatus.Orange, $"{s.GpuDriverResets}{Last(s.LastGpuDriverReset)}",
                    "Le pilote graphique a cessé de répondre puis a redémarré (écran noir quelques secondes, jeu qui plante). Causes fréquentes : " +
                    "overclock ou undervolt de la carte graphique, pilote à réinstaller proprement, alimentation trop juste.")
                : new("Plantages du pilote graphique", DiagStatus.Green, "Aucun", "Le pilote graphique n'a pas planté."),
            s.Whea > 0
                ? new("Erreurs matérielles (WHEA)", s.Whea >= 10 ? DiagStatus.Red : DiagStatus.Orange, $"{s.Whea}{Last(s.LastWhea)}",
                    "Le processeur ou la mémoire a signalé des erreurs matérielles. Souvent un overclock RAM (XMP trop poussé) ou CPU instable, ou un undervolt trop fort : " +
                    "reviens aux réglages par défaut du BIOS pour tester.")
                : new("Erreurs matérielles (WHEA)", DiagStatus.Green, "Aucune", "Aucune erreur matérielle signalée."),
        };
        var shutdowns = s.UnexpectedShutdowns ?? s.KernelPower41;
        var lastShutdown = s.UnexpectedShutdowns is null ? s.LastKernelPower41 : s.LastUnexpectedShutdown;
        checks.Add(shutdowns > 0
            ? new("Redémarrages inattendus", DiagStatus.Orange, $"{shutdowns}{Last(lastShutdown)}",
                "Le PC s'est éteint ou a redémarré sans arrêt propre. Normal après une coupure de courant ou un arrêt forcé (bouton maintenu) ; " +
                "sinon, suspect : alimentation, surchauffe ou overclock.")
            : new("Redémarrages inattendus", DiagStatus.Green, "Aucun", "Aucun arrêt brutal."));
        return checks;
    }

    public static DiagCheck AppCrashes(IReadOnlyList<AppCrash>? crashes, IReadOnlyCollection<string>? libraryExes = null)
    {
        if (crashes is null) return new("Plantages d'applis", DiagStatus.Info, "Illisible", "Le journal des applis n'a pas pu être lu.");
        if (crashes.Count == 0) return new("Plantages d'applis", DiagStatus.Green, "Aucun", "Aucune appli n'a planté.");
        var total = crashes.Sum(c => c.Count);
        var value = $"{total} · " + string.Join(", ", crashes.Take(3).Select(c => $"{Path.GetFileNameWithoutExtension(c.App)} ({c.Count})"));
        var games = crashes.Where(c => IsGame(c.App, libraryExes)).ToList();
        var frequent = crashes.Where(c => c.Count >= 3).ToList();
        if (games.Count > 0)
            return new("Plantages d'applis", DiagStatus.Orange, value,
                $"Un jeu a planté ({Path.GetFileNameWithoutExtension(games[0].App)}) : vérifie ses fichiers dans le lanceur (Steam : Propriétés → Fichiers installés → " +
                "Vérifier), mets à jour le pilote graphique et retire un overclock s'il y en a un.");
        if (crashes.Count >= 5)
            return new("Plantages d'applis", DiagStatus.Orange, value,
                "Beaucoup d'applis différentes plantent : pense à la RAM (XMP trop poussé, voir aussi les erreurs WHEA), à un overclock instable, " +
                "ou à des fichiers de Windows abîmés (« Réparer Windows » les vérifie).") { Action = new OpenRepairAction() };
        if (frequent.Count > 0)
            return new("Plantages d'applis", DiagStatus.Orange, value,
                $"{Path.GetFileNameWithoutExtension(frequent[0].App)} plante souvent : mets-la à jour ou réinstalle-la.");
        return new("Plantages d'applis", DiagStatus.Info, value, "Quelques plantages isolés : rien d'inquiétant s'ils ne se répètent pas.");
    }
}
