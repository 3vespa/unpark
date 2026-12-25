using Unpark.Core.Modes;

namespace Unpark.Core.Bilan;

/// <summary>
/// Applis connues pour être lourdes au démarrage (elles restent en fond sans servir en jeu). Windows ne donne aucune mesure officielle
/// de l'impact au démarrage : c'est une liste courte, reconnue par le nom de l'entrée ou sa commande.
/// Jamais signalés (choix de l'utilisateur, 25/12/2026) : les lanceurs de jeux et Discord, que les joueurs veulent au démarrage,
/// et les logiciels RGB et de périphériques (liste protégée d'Unpark).
/// </summary>
public static class HeavyStartupApps
{
    /// <summary>Lanceurs de jeux et Discord : jamais signalés.</summary>
    public static readonly IReadOnlyList<string> GamerApps =
    [
        "Steam", "Discord", "Battle.net", "Blizzard", "EA app", "EADesktop", "Electronic Arts", "Origin",
        "Epic Games", "EpicGamesLauncher", "EpicWebHelper", "Riot Client", "RiotClient", "Riot Games",
    ];

    /// <summary>(nom affiché, mots reconnus dans le nom de l'entrée ou sa commande).</summary>
    public static readonly IReadOnlyList<(string Name, string[] Markers)> Known =
    [
        ("Microsoft Teams", ["Teams", "ms-teams"]),
        ("Spotify", ["Spotify"]),
        ("Adobe", ["Adobe", "Creative Cloud", "CCXProcess", "Acrobat"]),
        ("Edge (démarrage anticipé)", ["MicrosoftEdgeAutoLaunch"]),
        ("Skype", ["Skype"]),
        ("Zoom", ["\\Zoom\\bin\\", "ZoomOpener"]),
        ("Dropbox", ["Dropbox"]),
        ("Google Drive", ["GoogleDriveFS", "Google Drive"]),
        ("iCloud", ["iCloud"]),
        ("CCleaner", ["CCleaner"]),
        ("Opera", ["Opera Browser Assistant", "Opera GX", "\\Opera\\", "\\Opera GX\\"]),
        ("uTorrent / BitTorrent", ["uTorrent", "BitTorrent"]),
        ("Wondershare", ["Wondershare"]),
    ];

    /// <summary>Noms (sans doublon, dans l'ordre de la liste) des applis lourdes connues parmi celles qui se lancent au démarrage.</summary>
    public static IReadOnlyList<string> Find(IEnumerable<BilanStartupApp> apps)
    {
        var found = new HashSet<string>();
        foreach (var app in apps)
        {
            if (IsGamerApp(app) || PeripheralSoftware.Protection(null, app.Name, app.Command) is not null) continue;
            foreach (var (name, markers) in Known)
                if (markers.Any(m => app.Name.Contains(m, StringComparison.OrdinalIgnoreCase) || app.Command.Contains(m, StringComparison.OrdinalIgnoreCase)))
                    found.Add(name);
        }
        return Known.Select(k => k.Name).Where(found.Contains).ToList();
    }

    public static bool IsGamerApp(BilanStartupApp app) =>
        GamerApps.Any(g => app.Name.Contains(g, StringComparison.OrdinalIgnoreCase) || app.Command.Contains(g, StringComparison.OrdinalIgnoreCase));
}
