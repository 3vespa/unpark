using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Unpark.Core.Repair;

/// <summary>
/// Texte de la console de « Réparer Windows » (v1.7.1) : décodage des octets écrits par les commandes de Windows, lignes réécrites
/// par « \r » (pourcentages de sfc et de DISM), et pourcentage en cours. Fonctions pures, testées sous Linux.
/// <list type="bullet">
/// <item>sfc écrit en UTF-16 LE (sans BOM) quand sa sortie est redirigée ;</item>
/// <item>chkdsk et DISM écrivent dans la page de codes OEM de la console (850 en français, 437 en anglais) ;</item>
/// <item>un texte UTF-8 valide qui contient des caractères non ASCII est lu en UTF-8.</item>
/// </list>
/// </summary>
public static partial class ConsoleText
{
    static ConsoleText() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Décode tous les octets reçus d'une commande (relu en entier à chaque morceau : quelques dizaines de Ko au plus).</summary>
    public static string Decode(ReadOnlySpan<byte> bytes, int oemCodePage)
    {
        if (bytes.Length == 0) return "";
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes[2..(2 + (bytes.Length - 2) / 2 * 2)]);
        if (LooksUtf16(bytes)) return Encoding.Unicode.GetString(bytes[..(bytes.Length / 2 * 2)]);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes[3..]);
        if (HasNonAscii(bytes) && IsStrictUtf8(bytes)) return Encoding.UTF8.GetString(bytes);
        return Oem(oemCodePage).GetString(bytes);
    }

    /// <summary>UTF-16 LE sans BOM : beaucoup d'octets nuls aux positions impaires (texte latin), presque aucun aux positions paires.</summary>
    public static bool LooksUtf16(ReadOnlySpan<byte> bytes)
    {
        var n = Math.Min(bytes.Length / 2, 256);
        if (n < 2) return false;
        int oddZero = 0, evenZero = 0;
        for (var i = 0; i < n; i++)
        {
            if (bytes[2 * i] == 0) evenZero++;
            if (bytes[2 * i + 1] == 0) oddZero++;
        }
        return oddZero >= n * 0.4 && evenZero <= n * 0.1;
    }

    private static bool HasNonAscii(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes) if (b >= 0x80) return true;
        return false;
    }

    private static bool IsStrictUtf8(ReadOnlySpan<byte> bytes)
    {
        // Un morceau peut couper un caractère : jusqu'à 3 octets incomplets à la fin sont tolérés.
        for (var cut = 0; cut <= Math.Min(3, bytes.Length - 1); cut++)
        {
            try
            {
                _ = new UTF8Encoding(false, true).GetString(bytes[..^cut]);
                return true;
            }
            catch (DecoderFallbackException) { }
        }
        return false;
    }

    private static Encoding Oem(int codePage)
    {
        try { return Encoding.GetEncoding(codePage is > 0 ? codePage : 850); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return Encoding.GetEncoding(850); }
    }

    /// <summary>
    /// Lignes telles que la console les montre : « \r\n » et « \n » passent à la ligne, un « \r » seul réécrit la ligne en cours
    /// (seul le dernier texte non vide est gardé). Les lignes vides en double sont fusionnées.
    /// </summary>
    public static IReadOnlyList<string> Lines(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\r\n", "\n").Replace("\r\n", "\n").Split('\n'))
        {
            var parts = raw.Split('\r');
            var line = parts.LastOrDefault(p => p.Trim().Length > 0) ?? "";
            line = line.Replace("\0", "").TrimEnd();
            if (line.Length == 0 && (lines.Count == 0 || lines[^1].Length == 0)) continue;
            lines.Add(line);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>Dernier pourcentage écrit (« [====  45.0% ] » de DISM, « Vérification 45 % terminée. » de sfc), ou null.</summary>
    public static double? LastPercent(string text)
    {
        var matches = PercentRegex().Matches(text);
        for (var i = matches.Count - 1; i >= 0; i--)
        {
            if (double.TryParse(matches[i].Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 100)
                return p;
        }
        return null;
    }

    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d+)?)\s?%")]
    private static partial Regex PercentRegex();

    /// <summary>Texte simplifié pour la lecture des résultats : minuscules, apostrophes droites, espaces fines et insécables en espace.</summary>
    public static string Normalize(string text) =>
        text.Replace('\u2019', '\'').Replace('\u00A0', ' ').Replace('\u202F', ' ').ToLowerInvariant();
}
