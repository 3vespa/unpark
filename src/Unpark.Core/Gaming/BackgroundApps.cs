namespace Unpark.Core.Gaming;

/// <summary>Overlay ou programme connu pour travailler pendant les parties, avec où le régler dans ses propres paramètres.</summary>
public sealed record BackgroundApp(string Label, string Advice);

/// <summary>
/// Overlays et programmes lourds reconnus d'après le NOM de leurs processus (liste du système : aucun processus n'est ouvert).
/// Unpark ne modifie jamais leurs réglages : il dit seulement où les changer. Leur effet dépend du jeu : souvent nul, parfois des
/// saccades (overlays qui s'injectent dans le jeu, logiciels RGB qui interrogent le matériel en continu, enregistrement permanent).
/// </summary>
public static class BackgroundApps
{
    private static readonly (string[] Processes, BackgroundApp App)[] Known =
    [
        (["Discord"], new("Discord", "overlay en jeu : Discord → Paramètres → Overlay de jeu, à désactiver si tu ne t'en sers pas")),
        (["NVIDIA Overlay"], new("Overlay NVIDIA", "NVIDIA App → Paramètres → Overlay, à désactiver si tu n'enregistres pas")),
        (["RadeonSoftware", "AMDRSServ"], new("AMD Software", "overlay et enregistrement : AMD Software → Paramètres → Préférences et Enregistrement")),
        (["RTSS"], new("RivaTuner Statistics Server", "utile comme limiteur de FPS ; l'affichage à l'écran ajoute un peu de travail")),
        (["MSIAfterburner"], new("MSI Afterburner", "surveillance du matériel : règle l'intervalle d'interrogation à 1000 ms ou plus")),
        (["obs64", "obs32"], new("OBS Studio", "la capture coûte des performances : ferme-le si tu ne diffuses ou n'enregistres pas")),
        (["Overwolf"], new("Overwolf", "overlay en jeu : à fermer si tu ne t'en sers pas pendant la partie")),
        (["Medal"], new("Medal", "enregistrement en continu : à couper si tu n'en as pas besoin")),
        (["wallpaper32", "wallpaper64"], new("Wallpaper Engine", "vérifie « Autres applications en plein écran → Pause » dans ses paramètres")),
        (["iCUE"], new("Corsair iCUE", "logiciel RGB : réduis les effets ou ferme-le pendant les parties si tu constates des saccades")),
        (["ArmouryCrate", "ArmouryCrateControlInterface"], new("ASUS Armoury Crate", "logiciel constructeur : désactive les effets lumineux inutiles")),
        (["Razer Synapse 3", "Razer Synapse", "RazerCentral"], new("Razer Synapse", "logiciel RGB : réduis les effets pendant les parties")),
        (["SignalRgb"], new("SignalRGB", "logiciel RGB : les effets animés sollicitent le processeur en continu")),
        (["lghub", "lghub_agent"], new("Logitech G HUB", "logiciel de périphériques : ferme les effets lumineux inutiles")),
    ];

    /// <summary>Programmes reconnus parmi les processus en cours, sans doublon, dans l'ordre de la liste. Les anti-triche ne sont jamais listés.</summary>
    public static IReadOnlyList<BackgroundApp> Identify(IEnumerable<string> processNames)
    {
        var running = processNames.Where(n => !AntiCheat.IsAntiCheatProcess(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Known.Where(k => k.Processes.Any(running.Contains)).Select(k => k.App).ToList();
    }
}
