using System.Diagnostics;
using System.Runtime.Versioning;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Jeux ouverts, pour refuser le diagnostic avancé (et l'arrêter si un jeu est lancé pendant le test).
/// Compatibilité anti-triche : Unpark ne lit que les NOMS des processus (liste de Windows), il n'ouvre aucun processus,
/// ni jeu ni anti-triche. Un jeu est reconnu par son nom : liste de jeux connus, plus les .exe trouvés dans les dossiers des bibliothèques
/// (Steam, Epic, Riot, Battle.net, EA, Ubisoft, Xbox), sans les lanceurs, installateurs, rapports de plantage ni anti-triche.
/// </summary>
public static class RunningGames
{
    /// <summary>Jeux courants, reconnus même installés hors d'une bibliothèque connue (nom du processus, sans .exe).</summary>
    public static IReadOnlyList<string> KnownGames { get; } =
    [
        "VALORANT-Win64-Shipping", "League of Legends", "cs2", "FortniteClient-Win64-Shipping", "r5apex", "r5apex_dx12",
        "RocketLeague", "Overwatch", "dota2", "EscapeFromTarkov", "TslGame", "RainbowSix", "RainbowSix_Vulkan",
        "DeadByDaylight-Win64-Shipping", "Marvel-Win64-Shipping", "GTA5", "GTA5_Enhanced", "RDR2", "eldenring", "Cyberpunk2077",
        "Minecraft.Windows", "Wow", "Diablo IV", "Hearthstone", "destiny2", "RustClient", "GenshinImpact", "FC25", "FC26",
    ];

    /// <summary>Lanceurs et services des plateformes : ouverts en permanence, ils ne chargent pas le PC.</summary>
    private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "EpicOnlineServicesHost",
        "RiotClientServices", "RiotClientUx", "RiotClientUxRender", "RiotClientCrashHandler", "Riot Client",
        "Battle.net", "Agent", "BlizzardError", "EADesktop", "EABackgroundService", "EALocalHostSvc", "EAConnect_microsoft",
        "upc", "UbisoftConnect", "UplayWebCore", "UbisoftGameLauncher", "UbisoftGameLauncher64",
        "XboxPcApp", "XboxPcAppFT", "gamingservices", "gamingservicesnet", "GameBar", "GameBarFTServer",
        "Unpark",
    };

    /// <summary>Morceaux de noms d'outils livrés avec les jeux (installateurs, rapports de plantage, prérequis…), jamais pris pour un jeu.</summary>
    private static readonly string[] Helpers =
    [
        "crash", "setup", "redist", "unins", "install", "prereq", "launcher", "helper", "report", "update", "patch",
        "easyanticheat", "battleye", "anticheat", "dxsetup", "dotnet", "vcredist", "cefprocess", "webhelper", "QtWebEngine",
        "touchup", "cleanup", "uploader", "service", "overlay", "bootstrap", "elevate", "repair", "config", "settings", "benchmark",
    ];

    /// <summary>Un nom d'exécutable (sans .exe) trouvé dans un dossier de jeux est-il un jeu, et pas un outil livré avec ?</summary>
    public static bool LooksLikeGame(string exeName) =>
        exeName.Length > 0
        && !Launchers.Contains(exeName)
        && !AntiCheat.IsAntiCheatProcess(exeName)
        && !Helpers.Any(h => exeName.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Processus ouverts qui sont des jeux (noms triés, sans doublon).</summary>
    /// <param name="running">Noms des processus ouverts (sans .exe).</param>
    /// <param name="libraryExeNames">Noms des .exe trouvés dans les dossiers des bibliothèques de jeux (sans .exe).</param>
    public static IReadOnlyList<string> Match(IEnumerable<string> running, IEnumerable<string> libraryExeNames)
    {
        var games = new HashSet<string>(KnownGames, StringComparer.OrdinalIgnoreCase);
        games.UnionWith(libraryExeNames.Where(LooksLikeGame));
        return running
            .Where(n => games.Contains(n) && !Launchers.Contains(n) && !AntiCheat.IsAntiCheatProcess(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Dossier où chercher les .exe : pour Steam, steamapps\common de la bibliothèque (le reste est la plateforme elle-même).</summary>
    public static string ScanRoot(GameFolder folder) =>
        folder.Launcher == "Steam" ? Path.Combine(folder.Path, "steamapps", "common") : folder.Path;

    /// <summary>
    /// Noms des .exe des bibliothèques de jeux. Lecture du disque seulement (noms de fichiers), bornée en profondeur, en nombre et en temps
    /// pour rester rapide même avec de grosses bibliothèques. Les dossiers illisibles sont ignorés.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static IReadOnlyCollection<string> ScanLibraries(IRegistry registry, TimeSpan budget, int maxFiles = 50_000)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var watch = Stopwatch.StartNew();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = 6,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        };
        IReadOnlyList<GameFolder> folders;
        try { folders = GameLibraries.Find(registry); }
        catch { return names; }
        var seen = 0;
        foreach (var folder in folders)
        {
            try
            {
                var root = ScanRoot(folder);
                if (!Directory.Exists(root)) continue;
                foreach (var file in Directory.EnumerateFiles(root, "*.exe", options))
                {
                    names.Add(Path.GetFileNameWithoutExtension(file));
                    if (++seen >= maxFiles || watch.Elapsed > budget) return names;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* dossier illisible */ }
        }
        return names;
    }

    /// <summary>Noms des processus ouverts. Process.GetProcesses lit la liste de Windows sans ouvrir aucun processus.</summary>
    public static IReadOnlyList<string> ProcessNames()
    {
        var names = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
                names.Add(p.ProcessName);
        return names;
    }
}
