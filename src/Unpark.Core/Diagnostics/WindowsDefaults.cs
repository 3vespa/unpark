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
/// <paramref name="NoEffect"/> : réglage sans effet mesurable mais sans danger (Nagle…) : simple information grise, jamais un problème.
/// <paramref name="Dynamic"/> : valeurs lues sur le PC (une par carte réseau, par exemple), à la place de <paramref name="Values"/>.
/// <paramref name="ListedSeparately"/> : bouton ajouté à une ligne existante du Diagnostic (Game Bar), pas de ligne à part.
/// </summary>
public sealed record DefaultDefinition(
    string Id, string Title, string Explanation, bool RequiresRestart,
    IReadOnlyList<DefaultValue> Values, Func<IRegistry, bool> Exists, Func<IRegistry, string> Describe,
    bool NoEffect = false, Func<IRegistry, IReadOnlyList<DefaultValue>>? Dynamic = null, bool ListedSeparately = false)
{
    /// <summary>Valeurs à vérifier sur ce PC.</summary>
    public IReadOnlyList<DefaultValue> ValuesIn(IRegistry registry) => Dynamic?.Invoke(registry) ?? Values;
}

/// <summary>
/// Valeurs de Windows que des optimiseurs ou des Windows modifiés changent à tort : services désactivés (DPS, Spouleur, SysMain,
/// gestion radio, Windows Search), Prefetch coupé, maintenance automatique coupée, priorités « Games » du MMCSS, délais d'arrêt et
/// fermeture forcée des applis. En simple information (sans effet mesurable, sans danger) : Nagle, Network Throttling, SvcHostSplitThresholdInKB.
/// Unpark n'écrit aucune de ces valeurs dans ses réglages : il ne fait que les détecter, et les remettre à la valeur de Windows sur demande
/// (sauvegarde avant, relecture après ; « Tout annuler » garde la valeur de Windows, choix du 10/12/2026). Jamais de service désactivé : la seule valeur écrite
/// pour un service est son type de démarrage d'origine dans Windows, par le gestionnaire de services (ChangeServiceConfig, comme « sc config »).
/// </summary>
public static class WindowsDefaults
{
    /// <summary>Préfixe des identifiants (clés de sauvegarde : ne jamais les renommer).</summary>
    public const string IdPrefix = "defaut-windows.";

    private const string NotUnpark =
        " Ce n'est pas un réglage d'Unpark : il vient d'un autre outil ou d'une version modifiée de Windows. " +
        "« Remettre par défaut » remet la valeur de Windows (l'ancienne est sauvegardée avant).";

    private const string NoEffectText =
        " Réglage sans effet mesurable, modifié par un autre outil : il ne casse rien, ce n'est pas compté comme un problème. " +
        "« Remettre par défaut » remet la valeur de Windows (l'ancienne est sauvegardée avant).";

    private const int ServiceDisabled = 4;
    private const int ServiceManual = 3;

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
        // v1.4.5 : Windows Search (automatique dans Windows) signalé aussi en manuel : l'index n'est plus tenu à jour.
        Service("wsearch", "WSearch", "Windows Search (indexation)", 2,
            "Désactivé ou en manuel : la recherche du menu Démarrer, de l'Explorateur et d'Outlook devient lente ou incomplète. " +
            "Aucun gain de FPS : l'indexeur de Windows se met déjà en retrait quand le PC est utilisé.",
            flagged: start => start is ServiceDisabled or ServiceManual),

        new(IdPrefix + "prefetch", "Prefetch (préchargement des programmes)",
            "Coupé : Windows ne prépare plus le lancement des programmes que tu utilises, ils démarrent plus lentement. Aucun gain de FPS, même sur SSD." +
            NotUnpark + " Redémarrage nécessaire.",
            true,
            [new(new(RegHive.LocalMachine, PrefetchKey, "EnablePrefetcher"), RegValue.DWord(3), v => v is null || Number(v) == 3)],
            _ => true, r => $"EnablePrefetcher = {Show(r.Get(new(RegHive.LocalMachine, PrefetchKey, "EnablePrefetcher")))} (Windows : 3)"),

        new(IdPrefix + "maintenance", "Maintenance automatique",
            "Coupée : Windows ne fait plus son entretien (TRIM des SSD, mises à jour des applis, analyses de sécurité, nettoyage)." + NotUnpark,
            false,
            [new(new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled"),
                RegValue.DWord(0), v => v is null || Number(v) == 0)],
            _ => true, _ => "Désactivée (MaintenanceDisabled = 1)"),

        Games(),
        ShutdownTimeouts(),

        // v1.4.5 : enregistrement en arrière-plan de la Game Bar (désactivé dans un Windows neuf), bouton sur la ligne de la Game Bar.
        new(GameBarId, "Enregistrement en arrière-plan de la Game Bar",
            "La Game Bar enregistre en continu les dernières minutes de jeu : quelques % de FPS et des écritures sur le disque en plus. " +
            "Le couper remet la valeur de Windows (désactivé) ; « Tout annuler » le réactive.",
            false,
            [new(new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled"), RegValue.DWord(0),
                v => v is null || Number(v) == 0)],
            _ => true, _ => "Enregistrement en arrière-plan actif", ListedSeparately: true),

        // ---- Sans effet mesurable (simple information grise) ----
        Nagle(),
        new(IdPrefix + "network-throttling", "Network Throttling (NetworkThrottlingIndex)",
            "Modifié : réglage des anciennes versions de Windows pour la lecture multimédia, sans effet mesurable sur le ping ni sur les FPS." + NoEffectText,
            true,
            [new(NetworkThrottling, RegValue.DWord(10), v => v is null || Number(v) == 10)],
            _ => true, r => $"NetworkThrottlingIndex = {Show(r.Get(NetworkThrottling))} (Windows : 10)", NoEffect: true),
        new(IdPrefix + "svchost-split", "Regroupement des services (SvcHostSplitThresholdInKB)",
            "Modifié : Windows regroupe ses services dans moins de processus svchost.exe. Le Gestionnaire des tâches est plus court, mais ni la mémoire libre " +
            "ni les FPS ne changent de façon mesurable, et un service qui plante peut en entraîner d'autres." + NoEffectText,
            true,
            [new(SvcHostSplit, RegValue.DWord(SvcHostSplitWindows), v => v is null || Number(v) == SvcHostSplitWindows)],
            _ => true, r => $"SvcHostSplitThresholdInKB = {Show(r.Get(SvcHostSplit))} (Windows : {SvcHostSplitWindows})", NoEffect: true),
    ];

    private const string PrefetchKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";
    // Propriétés (et non champs) : lues pendant l'initialisation de Definitions, déclarée plus haut.
    private static RegPath NetworkThrottling => new(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex");
    private static RegPath SvcHostSplit => new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB");
    /// <summary>Valeur écrite par l'installation de Windows (0x380000, soit 3,5 Go).</summary>
    public const int SvcHostSplitWindows = 0x380000;
    private const string TcpInterfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    /// <summary>
    /// Nagle désactivé (TcpAckFrequency, TCPNoDelay) sur une ou plusieurs cartes réseau. Windows ne définit pas ces valeurs :
    /// « Remettre par défaut » les supprime.
    /// </summary>
    private static DefaultDefinition Nagle()
    {
        static IReadOnlyList<DefaultValue> Values(IRegistry r) =>
            r.SubKeyNames(RegHive.LocalMachine, TcpInterfaces)
                .SelectMany(i => new[] { "TcpAckFrequency", "TCPNoDelay" }
                    .Select(n => new DefaultValue(new(RegHive.LocalMachine, $@"{TcpInterfaces}\{i}", n), null, v => v is null)))
                .ToList();
        return new(IdPrefix + "nagle", "Algorithme de Nagle (TcpAckFrequency, TCPNoDelay)",
            "Modifié : la plupart des jeux désactivent déjà Nagle eux-mêmes sur leurs connexions, ce réglage ne change donc pas le ping en jeu." + NoEffectText,
            true, [], _ => true,
            r => $"{Values(r).Count(v => r.Get(v.Path) is not null)} valeur(s) ajoutée(s) sur les cartes réseau (Windows : absentes)",
            NoEffect: true, Dynamic: Values);
    }

    /// <summary>
    /// Modifications présentes sur ce PC (identifiants), dans l'ordre de <see cref="Definitions"/>. <paramref name="registry"/> doit être
    /// un <see cref="ServiceStartRegistry"/> pour lire les services auprès du gestionnaire de services.
    /// </summary>
    public static IReadOnlyList<string> Changed(IRegistry registry) =>
        Definitions.Where(d => !d.ListedSeparately && d.Exists(registry) && !IsDefault(registry, d)).Select(d => d.Id).ToList();

    /// <summary>Enregistrement en arrière-plan de la Game Bar (bouton de la ligne « Captures de la Xbox Game Bar »).</summary>
    public const string GameBarId = IdPrefix + "gamebar-arriere-plan";
    /// <summary>Optimisation de la distribution sur « PC sur Internet » (bouton de la ligne « Envoi des mises à jour à d'autres PC »).</summary>
    public const string DeliveryInternetId = IdPrefix + "distribution-internet";
    /// <summary>Optimisations pour les jeux en fenêtré coupées explicitement (bouton de la ligne « Optimisations pour les jeux en fenêtré »).</summary>
    public const string WindowedGamesId = IdPrefix + "jeux-fenetre";

    public static bool IsDefault(IRegistry registry, DefaultDefinition d) => d.ValuesIn(registry).All(v => v.IsFine(registry.Get(v.Path)));

    public static DefaultDefinition? Find(string id) => Definitions.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// Page Réglages manuels → Services Windows (v1.7.1) : phrase commune, affichée une seule fois en haut de la page. « Tout annuler »
    /// garde ces valeurs de Windows (choix du 10/12/2026) : le texte ne promet pas de retour en arrière.
    /// </summary>
    public const string PageIntro =
        "Ce ne sont pas des réglages d'Unpark : ces valeurs ont été changées par un autre outil ou par une version modifiée de Windows. " +
        "« Remettre par défaut » remet la valeur de Windows, après avoir sauvegardé l'ancienne. « Tout annuler » garde ensuite la valeur de Windows. " +
        "Tu avais coupé un service exprès ? Tu peux le recouper toi-même dans Services (services.msc).";

    /// <summary>Titre court et une seule phrase (ce qui ne marche plus quand c'est changé), pour la page Services Windows.</summary>
    public sealed record ShortLabel(string Title, string Effect);

    private static readonly Dictionary<string, ShortLabel> Labels = new()
    {
        [IdPrefix + "service-dps"] = new("Service de diagnostic", "Coupé : Windows ne détecte plus les problèmes, et les utilitaires de résolution ne marchent plus."),
        [IdPrefix + "service-spooler"] = new("Spouleur d'impression", "Coupé : plus aucune impression, même « Microsoft Print to PDF »."),
        [IdPrefix + "service-sysmain"] = new("SysMain", "Coupé : les programmes que tu utilises souvent démarrent plus lentement."),
        [IdPrefix + "service-rmsvc"] = new("Gestion radio", "Coupé : le mode Avion et les boutons Wi-Fi et Bluetooth peuvent ne plus marcher."),
        [IdPrefix + "service-wsearch"] = new("Windows Search", "Coupé ou en manuel : la recherche du menu Démarrer et de l'Explorateur devient lente ou incomplète."),
        [IdPrefix + "prefetch"] = new("Prefetch", "Coupé : les programmes que tu utilises démarrent plus lentement."),
        [IdPrefix + "maintenance"] = new("Maintenance automatique", "Coupée : Windows ne fait plus son entretien (TRIM des SSD, mises à jour des applis, analyses de sécurité)."),
        [IdPrefix + "mmcss-jeux"] = new("Priorités « Games » (MMCSS)", "Modifiées : le son peut grésiller et le reste du PC ralentir pendant le jeu."),
        [IdPrefix + "delais-arret"] = new("Délais d'arrêt", "Raccourcis : à l'arrêt, les programmes sont fermés sans avoir le temps d'enregistrer."),
        [GameBarId] = new("Enregistrement de la Game Bar", "Activé : quelques % de FPS et des écritures sur le disque en plus pendant le jeu."),
        [IdPrefix + "nagle"] = new("Nagle", "Modifié : aucun effet sur le ping en jeu, et rien ne casse."),
        [IdPrefix + "network-throttling"] = new("Network Throttling", "Modifié : aucun effet mesurable sur le ping ni sur les FPS, et rien ne casse."),
        [IdPrefix + "svchost-split"] = new("Regroupement des services", "Modifié : un service qui plante peut en entraîner d'autres avec lui."),
        [DeliveryInternetId] = new("Envoi des mises à jour", "Sur « PC sur Internet » : ta connexion envoie des mises à jour à des PC inconnus."),
        [WindowedGamesId] = new("Jeux en fenêtré", "Coupées : les jeux en fenêtré gardent l'ancien mode d'affichage, avec plus de retard."),
    };

    /// <summary>Titre court et phrase d'un élément « Valeur de Windows », ou null si l'identifiant est inconnu.</summary>
    public static ShortLabel? Label(string id) => Labels.GetValueOrDefault(id);

    /// <summary>
    /// Un réglage réversible par modification détectable (bouton « Remettre par défaut » et « Tout annuler »). Les types de démarrage des
    /// services passent par le gestionnaire de services (<paramref name="services"/>), le reste par le registre.
    /// </summary>
    public static IReadOnlyList<ISetting> Create(SettingContext ctx, IServiceConfigApi services)
    {
        var withServices = ctx with { Registry = new ServiceStartRegistry(ctx.Registry, services) };
        return [.. Definitions.Select(d => (ISetting)new WindowsDefaultSetting(withServices, d)), new DeliveryOptimizationLanSetting(ctx), new WindowedGamesDefaultSetting(ctx)];
    }

    // ---------- Définitions ----------

    private static RegPath ServiceStart(string service) => new(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{service}", "Start");

    private static DefaultDefinition Service(string id, string service, string name, int windowsStart, string effect, Func<long, bool>? flagged = null)
    {
        var start = ServiceStart(service);
        var windows = windowsStart == 2 ? "automatique" : "manuel";
        var isFlagged = flagged ?? (s => s == ServiceDisabled);
        return new(IdPrefix + "service-" + id, $"Service « {name} »",
            effect + NotUnpark + " Redémarrage nécessaire.",
            true,
            [new(start, RegValue.DWord(windowsStart), v => v is null || !isFlagged(Number(v)))],
            r => r.Get(start) is not null, // service absent (retiré par un Windows modifié) : rien à remettre
            r => $"{(r.Get(start) is { } v && Number(v) == ServiceManual ? "En manuel" : "Désactivé")} ({service} ; Windows : démarrage {windows})");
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
            "Modifiées : réglage d'un autre outil, sans gain prouvé, qui peut faire grésiller le son ou ralentir le reste du PC pendant le jeu." +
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
        var wrong = Definition.ValuesIn(ctx.Registry).Select(v => (v, Now: ctx.Registry.Get(v.Path))).Where(x => !x.v.IsFine(x.Now))
            .Select(x => $"{ctx.Describe(x.v.Path)} vaut {x.Now?.ToString() ?? "(absente)"} au lieu de {x.v.Default?.ToString() ?? "(absente)"}").ToList();
        return wrong.Count == 0 ? null : string.Join(" ; ", wrong);
    }

    public void Apply()
    {
        foreach (var v in Definition.ValuesIn(ctx.Registry))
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

/// <summary>
/// Optimisation de la distribution réglée sur « PC sur Internet » dans Paramètres (DownloadMode = 3) : remise sur « PC de mon réseau
/// local » (1), la valeur de Windows. Paramètres range ce choix dans le profil du service réseau (HKEY_USERS\S-1-5-20) : ce chemin
/// ne passe pas par la sauvegarde générique du registre (qui suit le profil du compte connecté), d'où ce réglage à part.
/// Rien n'est fait si une stratégie DODownloadMode existe (elle l'emporte sur Paramètres).
/// </summary>
public sealed class DeliveryOptimizationLanSetting(SettingContext ctx) : ISetting, IExplainsState
{
    public const string NetworkServiceSid = "S-1-5-20";
    public const int Internet = 3;
    public const int LocalNetwork = 1;
    private const string BackupKey = "text:do.downloadMode";
    public static readonly RegPath SettingsPath =
        new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode") { UserSid = NetworkServiceSid };

    public string Id => WindowsDefaults.DeliveryInternetId;
    public string Name => "Optimisation de la distribution : PC de mon réseau local";
    public string Description => "Windows ne partage plus ses mises à jour avec des PC sur Internet, seulement avec ceux de ton réseau local (valeur de Windows).";
    public bool RequiresRestart => true;

    public bool IsApplied() => ctx.Registry.Get(SettingsPath) is not { } v || WindowsDefaults.Number(v) != Internet;

    public string? NotAppliedDetail() => IsApplied() ? null : $"{SettingsPath} vaut encore {Internet} (PC sur Internet)";

    public void Apply()
    {
        var current = ctx.Registry.Get(SettingsPath);
        ctx.Backup.RecordOriginal(Id, Name, BackupKey, BackupValue.OfText(current is null ? "absente" : WindowsDefaults.Number(current).ToString(CultureInfo.InvariantCulture)));
        if (IsApplied())
        {
            ctx.Log.Info($"[{Name}] déjà sur une autre valeur que « PC sur Internet » : rien à changer");
            return;
        }
        ctx.Registry.Set(SettingsPath, RegValue.DWord(LocalNetwork));
        ctx.Log.Info($"[{Name}] {SettingsPath} : {Internet} (PC sur Internet) → {LocalNetwork} (réseau local)");
    }

    public void Revert()
    {
        var original = ctx.Backup.GetOriginal(Id, BackupKey)?.Text;
        if (original is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        if (original == "absente") ctx.Registry.Delete(SettingsPath);
        else if (int.TryParse(original, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mode)) ctx.Registry.Set(SettingsPath, RegValue.DWord(mode));
        ctx.Log.Info($"[{Name}] {SettingsPath} remis à {original}, comme avant");
        ctx.Backup.RemoveEntry(Id);
    }
}

/// <summary>
/// Optimisations pour les jeux en fenêtré coupées explicitement (« SwapEffectUpgradeEnable=0; » dans DirectXUserGlobalSettings) :
/// le choix est retiré, Windows reprend sa valeur par défaut. Les autres choix de la même valeur (VRR, Auto HDR…) sont gardés.
/// « Tout annuler » remet la valeur d'origine exacte.
/// </summary>
public sealed class WindowedGamesDefaultSetting(SettingContext ctx) : ISetting
{
    private const string Key = "SwapEffectUpgradeEnable";
    private static readonly RegPath ValuePath = Unpark.Core.Gaming.WindowedGamesSetting.ValuePath;

    public string Id => WindowsDefaults.WindowedGamesId;
    public string Name => "Optimisations pour les jeux en fenêtré : valeur de Windows";
    public string Description => "Retire le choix « désactivées » fait dans Paramètres ou par un autre outil : Windows reprend sa valeur par défaut.";
    public bool RequiresRestart => false;

    public bool IsApplied() => !(Unpark.Core.Gaming.WindowedGamesSetting.Parse(ctx.Registry.Get(ValuePath)?.Text).TryGetValue(Key, out var v) && v == "0");

    public void Apply()
    {
        var current = ctx.Registry.Get(ValuePath);
        ctx.Backup.RecordOriginal(Id, Name, ValuePath.BackupKey, BackupValue.Of(current));
        var pairs = Unpark.Core.Gaming.WindowedGamesSetting.Parse(current?.Text);
        if (!pairs.Remove(Key)) return;
        if (pairs.Count == 0) ctx.Registry.Delete(ValuePath);
        else ctx.Registry.Set(ValuePath, RegValue.String(Unpark.Core.Gaming.WindowedGamesSetting.Join(pairs)));
        ctx.Log.Info($"[{Name}] {Key}=0 retiré de {ValuePath}");
    }

    public void Revert() => RegistrySetting.RevertFromBackup(ctx, Id, Name);
}
