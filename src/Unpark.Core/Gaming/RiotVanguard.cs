using Unpark.Core.Registry;

namespace Unpark.Core.Gaming;

/// <summary>
/// Riot Vanguard, l'anti-triche de Valorant et League of Legends. Il peut exiger l'Intégrité de la mémoire (HVCI) :
/// sans elle, le jeu peut refuser de se lancer (erreur VAN: RESTRICTION). S'il est installé, Unpark bloque le réglage
/// qui la désactive. Détection en lecture seule : services vgc (service utilisateur) ou vgk (pilote noyau) dans le registre.
/// </summary>
public static class RiotVanguard
{
    public const string Warning =
        "Riot Vanguard peut exiger l'Intégrité de la mémoire. La désactiver peut bloquer le lancement de Valorant (erreur VAN: RESTRICTION).";

    public static IReadOnlyList<string> ServiceNames { get; } = ["vgc", "vgk"];

    /// <summary>Clé de registre du service (HKLM\SYSTEM\CurrentControlSet\Services\…).</summary>
    public static string ServiceKey(string name) => $@"SYSTEM\CurrentControlSet\Services\{name}";

    /// <summary>Un service Windows a toujours ImagePath (chemin du programme) et Start (type de démarrage).</summary>
    public static bool IsInstalled(IRegistry registry) =>
        ServiceNames.Any(name =>
            registry.Get(new RegPath(RegHive.LocalMachine, ServiceKey(name), "ImagePath")) is not null ||
            registry.Get(new RegPath(RegHive.LocalMachine, ServiceKey(name), "Start")) is not null);
}
