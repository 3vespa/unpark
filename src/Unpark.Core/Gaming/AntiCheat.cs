namespace Unpark.Core.Gaming;

/// <summary>
/// Compatibilité anti-triche : Riot Vanguard (Valorant, League of Legends), FACEIT, Easy Anti-Cheat, BattlEye.
/// Unpark ne touche jamais à ce dont ils ont besoin : ni leurs programmes de démarrage, ni leurs processus, ni leurs applis,
/// ni les fonctions de sécurité de Windows qu'ils exigent (voir RiotVanguard pour l'Intégrité de la mémoire).
/// Tout est en lecture seule : ces listes servent uniquement à PROTÉGER (refuser, masquer, ignorer).
/// </summary>
public static class AntiCheat
{
    private sealed record Protected(string Owner, string[] Markers);

    /// <summary>
    /// Programmes de démarrage protégés : un marqueur trouvé dans le nom ou la commande de l'entrée.
    /// L'icône de Sécurité Windows en fait partie (« services de sécurité Windows »).
    /// </summary>
    private static readonly Protected[] StartupEntries =
    [
        new("Riot Vanguard (Valorant, League of Legends)", ["vgtray", "Riot Vanguard"]),
        new("FACEIT", ["FACEIT"]),
        new("Easy Anti-Cheat", ["EasyAntiCheat", "Easy Anti-Cheat"]),
        new("BattlEye", ["BattlEye", "BEService"]),
        new("Sécurité Windows", ["SecurityHealthSystray", "SecurityHealth"]),
    ];

    /// <summary>
    /// Raison de protection d'un programme de démarrage (null s'il n'est pas protégé). Unpark refuse de le désactiver ;
    /// le réactiver reste possible.
    /// </summary>
    public static string? StartupProtection(string name, string command)
    {
        foreach (var p in StartupEntries)
            if (p.Markers.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase) || command.Contains(m, StringComparison.OrdinalIgnoreCase)))
                return $"Protégé : utilisé par {p.Owner}. Unpark ne le désactive pas.";
        return null;
    }

    /// <summary>Processus des anti-triche (nom sans .exe), jamais ouverts par Unpark, même en lecture (Diagnostic).</summary>
    private static readonly string[] ProcessPrefixes = ["vgc", "vgtray", "vgm", "EasyAntiCheat", "BEService", "BEDaisy", "FACEIT"];

    public static bool IsAntiCheatProcess(string processName) =>
        ProcessPrefixes.Any(p => processName.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Débuts de noms de paquets (applis du Store) toujours protégés (l'ancien Debloat les épargnait ; plus rien n'est désinstallé depuis la v1.7.0) : éditeurs de jeux et d'anti-triche,
    /// au cas où l'un d'eux serait installé comme appli du Store.
    /// </summary>
    public static IReadOnlyList<string> PackagePrefixes { get; } = ["RiotGames", "EasyAntiCheat", "BattlEye", "FACEIT", "Epic", "Valve", "EA.", "ElectronicArts", "Ubisoft", "ActivisionBlizzard", "Blizzard", "Bethesda"];
}
