using System.Globalization;
using Unpark.Core.Backup;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Core.Diagnostics;

/// <summary>
/// Une valeur de registre de Windows : valeur par défaut à remettre, et valeurs considérées comme saines (absence comprise).
/// <paramref name="Default"/> null : Windows ne définit pas cette valeur, « Remettre par défaut » la supprime.
/// </summary>
public sealed record DefaultValue(RegPath Path, RegValue? Default, Func<RegValue?, bool> IsFine);

/// <summary>
/// Modification déconseillée faite par un autre optimiseur ou une version modifiée de Windows (jamais par Unpark), détectée par le
/// Diagnostic. <paramref name="Exists"/> : la modification peut exister sur ce PC (ex. le service est installé).
/// </summary>
public sealed record DefaultDefinition(
    string Id, string Title, string Explanation, bool RequiresRestart,
    IReadOnlyList<DefaultValue> Values, Func<IRegistry, bool> Exists, Func<IRegistry, string> Describe);

/// <summary>
/// Valeurs de Windows que des optimiseurs ou des Windows modifiés changent à tort : services désactivés (DPS, Spouleur, SysMain,
/// gestion radio), maintenance automatique coupée, priorités « Games » du MMCSS, délais d'arrêt et fermeture forcée des applis.
/// Unpark n'écrit aucune de ces valeurs dans ses réglages : il ne fait que les détecter, et les remettre à la valeur de Windows sur demande
/// (sauvegarde avant, relecture après, « Tout annuler » remet la valeur d'avant). Jamais de service désactivé : la seule valeur écrite
/// pour un service est son type de démarrage d'origine dans Windows, par le gestionnaire de services (ChangeServiceConfig, comme « sc config »).
/// </summary>
public static class WindowsDefaults
{
    /// <summary>Préfixe des identifiants (clés de sauvegarde : ne jamais les renommer).</summary>
    public const string IdPrefix = "defaut-windows.";

    private const string NotUnpark =
        " Ce n'est pas un réglage d'Unpark : il vient d'un autre optimiseur ou d'une version modifiée de Windows. " +
        "« Remettre par défaut » remet la valeur de Windows (sauvegardée avant, « Tout annuler » sait revenir en arrière).";

    private const int ServiceDisabled = 4;

    public static IReadOnlyList<DefaultDefinition> Definitions { get; } =
    [
        Service("dps", "DPS", "Service de stratégie de diagnostic", 2,
            "Désactivé : Windows ne détecte plus les problèmes, et les utilitaires de résolution des problèmes ne marchent plus. Aucun gain de FPS."),
        Service("spooler", "Spooler", "Spouleur d'impression", 2,
            "Désactivé : plus aucune impression, même « Microsoft Print to PDF ». Aucun gain de FPS."),
        Service("sysmain", "SysMain", "SysMain (préchargement des applis)", 2,
            "Désactivé : Windows ne précharge plus les programmes que tu utilises souvent, ils démarrent plus lentement. Aucun gain de FPS mesurable."),
        Service("rmsvc", "RmSvc", "Service de gestion radio", 3,
            "Désactivé : le mode Avion et les boutons Wi-Fi et Bluetooth des Paramètres rapides peuvent ne plus marcher."),

        new(IdPrefix + "maintenance", "Maintenance automatique",
            "Coupée : Windows ne fait plus son entretien (TRIM des SSD, mises à jour des applis, analyses de sécurité, nettoyage)." + NotUnpark,
            false,
            [new(new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled"),
                RegValue.DWord(0), v => v is null || Number(v) == 0)],
            _ => true, _ => "Désactivée (MaintenanceDisabled = 1)"),

        Games(),
        ShutdownTimeouts(),
    ];

    /// <summary>
    /// Modifications présentes sur ce PC (identifiants), dans l'ordre de <see cref="Definitions"/>. <paramref name="registry"/> doit être
    /// un <see cref="ServiceStartRegistry"/> pour lire les services auprès du gestionnaire de services.
    /// </summary>
    public static IReadOnlyList<string> Changed(IRegistry registry) =>
        Definitions.Where(d => d.Exists(registry) && !IsDefault(registry, d)).Select(d => d.Id).ToList();

    public static bool IsDefault(IRegistry registry, DefaultDefinition d) => d.Values.All(v => v.IsFine(registry.Get(v.Path)));

    public static DefaultDefinition? Find(string id) => Definitions.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// Un réglage réversible par modification détectable (bouton « Remettre par défaut » et « Tout annuler »). Les types de démarrage des
    /// services passent par le gestionnaire de services (<paramref name="services"/>), le reste par le registre.
    /// </summary>
    public static IReadOnlyList<ISetting> Create(SettingContext ctx, IServiceConfigApi services)
    {
        var withServices = ctx with { Registry = new ServiceStartRegistry(ctx.Registry, services) };
        return Definitions.Select(d => (ISetting)new WindowsDefaultSetting(withServices, d)).ToList();
    }

    // ---------- Définitions ----------

    private static RegPath ServiceStart(string service) => new(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{service}", "Start");

    private static DefaultDefinition Service(string id, string service, string name, int windowsStart, string effect)
    {
        var start = ServiceStart(service);
        var windows = windowsStart == 2 ? "automatique" : "manuel";
        return new(IdPrefix + "service-" + id, $"Service « {name} »",
            effect + NotUnpark + " Redémarrage nécessaire.",
            true,
            [new(start, RegValue.DWord(windowsStart), v => v is null || Number(v) != ServiceDisabled)],
            r => r.Get(start) is not null, // service absent (retiré par un Windows modifié) : rien à remettre
            _ => $"Désactivé ({service} ; Windows : démarrage {windows})");
    }

    private const string GamesKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games";

    private static DefaultDefinition Games()
    {
        DefaultValue Dword(string name, int value) =>
            new(new(RegHive.LocalMachine, GamesKey, name), RegValue.DWord(value), v => v is null || Number(v) == value);
        DefaultValue Text(string name, string value) =>
            new(new(RegHive.LocalMachine, GamesKey, name), RegValue.String(value),
                v => v is null || string.Equals(v.Text?.Trim(), value, StringComparison.OrdinalIgnoreCase));
        DefaultValue[] values = [Dword("GPU Priority", 8), Dword("Priority", 2), Text("Scheduling Category", "Medium"), Text("SFIO Priority", "Normal")];
        return new(IdPrefix + "mmcss-jeux", "Priorités « Games » du planificateur multimédia (MMCSS)",
            "Modifiées : réglage d'optimiseur sans gain prouvé, qui peut faire grésiller le son ou ralentir le reste du PC pendant le jeu." +
            NotUnpark + " Redémarrage nécessaire.",
            true, values, _ => true, r => Mismatches(r, values));
    }

    private static DefaultDefinition ShutdownTimeouts()
    {
        const string desktop = @"Control Panel\Desktop";
        // Délais : la valeur de Windows ou plus (plus long = arrêt plus lent, sans risque) ; absente = valeur intégrée de Windows.
        // WaitToKillServiceTimeout existe dans un Windows neuf (« 5000 ») : remis à cette valeur. Les valeurs de Control Panel\Desktop
        // n'existent pas dans un Windows neuf : supprimées (Windows reprend sa valeur intégrée), comme le recommande UserDiag.
        DefaultValue AtLeast(RegHive hive, string key, string name, int windows, bool definedByWindows) =>
            new(new(hive, key, name), definedByWindows ? RegValue.String(windows.ToString(CultureInfo.InvariantCulture)) : null,
                v => v is null || Number(v) >= windows);
        DefaultValue[] values =
        [
            AtLeast(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", 5000, definedByWindows: true),
            AtLeast(RegHive.CurrentUser, desktop, "WaitToKillAppTimeout", 20000, definedByWindows: false),
            AtLeast(RegHive.CurrentUser, desktop, "HungAppTimeout", 5000, definedByWindows: false),
            new(new(RegHive.CurrentUser, desktop, "AutoEndTasks"), null, v => v is null || Number(v) == 0),
        ];
        return new(IdPrefix + "delais-arret", "Délais d'arrêt de Windows",
            "Raccourcis, ou fermeture forcée des applis : à l'arrêt, Windows ferme les programmes sans leur laisser le temps d'enregistrer " +
            "(travail non enregistré perdu, fichiers ou sauvegardes de jeux abîmés)." + NotUnpark + " Pris en compte à la prochaine ouverture de session.",
            true, values, _ => true, r => Mismatches(r, values));
    }

    private static string Mismatches(IRegistry r, IEnumerable<DefaultValue> values) =>
        string.Join(", ", values.Select(v => (v, Now: r.Get(v.Path))).Where(x => !x.v.IsFine(x.Now))
            .Select(x => $"{x.v.Path.Name} = {Show(x.Now)} (Windows : {Show(x.v.Default)})"));

    private static string Show(RegValue? v) => v is null ? "(absente)" : v.Kind is RegKind.String or RegKind.ExpandString ? v.Text ?? "" : v.Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Nombre d'une valeur DWORD ou texte (les optimiseurs écrivent l'un ou l'autre) ; -1 si illisible.</summary>
    internal static long Number(RegValue v) => v.Kind switch
    {
        RegKind.DWord or RegKind.QWord => v.Number,
        RegKind.String or RegKind.ExpandString => long.TryParse(v.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1,
        _ => -1,
    };
}

/// <summary>
/// Remet les valeurs de Windows d'une <see cref="DefaultDefinition"/>. Seules les valeurs modifiées sont sauvegardées puis écrites ;
/// l'annulation remet exactement la valeur d'avant (celle de l'autre optimiseur).
/// </summary>
public sealed class WindowsDefaultSetting(SettingContext ctx, DefaultDefinition definition) : ISetting, IExplainsState
{
    public DefaultDefinition Definition { get; } = definition;
    public string Id => Definition.Id;
    public string Name => $"Valeur de Windows : {Definition.Title}";
    public string Description => Definition.Explanation;
    public bool RequiresRestart => Definition.RequiresRestart;

    public bool IsApplied() => WindowsDefaults.IsDefault(ctx.Registry, Definition);

    public string? NotAppliedDetail()
    {
        var wrong = Definition.Values.Select(v => (v, Now: ctx.Registry.Get(v.Path))).Where(x => !x.v.IsFine(x.Now))
            .Select(x => $"{ctx.Describe(x.v.Path)} vaut {x.Now?.ToString() ?? "(absente)"} au lieu de {x.v.Default?.ToString() ?? "(absente)"}").ToList();
        return wrong.Count == 0 ? null : string.Join(" ; ", wrong);
    }

    public void Apply()
    {
        foreach (var v in Definition.Values)
        {
            var current = ctx.Registry.Get(v.Path);
            if (v.IsFine(current)) continue; // valeur saine : ni sauvegardée ni touchée
            ctx.Backup.RecordOriginal(Id, Name, v.Path.BackupKey, BackupValue.Of(current));
            if (v.Default is null) ctx.Registry.Delete(v.Path); // valeur que Windows ne définit pas : supprimée
            else ctx.Registry.Set(v.Path, v.Default);
            ctx.Log.Info($"[{Name}] {ctx.Describe(v.Path)} : {current?.ToString() ?? "(absente)"} → {v.Default?.ToString() ?? "(supprimée)"}");
        }
    }

    public void Revert() => RegistrySetting.RevertFromBackup(ctx, Id, Name);
}
