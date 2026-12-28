using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Core.Power;

/// <summary>Forme du PC, lue une fois (WMI, batterie, veille moderne, logiciels du constructeur).</summary>
/// <param name="Chassis">Types de boîtier SMBIOS lus (Win32_SystemEnclosure.ChassisTypes), pour expliquer la détection.</param>
/// <param name="HasBattery">Batterie détectée (null : non lue).</param>
public sealed record DeviceForm(bool IsLaptop, bool ModernStandby, IReadOnlyList<string> OemSoftware,
    IReadOnlyList<int>? Chassis = null, bool? HasBattery = null)
{
    public static DeviceForm Desktop { get; } = new(false, false, []);


    /// <summary>Ce qu'Unpark a détecté, en clair (Infos système).</summary>
    public string Summary => $"{(IsLaptop ? "PC portable" : "PC fixe")}, {(ModernStandby ? "avec" : "sans")} veille moderne";

    /// <summary>Sur quoi la détection se base (Infos système et journal).</summary>
    public string Basis
    {
        get
        {
            var chassis = Chassis is { Count: > 0 } c ? string.Join(", ", c.Select(t => $"{t} ({DeviceDetection.ChassisName(t)})")) : "non lu";
            var battery = HasBattery switch { true => "oui", false => "non", null => "non lue" };
            return $"Boîtier SMBIOS : {chassis} ; batterie : {battery} ; veille moderne (Windows) : {(ModernStandby ? "oui" : "non")}";
        }
    }

    /// <summary>
    /// Réglage d'alimentation qui ne concerne pas ce PC (raison affichable), null sinon. Depuis la v1.7.0, le plan Équilibré et le mode
    /// « Meilleures performances » concernent tous les PC (les plans Unpark sont retirés) ; seul le Mode frais est réservé aux portables.
    /// </summary>
    public string? NotConcerned(string settingId) => settingId switch
    {
        CoolModeSetting.SettingId when !IsLaptop => "Non concerné : PC portable uniquement",
        _ => null,
    };

    /// <summary>Identifiant du plan Unpark Portable (<see cref="PowerSettings.PortableProfile"/>).</summary>
    public const string PortablePlanId = "power.portable";
}

public static class DeviceDetection
{
    /// <summary>
    /// Types de boîtier SMBIOS (Win32_SystemEnclosure.ChassisTypes) d'un portable : 8 portable, 9 laptop, 10 notebook,
    /// 11 appareil de poche, 12 station d'accueil, 14 sous-notebook, 18 extension, 21 périphérique, 30 tablette,
    /// 31 convertible, 32 détachable.
    /// </summary>
    private static readonly HashSet<int> PortableChassis = [8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32];

    /// <summary>
    /// Types d'un PC fixe : 3 bureau, 4 bureau extra-plat, 5 boîte à pizza, 6 mini-tour, 7 tour, 13 tout-en-un,
    /// 15 compact, 16 boîtier « lunch box », 17 châssis principal, 23 serveur en rack, 24 boîtier d'extension,
    /// 34 système embarqué, 35 mini-PC, 36 clé PC.
    /// </summary>
    private static readonly HashSet<int> DesktopChassis = [3, 4, 5, 6, 7, 13, 15, 16, 17, 23, 24, 34, 35, 36];

    /// <summary>
    /// Portable si le boîtier le dit. Boîtier de PC fixe : jamais portable, même avec une batterie (onduleur USB).
    /// Boîtier inconnu (1 « autre », 2 « inconnu », absent) : on se fie à la présence d'une batterie.
    /// </summary>
    /// <summary>Nom d'un type de boîtier SMBIOS (Infos système).</summary>
    public static string ChassisName(int type) => type switch
    {
        1 => "autre", 2 => "inconnu", 3 => "bureau", 4 => "bureau extra-plat", 5 => "boîte à pizza", 6 => "mini-tour", 7 => "tour",
        8 => "portable", 9 => "laptop", 10 => "notebook", 11 => "appareil de poche", 12 => "station d'accueil", 13 => "tout-en-un",
        14 => "sous-notebook", 15 => "compact", 16 => "lunch box", 17 => "châssis principal", 18 => "extension", 21 => "périphérique",
        23 => "serveur en rack", 24 => "boîtier d'extension", 30 => "tablette", 31 => "convertible", 32 => "détachable",
        34 => "système embarqué", 35 => "mini-PC", 36 => "clé PC", _ => "autre type",
    };

    public static bool IsLaptop(IReadOnlyList<int> chassisTypes, bool hasBattery)
    {
        if (chassisTypes.Any(PortableChassis.Contains)) return true;
        if (chassisTypes.Any(DesktopChassis.Contains)) return false;
        return hasBattery;
    }

    /// <summary>Lit la forme du PC. Une lecture qui échoue compte comme « non » (PC fixe : rien ne change).</summary>
    public static DeviceForm Read(IPowerApi power, IRegistry registry, IEnumerable<string> packageNames)
    {
        bool Safe(Func<bool> read) { try { return read(); } catch { return false; } }
        IReadOnlyList<int> chassis;
        try { chassis = power.GetChassisTypes(); } catch { chassis = []; }
        bool? battery;
        try { battery = power.HasBattery(); } catch { battery = null; }
        var laptop = IsLaptop(chassis, battery == true);
        // Veille moderne lue sur tous les PC : des PC fixes (mini-PC, tout-en-un, certaines cartes mères) l'utilisent aussi.
        var modernStandby = Safe(power.IsModernStandby);
        if (!laptop) return new DeviceForm(false, modernStandby, [], chassis, battery);
        return new DeviceForm(true, modernStandby, OemPowerSoftware.Detect(registry, packageNames), chassis, battery);
    }
}

/// <summary>
/// Logiciels du constructeur qui gèrent souvent les ventilateurs et les profils de puissance des portables.
/// Unpark ne lutte jamais contre eux : s'ils sont détectés, la page conseille de régler le profil dans ce logiciel.
/// Détection en lecture seule : service Windows (registre) ou appli du Store installée.
/// Noms relevés à la main : à confirmer sur de vrais portables.
/// </summary>
public static class OemPowerSoftware
{
    private sealed record Known(string Name, string[] Services, string[] PackagePrefixes);

    private static readonly Known[] All =
    [
        new("Armoury Crate (ASUS)", ["ArmouryCrateService", "ArmouryCrateControlInterface"], ["B9ECED6F.ArmouryCrate"]),
        new("Lenovo Vantage", ["LenovoVantageService", "ImControllerService"], ["E046963F.LenovoCompanion", "E046963F.LenovoLegionToolkit"]),
        new("MSI Center", ["MSI_Center_Service", "MSI_Central_Service"], ["9426MICRO-STARINTERNATION.MSICenter"]),
        new("Omen Gaming Hub (HP)", ["HPOmenCap", "OmenCommandCenterBackground"], ["AD2F1837.OMENCommandCenter"]),
        new("Alienware Command Center (Dell)", ["AWCCService"], ["DellInc.AlienwareCommandCenter"]),
        new("PredatorSense / NitroSense (Acer)", ["PSSvc", "NitroSenseService"], ["AcerIncorporated.PredatorSense", "AcerIncorporated.NitroSense"]),
        new("Gigabyte Control Center", ["GigabyteControlCenterService"], ["GIGABYTETECHNOLOGYCO.LTD.GIGABYTEControlCenter"]),
    ];

    public static IReadOnlyList<string> Detect(IRegistry registry, IEnumerable<string> packageNames)
    {
        var packages = packageNames.ToList();
        bool ServiceExists(string name) =>
            registry.Get(new RegPath(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "ImagePath")) is not null ||
            registry.Get(new RegPath(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "Start")) is not null;
        return All
            .Where(k => k.Services.Any(ServiceExists) ||
                        k.PackagePrefixes.Any(p => packages.Any(n => n.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
            .Select(k => k.Name)
            .ToList();
    }
}

/// <summary>
/// Réglage d'alimentation du mode Recommandé depuis la v1.7.0, sur tous les PC (fixe, portable, veille moderne, Ryzen X3D) : le plan
/// **Équilibré** de Windows, avec le mode d'alimentation **« Meilleures performances »** quand le PC est branché (Paramètres → Système →
/// Alimentation). C'est le réglage que Microsoft recommande ; il remplace les plans Unpark Performance et Unpark Portable.
///
/// Plan : powercfg /setactive (plan de Windows, jamais modifié). Mode : uniquement par l'API qu'utilise Paramètres
/// (PowerGetActualOverlayScheme / PowerSetActiveOverlayScheme), AUCUNE écriture dans le registre (la v1.0.2 écrivait
/// HKLM\…\Power\User\PowerSchemes, refusé même en administrateur). Windows garde un mode séparé pour la batterie : le mode ne se règle
/// que PC branché (sinon on changerait le mode « sur batterie », qui garde la valeur de Windows), et l'annulation aussi.
/// Sauvegarde : le plan actif d'avant Unpark (s'il n'était pas Équilibré) et le mode en vigueur avant Unpark (Guid.Empty = « Équilibré / recommandé »).
/// Plan Équilibré absent (constructeur qui l'a remplacé par son plan) : le plan actif est gardé, seul le mode est réglé.
/// </summary>
public sealed class PowerModeSetting(SettingContext ctx, IPowerApi power, ICommandRunner commands) : ISetting, Unpark.Core.Gaming.IConditionalSetting
{
    public const string SettingId = "power.mode";
    /// <summary>Mode « Meilleures performances » (GUID de Windows).</summary>
    public static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");
    /// <summary>Mode d'origine sauvegardé par la v1.0.3 et suivantes.</summary>
    public const string OriginalKey = "text:power.mode.original";
    /// <summary>Plan actif d'avant Unpark (v1.7.0), remis par « Annuler » et « Tout annuler ».</summary>
    public const string PreviousSchemeKey = "text:power.mode.previousScheme";
    /// <summary>
    /// Clé lue seulement (jamais écrite) : sauvegarde laissée par la v1.0.2, qui y avait noté la valeur d'origine du registre
    /// (ActiveOverlayAcPowerScheme). Valeur absente = mode « recommandé » (Guid.Empty).
    /// </summary>
    public static readonly RegPath LegacyAcOverlayPath = new(RegHive.LocalMachine,
        @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActiveOverlayAcPowerScheme");

    public const string PlugInMessage =
        "Branche ton PC sur secteur, puis réessaie : le mode « sur secteur » ne se règle que PC branché (Windows garde un mode séparé pour la batterie).";

    public string Id => SettingId;
    public string Name => "Plan Équilibré et mode « Meilleures performances »";
    public string Description =>
        "Le réglage que recommande Windows : le plan Équilibré, avec le mode d'alimentation « Meilleures performances » quand le PC est branché " +
        "(Paramètres → Système → Alimentation). Le processeur monte à fond dès qu'un jeu le demande et se repose le reste du temps. Sur batterie, rien ne change.";
    public bool RequiresRestart => false;

    private bool OnAc()
    {
        try { return power.IsOnAcPower(); }
        catch { return true; } // état de la batterie illisible : PC fixe le plus souvent
    }

    private bool BalancedExists() => power.ListSchemes().Contains(PowerSettings.Balanced) || power.GetSchemeName(PowerSettings.Balanced) is not null;

    public string? UnavailableReason() => OnAc() ? null : PlugInMessage;

    /// <summary>Plan Équilibré actif (s'il existe) et mode « Meilleures performances » sur secteur (lisible seulement PC branché).</summary>
    public bool IsApplied() =>
        OnAc() && (power.GetActiveScheme() == PowerSettings.Balanced || !BalancedExists()) && power.GetActualOverlay() == BestPerformance;

    /// <summary>Note le plan d'avant Unpark (jamais écrasé : la première valeur reste). Sert aussi au passage depuis un ancien plan Unpark.</summary>
    public void RecordPreviousScheme(Guid scheme) =>
        ctx.Backup.RecordOriginal(Id, Name, PreviousSchemeKey, BackupValue.OfText(scheme.ToString()));

    /// <summary>Active le plan Équilibré s'il existe (sauvegarde du plan d'avant). true s'il est actif ensuite.</summary>
    public bool ActivateBalanced()
    {
        var active = power.GetActiveScheme();
        if (active == PowerSettings.Balanced) return true;
        if (!BalancedExists())
        {
            ctx.Log.Info($"[{Name}] plan Équilibré absent de ce PC (plan du constructeur) : plan « {power.GetSchemeName(active) ?? active.ToString()} » gardé");
            return false;
        }
        RecordPreviousScheme(active);
        Powercfg($"/setactive {PowerSettings.Balanced}");
        if (power.GetActiveScheme() != PowerSettings.Balanced) throw new InvalidOperationException("Windows n'a pas activé le plan Équilibré.");
        ctx.Log.Info($"[{Name}] plan « {power.GetSchemeName(active) ?? active.ToString()} » → « Équilibré »");
        return true;
    }

    public void Apply()
    {
        if (!OnAc()) throw new InvalidOperationException(PlugInMessage);
        ActivateBalanced();
        var current = power.GetActualOverlay();
        ctx.Backup.RecordOriginal(Id, Name, OriginalKey, BackupValue.OfText(current.ToString()));
        if (current != BestPerformance) power.SetOverlay(BestPerformance);
        var now = power.GetActualOverlay();
        if (now != BestPerformance)
            throw new InvalidOperationException(
                $"Windows n'a pas appliqué le mode « Meilleures performances » (mode en vigueur : {OverlayName(now)}). Un logiciel du constructeur ou une stratégie d'entreprise le gère peut-être.");
        ctx.Log.Info($"[{Name}] mode d'alimentation sur secteur : {OverlayName(current)} → {OverlayName(BestPerformance)}");
    }

    public void Revert()
    {
        var entry = ctx.Backup.Get(Id);
        if (entry is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        // 1. Mode d'alimentation (seulement s'il a été réglé). Sauvegarde de la v1.0.2 d'abord : c'est l'état d'avant Unpark.
        Guid? original = null;
        if (ctx.Backup.GetOriginal(Id, LegacyAcOverlayPath.BackupKey) is { } legacy)
            original = legacy.Exists && Guid.TryParse(legacy.Registry?.Text ?? legacy.Text, out var g) ? g : Guid.Empty;
        else if (ctx.Backup.GetOriginal(Id, OriginalKey) is { } o)
            original = Guid.TryParse(o.Text, out var og) ? og : Guid.Empty;
        if (original is { } mode)
        {
            if (!OnAc()) throw new InvalidOperationException(PlugInMessage.Replace("puis réessaie", "puis relance « Annuler » ou « Tout annuler »"));
            var current = power.GetActualOverlay();
            if (current != mode) power.SetOverlay(mode);
            ctx.Log.Info($"[{Name}] mode d'alimentation sur secteur remis à l'origine : {OverlayName(current)} → {OverlayName(mode)}");
        }

        // 2. Plan d'avant Unpark, s'il existe encore (jamais un ancien plan Unpark, supprimé).
        if (Guid.TryParse(ctx.Backup.GetOriginal(Id, PreviousSchemeKey)?.Text, out var previous))
        {
            var exists = power.ListSchemes().Contains(previous) || power.GetSchemeName(previous) is not null;
            if (previous == PowerSettings.Unpark || previous == PowerSettings.UnparkPortable)
                ctx.Log.Info($"[{Name}] ancien plan Unpark noté comme plan d'avant : Équilibré gardé");
            else if (!exists)
                ctx.Log.Info($"[{Name}] plan d'avant Unpark ({previous}) introuvable : plan actif gardé");
            else if (power.GetActiveScheme() != previous)
            {
                Powercfg($"/setactive {previous}");
                ctx.Log.Info($"[{Name}] plan d'avant Unpark remis : « {power.GetSchemeName(previous) ?? previous.ToString()} »");
            }
        }
        ctx.Backup.RemoveEntry(Id);
    }

    private void Powercfg(string args)
    {
        var result = commands.Run("powercfg.exe", args);
        ctx.Log.Info($"[{Name}] powercfg {args} → {(result.Ok ? "OK" : $"code {result.ExitCode} {result.Text}")}");
        if (!result.Ok) throw new InvalidOperationException($"powercfg {args} a échoué : {result.Text}");
    }

    /// <summary>Nom lisible d'un mode d'alimentation de Windows (journal et messages).</summary>
    public static string OverlayName(Guid overlay) => overlay.ToString() switch
    {
        "00000000-0000-0000-0000-000000000000" => "« Équilibré (recommandé) »",
        "ded574b5-45a0-4f42-8737-46345c09c238" => "« Meilleures performances »",
        "3af9b8d9-7c97-431d-ad78-34a8bfea439f" => "« Performances supérieures »",
        "961cc777-2547-4f9d-8174-7d86181b8a7a" => "« Meilleure efficacité énergétique »",
        _ => overlay.ToString(),
    };
}

/// <summary>
/// Mode frais (portables) : plafonne l'état maximal du processeur à 99 % sur secteur ET sur batterie, ce qui coupe le
/// turbo sur la plupart des processeurs. Le PC chauffe nettement moins et fait moins de bruit, contre une perte de
/// performances. S'applique au plan actif ; les valeurs d'origine de chaque plan modifié sont sauvegardées.
/// </summary>
public sealed class CoolModeSetting(SettingContext ctx, IPowerApi power, ICommandRunner commands) : ISetting
{
    public const string SettingId = "power.cool";
    public const uint Cap = 99;
    private const string Prefix = "text:power.cool:";

    public string Id => SettingId;
    public string Name => "Mode frais";
    public string Description => "Moins de chaleur et de bruit, mais moins de performances en jeu. Utile pour la bureautique ou si ton portable surchauffe.";
    public bool RequiresRestart => false;

    private static readonly Guid Sub = PowerSettings.ProcessorSubGroup;
    private static readonly Guid[] Targets = [PowerSettings.ProcThrottleMax, PowerSettings.ProcThrottleMaxEfficient];

    public bool IsApplied()
    {
        var scheme = power.GetActiveScheme();
        return power.ReadAc(scheme, Sub, PowerSettings.ProcThrottleMax) == Cap && power.ReadDc(scheme, Sub, PowerSettings.ProcThrottleMax) == Cap;
    }

    public void Apply()
    {
        var scheme = power.GetActiveScheme();
        foreach (var setting in Targets)
        {
            if (power.ReadAc(scheme, Sub, setting) is not { } ac || power.ReadDc(scheme, Sub, setting) is not { } dc) continue; // cœurs efficaces absents
            ctx.Backup.RecordOriginal(Id, Name, Key(scheme, setting), BackupValue.OfText($"{ac}/{dc}"));
            Powercfg($"/setacvalueindex {scheme} {Sub} {setting} {Cap}");
            Powercfg($"/setdcvalueindex {scheme} {Sub} {setting} {Cap}");
        }
        Powercfg($"/setactive {scheme}"); // prise en compte immédiate des nouvelles valeurs du plan actif
        ctx.Log.Info($"[{Name}] état maximal du processeur plafonné à {Cap} % (secteur et batterie) sur « {power.GetSchemeName(scheme) ?? scheme.ToString()} »");
    }

    public void Revert()
    {
        var entry = ctx.Backup.Get(Id);
        if (entry is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        var schemes = power.ListSchemes();
        var restored = new HashSet<Guid>();
        foreach (var (key, original) in entry.Originals)
        {
            if (!TryParseKey(key, out var scheme, out var setting) || original.Text?.Split('/') is not [var ac, var dc]) continue;
            if (!schemes.Contains(scheme))
            {
                ctx.Log.Info($"[{Name}] plan {scheme} supprimé entre-temps : rien à remettre");
                continue;
            }
            Powercfg($"/setacvalueindex {scheme} {Sub} {setting} {ac}");
            Powercfg($"/setdcvalueindex {scheme} {Sub} {setting} {dc}");
            restored.Add(scheme);
            ctx.Log.Info($"[{Name}] « {power.GetSchemeName(scheme) ?? scheme.ToString()} » : état maximal remis à {ac} % / {dc} %");
        }

        // Plan Unpark créé pendant que le Mode frais était actif (copie d'Équilibré plafonné) : il a hérité du plafond.
        // On le lève aussi : 100 % sur secteur, valeur d'Équilibré (qui vient d'être remise) sur batterie.
        foreach (var unpark in new[] { PowerSettings.UnparkPortable, PowerSettings.Unpark }.Where(g => schemes.Contains(g) && !restored.Contains(g)))
        {
            foreach (var setting in Targets)
            {
                if (power.ReadAc(unpark, Sub, setting) != Cap) continue;
                var dc = power.ReadDc(PowerSettings.Balanced, Sub, setting) ?? 100;
                Powercfg($"/setacvalueindex {unpark} {Sub} {setting} 100");
                Powercfg($"/setdcvalueindex {unpark} {Sub} {setting} {dc}");
                ctx.Log.Info($"[{Name}] « {power.GetSchemeName(unpark) ?? unpark.ToString()} » : plafond hérité levé (100 % / {dc} %)");
            }
        }
        Powercfg($"/setactive {power.GetActiveScheme()}");
        ctx.Backup.RemoveEntry(Id);
    }

    private static string Key(Guid scheme, Guid setting) => $"{Prefix}{scheme}:{setting}";

    private static bool TryParseKey(string key, out Guid scheme, out Guid setting)
    {
        scheme = setting = Guid.Empty;
        return key.StartsWith(Prefix, StringComparison.Ordinal) && key[Prefix.Length..].Split(':') is [var s, var t]
               && Guid.TryParse(s, out scheme) && Guid.TryParse(t, out setting);
    }

    private void Powercfg(string args)
    {
        var result = commands.Run("powercfg.exe", args);
        ctx.Log.Info($"[{Name}] powercfg {args} → {(result.Ok ? "OK" : $"code {result.ExitCode} {result.Text}")}");
        if (!result.Ok) throw new InvalidOperationException($"powercfg {args} a échoué : {result.Text}");
    }
}
