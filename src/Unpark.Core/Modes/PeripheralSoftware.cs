namespace Unpark.Core.Modes;

/// <summary>
/// Liste protégée du mode Maximal (choix de l'utilisateur, 10/12/2026) : les logiciels RGB et de périphériques (souris, clavier, casque),
/// leurs services, leurs entrées de démarrage, leurs tâches et leurs programmes de mise à jour ne sont jamais touchés ni mis en manuel.
/// Après le mode Maximal, le RGB et les profils de périphériques marchent exactement comme avant. Unpark ne touche jamais aux pilotes.
/// Reconnaissance par l'éditeur ou par des mots du nom, du nom affiché ou du chemin : les noms exacts des services changent d'une version
/// à l'autre, donc la liste est volontairement large (dans le doute, on ne touche pas).
/// </summary>
public static class PeripheralSoftware
{
    /// <summary>Éditeurs de logiciels RGB et de périphériques (comparaison sans casse, sur une partie du nom).</summary>
    public static readonly IReadOnlyList<string> Publishers =
    [
        "Corsair", "Razer", "Logitech", "Logi ", "ASUSTeK", "ASUS", "Micro-Star", "MSI", "NZXT", "WhirlwindFX", "Whirlwind FX", "SignalRGB",
        "OpenRGB", "SteelSeries", "HyperX", "Kingston", "Wooting", "Roccat", "Turtle Beach", "Glorious", "Cooler Master", "HP Inc", "Elgato",
        "G.Skill", "Gigabyte", "AORUS", "ASRock", "Lian Li", "Thermaltake", "EVGA", "Alienware", "Redragon", "Endgame Gear", "Zowie",
        "Pulsar", "Lamzu", "Finalmouse", "Ducky", "Keychron", "Xtrfy", "Sharkoon", "Mad Catz", "Cherry", "Fnatic", "Nahimic",
    ];

    /// <summary>Mots des noms de logiciels, de services et de chemins (comparaison sans casse).</summary>
    public static readonly IReadOnlyList<string> Markers =
    [
        // Logiciels cités par l'utilisateur
        "iCUE", "Corsair", "Razer", "Synapse", "Chroma", "RzActionSvc", "Logitech", "LGHUB", "G HUB", "GHUB", "logi_", "LogiOptions", "Logi Options",
        "Armoury", "ArmouryCrate", "AURA", "LightingService", "ROG ", "ROGLive", "MSI Center", "MSI_", "MSIService", "Mystic", "Dragon Center",
        "NZXT", "CAM", "SignalRGB", "Signal RGB", "OpenRGB", "SteelSeries", "GG.exe", "SteelSeriesGG", "SteelSeriesEngine", "HyperX", "NGENUITY",
        "Wooting", "Wootility",
        // Utilitaires de souris, de clavier, de casque et RGB en général
        "RGB", "Lighting", "LED", "Mouse", "Keyboard", "Headset", "Macro", "Fusion", "RGBFusion", "Polychrome", "JackNet", "Roccat", "Swarm",
        "Turtle Beach", "Glorious", "MasterPlus", "Elgato", "Stream Deck", "StreamDeck", "Trident Z", "Thermaltake", "TT RGB", "L-Connect",
        "Precision X", "AlienFX", "Alienware Command", "Nahimic", "Sonic Studio", "Wave Link", "Mad Catz", "Keychron", "Via", "QMK",
    ];

    /// <summary>
    /// Raison de protection (texte affiché) si l'élément appartient à un logiciel RGB ou de périphérique, null sinon.
    /// <paramref name="texts"/> : nom du service ou de l'entrée, nom affiché, commande ou chemin du fichier.
    /// </summary>
    public static string? Protection(string? publisher, params string?[] texts)
    {
        if (!string.IsNullOrWhiteSpace(publisher) && Publishers.Any(p => publisher.Contains(p, StringComparison.OrdinalIgnoreCase)))
            return Reason;
        foreach (var t in texts)
        {
            if (string.IsNullOrWhiteSpace(t)) continue;
            if (Markers.Any(m => ContainsWord(t, m))) return Reason;
        }
        return null;
    }

    public const string Reason =
        "Logiciel RGB ou de périphérique (souris, clavier, casque) : jamais touché par le mode Maximal, pour que l'éclairage et les profils marchent comme avant.";

    /// <summary>
    /// Le mot apparaît-il dans le texte ? Les mots courts (3 lettres ou moins, ou en majuscules comme « CAM », « LED », « Via ») doivent être
    /// entourés de séparateurs : « CAM » protège « NZXT CAM » ou « CAM.exe », pas « Camtasia ». Les mots longs suffisent tels quels.
    /// </summary>
    internal static bool ContainsWord(string text, string marker)
    {
        if (marker.Length > 4 || marker.Contains(' ') || marker.EndsWith('_') || marker.Contains('.'))
            return text.Contains(marker, StringComparison.OrdinalIgnoreCase);
        var i = 0;
        while ((i = text.IndexOf(marker, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var before = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            var end = i + marker.Length;
            var after = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after) return true;
            i = end;
        }
        return false;
    }
}
