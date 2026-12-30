using Unpark.Core.Diagnostics;

namespace Unpark.Core.Bilan;

/// <summary>Une page officielle : celle du modèle, une recherche de la marque avec le modèle, ou la page support générale de la marque.</summary>
public enum OfficialPageKind { Model, Search, BrandHome }

public sealed record OfficialPage(string Brand, string Url, OfficialPageKind Kind)
{
    /// <summary>Texte du bouton : « Page officielle ASUS », « Page support MSI »…</summary>
    public string ButtonText => Kind switch
    {
        OfficialPageKind.Model => $"Page officielle {Brand}",
        OfficialPageKind.Search => $"Recherche support {Brand}",
        _ => $"Page support {Brand}",
    };
}

/// <summary>
/// v1.8.0 (Mon PC, pilotes et BIOS) : liens vers les pages OFFICIELLES des fabricants, et seulement celles-là (liste fermée, testée).
/// Unpark n'installe, ne télécharge et ne redistribue jamais aucun pilote ni BIOS : le bouton ouvre seulement la page dans le navigateur.
/// Lien direct vers la page du modèle quand l'adresse est prévisible (ASUS, MSI, ASRock), sinon recherche ou page support de la marque.
/// </summary>
public static class OfficialPages
{
    /// <summary>Seuls domaines autorisés (https). Un lien hors de cette liste n'est jamais ouvert.</summary>
    public static readonly IReadOnlySet<string> AllowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "www.nvidia.com", "www.amd.com", "www.intel.com", "www.realtek.com",
        "www.asus.com", "www.msi.com", "www.gigabyte.com", "www.asrock.com",
        "www.dell.com", "support.hp.com", "pcsupport.lenovo.com", "www.acer.com",
    };

    public static bool IsOfficial(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && AllowedHosts.Contains(u.Host)
        && string.IsNullOrEmpty(u.UserInfo) && u.IsDefaultPort;

    public const string NvidiaDrivers = DriverPages.Nvidia;
    public const string AmdDrivers = DriverPages.Amd;
    public const string IntelDrivers = DriverPages.Intel;
    /// <summary>Realtek, famille 2.5GbE / 5G / 10G (« Realtek Gaming 2.5GbE Family Controller »…).</summary>
    public const string Realtek25G = "https://www.realtek.com/Download/List?cate_id=584";

    public const string AsusSupport = "https://www.asus.com/fr/support/";
    public const string MsiSupport = "https://www.msi.com/support";
    public const string GigabyteSupport = "https://www.gigabyte.com/Support";
    public const string AsrockSupport = "https://www.asrock.com/support/index.asp";
    public const string DellSupport = "https://www.dell.com/support/home/fr-fr";
    public const string HpSupport = "https://support.hp.com/fr-fr/drivers";
    public const string LenovoSupport = "https://pcsupport.lenovo.com/fr/fr";
    public const string AcerSupport = "https://www.acer.com/fr-fr/support/drivers-and-manuals";

    /// <summary>Marque reconnue d'après le fabricant SMBIOS (« ASUSTeK COMPUTER INC. », « Micro-Star International Co., Ltd. »…), ou null.</summary>
    public static string? Brand(string manufacturer)
    {
        var m = manufacturer.ToUpperInvariant();
        if (m.Contains("ASUS")) return "ASUS";
        if (m.Contains("MICRO-STAR") || m.StartsWith("MSI", StringComparison.Ordinal)) return "MSI";
        if (m.Contains("GIGABYTE")) return "Gigabyte";
        if (m.Contains("ASROCK")) return "ASRock";
        if (m.StartsWith("DELL", StringComparison.Ordinal) || m.Contains("ALIENWARE")) return "Dell";
        if (m.StartsWith("HP", StringComparison.Ordinal) || m.Contains("HEWLETT")) return "HP";
        if (m.Contains("LENOVO")) return "Lenovo";
        if (m.StartsWith("ACER", StringComparison.Ordinal)) return "Acer";
        return null;
    }

    /// <summary>Page support générale d'une marque reconnue.</summary>
    public static string? BrandHome(string brand) => brand switch
    {
        "ASUS" => AsusSupport,
        "MSI" => MsiSupport,
        "Gigabyte" => GigabyteSupport,
        "ASRock" => AsrockSupport,
        "Dell" => DellSupport,
        "HP" => HpSupport,
        "Lenovo" => LenovoSupport,
        "Acer" => AcerSupport,
        _ => null,
    };

    /// <summary>Fabricant et modèle à afficher et à chercher : la carte mère d'un PC fixe, le PC lui-même pour un portable.</summary>
    public static (string Manufacturer, string Model) Machine(BoardData board, bool isLaptop) =>
        isLaptop || board.BoardProduct.Length == 0 || IsPlaceholder(board.BoardProduct)
            ? (board.SystemManufacturer, board.SystemModel)
            : (board.BoardManufacturer, board.BoardProduct);

    /// <summary>« To be filled by O.E.M. », « Default string », « System Product Name » : pas un vrai modèle.</summary>
    public static bool IsPlaceholder(string value)
    {
        var v = value.Trim().ToUpperInvariant();
        return v.Length == 0 || v.Contains("TO BE FILLED") || v.Contains("DEFAULT STRING") || v == "SYSTEM PRODUCT NAME" || v == "NOT APPLICABLE"
               || v == "BASE BOARD" || v == "O.E.M." || v == "NONE";
    }

    /// <summary>
    /// Page support du modèle (BIOS, pilotes de la carte mère ou du PC). null si la marque n'est pas reconnue.
    /// ASUS : page du modèle (carte mère) ou recherche (portable) ; MSI : page du modèle d'une carte mère ; ASRock : page du modèle
    /// (AMD ou Intel selon le processeur) ; Gigabyte (l'adresse dépend de la révision) et les fabricants de PC : page support de la marque.
    /// </summary>
    public static OfficialPage? Board(BoardData board, bool isLaptop)
    {
        var (manufacturer, model) = Machine(board, isLaptop);
        if (Brand(manufacturer) is not { } brand)
        {
            // Modèle illisible (« To be filled by O.E.M. ») et PC sans marque : page support du fabricant de la carte mère, s'il est connu.
            return Brand(board.BoardManufacturer) is { } boardBrand && BrandHome(boardBrand) is { } boardHome
                ? new(boardBrand, boardHome, OfficialPageKind.BrandHome) : null;
        }
        var clean = model.Trim();
        var known = !IsPlaceholder(clean);
        switch (brand)
        {
            case "ASUS" when known && !isLaptop:
                return new(brand, $"https://www.asus.com/supportonly/{Uri.EscapeDataString(clean.ToLowerInvariant())}/helpdesk_bios/", OfficialPageKind.Model);
            case "ASUS" when known:
                return new(brand, $"https://www.asus.com/fr/searchresult?searchType=support&searchKey={Uri.EscapeDataString(clean)}", OfficialPageKind.Search);
            case "MSI" when known && !isLaptop && MsiModel(clean) is { } msi:
                return new(brand, $"https://www.msi.com/Motherboard/{msi}/support", OfficialPageKind.Model);
            case "ASRock" when known && !isLaptop && AsrockPlatform(board) is { } platform:
                return new(brand, $"https://www.asrock.com/mb/{platform}/{Uri.EscapeDataString(clean)}/index.asp", OfficialPageKind.Model);
            case "Gigabyte" when known && !isLaptop && GigabyteModel(clean) is { } gigabyte && GigabyteRevision(board.BoardVersion) is { } rev:
                return new(brand, $"https://www.gigabyte.com/Motherboard/{gigabyte}-rev-{rev}/support", OfficialPageKind.Model);
        }
        return BrandHome(brand) is { } home ? new(brand, home, OfficialPageKind.BrandHome) : null;
    }

    /// <summary>
    /// Pages à proposer pour la carte mère ou le PC : la page du modèle, puis une page de secours (recherche support ASUS, sinon page support
    /// de la marque) au cas où la page du modèle n'existe pas. Les sites des fabricants refusent les vérifications automatiques (protection
    /// contre les robots) : Unpark ne peut pas savoir à l'avance si la page existe, et il n'envoie rien sans ton clic.
    /// </summary>
    public static IReadOnlyList<OfficialPage> BoardPages(BoardData board, bool isLaptop)
    {
        if (Board(board, isLaptop) is not { } page) return [];
        if (page.Kind != OfficialPageKind.Model) return [page];
        var (_, model) = Machine(board, isLaptop);
        OfficialPage? fallback = page.Brand == "ASUS"
            ? new(page.Brand, $"https://www.asus.com/fr/searchresult?searchType=support&searchKey={Uri.EscapeDataString(model.Trim())}", OfficialPageKind.Search)
            : BrandHome(page.Brand) is { } home ? new(page.Brand, home, OfficialPageKind.BrandHome) : null;
        return fallback is null ? [page] : [page, fallback];
    }

    /// <summary>« B550 AORUS ELITE » → « B550-AORUS-ELITE » ; « Z390 AORUS PRO-CF » → « Z390-AORUS-PRO » (suffixe d'usine « -CF » retiré).</summary>
    public static string? GigabyteModel(string product)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(product.Trim(), @"-CF$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        if (name.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9 \-\+]+$")) return null;
        return System.Text.RegularExpressions.Regex.Replace(name, @"\s+", "-");
    }

    /// <summary>
    /// Révision Gigabyte d'après Win32_BaseBoard.Version : « 1.0 » → « 10 », « 1.1 » → « 11 », « 1.x » → « 1x » (adresses « …-rev-10 »).
    /// « x.x », « Default string » ou vide → null : la page dépend de la révision (A520M DS3H V2 : rev-10, rev-11 et rev-12), on ne devine pas.
    /// </summary>
    public static string? GigabyteRevision(string version)
    {
        var m = System.Text.RegularExpressions.Regex.Match(version.Trim(), @"^(?:rev\.?\s*)?([1-9])\.([0-9xX])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value + m.Groups[2].Value.ToLowerInvariant() : null;
    }

    /// <summary>« MAG B550 TOMAHAWK (MS-7C91) » → « MAG-B550-TOMAHAWK » ; un simple « MS-7C91 » (carte d'un fabricant de PC) → null.</summary>
    public static string? MsiModel(string product)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(product, @"\(\s*MS-[0-9A-Z]+\s*\)", "").Trim();
        if (name.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(name, @"^MS-[0-9A-Z]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9 \-\+]+$")) return null;
        return System.Text.RegularExpressions.Regex.Replace(name, @"\s+", "-");
    }

    private static string? AsrockPlatform(BoardData board)
    {
        var cpu = (board.CpuManufacturer + " " + board.CpuName).ToUpperInvariant();
        if (cpu.Contains("AMD")) return "AMD";
        if (cpu.Contains("INTEL")) return "Intel";
        return null;
    }

    /// <summary>Page des pilotes de la carte graphique (NVIDIA, AMD, Intel), ou null.</summary>
    public static OfficialPage? Gpu(string gpuName) =>
        DriverPages.For(gpuName) is { } p ? new(p.Vendor, p.Url, OfficialPageKind.Model) : null;

    /// <summary>Page du pilote chipset : AMD (« AMD Chipset Software ») ou Intel (assistant de pilotes Intel).</summary>
    public static OfficialPage Chipset(bool amd) => amd ? new("AMD", AmdDrivers, OfficialPageKind.Model) : new("Intel", IntelDrivers, OfficialPageKind.Model);

    /// <summary>
    /// Page du pilote d'une carte réseau : Intel (et Killer, aujourd'hui Intel), Realtek 2.5G / 5G / 10G ; sinon la page du PC ou de la carte mère
    /// (Realtek Gigabit, MediaTek, Qualcomm… : leurs pilotes passent par le fabricant de la carte mère ou du PC).
    /// </summary>
    public static OfficialPage? Network(string description, OfficialPage? machinePage)
    {
        var d = description.ToUpperInvariant();
        if (d.Contains("INTEL") || d.Contains("KILLER")) return new("Intel", IntelDrivers, OfficialPageKind.Model);
        if (d.Contains("REALTEK") && (d.Contains("2.5G") || d.Contains("5G ") || d.Contains("10G") || d.Contains("5GBE")))
            return new("Realtek", Realtek25G, OfficialPageKind.Model);
        return machinePage;
    }
}
