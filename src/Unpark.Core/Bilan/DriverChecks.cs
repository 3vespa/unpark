using Unpark.Core.Diagnostics;
using Unpark.Core.Network;
using Unpark.Core.Power;

namespace Unpark.Core.Bilan;

/// <summary>
/// v1.8.0, Mon PC : pilotes et BIOS. LECTURE SEULE (WMI, registre) ; aucune donnée envoyée. Chaque ligne : version et date du pilote
/// (ou « Aucun pilote / pilote Microsoft de base »), ✅ récent, ⚠️ plus de 12 mois (2 ans pour le BIOS), ❌ absent, et un bouton vers la page
/// OFFICIELLE (<see cref="OfficialPages"/>). Unpark n'installe, ne télécharge et ne redistribue jamais aucun pilote ni BIOS.
/// </summary>
public static class DriverChecks
{
    public const string ChipsetTitle = "Pilote chipset";
    public const string BoardTitle = "Carte mère";
    public const string LaptopTitle = "PC portable";
    public const string NetworkTitle = "Carte réseau";
    public const string BiosTitle = "BIOS";

    /// <summary>Pilotes : signalés au-delà de 12 mois.</summary>
    public const double DriverMaxMonths = 12;
    /// <summary>BIOS : signalé au-delà de 2 ans.</summary>
    public const double BiosMaxMonths = 24;
    /// <summary>Pilote graphique « très ancien » : seuil des notifications.</summary>
    public const double GpuNotifyMonths = 24;

    public const string BaseDriverText = "Pilote Microsoft de base";
    public const string NoDriverText = "Aucun pilote";
    public const string NotRecognized = "Non reconnu";

    public const string LaptopAdvice = "Sur un portable, prends de préférence les pilotes du site du fabricant du PC : ils sont prévus pour ton modèle.";

    public const string BiosWarning =
        "Mets à jour depuis le BIOS ou l'outil du fabricant, ne coupe jamais le courant pendant. " +
        "Utile surtout pour la stabilité et la compatibilité (Ryzen notamment).";

    public const string NoInstallNote = "Unpark n'installe et ne télécharge rien : le bouton ouvre seulement la page officielle.";

    private static double Months(DateTime now, DateTime date) => (now - date).TotalDays / 30.44;

    private static BilanCheck Unknown(string title, string why) => new(title, BilanStatus.Unknown, BilanAnalyzer.NotVerifiable, why);

    private static IReadOnlyList<BilanLink> Page(OfficialPage? page) =>
        page is { } p && OfficialPages.IsOfficial(p.Url) ? [new BilanLink(p.ButtonText, BilanLinkKind.WebPage, p.Url)] : [];

    // ---------- Carte graphique ----------

    public static IReadOnlyList<BilanCheck> Gpus(IReadOnlyList<GpuData>? gpus, bool? isLaptop, DateTime now)
    {
        const string title = BilanAnalyzer.DriverTitle;
        if (gpus is null || gpus.Count == 0) return [Unknown(title, "Windows n'a pas donné la carte graphique.")];
        var real = gpus.Where(g => !BilanAnalyzer.IsBasic(g.Name)).ToList();
        if (real.Count == 0)
            return [new BilanCheck(title, BilanStatus.Bad, BaseDriverText,
                "Windows utilise son pilote de base : les jeux tournent très mal. Installe le pilote du fabricant de ta carte graphique (NVIDIA, AMD ou Intel)" +
                (isLaptop == true ? ", ou celui du fabricant du PC." : ".") + " " + NoInstallNote)
            {
                NotifyKey = "pilote-graphique",
            }];

        return real.Select(g =>
        {
            var name = real.Count > 1 ? $"{title} ({g.Name})" : title;
            var links = Page(OfficialPages.Gpu(g.Name));
            if (g.DriverDate is not { } date)
                return Unknown(name, "Date du pilote illisible.") with { Value = $"{g.Name} — version {g.DriverVersion}", Links = links };
            var value = $"{g.Name} — version {g.DriverVersion} du {date:dd/MM/yyyy}";
            var months = Months(now, date);
            if (months <= DriverMaxMonths) return new BilanCheck(name, BilanStatus.Ok, value, "Pilote récent (moins de 12 mois).") { Links = links };
            return new BilanCheck(name, BilanStatus.Warn, value,
                "Pilote de plus de 12 mois : une mise à jour corrige des bugs et améliore souvent les jeux récents. " +
                (isLaptop == true ? LaptopAdvice + " " : "") + NoInstallNote)
            {
                Links = links,
                NotifyKey = months > GpuNotifyMonths ? "pilote-graphique" : null,
            };
        }).ToList();
    }

    // ---------- Chipset ----------

    /// <summary>Plateforme d'après le processeur : true = AMD, false = Intel, null = inconnue.</summary>
    public static bool? IsAmdPlatform(BoardData? board)
    {
        var cpu = ((board?.CpuManufacturer ?? "") + " " + (board?.CpuName ?? "")).ToUpperInvariant();
        if (cpu.Contains("AMD")) return true;
        if (cpu.Contains("INTEL")) return false;
        return null;
    }

    /// <summary>
    /// Pilote chipset : périphériques « Système » d'AMD (PCI\VEN_1022) ou d'Intel (PCI\VEN_8086). Un pilote fourni par AMD ou Intel = installé
    /// (on garde le plus récent : les fichiers INF d'Intel portent souvent une date très ancienne, le pilote Management Engine une vraie date).
    /// Seulement des pilotes de Microsoft = « pilote Microsoft de base ».
    /// </summary>
    /// <param name="amdPackage">Paquet « AMD Chipset Software » (programmes installés) : sa version est affichée, pas celle d'un sous-pilote.
    /// Illisible ou absent : seulement la date du pilote le plus récent.</param>
    public static BilanCheck Chipset(IReadOnlyList<DeviceDriver>? drivers, BoardData? board, bool? isLaptop, DateTime now,
        Unpark.Core.Hardware.AmdChipsetData? amdPackage = null)
    {
        if (drivers is null) return Unknown(ChipsetTitle, "Les pilotes du système n'ont pas pu être lus.");
        if (IsAmdPlatform(board) is not { } amd) return Unknown(ChipsetTitle, "Windows n'a pas donné le fabricant du processeur.");
        var vendor = amd ? "AMD" : "Intel";
        var title = $"{ChipsetTitle} ({vendor})";
        var vendorId = amd ? "VEN_1022" : "VEN_8086";
        var platform = drivers.Where(d => d.HardwareId.Contains(vendorId, StringComparison.OrdinalIgnoreCase)).ToList();
        var page = isLaptop == true ? OfficialPages.Board(board!, true) ?? OfficialPages.Chipset(amd) : OfficialPages.Chipset(amd);
        var links = Page(page);
        var advice = isLaptop == true ? LaptopAdvice : amd
            ? "Télécharge « AMD Chipset Software » sur la page officielle d'AMD (Pilotes et assistance → Chipsets → ton chipset)."
            : "L'assistant de pilotes d'Intel trouve le pilote chipset et le pilote Management Engine pour ton PC.";
        if (platform.Count == 0)
            return new BilanCheck(title, BilanStatus.Bad, NoDriverText,
                $"Aucun pilote chipset {vendor} trouvé. {advice} {NoInstallNote}") { Links = links };

        var fromVendor = platform.Where(d => IsVendorProvider(d.Provider, amd)).ToList();
        if (fromVendor.Count == 0)
            return new BilanCheck(title, BilanStatus.Bad, BaseDriverText,
                $"Windows utilise ses pilotes de base pour le chipset {vendor} : le pilote du fabricant apporte la gestion d'énergie prévue pour ton processeur " +
                $"et des correctifs. {advice} {NoInstallNote}") { Links = links };

        var latest = fromVendor.Where(d => d.Date is { Year: >= 2005 }).MaxBy(d => d.Date) ?? fromVendor[0];
        // v1.8.0 : aucune alerte d'âge pour le chipset. AMD (et Intel) gardent d'anciennes dates de pilotes dans leurs nouveaux paquets :
        // la date ne dit pas si le paquet est à jour (vu avec AMD Chipset Software 8.11.26.148, pilotes du 09/09/2025). Installé = ✅,
        // avec le lien officiel pour vérifier s'il y a plus récent.
        // AMD : chaque sous-pilote (SMBus, GPIO, PSP…) a sa propre version ; la version qui compte est celle du paquet « AMD Chipset Software ».
        var packageVersion = amd && amdPackage is { Installed: true, Version: { } pv } && pv.Trim().Length > 0 ? pv.Trim() : null;
        var date = latest.Date is { Year: >= 2005 } d0 ? d0 : (DateTime?)null;
        var value = amd
            ? packageVersion is not null ? $"AMD Chipset Software {packageVersion}"
                : date is { } d1 ? $"Pilotes AMD du {d1:dd/MM/yyyy}" : "Pilotes AMD installés"
            : date is { } d2 ? $"Version {latest.Version} du {d2:dd/MM/yyyy}" : $"Version {latest.Version}";
        return new BilanCheck(title, BilanStatus.Ok, value,
            $"Pilote chipset {vendor} installé. Pour savoir s'il existe une version plus récente, compare avec la page officielle " +
            $"({(amd ? "la date des pilotes ne le dit pas : AMD garde d'anciennes dates dans ses nouveaux paquets" : "la date des fichiers d'Intel est souvent ancienne")})." +
            (isLaptop == true ? " " + LaptopAdvice : ""))
            { Links = links };
    }

    private static bool IsVendorProvider(string provider, bool amd) =>
        amd ? provider.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) || provider.Contains("AMD", StringComparison.Ordinal)
            : provider.Contains("Intel", StringComparison.OrdinalIgnoreCase);

    // ---------- Carte mère (ou PC portable) ----------

    public static BilanCheck Board(BoardData? board, bool? isLaptop)
    {
        var laptop = isLaptop == true;
        var title = laptop ? LaptopTitle : BoardTitle;
        if (board is null) return Unknown(title, "Windows n'a pas donné la carte mère.");
        var (manufacturer, model) = OfficialPages.Machine(board, laptop);
        var brand = OfficialPages.Brand(manufacturer);
        var shown = $"{brand ?? manufacturer.Trim()} {(OfficialPages.IsPlaceholder(model) ? "" : model.Trim())}".Trim();
        if (shown.Length == 0) return Unknown(title, "Windows n'a pas donné la marque ni le modèle.");
        var pages = OfficialPages.BoardPages(board, laptop);
        if (brand is null)
            return new BilanCheck(title, BilanStatus.Info, $"{shown} ({NotRecognized})",
                "Marque non reconnue par Unpark : cherche le modèle sur le site support du fabricant pour le BIOS et les pilotes.") { NothingToDo = true };
        var why = pages.FirstOrDefault()?.Kind switch
        {
            OfficialPageKind.Model => $"Page support du modèle : BIOS, pilotes et manuel. Si elle ne correspond pas à ta carte, « {pages.ElementAtOrDefault(1)?.ButtonText ?? "la page support"} » permet de la chercher.",
            OfficialPageKind.Search => $"Recherche support {brand} avec ton modèle déjà rempli : BIOS, pilotes et manuel.",
            _ when brand == "Gigabyte" => $"L'adresse de la page Gigabyte dépend de la révision de la carte, que Windows ne donne pas ici (elle est écrite sur la carte, ex. « REV 1.0 ») : sur la page support Gigabyte, cherche « {shown} » et choisis ta révision.",
            _ => $"Modèle non reconnu dans l'adresse : sur la page support {brand}, cherche « {shown} ».",
        };
        return new BilanCheck(title, BilanStatus.Info, shown, why) { Links = pages.Select(p => new BilanLink(p.ButtonText, BilanLinkKind.WebPage, p.Url)).ToList(), NothingToDo = true };
    }

    // ---------- Cartes réseau ----------

    public static IReadOnlyList<BilanCheck> Network(IReadOnlyList<NetAdapterInfo>? adapters, BoardData? board, bool? isLaptop, DateTime now)
    {
        if (adapters is null) return [Unknown(NetworkTitle, "Les cartes réseau n'ont pas pu être lues.")];
        var physical = adapters.Where(a => a.Physical && a.Kind is NetKind.Ethernet or NetKind.Wifi)
            .DistinctBy(a => a.Description).OrderBy(a => a.Kind).ToList();
        if (physical.Count == 0)
            return [new BilanCheck(NetworkTitle, BilanStatus.Info, "Aucune carte Ethernet ni Wi-Fi trouvée",
                "Windows ne montre aucune carte réseau physique (ou elles sont désactivées).")];
        var machine = board is null ? null : OfficialPages.Board(board, isLaptop == true);
        return physical.Select(a =>
        {
            var title = $"{NetworkTitle} ({(a.Kind == NetKind.Wifi ? "Wi-Fi" : "Ethernet")})";
            var links = Page(isLaptop == true ? machine ?? OfficialPages.Network(a.Description, null) : OfficialPages.Network(a.Description, machine));
            if (a.DriverVersion.Length == 0 && a.DriverDate is null)
                return new BilanCheck(title, BilanStatus.Bad, $"{a.Description} — {NoDriverText}", "Aucun pilote pour cette carte. " + NoInstallNote) { Links = links };
            if (a.DriverDate is not { } date)
                return Unknown(title, "Date du pilote illisible.") with { Value = $"{a.Description} — version {a.DriverVersion}", Links = links };
            var value = $"{a.Description} — version {a.DriverVersion} du {date:dd/MM/yyyy}";
            return Months(now, date) <= DriverMaxMonths
                ? new BilanCheck(title, BilanStatus.Ok, value, "Pilote récent (moins de 12 mois).") { Links = links }
                : new BilanCheck(title, BilanStatus.Warn, value,
                    "Pilote de plus de 12 mois : une version récente corrige souvent des bugs de connexion (coupures, Wi-Fi instable). " +
                    (isLaptop == true ? LaptopAdvice + " " : "") + NoInstallNote) { Links = links };
        }).ToList();
    }

    // ---------- BIOS ----------

    public static BilanCheck Bios(BiosData? bios, BoardData? board, bool? isLaptop, DateTime now)
    {
        if (bios is null) return Unknown(BiosTitle, "Windows n'a pas donné la version du BIOS.");
        IReadOnlyList<OfficialPage> pages = board is null ? [] : OfficialPages.BoardPages(board, isLaptop == true);
        var links = pages.Select(p => new BilanLink(p.ButtonText, BilanLinkKind.WebPage, p.Url)).ToList();
        if (isLaptop != true) links.Add(new BilanLink(BiosRestart.ButtonText, BilanLinkKind.Bios));
        var version = bios.Version.Trim().Length > 0 ? bios.Version.Trim() : "?";
        if (bios.Date is not { } date)
            return Unknown(BiosTitle, "Date du BIOS illisible.") with { Value = $"Version {version}", Links = links };
        var value = $"Version {version} du {date:dd/MM/yyyy}";
        if (Months(now, date) <= BiosMaxMonths)
            return new BilanCheck(BiosTitle, BilanStatus.Ok, value, "BIOS de moins de 2 ans : pas besoin d'y toucher. " + BiosWarning) { Links = links };
        return new BilanCheck(BiosTitle, BilanStatus.Warn, value, "BIOS de plus de 2 ans. " + BiosWarning + " " + NoInstallNote) { Links = links };
    }
}
