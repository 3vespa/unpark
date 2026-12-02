using System.Runtime.Versioning;
using System.Text.Json;
using Unpark.Core.Diagnostics;
using Unpark.Core.Registry;

namespace Unpark.Core.Gaming;

/// <summary>
/// Dossiers où sont installés les jeux : Steam, Epic Games, Riot (Valorant, League of Legends), Battle.net, EA app, Ubisoft Connect, Xbox.
/// LECTURE SEULE : fichiers des lanceurs et entrées « Applications installées », jamais les fichiers des jeux eux-mêmes.
/// Sert au Diagnostic (jeux sur disque dur) et au réglage d'indexation.
/// </summary>
public static class GameLibraries
{
    /// <summary>Lanceur d'après l'éditeur indiqué dans « Applications installées », ou null (pas un éditeur de jeux suivi).</summary>
    public static string? LauncherForPublisher(string? publisher) => publisher?.Trim() switch
    {
        null or "" => null,
        var p when p.StartsWith("Blizzard", StringComparison.OrdinalIgnoreCase) => "Battle.net",
        var p when p.StartsWith("Electronic Arts", StringComparison.OrdinalIgnoreCase) => "EA app",
        var p when p.StartsWith("Ubisoft", StringComparison.OrdinalIgnoreCase) => "Ubisoft Connect",
        var p when p.StartsWith("Riot Games", StringComparison.OrdinalIgnoreCase) => "Riot Games",
        _ => null,
    };

    /// <summary>Dossiers des jeux Riot dans RiotClientInstalls.json (clés de « associated_client »).</summary>
    public static IReadOnlyList<string> ParseRiotInstalls(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("associated_client", out var clients) || clients.ValueKind != JsonValueKind.Object) return [];
            return clients.EnumerateObject()
                .Select(p => p.Name.Replace('/', '\\').TrimEnd('\\'))
                .Where(p => p.Length >= 3 && p[1] == ':')
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Retire les doublons et les dossiers contenus dans un autre dossier de la liste (un seul chemin par bibliothèque).</summary>
    public static IReadOnlyList<GameFolder> Deduplicate(IEnumerable<GameFolder> folders)
    {
        static string Norm(string p) => p.Replace('/', '\\').TrimEnd('\\') + "\\";
        var list = folders.Where(f => f.Path.Length >= 3).GroupBy(f => Norm(f.Path), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        return list.Where(f => !list.Any(o => !ReferenceEquals(o, f) && Norm(f.Path).StartsWith(Norm(o.Path), StringComparison.OrdinalIgnoreCase)
                                              && Norm(f.Path).Length > Norm(o.Path).Length)).ToList();
    }

    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<GameFolder> Find(IRegistry registry)
    {
        var list = new List<GameFolder>();
        void Try(Action read) { try { read(); } catch { /* lanceur absent ou fichier illisible */ } }

        Try(() =>
        {
            var steam = registry.Get(new RegPath(RegHive.CurrentUser, @"Software\Valve\Steam", "SteamPath"))?.Text;
            if (steam is null) return;
            var vdf = Path.Combine(steam.Replace('/', '\\'), "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf)) list.AddRange(DiagnosticParsers.ParseSteamLibraries(File.ReadAllText(vdf)).Select(p => new GameFolder("Steam", p)));
        });
        Try(() =>
        {
            var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(epic)) return;
            foreach (var item in Directory.EnumerateFiles(epic, "*.item"))
                if (DiagnosticParsers.ParseEpicManifest(File.ReadAllText(item)) is { } location) list.Add(new GameFolder("Epic Games", location));
        });
        Try(() =>
        {
            var riot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "RiotClientInstalls.json");
            if (File.Exists(riot)) list.AddRange(ParseRiotInstalls(File.ReadAllText(riot)).Where(Directory.Exists).Select(p => new GameFolder("Riot Games", p)));
        });
        // Battle.net, EA app, Ubisoft Connect (et Riot) : jeux déclarés dans « Applications installées » avec leur dossier.
        Try(() =>
        {
            foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            {
                using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var app = uninstall.OpenSubKey(name);
                    if (LauncherForPublisher(app?.GetValue("Publisher") as string) is not { } launcher) continue;
                    if (app?.GetValue("InstallLocation") is string location && location.Length >= 3 && Directory.Exists(location))
                        list.Add(new GameFolder(launcher, location.Trim('"')));
                }
            }
        });
        // Xbox (Game Pass, Microsoft Store) : dossier « XboxGames » à la racine des disques.
        Try(() =>
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var xbox = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                if (Directory.Exists(xbox)) list.Add(new GameFolder("Xbox", xbox));
            }
        });
        return Deduplicate(list);
    }
}
