using Unpark.Core.Diagnostics;
using Unpark.Core.Registry;

namespace Unpark.Core.Gaming;

/// <summary>
/// Lecture (seule) des réglages de Windows qui comptent en jeu, pour le Diagnostic : optimisations des jeux en fenêtré, fréquence
/// d'actualisation variable, captures de la Xbox Game Bar, accélération de la souris, carte graphique choisie pour chaque jeu.
/// </summary>
public static class GamingState
{
    public static readonly RegPath GameDvrEnabled = new(RegHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
    public static readonly RegPath AppCaptureEnabled = new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
    public static readonly RegPath HistoricalCaptureEnabled = new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled");
    public static readonly RegPath MouseSpeed = new(RegHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed");
    private const string GpuPreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    private static Dictionary<string, string> Global(IRegistry r) => WindowedGamesSetting.Parse(r.Get(WindowedGamesSetting.ValuePath)?.Text);

    /// <summary>Optimisations pour les jeux en fenêtré (Windows 11 22H2 et plus) ; null si elles n'existent pas sur cette version.</summary>
    public static bool? WindowedOptimizations(IRegistry r, int windowsBuild) =>
        windowsBuild >= WindowedGamesSetting.MinBuild ? Global(r).TryGetValue("SwapEffectUpgradeEnable", out var v) && v == "1" : null;

    /// <summary>Optimisations pour les jeux en fenêtré coupées explicitement (SwapEffectUpgradeEnable=0, par Paramètres ou un autre outil).</summary>
    public static bool WindowedOptimizationsForcedOff(IRegistry r, int windowsBuild) =>
        windowsBuild >= WindowedGamesSetting.MinBuild && Global(r).TryGetValue("SwapEffectUpgradeEnable", out var v) && v == "0";

    /// <summary>« Fréquence d'actualisation variable » de Paramètres → Graphiques (désactivée par défaut). Le réglage n'apparaît qu'avec un écran compatible.</summary>
    public static bool VariableRefreshRate(IRegistry r) => Global(r).TryGetValue("VRROptimizeEnable", out var v) && v == "1";

    /// <summary>Captures de la Game Bar possibles (Win+Alt+R) : oui par défaut, non si Windows ou Unpark les a coupées.</summary>
    public static bool GameBarCaptures(IRegistry r) =>
        r.Get(GameDvrEnabled) is not { Number: 0 } && r.Get(AppCaptureEnabled) is not { Number: 0 };

    /// <summary>Enregistrement en arrière-plan (« Enregistrer ce qui vient de se passer ») : désactivé par défaut.</summary>
    public static bool GameBarBackgroundRecording(IRegistry r) => GameBarCaptures(r) && r.Get(HistoricalCaptureEnabled) is { Number: not 0 };

    /// <summary>« Améliorer la précision du pointeur » (activé par défaut dans Windows).</summary>
    public static bool MouseAcceleration(IRegistry r) => (r.Get(MouseSpeed)?.Text ?? "1").Trim() != "0";

    /// <summary>Choix de carte graphique enregistrés pour les exe situés dans un dossier de jeux.</summary>
    public static IReadOnlyList<GameGpuPreference> GameGpuPreferences(IRegistry r, IReadOnlyList<string> gameFolders)
    {
        static string Norm(string p) => p.Replace('/', '\\').TrimEnd('\\') + "\\";
        var folders = gameFolders.Select(Norm).ToList();
        var list = new List<GameGpuPreference>();
        foreach (var name in r.ValueNames(RegHive.CurrentUser, GpuPreferencesKey))
        {
            if (name == "DirectXUserGlobalSettings" || !folders.Any(f => name.StartsWith(f, StringComparison.OrdinalIgnoreCase))) continue;
            var pairs = WindowedGamesSetting.Parse(r.Get(new RegPath(RegHive.CurrentUser, GpuPreferencesKey, name))?.Text);
            if (pairs.TryGetValue("GpuPreference", out var v) && int.TryParse(v, out var pref) && pref is 1 or 2)
            {
                var path = name.Replace('/', '\\');
                list.Add(new GameGpuPreference(path[(path.LastIndexOf('\\') + 1)..], pref));
            }
        }
        return list;
    }
}
