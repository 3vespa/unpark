namespace Unpark.Core.Power;

/// <summary>
/// Un paramètre d'alimentation : sous-groupe + paramètre (alias powercfg quand il existe, sinon GUID), valeur Unpark (sur secteur).
/// Les GUID sont ceux de Windows (identiques sur Windows 10 et 11) ; ils servent aussi à lire l'état via powrprof.dll.
/// <paramref name="HiddenByDefault"/> : caché par Windows ET rendu visible par Unpark dans les Options d'alimentation
/// (annulé avec le plan). Un réglage caché peut être réglé sans être rendu visible : c'est le cas des réglages fins du stationnement.
/// </summary>
public sealed record PowerSettingDef(
    string Label,
    Guid SubGroup,
    string? SubAlias,
    Guid Setting,
    string? Alias,
    uint Value,
    string ValueText,
    bool HiddenByDefault = false,
    bool Optional = false,
    PowerValueKind Kind = PowerValueKind.Percent,
    uint[]? AlsoAccepted = null)
{
    /// <summary>
    /// Valeur considérée comme en place : la valeur Unpark, ou une valeur volontairement choisie par ailleurs
    /// (ex. 99 % pour l'état maximal quand le Mode frais est activé). Une telle valeur n'est jamais écrasée.
    /// </summary>
    public bool Accepts(uint value) => value == Value || AlsoAccepted?.Contains(value) == true;

    /// <summary>Valeur lisible (« 100 % », « Jamais », « Agressif »…).</summary>
    public string Format(uint? value) => value is not { } v ? "—" : Kind switch
    {
        PowerValueKind.Percent => $"{v} %",
        PowerValueKind.Seconds => v == 0 ? "Jamais" : v % 60 == 0 ? $"{v / 60} min" : $"{v} s",
        PowerValueKind.Boost => v switch
        {
            0 => "Désactivé", 1 => "Activé", 2 => "Agressif", 3 => "Efficace activé", 4 => "Efficace agressif",
            5 => "Agressif garanti", 6 => "Efficace agressif garanti", _ => v.ToString(),
        },
        PowerValueKind.OnOff => v == 0 ? "Désactivée" : "Activée",
        PowerValueKind.Aspm => v switch { 0 => "Désactivée", 1 => "Économies modérées", 2 => "Économies maximales", _ => v.ToString() },
        PowerValueKind.Intervals => v <= 1 ? $"{v} intervalle" : $"{v} intervalles",
        PowerValueKind.Milliseconds => $"{v} ms",
        PowerValueKind.ParkingPolicy => v switch
        {
            0 => "Nombre idéal de cœurs", 1 => "Un seul cœur", 2 => "Tous les cœurs possibles", 3 => "Un huitième des cœurs", _ => v.ToString(),
        },
        // IDLEDISABLE : 0 = inactivité autorisée (comportement normal de Windows), 1 = désactivée.
        PowerValueKind.ProcessorIdle => v == 0 ? "Activée" : "Désactivée",
        PowerValueKind.Wireless => v switch
        {
            0 => "Performances maximales", 1 => "Économie faible", 2 => "Économie moyenne", 3 => "Économie maximale", _ => v.ToString(),
        },
        PowerValueKind.Epp => v.ToString(),
        _ => v.ToString(),
    };

    /// <summary>Nom passé à powercfg : l'alias s'il existe, sinon le GUID.</summary>
    public string SubArg => SubAlias ?? SubGroup.ToString();
    public string SettingArg => Alias ?? Setting.ToString();
}

public enum PowerValueKind { Percent, Seconds, Boost, OnOff, Aspm, Intervals, Milliseconds, ParkingPolicy, ProcessorIdle, Wireless, Epp }

/// <summary>
/// Un plan Unpark : son GUID fixe, son identifiant de sauvegarde, ses paramètres et les plans Windows à copier.
/// <paramref name="BalancedOnBattery"/> : sur batterie, valeurs du plan Équilibré même si le PC n'a pas de batterie détectée.
/// </summary>
public sealed record PowerPlanProfile(
    Guid Scheme,
    string SettingId,
    string PlanName,
    string PlanDescription,
    IReadOnlyList<PowerSettingDef> Settings,
    IReadOnlyList<Guid> Sources,
    bool BalancedOnBattery);

/// <summary>Plans et paramètres utilisés par les plans « Unpark Performance » (PC fixe) et « Unpark Portable ».</summary>
public static class PowerSettings
{
    // Plans fournis par Windows.
    public static readonly Guid Ultimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");      // Performances optimales
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); // Performances élevées
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");        // Utilisation normale / Équilibré

    /// <summary>GUID fixe du plan Unpark : on le retrouve sans lire la sortie de powercfg (qui dépend de la langue).</summary>
    public static readonly Guid Unpark = new("3f6a2b8e-9d41-4c7a-b5e2-6d1f0a9c8e47");
    /// <summary>GUID fixe du plan Unpark Portable (même principe).</summary>
    public static readonly Guid UnparkPortable = new("7c1e4f2a-3b5d-4e8f-9a6c-2d4b8e1f5a93");

    public const string UnparkName = "Unpark Performance";
    public const string UnparkDescription = "Plan d'alimentation gaming créé par Unpark (cœurs toujours actifs, processeur à 100 %).";
    public const string PortableName = "Unpark Portable";
    public const string PortableDescription = "Plan d'alimentation pour portable créé par Unpark (performances quand il faut, processeur au repos sinon).";

    /// <summary>État maximal du processeur : seul paramètre que le Mode frais change (99 % coupe le turbo).</summary>
    public static readonly Guid ProcThrottleMax = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    /// <summary>Même paramètre pour les cœurs efficaces des processeurs Intel hybrides (absent ailleurs).</summary>
    public static readonly Guid ProcThrottleMaxEfficient = new("bc5038f7-23e0-4960-96da-33abaf5935ed");
    public static Guid ProcessorSubGroup => SubProcessor;

    private static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid SubDisk = new("0012ee47-9041-4b5d-9b77-535fba8b1442");
    private static readonly Guid SubUsb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid SubPciExpress = new("501a4d13-42af-4429-9fd1-a8139f2c5b1e");
    private static readonly Guid SubSleep = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid SubWireless = new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1");

    /// <summary>
    /// Valeurs sur secteur alignées sur le plan « Bitsum Highest Performance » de ParkControl (export powercfg /query),
    /// pour tout ce qui touche aux performances : processeur et stationnement des cœurs, PCI Express, USB, disque, veille, Wi-Fi.
    /// Affichage, luminosité, multimédia, fond d'écran et batterie ne sont volontairement pas touchés (valeurs de Windows).
    /// Sur batterie (portable), Unpark garde les valeurs du plan Équilibré (voir UnparkPowerPlan).
    /// Alias powercfg seulement pour les réglages qui en ont un sur toutes les versions de Windows 10/11 ; sinon le GUID
    /// (un alias inconnu ferait échouer powercfg, donc l'installation entière du plan).
    /// </summary>
    public static IReadOnlyList<PowerSettingDef> All { get; } =
    [
        // ---- Processeur : stationnement des cœurs, états, boost ----
        new("Cœurs actifs minimum (core parking désactivé)", SubProcessor, "SUB_PROCESSOR",
            new("0cc5b647-c1df-4637-891a-dec35c318583"), "CPMINCORES", 100, "100 %", HiddenByDefault: true),
        new("Cœurs actifs minimum, cœurs efficaces (Intel hybride)", SubProcessor, "SUB_PROCESSOR",
            new("0cc5b647-c1df-4637-891a-dec35c318584"), null, 100, "100 %", HiddenByDefault: true, Optional: true),
        new("Cœurs actifs maximum", SubProcessor, "SUB_PROCESSOR",
            new("ea062031-0e34-4ff1-9b6d-eb1059334028"), null, 100, "100 %"),
        new("Stationnement : seuil de simultanéité", SubProcessor, "SUB_PROCESSOR",
            new("2430ab6f-a520-44a2-9601-f7f23b5134b1"), null, 97, "97 %"),
        new("Stationnement : délai avant de réveiller des cœurs", SubProcessor, "SUB_PROCESSOR",
            new("2ddd5a84-5a71-437e-912a-db0b8c788732"), null, 1, "1 intervalle", Kind: PowerValueKind.Intervals),
        new("Stationnement : délai avant de stationner des cœurs", SubProcessor, "SUB_PROCESSOR",
            new("dfd10d17-d5eb-45dd-877a-9a34ddd15c82"), null, 20, "20 intervalles", Kind: PowerValueKind.Intervals),
        new("Stationnement : cœurs réveillés à la fois", SubProcessor, "SUB_PROCESSOR",
            new("c7be0679-2817-4d69-9d02-519a537ed0c6"), null, 2, "Tous les cœurs possibles", Kind: PowerValueKind.ParkingPolicy),
        new("Stationnement : cœurs stationnés à la fois", SubProcessor, "SUB_PROCESSOR",
            new("71021b41-c749-4d21-be74-a00f335d582b"), null, 0, "Nombre idéal de cœurs", Kind: PowerValueKind.ParkingPolicy),
        new("Intervalle de contrôle des performances", SubProcessor, "SUB_PROCESSOR",
            new("4d2b0152-7d5c-498b-88e2-34345392a2c5"), null, 15, "15 ms", Kind: PowerValueKind.Milliseconds),
        new("Inactivité du processeur (états de repos)", SubProcessor, "SUB_PROCESSOR",
            new("5d76a2ca-e8c0-402f-a133-2158492d58ad"), null, 0, "Activée", Kind: PowerValueKind.ProcessorIdle),
        new("État minimal du processeur", SubProcessor, "SUB_PROCESSOR",
            new("893dee8e-2bef-41e0-89c6-b55d0929964c"), "PROCTHROTTLEMIN", 100, "100 %"),
        new("État minimal du processeur, cœurs efficaces (Intel hybride)", SubProcessor, "SUB_PROCESSOR",
            new("893dee8e-2bef-41e0-89c6-b55d0929964d"), null, 100, "100 %", HiddenByDefault: true, Optional: true),
        new("État maximal du processeur", SubProcessor, "SUB_PROCESSOR",
            new("bc5038f7-23e0-4960-96da-33abaf5935ec"), "PROCTHROTTLEMAX", 100, "100 %"),
        new("État maximal du processeur, cœurs efficaces (Intel hybride)", SubProcessor, "SUB_PROCESSOR",
            new("bc5038f7-23e0-4960-96da-33abaf5935ed"), null, 100, "100 %", HiddenByDefault: true, Optional: true),
        new("Mode boost du processeur", SubProcessor, "SUB_PROCESSOR",
            new("be337238-0d82-4146-a960-4f3749d470c7"), "PERFBOOSTMODE", 2, "Agressif", HiddenByDefault: true, Kind: PowerValueKind.Boost),

        // ---- Périphériques et veille ----
        new("Arrêt du disque dur", SubDisk, "SUB_DISK",
            new("6738e2c4-e8a5-4a42-b16a-e040e769756e"), "DISKIDLE", 0, "Jamais", Kind: PowerValueKind.Seconds),
        new("Gestion d'alimentation PCI Express (ASPM)", SubPciExpress, "SUB_PCIEXPRESS",
            new("ee12f906-d277-404b-b6da-e5fa1a576df5"), "ASPM", 0, "Désactivée", Kind: PowerValueKind.Aspm),
        // Activée, comme Bitsum et comme Windows par défaut : un périphérique USB inutilisé peut se mettre en veille.
        new("Suspension sélective USB", SubUsb, null,
            new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"), null, 1, "Activée", Kind: PowerValueKind.OnOff),
        new("Wi-Fi : mode d'économie d'énergie", SubWireless, null,
            new("12bbebe6-58d6-4636-95bb-3217ef867c1a"), null, 0, "Performances maximales", Optional: true, Kind: PowerValueKind.Wireless),
        new("Mise en veille", SubSleep, "SUB_SLEEP",
            new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da"), "STANDBYIDLE", 0, "Jamais", Kind: PowerValueKind.Seconds),
    ];

    /// <summary>
    /// « Unpark Portable », sur secteur : le meilleur compromis performances / chaleur. Sur batterie : valeurs du plan Équilibré.
    /// Copie d'Équilibré (le plan réglé par le constructeur, et le seul toujours présent sur un portable) : tout ce qui
    /// n'est pas listé ici garde la valeur d'Équilibré, notamment ASPM (la désactiver fait chauffer pour un gain quasi nul)
    /// et la suspension sélective USB.
    /// </summary>
    public static IReadOnlyList<PowerSettingDef> Portable { get; } =
    [
        // 50 % : stationnement modéré. La moitié des cœurs reste toujours prête ; les autres dorment au repos (moins de
        // chaleur) et se réveillent dès que la charge monte. Unpark Performance garde 100 % (tous toujours actifs).
        new("Cœurs actifs minimum (stationnement modéré)", SubProcessor, "SUB_PROCESSOR",
            new("0cc5b647-c1df-4637-891a-dec35c318583"), "CPMINCORES", 50, "50 %", HiddenByDefault: true),
        // 100 % : tous les cœurs restent disponibles quand un jeu les demande.
        new("Cœurs actifs maximum", SubProcessor, "SUB_PROCESSOR",
            new("ea062031-0e34-4ff1-9b6d-eb1059334028"), null, 100, "100 %"),
        // 1 intervalle : les cœurs stationnés se réveillent au plus vite (pas de saccade quand la charge monte).
        new("Stationnement : délai avant de réveiller des cœurs", SubProcessor, "SUB_PROCESSOR",
            new("2ddd5a84-5a71-437e-912a-db0b8c788732"), null, 1, "1 intervalle", Kind: PowerValueKind.Intervals),
        // Activée : les états de repos sont indispensables pour que le processeur refroidisse entre deux charges.
        new("Inactivité du processeur (états de repos)", SubProcessor, "SUB_PROCESSOR",
            new("5d76a2ca-e8c0-402f-a133-2158492d58ad"), null, 0, "Activée", Kind: PowerValueKind.ProcessorIdle),
        // 5 % (valeur d'Équilibré) : au repos, le processeur baisse fréquence et tension. C'est la plus grosse source de
        // chaleur évitée ; Unpark Performance le garde à 100 %.
        new("État minimal du processeur", SubProcessor, "SUB_PROCESSOR",
            new("893dee8e-2bef-41e0-89c6-b55d0929964c"), "PROCTHROTTLEMIN", 5, "5 %"),
        // 100 % : toute la puissance disponible en jeu. 99 % est accepté tel quel : c'est le Mode frais (turbo coupé).
        new("État maximal du processeur", SubProcessor, "SUB_PROCESSOR",
            ProcThrottleMax, "PROCTHROTTLEMAX", 100, "100 %", AlsoAccepted: [99]),
        // Agressif : le turbo démarre tout de suite quand la charge monte. Il ne reste pas permanent, car l'état minimal
        // à 5 % et la préférence énergétique laissent le processeur redescendre au repos.
        new("Mode boost du processeur", SubProcessor, "SUB_PROCESSOR",
            new("be337238-0d82-4146-a960-4f3749d470c7"), "PERFBOOSTMODE", 2, "Agressif", HiddenByDefault: true, Kind: PowerValueKind.Boost),
        // 20 (0 = performances max, 100 = économie max) : sur les processeurs récents (Intel Speed Shift, AMD CPPC), c'est ce
        // réglage qui pilote vraiment la fréquence. 20 favorise la réactivité tout en laissant ralentir quand rien ne tourne
        // (Équilibré : environ 33 à 50 ; Performances élevées : 0, qui garde les fréquences hautes en permanence).
        // Absent sur les processeurs plus anciens : ignoré.
        new("Préférence performances / énergie (EPP)", SubProcessor, "SUB_PROCESSOR",
            new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863"), null, 20, "20 (réactif)", Optional: true, Kind: PowerValueKind.Epp),
        // Jamais : pas de micro-gel quand un jeu recharge des données depuis un disque endormi.
        new("Arrêt du disque dur", SubDisk, "SUB_DISK",
            new("6738e2c4-e8a5-4a42-b16a-e040e769756e"), "DISKIDLE", 0, "Jamais", Kind: PowerValueKind.Seconds),
        // Performances maximales (déjà la valeur d'Équilibré sur secteur) : latence plus stable en ligne.
        new("Wi-Fi : mode d'économie d'énergie", SubWireless, null,
            new("12bbebe6-58d6-4636-95bb-3217ef867c1a"), null, 0, "Performances maximales", Optional: true, Kind: PowerValueKind.Wireless),
        // Jamais (sur secteur) : pas de mise en veille pendant une session de jeu.
        new("Mise en veille", SubSleep, "SUB_SLEEP",
            new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da"), "STANDBYIDLE", 0, "Jamais", Kind: PowerValueKind.Seconds),
    ];

    /// <summary>Plan des PC fixes : copie de Performances élevées (base du plan Bitsum), sinon Performances optimales, sinon Équilibré.</summary>
    public static PowerPlanProfile PerformanceProfile { get; } = new(
        Unpark, "power.unpark", UnparkName, UnparkDescription, All, [HighPerformance, Ultimate, Balanced], BalancedOnBattery: false);

    /// <summary>Plan des portables : copie d'Équilibré uniquement ; sur batterie, toujours les valeurs d'Équilibré.</summary>
    public static PowerPlanProfile PortableProfile { get; } = new(
        UnparkPortable, "power.portable", PortableName, PortableDescription, Portable, [Balanced], BalancedOnBattery: true);

    /// <summary>Tous les paramètres connus d'Unpark (les deux plans), sans doublon.</summary>
    public static IReadOnlyList<PowerSettingDef> Every { get; } = All.Concat(Portable).DistinctBy(d => d.Setting).ToList();
}
