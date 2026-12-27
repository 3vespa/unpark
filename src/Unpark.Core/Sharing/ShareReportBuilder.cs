using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Unpark.Core.Diagnostics;
using Unpark.Core.Network;
using Unpark.Core.SystemInfo;

namespace Unpark.Core.Sharing;

/// <summary>
/// Fabrique le rapport à partager à partir du diagnostic (le diagnostic avancé a été retiré en v1.6.4), en ne recopiant que des champs choisis,
/// tous passés par <see cref="ShareScrubber"/>, avec les mêmes longueurs maximales que le Worker. Aucun accès au PC : testé sous Linux.
/// Pas de liste des programmes, des dossiers de jeux, ni du nom de la connexion réseau.
/// </summary>
public static class ShareReportBuilder
{
    public const int Schema = 1;
    // Mêmes limites que worker/reports.js.
    public const int MaxName = 120, MaxValue = 300, MaxExplanation = 1500, MaxSections = 20, MaxChecks = 60, MaxGpus = 4, MaxDisks = 12,
        MaxDisplays = 6, MaxResults = 8;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static ShareReport Build(DiagnosticData? data, IReadOnlyList<DiagSection>? sections, CpuInfo? cpu,
        ShareScrubber scrubber, string appVersion)
    {
        string S(string? text, int max) => Cut(scrubber.Scrub(text), max);
        string? N(string? text, int max) => string.IsNullOrWhiteSpace(text) ? null : S(text.Trim(), max);

        var cpuName = N(cpu?.Name, MaxName);
        var config = new ShareConfig(
            cpuName,
            cpu?.Cores > 0 ? cpu.Cores : null,
            cpu?.Threads > 0 ? cpu.Threads : null,
            (data?.Gpus ?? []).Take(MaxGpus).Select(g => new ShareGpu(S(g.Name, MaxName), string.IsNullOrWhiteSpace(g.DriverVersion) ? null : Cut(scrubber.ScrubVersion(g.DriverVersion), 40))).ToList(),
            Ram(data?.Ram, data?.Board),
            (data?.Disks ?? []).Take(MaxDisks).Select(d => new ShareDisk(S(d.Model, MaxName), S(d.Media, 40), DiskSize(d, data!.Volumes),
                S(d.Health, 20))).ToList(),
            (data?.Displays ?? []).Take(MaxDisplays).Select(d => new ShareDisplay(S(d.Name, MaxName), d.Width, d.Height, d.CurrentHz, d.MaxHz)).ToList(),
            N(Windows(data), MaxName),
            N(Board(data?.Board), MaxName),
            Network(data?.Network, scrubber));

        var quick = (sections ?? []).Select(sec => (sec.Title, Checks: sec.Checks.Where(c => !IsPending(c) && !IsLink(c)).Select(c => WithAllCrashes(c, data)).ToList()))
            .Where(sec => sec.Checks.Count > 0).Take(MaxSections)
            .Select(sec => new ShareSection(S(sec.Title, MaxName),
                sec.Checks.Take(MaxChecks).Select(c => new ShareCheck(S(c.Title, MaxName), Status(c.Status), S(c.Value, MaxValue),
                    N(c.Explanation, MaxExplanation))).ToList())).ToList();

        return new(Schema, Cut(appVersion, 20), (data?.Now ?? DateTime.UtcNow).ToUniversalTime(), config, quick, null);
    }

    /// <summary>Tests faits seulement à la demande (ping sous charge, souris) : absents du rapport tant qu'ils n'ont pas été lancés.</summary>
    public static bool IsPending(DiagCheck c) =>
        c.Value == "Pas encore testé" && c.Title is DiagnosticAnalyzer.BufferbloatTitle or DiagnosticAnalyzer.MousePollingTitle;

    /// <summary>Liens de l'écran (« Voir le Bilan », « Voir avec UserDiag ») : rien à lire dans un rapport.</summary>
    public static bool IsLink(DiagCheck c) => c.Title is DiagnosticAnalyzer.BilanLinkTitle or DiagnosticAnalyzer.UserDiagTitle;

    /// <summary>Rapport : toutes les applis qui ont planté (l'écran n'en montre que 3), jusqu'à 10.</summary>
    private static DiagCheck WithAllCrashes(DiagCheck c, DiagnosticData? data)
    {
        if (c.Title != "Plantages d'applis" || data?.Stability?.AppCrashes is not { Count: > 3 } crashes) return c;
        var list = crashes.OrderByDescending(x => x.Count).Take(10).Select(x => $"{Path.GetFileNameWithoutExtension(x.App)} ({x.Count})");
        return c with { Value = $"{crashes.Sum(x => x.Count)} · {string.Join(", ", list)}{(crashes.Count > 10 ? $", et {crashes.Count - 10} autre(s)" : "")}" };
    }

    /// <summary>
    /// « Copier le rapport » : texte pour Discord, fabriqué à partir du MÊME rapport anonymisé que « Partager » : la config, toutes les lignes,
    /// et l'explication des lignes orange et rouges.
    /// </summary>
    public static string ToText(ShareReport r)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var all = r.Quick.SelectMany(x => x.Checks).ToList();
        int Count(string status) => all.Count(x => x.Status == status);
        var sb = new StringBuilder();
        sb.AppendLine($"**Rapport Unpark {r.App}** — {r.DiagnosedAt.ToLocalTime():dd/MM/yyyy HH:mm}");
        sb.AppendLine($"Résumé : {Count("red")} problème(s), {Count("orange")} point(s) à vérifier, {Count("green")} OK");
        sb.AppendLine("```");
        sb.AppendLine("== PC ==");
        foreach (var line in ConfigLines(r.Config, fr)) sb.AppendLine(line);
        foreach (var section in r.Quick)
        {
            sb.AppendLine();
            sb.AppendLine($"== {section.Title} ==");
            foreach (var check in section.Checks)
            {
                sb.AppendLine($"{Mark(check.Status)} {check.Title} : {check.Value}");
                if (check.Status is "orange" or "red" && !string.IsNullOrWhiteSpace(check.Explanation))
                    sb.AppendLine($"    → {Cut(check.Explanation.Trim(), 400)}");
            }
        }
        sb.AppendLine("```");
        return sb.ToString().TrimEnd();
    }

    private static IEnumerable<string> ConfigLines(ShareConfig c, CultureInfo fr)
    {
        if (c.Cpu is not null) yield return $"Processeur : {c.Cpu}{(c.CpuCores is { } co ? $" ({co} cœurs, {c.CpuThreads} fils)" : "")}";
        foreach (var g in c.Gpus) yield return $"Carte graphique : {g.Name}{(g.Driver is null ? "" : $" (pilote {g.Driver})")}";
        if (c.Ram is { } ram)
            yield return $"RAM : {ram.TotalGb.ToString("0.#", fr)} Go, {ram.Modules} barrette{(ram.Modules > 1 ? "s" : "")}" +
                         $"{(ram.Type is null ? "" : $" {ram.Type}")}{(ram.ConfiguredMts is { } mts ? $" à {mts} MT/s" : "")}" +
                         $"{(ram.DualChannel switch { true => ", double canal", false => ", simple canal", _ => "" })}" +
                         $"{(ram.Xmp is null ? "" : $", XMP {(ram.Xmp == "Active" ? "actif" : "inactif")}")}";
        if (c.Board is not null) yield return $"Carte mère / PC : {c.Board}";
        foreach (var d in c.Disks) yield return $"Disque : {d.Model} ({d.Type}{(d.SizeGb is { } gb ? $", {gb.ToString("0", fr)} Go" : "")}, santé {d.Health})";
        foreach (var d in c.Displays) yield return $"Écran : {d.Name} {d.Width}×{d.Height} à {d.Hz} Hz (max {d.MaxHz} Hz)";
        if (c.Network is { } n)
            yield return $"Réseau : {n.Kind}{(n.WifiBand is null ? "" : $" {n.WifiBand}")}{(n.Adapter is null ? "" : $", {n.Adapter}")}{(n.LinkMbps is { } l ? $", {l} Mb/s" : "")}";
        if (c.Windows is not null) yield return $"Windows : {c.Windows}";
    }

    public static string ToJson(ShareRequest request) => JsonSerializer.Serialize(request, Json);

    /// <summary>Aperçu lisible de ce qui sera envoyé, fabriqué à partir du même rapport (ce qu'on lit est exactement ce qui part).</summary>
    public static string Preview(ShareReport r, ShareFlags flags)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var sb = new StringBuilder();
        var c = r.Config;
        sb.AppendLine($"Unpark {r.App} — diagnostic du {r.DiagnosedAt.ToLocalTime():dd/MM/yyyy HH:mm}");
        sb.AppendLine();
        sb.AppendLine("CONFIG");
        foreach (var line in ConfigLines(c, fr)) sb.AppendLine(line);
        foreach (var section in r.Quick)
        {
            sb.AppendLine();
            sb.AppendLine(section.Title.ToUpper(fr));
            foreach (var check in section.Checks) sb.AppendLine($"{Mark(check.Status)} {check.Title} : {check.Value}");
        }
        if (r.Advanced is { } a)
        {
            sb.AppendLine();
            sb.AppendLine($"DIAGNOSTIC AVANCÉ ({(a.Completed ? "terminé" : a.StopReason ?? "arrêté")})");
            foreach (var res in a.Results) sb.AppendLine($"{Mark(res.Status)} {res.Title} : {res.Value}");
        }
        sb.AppendLine();
        sb.AppendLine("Les explications de chaque ligne sont aussi envoyées (pour le lien). " + MaskedText);
        if (flags.Public)
            sb.AppendLine("Liste publique : seulement la config (sans la carte réseau) et les couleurs / scores, sans aucune valeur ni explication.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Ce qui est remplacé par « [masqué] » (affiché dans l'aperçu).</summary>
    public const string MaskedText = "Remplacés par « [masqué] » : nom d'utilisateur et du PC, chemins de fichiers, adresses IP et MAC, " +
                                     "adresses e-mail, numéros de série, nom du réseau Wi-Fi, identifiants Windows et clés de produit.";

    private static string Mark(string status) => status switch { "green" => "[OK]", "orange" => "[!]", "red" => "[X]", _ => "[i]" };

    internal static string Status(DiagStatus s) => s switch
    {
        DiagStatus.Green => "green", DiagStatus.Orange => "orange", DiagStatus.Red => "red", _ => "info",
    };

    private static ShareRam? Ram(RamData? ram, BoardData? board)
    {
        if (ram is null) return null;
        var modules = ram.Modules.Where(m => m.CapacityBytes > 0).ToList();
        var type = modules.Select(m => m.SmbiosType).FirstOrDefault() switch { 26 => "DDR4", 34 => "DDR5", _ => null };
        var channels = modules.Select(DiagnosticParsers.MemoryChannel).ToList();
        bool? dual = modules.Count switch
        {
            0 => null,
            1 => false,
            _ => channels.All(ch => ch is not null) ? channels.Distinct().Count() > 1 : null,
        };
        // Limité par la plateforme : ni « actif » ni « inactif » (le site n'accepte que ces deux valeurs) → non renseigné.
        var xmp = DiagnosticAnalyzer.Xmp(modules, board) switch { XmpState.Active => "Active", XmpState.Inactive => "Inactive", _ => null };
        return new(Math.Round(ram.TotalBytes / 1073741824.0, 1), modules.Count, type,
            modules.Select(m => m.RatedMts).Where(v => v > 0).DefaultIfEmpty().Max() is var rated and > 0 ? rated : null,
            modules.Select(m => m.ConfiguredMts).Where(v => v > 0).DefaultIfEmpty().Min() is var conf and > 0 ? conf : null,
            dual, xmp);
    }

    private static double? DiskSize(DiskData d, IReadOnlyList<VolumeData> volumes)
    {
        var total = volumes.Where(v => d.DriveLetters.Contains(v.Letter, StringComparer.OrdinalIgnoreCase)).Sum(v => v.TotalBytes);
        return total > 0 ? Math.Round(total / 1e9) : null;
    }

    private static string? Windows(DiagnosticData? d)
    {
        if (d is null) return null;
        var edition = d.Windows?.WindowsEdition;
        return string.IsNullOrWhiteSpace(edition) ? d.WindowsVersion : $"{d.WindowsVersion} ({edition})";
    }

    private static string? Board(BoardData? b)
    {
        if (b is null) return null;
        var board = string.Join(" ", new[] { b.BoardManufacturer, b.BoardProduct }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return board.Length > 0 ? board : string.Join(" ", new[] { b.SystemManufacturer, b.SystemModel }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    private static ShareNetwork? Network(NetworkData? n, ShareScrubber scrubber)
    {
        if (n is null) return null;
        var a = n.Adapter;
        var kind = (a?.Kind, n.IsWifi) switch { (NetKind.Ethernet, _) => "Ethernet", (NetKind.Wifi, _) or (null, true) => "Wi-Fi", (null, false) => "Ethernet", _ => "Autre" };
        var band = n.Wifi?.Band switch { WifiBand.Ghz24 => "2,4 GHz", WifiBand.Ghz5 => "5 GHz", WifiBand.Ghz6 => "6 GHz", _ => null };
        int? link = a?.LinkSpeedBps > 0 ? (int)Math.Min(int.MaxValue, a.LinkSpeedBps / 1_000_000) : null;
        // Description = modèle de la carte ; jamais a.Name (nom de la connexion, modifiable par l'utilisateur).
        return new(string.IsNullOrWhiteSpace(a?.Description) ? null : Cut(scrubber.Scrub(a.Description), MaxName), kind, link, band);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
