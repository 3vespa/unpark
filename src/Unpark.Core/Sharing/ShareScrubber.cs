using System.Text.RegularExpressions;

namespace Unpark.Core.Sharing;

/// <summary>
/// Retire d'un texte ce qui pourrait identifier la personne ou son réseau, AVANT l'envoi : chemins de fichiers, adresses IP et MAC,
/// adresses e-mail, identifiants Windows (SID), clés de produit, nom du PC, nom d'utilisateur, et les valeurs propres à ce PC
/// (numéros de série, nom du réseau Wi-Fi) lues seulement pour être masquées. Tout devient « [masqué] ».
/// Le rapport ne contient de toute façon que des champs choisis (ShareReportBuilder) : ce filtre protège les textes du diagnostic.
/// </summary>
public sealed class ShareScrubber(string? machineName, string? userName, IEnumerable<string>? secrets = null)
{
    public const string Masked = "[masqué]";
    public const string Folder = Masked, Ip = Masked, Mac = Masked, Pc = Masked, User = Masked, Email = Masked;

    /// <summary>Serveurs publics mesurés par Unpark (Cloudflare, Google, Quad9) : leur adresse ne dit rien de la personne, elle est gardée.</summary>
    public static readonly IReadOnlySet<string> PublicServers = new HashSet<string> { "1.1.1.1", "1.0.0.1", "8.8.8.8", "8.8.4.4", "9.9.9.9" };

    /// <summary>Valeurs de remplissage des fabricants (« To be filled by O.E.M. »…) : ce ne sont pas des numéros de série.</summary>
    private static readonly string[] Filler =
    [
        "to be filled by o.e.m.", "default string", "system serial number", "none", "n/a", "not applicable", "not specified", "123456789",
        "0123456789", "base board serial number", "chassis serial number", "invalid", "unknown",
    ];

    private readonly IReadOnlyList<string> _secrets = (secrets ?? [])
        .Select(x => x?.Trim() ?? "")
        .Where(x => x.Length >= 3 && !Filler.Contains(x, StringComparer.OrdinalIgnoreCase) && x.Distinct().Count() > 1)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Length).ToList();

    // Un chemin peut contenir des espaces (« C:\Users\Jean Dupont\… ») : on retire jusqu'à la ponctuation (; , ( ) « » " :, « — »),
    // quitte à retirer aussi les mots qui suivent ; mieux vaut trop retirer que laisser passer un nom.
    private static readonly Regex DrivePath = new(@"\b[A-Za-z]:\\(?:(?! — )[^\r\n""«»<>|;,():])*", RegexOptions.CultureInvariant);
    private static readonly Regex UncPath = new(@"\\\\[^\s\\""«»<>|;,()]+\\(?:(?! — )[^\r\n""«»<>|;,():])*", RegexOptions.CultureInvariant);
    private static readonly Regex EnvPath = new(@"%[A-Za-z_]+%\\?[^\s""«»<>|;,()]*", RegexOptions.CultureInvariant);
    // Candidat IPv4 : exactement 4 nombres (pas un morceau de « 1.2.3.4.5 »). Gardé tel quel si une partie dépasse 255 ou s'il suit
    // « pilote », « version » ou « v » : c'est un numéro de version (pilotes AMD 27.20.1034.6, NVIDIA 31.0.15.4601, Intel Wi-Fi 22.200.0.6).
    private static readonly Regex Ipv4 = new(@"(?<!\d|\d\.)\d+(?:\.\d+){3}(?!\.?\d)", RegexOptions.CultureInvariant);
    private static readonly Regex VersionWord = new(@"(?:^|[^\p{L}\p{N}])(?:pilotes?|version|v)\s*:?\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // Candidat IPv6 ; gardé seulement s'il contient « :: » ou au moins 3 « : » (une heure « 16:22:04 » n'est pas une adresse).
    private static readonly Regex Ipv6 = new(@"(?<![\w:.])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?:%\w+)?(?![\w:.])", RegexOptions.CultureInvariant);
    private static readonly Regex MacAddress = new(@"\b[0-9A-Fa-f]{2}(?:[:-][0-9A-Fa-f]{2}){5}\b", RegexOptions.CultureInvariant);
    private static readonly Regex Sid = new(@"\bS-1-\d{1,2}(?:-\d+){1,14}\b", RegexOptions.CultureInvariant);
    private static readonly Regex ProductKey = new(@"\b[A-Z0-9]{5}(?:-[A-Z0-9]{5}){4}\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex EmailAddress = new(@"\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b", RegexOptions.CultureInvariant);

    /// <summary>Filtre avec le nom du PC et le nom d'utilisateur de cette session Windows.</summary>
    /// <param name="secrets">Numéros de série, nom du Wi-Fi… de ce PC (voir <c>WmiHardwareInfoApi.Identifiers</c>), à masquer partout.</param>
    public static ShareScrubber ForThisPc(IEnumerable<string>? secrets = null) => new(Environment.MachineName, Environment.UserName, secrets);

    public string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var s = EmailAddress.Replace(text, Email);
        s = UncPath.Replace(s, Folder);
        s = DrivePath.Replace(s, m => Folder + Trailing(m.Value));
        s = EnvPath.Replace(s, Folder);
        s = Sid.Replace(s, Masked);
        s = ProductKey.Replace(s, Masked);
        foreach (var secret in _secrets) s = Literal(s, secret);
        s = MacAddress.Replace(s, Mac);
        s = MaskIpv4(s);
        s = Ipv6.Replace(s, m => m.Value.Contains("::") || m.Value.Count(ch => ch == ':') >= 3 ? Ip : m.Value);
        s = Word(s, machineName, Pc);
        s = Word(s, userName, User);
        return s;
    }

    private static readonly Regex VersionOnly = new(@"^\d+(?:\.\d+){0,5}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Champ qui ne contient qu'un numéro de version (pilote de la carte graphique : « 19.30.25.10 ») : gardé tel quel, jamais pris pour une IP.
    /// Tout autre texte passe par <see cref="Scrub"/>.
    /// </summary>
    public string ScrubVersion(string? text)
    {
        var t = text?.Trim() ?? "";
        return VersionOnly.IsMatch(t) ? t : Scrub(text);
    }

    /// <summary>Adresses IPv4 masquées, sauf serveurs publics et numéros de version (partie au-dessus de 255, ou après « pilote », « version », « v »).</summary>
    private static string MaskIpv4(string s) => Ipv4.Replace(s, m =>
    {
        if (PublicServers.Contains(m.Value)) return m.Value;
        if (m.Value.Split('.').Any(part => part.Length > 3 || int.Parse(part, System.Globalization.CultureInfo.InvariantCulture) > 255)) return m.Value;
        return VersionWord.IsMatch(s.AsSpan(Math.Max(0, m.Index - 24), Math.Min(m.Index, 24))) ? m.Value : Ip;
    });

    /// <summary>Ponctuation de fin de phrase gardée (« dans C:\Jeux. » → « dans [dossier]. »).</summary>
    private static string Trailing(string path)
    {
        var trimmed = path.TrimEnd();
        var end = trimmed.Length;
        while (end > 0 && trimmed[end - 1] is '.' or ':' or '!' or '?') end--;
        return trimmed[end..] + path[trimmed.Length..];
    }

    /// <summary>Valeur exacte (numéro de série, nom du Wi-Fi), sans tenir compte de la casse, jamais au milieu d'un mot plus long.</summary>
    private static string Literal(string s, string value) =>
        Regex.Replace(s, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(value)}(?![\p{{L}}\p{{N}}])", Masked, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Word(string s, string? word, string replacement)
    {
        if (string.IsNullOrWhiteSpace(word) || word.Trim().Length < 3) return s;
        return Regex.Replace(s, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(word.Trim())}(?![\p{{L}}\p{{N}}_])", replacement,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
