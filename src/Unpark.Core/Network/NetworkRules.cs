using System.Text.RegularExpressions;

namespace Unpark.Core.Network;

/// <summary>
/// Règles pures (testées sans Windows) : quelles propriétés avancées sont des économies d'énergie, quelle valeur les coupe,
/// quelle valeur réduit le roaming Wi-Fi ou préfère la bande 5 GHz, et comment reconnaître un VPN.
/// Seulement des propriétés officielles exposées par le pilote de la carte (celles de l'onglet « Avancé ») : aucun réglage TCP caché.
/// </summary>
public static class NetworkRules
{
    // ---------- Économies d'énergie de la carte (Ethernet surtout) ----------

    /// <summary>
    /// Mots-clés connus : *EEE et *SelectiveSuspend sont standardisés par Microsoft ; les autres viennent des pilotes Intel et Realtek
    /// (Ethernet économe en énergie, Green Ethernet, Advanced EEE, Power Saving Mode, Giga Lite, System Idle Power Saver, Ultra Low Power).
    /// </summary>
    private static readonly HashSet<string> PowerSavingKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "*EEE", "EEE", "AdvancedEEE", "EEELinkAdvertisement", "EnableGreenEthernet", "GreenEthernet",
        "PowerSavingMode", "GigaLite", "*SelectiveSuspend", "SipsEnabled", "ULPMode",
    };

    /// <summary>Noms affichés reconnus quand le pilote utilise un mot-clé maison (anglais et français).</summary>
    private static readonly Regex PowerSavingName = new(
        @"energy[- ]efficient ethernet|green ethernet|power saving mode|économe en énergie|economie d'énergie|économie d'énergie|giga lite|system idle power saver|ultra low power",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Jamais touchées : réveil par le réseau (Wake on LAN), qui n'a aucun effet en jeu.</summary>
    private static readonly Regex WakeName = new(@"wake|réveil|wol\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex DisabledText = new(
        @"^\s*(\d+\.\s*)?(disabled?|off|désactivée?|désactiver|arrêt|aus|deaktiviert)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsPowerSaving(NetAdvancedProperty p) =>
        !WakeName.IsMatch(p.DisplayName) && !p.Keyword.Contains("Wake", StringComparison.OrdinalIgnoreCase)
        && (PowerSavingKeywords.Contains(p.Keyword) || PowerSavingName.IsMatch(p.DisplayName));

    /// <summary>Valeur qui désactive la propriété (celle que le pilote affiche « Désactivé »), ou null si on ne la trouve pas sans deviner.</summary>
    public static string? DisabledValue(NetAdvancedProperty p)
    {
        for (var i = 0; i < p.ValidRegistryValues.Count && i < p.ValidDisplayValues.Count; i++)
            if (DisabledText.IsMatch(p.ValidDisplayValues[i])) return p.ValidRegistryValues[i];
        // Interrupteur 0/1 sans texte reconnaissable : 0 = désactivé (convention des mots-clés standardisés).
        var values = p.ValidRegistryValues.OrderBy(v => v, StringComparer.Ordinal).ToList();
        return values.SequenceEqual(["0", "1"]) ? "0" : null;
    }

    /// <summary>Économie d'énergie actuellement active, avec la valeur qui la coupe ; null sinon.</summary>
    public static string? PowerSavingFix(NetAdvancedProperty p) =>
        IsPowerSaving(p) && DisabledValue(p) is { } off && off != p.RegistryValue ? off : null;

    // ---------- Wi-Fi : roaming et bande préférée ----------

    private static readonly HashSet<string> RoamingKeywords = new(StringComparer.OrdinalIgnoreCase)
        { "RoamAggressiveness", "RoamingAggressiveness", "*RoamAggressiveness" };
    private static readonly Regex RoamingName = new(@"roaming aggressiveness|agressivité de l'itinérance|agressivité du roaming|roam(ing)? sensitivity",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LowestText = new(@"lowest|le plus bas|la plus basse|minimum|très faible|plus faible", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> BandKeywords = new(StringComparer.OrdinalIgnoreCase)
        { "RoamingPreferredBandType", "*PreferredBand", "PreferredBand", "BandPreference" };
    private static readonly Regex BandName = new(@"preferred band|bande préférée|préférence de bande|band preference", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Prefer5Text = new(@"(prefer|préf).*\b5\s*(ghz|g)\b|\b5\s*(ghz|g)\b.*(prefer|préf)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Mentions6 = new(@"\b6\s*(ghz|g)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsRoaming(NetAdvancedProperty p) => RoamingKeywords.Contains(p.Keyword) || RoamingName.IsMatch(p.DisplayName);
    public static bool IsPreferredBand(NetAdvancedProperty p) => BandKeywords.Contains(p.Keyword) || BandName.IsMatch(p.DisplayName);

    /// <summary>Valeur « roaming le moins agressif » (jamais « désactivé ») : texte « Lowest » du pilote, sinon la plus petite valeur numérique.</summary>
    public static string? LowestRoamingValue(NetAdvancedProperty p)
    {
        var pairs = p.ValidRegistryValues.Zip(p.ValidDisplayValues, (v, d) => (Value: v, Display: d))
            .Where(x => !DisabledText.IsMatch(x.Display)).ToList();
        if (pairs.FirstOrDefault(x => LowestText.IsMatch(x.Display)) is { Value: not null } lowest) return lowest.Value;
        var numbers = pairs.Select(x => (x.Value, N: int.TryParse(x.Value, out var n) ? n : (int?)null)).Where(x => x.N is not null).ToList();
        return numbers.Count >= 2 ? numbers.MinBy(x => x.N)!.Value : null;
    }

    /// <summary>Valeur « préférer la bande 5 GHz », ou null si le pilote ne la propose pas.</summary>
    public static string? Prefer5GhzValue(NetAdvancedProperty p)
    {
        for (var i = 0; i < p.ValidRegistryValues.Count && i < p.ValidDisplayValues.Count; i++)
            if (Prefer5Text.IsMatch(p.ValidDisplayValues[i]) && !Mentions6.IsMatch(p.ValidDisplayValues[i])) return p.ValidRegistryValues[i];
        return null;
    }

    /// <summary>La préférence actuelle vise déjà le 6 GHz : on n'y touche pas (ce serait un recul).</summary>
    public static bool PrefersSixGhz(NetAdvancedProperty p) => Mentions6.IsMatch(p.DisplayValue) && Regex.IsMatch(p.DisplayValue, "prefer|préf", RegexOptions.IgnoreCase);

    /// <summary>
    /// Changements Wi-Fi proposés pour une propriété : roaming au plus bas ; bande 5 GHz préférée, sauf si la carte
    /// est connectée en 6 GHz ou préfère déjà le 6 GHz. null si rien à changer.
    /// </summary>
    public static string? WifiFix(NetAdvancedProperty p, WifiBand currentBand)
    {
        if (IsRoaming(p)) return LowestRoamingValue(p) is { } low && low != p.RegistryValue ? low : null;
        if (IsPreferredBand(p))
        {
            if (currentBand == WifiBand.Ghz6 || PrefersSixGhz(p)) return null;
            return Prefer5GhzValue(p) is { } five && five != p.RegistryValue ? five : null;
        }
        return null;
    }

    // ---------- Wi-Fi : bande et signal ----------

    /// <summary>Bande à partir de la fréquence centrale (en kHz, comme la donne l'API Wi-Fi de Windows).</summary>
    public static WifiBand BandFromFrequencyKhz(long khz) => khz switch
    {
        >= 2_400_000 and < 2_500_000 => WifiBand.Ghz24,
        >= 5_150_000 and < 5_925_000 => WifiBand.Ghz5,
        >= 5_925_000 and <= 7_125_000 => WifiBand.Ghz6,
        _ => WifiBand.Unknown,
    };

    /// <summary>Bande à partir du canal seul (secours) : 1-14 = 2,4 GHz ; au-delà, 5 GHz (le 6 GHz ne se distingue pas par le canal).</summary>
    public static WifiBand BandFromChannel(int channel) => channel switch
    {
        >= 1 and <= 14 => WifiBand.Ghz24,
        >= 32 and <= 177 => WifiBand.Ghz5,
        _ => WifiBand.Unknown,
    };

    public static string BandText(WifiBand band) => band switch
    {
        WifiBand.Ghz24 => "2,4 GHz",
        WifiBand.Ghz5 => "5 GHz",
        WifiBand.Ghz6 => "6 GHz",
        _ => "bande inconnue",
    };

    /// <summary>Qualité Windows (0-100) → dBm approximatif, quand la puissance n'est pas donnée : 0 % ≈ -100 dBm, 100 % ≈ -50 dBm.</summary>
    public static int QualityToDbm(int quality) => Math.Clamp(quality, 0, 100) / 2 - 100;

    // ---------- Connexion limitée (forfait) ----------

    /// <summary>
    /// Coût de la connexion selon Windows (NLM_CONNECTION_COST) : limitée si le forfait est fixe ou variable, en itinérance,
    /// proche ou au-delà de sa limite. 0 (inconnu) ou « illimitée » : pas limitée.
    /// </summary>
    public static bool IsMeteredCost(uint cost) =>
        (cost & (0x2u /* FIXED */ | 0x4u /* VARIABLE */ | 0x10000u /* OVERDATALIMIT */ | 0x40000u /* ROAMING */ | 0x80000u /* APPROACHINGDATALIMIT */)) != 0;

    // ---------- VPN et cartes virtuelles ----------

    private static readonly Regex VpnText = new(
        @"wireguard|wintun|tap-windows|\btap\b|openvpn|nordlynx|nordvpn|protonvpn|proton vpn|mullvad|expressvpn|surfshark|cyberghost|windscribe|" +
        @"private internet access|\bpia\b|tunnelbear|hotspot shield|anyconnect|cisco|fortinet|forticlient|globalprotect|pangp|zscaler|" +
        @"zerotier|tailscale|hamachi|radmin|softether|\bvpn\b|ikev2|l2tp|pptp|sstp",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Carte d'un VPN ou d'un réseau virtuel privé (ZeroTier, Tailscale, Hamachi…), d'après son nom ou sa description.</summary>
    public static bool IsVpn(string name, string description) => VpnText.IsMatch(name) || VpnText.IsMatch(description);

    private static readonly Regex VirtualText = new(
        @"hyper-v|vethernet|virtualbox|vmware|\bwsl\b|loopback|bluetooth|wan miniport|teredo|isatap|6to4|kernel debug|npcap|wi-fi direct|microsoft wi-fi direct",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsVirtual(string name, string description) => IsVpn(name, description) || VirtualText.IsMatch(name) || VirtualText.IsMatch(description);
}
