using System.Text.RegularExpressions;

namespace Unpark.Core.Sharing;

/// <summary>
/// Retire d'un texte ce qui pourrait identifier la personne ou son réseau, AVANT l'envoi : chemins de fichiers, adresses IP et MAC,
/// adresses e-mail, nom du PC, nom d'utilisateur. Le rapport ne contient de toute façon que des champs choisis (ShareReportBuilder) :
/// ce filtre protège les textes du diagnostic qui citent des dossiers ou des programmes.
/// </summary>
public sealed class ShareScrubber(string? machineName, string? userName)
{
    public const string Folder = "[dossier]", Ip = "[IP]", Mac = "[MAC]", Pc = "[PC]", User = "[utilisateur]", Email = "[e-mail]";

    // Un chemin peut contenir des espaces (« C:\Users\Jean Dupont\… ») : on retire jusqu'à la ponctuation (; , ( ) « » " :, « — »),
    // quitte à retirer aussi les mots qui suivent ; mieux vaut trop retirer que laisser passer un nom.
    private static readonly Regex DrivePath = new(@"\b[A-Za-z]:\\(?:(?! — )[^\r\n""«»<>|;,():])*", RegexOptions.CultureInvariant);
    private static readonly Regex UncPath = new(@"\\\\[^\s\\""«»<>|;,()]+\\(?:(?! — )[^\r\n""«»<>|;,():])*", RegexOptions.CultureInvariant);
    private static readonly Regex EnvPath = new(@"%[A-Za-z_]+%\\?[^\s""«»<>|;,()]*", RegexOptions.CultureInvariant);
    private static readonly Regex Ipv4 = new(@"\b(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}\b", RegexOptions.CultureInvariant);
    // Candidat IPv6 ; gardé seulement s'il contient « :: » ou au moins 3 « : » (une heure « 16:22:04 » n'est pas une adresse).
    private static readonly Regex Ipv6 = new(@"(?<![\w:.])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?:%\w+)?(?![\w:.])", RegexOptions.CultureInvariant);
    private static readonly Regex MacAddress = new(@"\b[0-9A-Fa-f]{2}(?:[:-][0-9A-Fa-f]{2}){5}\b", RegexOptions.CultureInvariant);
    private static readonly Regex EmailAddress = new(@"\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b", RegexOptions.CultureInvariant);

    /// <summary>Filtre avec le nom du PC et le nom d'utilisateur de cette session Windows.</summary>
    public static ShareScrubber ForThisPc() => new(Environment.MachineName, Environment.UserName);

    public string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var s = EmailAddress.Replace(text, Email);
        s = UncPath.Replace(s, Folder);
        s = DrivePath.Replace(s, m => Folder + Trailing(m.Value));
        s = EnvPath.Replace(s, Folder);
        s = MacAddress.Replace(s, Mac);
        s = Ipv4.Replace(s, Ip);
        s = Ipv6.Replace(s, m => m.Value.Contains("::") || m.Value.Count(ch => ch == ':') >= 3 ? Ip : m.Value);
        s = Word(s, machineName, Pc);
        s = Word(s, userName, User);
        return s;
    }

    /// <summary>Ponctuation de fin de phrase gardée (« dans C:\Jeux. » → « dans [dossier]. »).</summary>
    private static string Trailing(string path)
    {
        var trimmed = path.TrimEnd();
        var end = trimmed.Length;
        while (end > 0 && trimmed[end - 1] is '.' or ':' or '!' or '?') end--;
        return trimmed[end..] + path[trimmed.Length..];
    }

    private static string Word(string s, string? word, string replacement)
    {
        if (string.IsNullOrWhiteSpace(word) || word.Trim().Length < 3) return s;
        return Regex.Replace(s, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(word.Trim())}(?![\p{{L}}\p{{N}}_])", replacement,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
