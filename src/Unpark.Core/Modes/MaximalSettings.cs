using System.Globalization;
using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Power;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Core.Modes;

/// <summary>Ce que le PC contient, pour ne proposer que les éléments du mode Maximal qui ont un effet.</summary>
/// <param name="Build">Numéro de build de Windows.</param>
/// <param name="IsLaptop">PC portable (lu à la demande : détection asynchrone).</param>
/// <param name="EdgeInstalled">Microsoft Edge installé (pour « Edge allégé »).</param>
/// <param name="ModernStandby">PC en veille moderne (lu à la demande) : pas de plan Unpark Performance, donc pas d'options d'alimentation.</param>
public sealed record MaximalEnvironment(int Build, Func<bool> IsLaptop, bool EdgeInstalled = true, Func<bool>? ModernStandby = null)
{
    /// <summary>Tout présent, PC fixe sous Windows 11 24H2 (tests).</summary>
    public static MaximalEnvironment Desktop { get; } = new(26100, () => false);
}

/// <summary>
/// Éléments propres au mode Maximal (v1.6.0). Les identifiants servent de clés dans backup.json : ne jamais les renommer.
/// Éléments repris de WinUtil (Chris Titus Tech, licence MIT, voir THIRD-PARTY-NOTICES.md) : idées réécrites en C#, chaque valeur vérifiée.
/// </summary>
public static class MaximalSettings
{
    public const string DiagTrackId = MaximalMode.IdPrefix + "service.diagtrack";
    public const string SpoolerId = MaximalMode.IdPrefix + "service.spooler";
    public const string TrkWksId = MaximalMode.IdPrefix + "service.trkwks";
    public const string MapsBrokerId = MaximalMode.IdPrefix + "service.mapsbroker";
    public const string PcaSvcId = MaximalMode.IdPrefix + "service.pcasvc";
    public const string SysMainId = MaximalMode.IdPrefix + "service.sysmain";
    public const string EndTaskId = MaximalMode.IdPrefix + "endtask";
    public const string BsodDetailsId = MaximalMode.IdPrefix + "bsod-details";
    public const string PwshTelemetryId = MaximalMode.IdPrefix + "pwsh-telemetry";
    public const string BraveId = MaximalMode.IdPrefix + "brave";
    public const string NvmeId = MaximalMode.IdPrefix + "power.nvme";
    public const string UsbSuspendId = MaximalMode.IdPrefix + "power.usb-suspend";
    // Ajouts du 10/12/2026 (liste validée par l'utilisateur, reprise de WinUtil)
    public const string StorSvcId = MaximalMode.IdPrefix + "service.storsvc";
    public const string SharedAccessId = MaximalMode.IdPrefix + "service.sharedaccess";
    public const string WSearchId = MaximalMode.IdPrefix + "service.wsearch";
    public const string LocationId = MaximalMode.IdPrefix + "location";
    public const string TransparencyId = MaximalMode.IdPrefix + "transparency";
    public const string ReservedStorageId = MaximalMode.IdPrefix + "reserved-storage";
    public const string HomeGalleryId = MaximalMode.IdPrefix + "explorer-home-gallery";
    public const string UpdatersId = MaximalMode.IdPrefix + "updaters";
    public const string DeviceMetadataId = MaximalMode.IdPrefix + "device-metadata";
    public const string EdgeId = MaximalMode.IdPrefix + "edge";
    public const string VisualFxId = MaximalMode.IdPrefix + "visualfx";

    /// <summary>Type de démarrage : manuel (le service démarre seulement si un programme en a besoin).</summary>
    public const int Manual = 3;
    /// <summary>Type de démarrage : désactivé.</summary>
    public const int Disabled = 4;

    public const string BravePolicies = @"SOFTWARE\Policies\BraveSoftware\Brave";
    public const string EnvironmentKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    public const string PrintersKey = @"SYSTEM\CurrentControlSet\Control\Print\Printers";
    public const string EdgePolicies = @"SOFTWARE\Policies\Microsoft\Edge";
    /// <summary>Stratégie « Désactiver l'emplacement » (documentation Microsoft : gérer les connexions de Windows vers les services Microsoft, Location).</summary>
    public const string LocationPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors";
    /// <summary>Stratégie « Empêcher la récupération des métadonnées de périphérique à partir d'Internet » (Policy CSP DeviceInstallation).</summary>
    public const string DeviceMetadataKey = @"SOFTWARE\Policies\Microsoft\Windows\Device Metadata";
    /// <summary>Accueil et Galerie du volet de navigation de l'Explorateur (System.IsPinnedToNameSpaceTree, documenté par Microsoft pour les extensions du Shell).</summary>
    public const string HomeClsid = "{f874310e-b6b7-47dc-bc84-b9e6b38f5903}";
    public const string GalleryClsid = "{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}";

    /// <summary>Texte des options USB, choisi par l'utilisateur (10/12/2026).</summary>
    public const string UsbText =
        "Utile seulement si ton casque, ton DAC ou un périphérique USB se coupe ou grésille ; aucun gain pour la souris ni les FPS ; " +
        "Microsoft déconseille de désactiver la veille sélective.";

    /// <summary>Sous-groupe « Disque » et tolérances de latence NVMe (documentation Microsoft des réglages d'alimentation NVMe).</summary>
    public static readonly Guid SubDisk = new("0012ee47-9041-4b5d-9b77-535fba8b1442");
    public static readonly Guid NvmePrimaryLatencyTolerance = new("fc95af4d-40e7-4b6d-835a-56d131dbc80e");
    public static readonly Guid NvmeSecondaryLatencyTolerance = new("dbc9e238-6de9-49e3-92cd-8c2b4946b472");
    /// <summary>Sous-groupe « Paramètres USB » et suspension sélective (déjà écrite par le plan Unpark).</summary>
    public static readonly Guid SubUsb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    public static readonly Guid UsbSelectiveSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

    /// <summary>
    /// Tous les éléments, même absents de ce PC, pour que « Tout annuler » les défasse toujours. Les types de démarrage des services passent
    /// par le gestionnaire de services (<paramref name="services"/>), jamais par le registre.
    /// </summary>
    /// <param name="ui">Effets visuels (SystemParametersInfo) ; sans lui, l'élément « Effets visuels allégés » n'est pas créé (tests).</param>
    public static IReadOnlyList<ISetting> Create(SettingContext ctx, IServiceConfigApi services, IPowerApi power, ICommandRunner commands, MaximalEnvironment env,
        ISystemUiApi? ui = null)
    {
        var withServices = ctx with { Registry = new ServiceStartRegistry(ctx.Registry, services) };
        MaximalServiceSetting Service(string id, string service, string name, int target, MaximalRisk risk, string effect, string breaks,
            UserDiagStatus userDiag, bool defaultChecked, Func<string?>? condition = null) =>
            new(withServices, id, service, name, target, risk, effect, breaks, userDiag, defaultChecked, condition);

        var items = new List<ISetting>
        {
            // ---- Confort et confidentialité (repris de WinUtil) ----
            new MaximalRegistrySetting(ctx, EndTaskId, "« Fin de tâche » au clic droit de la barre des tâches",
                "Ajoute « Fin de tâche » au clic droit d'une appli dans la barre des tâches, pour fermer un programme bloqué sans le Gestionnaire des tâches. " +
                "C'est l'option de Paramètres → Système → Pour les développeurs.",
                requiresRestart: false,
                [new(new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask"), RegValue.DWord(1))],
                MaximalGroup.WinUtil, MaximalRisk.Safe, "Rien : une ligne de plus dans le menu du clic droit.",
                condition: () => env.Build < 22631 ? "Seulement sur Windows 11 23H2 et plus récent." : null),
            new MaximalRegistrySetting(ctx, BsodDetailsId, "Écran bleu détaillé",
                "En cas d'écran bleu, Windows affiche le code d'erreur et ses paramètres, utiles pour trouver le pilote en cause.",
                requiresRestart: true,
                [new(new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\CrashControl", "DisplayParameters"), RegValue.DWord(1))],
                MaximalGroup.WinUtil, MaximalRisk.Safe,
                "Rien. Sur Windows 11 24H2 et plus récent, l'écran d'arrêt a changé : l'affichage des paramètres reste à vérifier."),
            new MaximalRegistrySetting(ctx, PwshTelemetryId, "Télémétrie de PowerShell 7 coupée",
                "PowerShell 7 n'envoie plus ses statistiques d'utilisation à Microsoft : variable d'environnement POWERSHELL_TELEMETRY_OPTOUT, " +
                "la méthode documentée par Microsoft. Pris en compte à la prochaine ouverture de session.",
                requiresRestart: true,
                [new(new RegPath(RegHive.LocalMachine, EnvironmentKey, "POWERSHELL_TELEMETRY_OPTOUT"), RegValue.String("1"))],
                MaximalGroup.WinUtil, MaximalRisk.Safe, "Rien : PowerShell marche pareil.",
                condition: () => PwshInstalled(ctx.Registry) ? null : "PowerShell 7 n'est pas installé."),
            new MaximalRegistrySetting(ctx, BraveId, "Brave allégé",
                "Stratégies officielles de Brave : Rewards, Wallet, VPN, Leo (assistant IA), News et Talk désactivés, statistiques d'utilisation " +
                "(ping et P3A) coupées. Tor reste disponible dans les fenêtres privées.",
                requiresRestart: false,
                [
                    Brave("BraveRewardsDisabled", 1), Brave("BraveWalletDisabled", 1), Brave("BraveVPNDisabled", 1), Brave("BraveAIChatEnabled", 0),
                    Brave("BraveNewsDisabled", 1), Brave("BraveTalkDisabled", 1), Brave("BraveStatsPingEnabled", 0), Brave("BraveP3AEnabled", 0),
                ],
                MaximalGroup.WinUtil, MaximalRisk.Safe,
                "Tant que c'est appliqué, Brave affiche « géré par votre organisation » (brave://management). « Tout annuler » retire les stratégies et la mention.",
                defaultChecked: false,
                condition: () => BraveInstalled(ctx.Registry) ? null : "Brave n'est pas installé."),

            new MaximalRegistrySetting(ctx, HomeGalleryId, "Accueil et Galerie retirés de l'Explorateur",
                "L'Explorateur s'ouvre sur « Ce PC », et Accueil et Galerie disparaissent du volet de gauche. Confort seulement : aucun gain de vitesse.",
                requiresRestart: true,
                [
                    new(new RegPath(RegHive.CurrentUser, $@"Software\Classes\CLSID\{HomeClsid}", "System.IsPinnedToNameSpaceTree"), RegValue.DWord(0)),
                    new(new RegPath(RegHive.CurrentUser, $@"Software\Classes\CLSID\{GalleryClsid}", "System.IsPinnedToNameSpaceTree"), RegValue.DWord(0)),
                    new(new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo"), RegValue.DWord(1)),
                ],
                MaximalGroup.WinUtil, MaximalRisk.Safe,
                "On perd la liste des fichiers récents et des favoris de l'Accueil, et la Galerie de photos de l'Explorateur.",
                condition: () => env.Build < 22621 ? "Seulement sur Windows 11 22H2 et plus récent (Accueil et Galerie n'existent pas avant)." : null),
            new MaximalRegistrySetting(ctx, TransparencyId, "Transparence coupée",
                "Même interrupteur que Paramètres → Personnalisation → Couleurs → Effets de transparence : menus, barre des tâches et fenêtres opaques. " +
                "Gain très faible, surtout sur une carte graphique intégrée.",
                requiresRestart: true,
                [new(new RegPath(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"), RegValue.DWord(0))],
                MaximalGroup.WinUtil, MaximalRisk.Breaks, "Windows perd son effet de verre (Mica, Acrylique) : c'est seulement visuel.",
                defaultChecked: false),
            new MaximalRegistrySetting(withServices, LocationId, "Localisation coupée",
                "Stratégie Microsoft « Désactiver l'emplacement » et service de géolocalisation (lfsvc) désactivé : plus aucune appli ne peut lire la position du PC.",
                requiresRestart: true,
                [
                    new(new RegPath(RegHive.LocalMachine, LocationPolicyKey, "DisableLocation"), RegValue.DWord(1)),
                    new(new RegPath(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\lfsvc", "Start"), RegValue.DWord(Disabled)),
                ],
                MaximalGroup.WinUtil, MaximalRisk.Breaks,
                "Plus de météo locale automatique, de « Localiser mon appareil » ni de fuseau horaire réglé tout seul. Paramètres affiche la localisation comme gérée par l'organisation.",
                defaultChecked: false, userDiag: UserDiagStatus.Flagged,
                condition: () => services.GetStartType("lfsvc") is null ? "Le service de géolocalisation (lfsvc) n'existe pas sur ce PC." : null),
            new MaximalRegistrySetting(ctx, DeviceMetadataId, "Applis compagnons bloquées au branchement d'un périphérique",
                "Stratégie Microsoft « Empêcher la récupération des métadonnées de périphérique à partir d'Internet » : Windows ne télécharge plus " +
                "d'appli ou d'icône du fabricant quand tu branches un écran, une souris ou un casque. Ce qui est déjà installé n'est pas touché.",
                requiresRestart: false,
                [new(new RegPath(RegHive.LocalMachine, DeviceMetadataKey, "PreventDeviceMetadataFromNetwork"), RegValue.DWord(1))],
                MaximalGroup.WinUtil, MaximalRisk.Safe,
                "Le logiciel d'une nouvelle souris ou d'un nouveau clavier ne s'installe plus tout seul : il faut le télécharger sur le site du fabricant.",
                defaultChecked: false),
            new MaximalRegistrySetting(ctx, EdgeId, "Edge allégé",
                "Stratégies officielles de Microsoft Edge : assistant d'achat, Microsoft Rewards, écran de premier lancement, campagne « navigateur par défaut » " +
                "et pages d'erreur en ligne désactivés. Complète les réglages d'Edge de la page Réglages manuels.",
                requiresRestart: false,
                [
                    Edge("EdgeShoppingAssistantEnabled", 0), Edge("ShowMicrosoftRewards", 0), Edge("HideFirstRunExperience", 1),
                    Edge("DefaultBrowserSettingsCampaignEnabled", 0), Edge("AlternateErrorPagesEnabled", 0),
                ],
                MaximalGroup.WinUtil, MaximalRisk.Safe,
                "Edge affiche « Votre navigateur est géré par votre organisation » tant que c'est appliqué.",
                condition: () => env.EdgeInstalled ? null : "Microsoft Edge n'est pas installé."),
            new MaximalReservedStorageSetting(ctx, commands, ReservedStorageId),

            // ---- Services Windows (gestionnaire de services, sauvegarde, relecture) ----
            Service(DiagTrackId, "DiagTrack", "Service de télémétrie (DiagTrack) désactivé", Disabled, MaximalRisk.Safe,
                "« Expériences des utilisateurs connectés et télémétrie » ne tourne plus : moins d'envois à Microsoft, moins d'activité disque et réseau.",
                "Rien d'utile : Windows Update, le Store et Defender marchent sans lui.", UserDiagStatus.Flagged, defaultChecked: true),
            Service(TrkWksId, "TrkWks", "Suivi des liens distribués (TrkWks) en manuel", Manual, MaximalRisk.Safe,
                "Ne démarre plus avec Windows : il ne sert qu'aux raccourcis vers des fichiers déplacés sur un réseau d'entreprise.",
                "Rien sur un PC personnel.", UserDiagStatus.Flagged, defaultChecked: true),
            Service(MapsBrokerId, "MapsBroker", "Cartes téléchargées (MapsBroker) en manuel", Manual, MaximalRisk.Safe,
                "Ne démarre plus avec Windows : il ne sert qu'aux cartes hors connexion de l'appli Cartes.",
                "Rien : il démarre encore si l'appli Cartes en a besoin.", UserDiagStatus.Flagged, defaultChecked: true),
            Service(PcaSvcId, "PcaSvc", "Assistant Compatibilité des programmes (PcaSvc) en manuel", Manual, MaximalRisk.Breaks,
                "Ne démarre plus avec Windows : il surveille les vieux programmes pour proposer des réglages de compatibilité.",
                "Les vieux programmes ne proposent plus d'aide de compatibilité après un plantage.", UserDiagStatus.None, defaultChecked: false),
            Service(SpoolerId, "Spooler", "Spouleur d'impression désactivé (sans imprimante)", Disabled, MaximalRisk.Breaks,
                "Plus de service d'impression en arrière-plan.",
                "Plus aucune impression, même « Microsoft Print to PDF ». Proposé seulement si aucune imprimante physique n'est installée.",
                UserDiagStatus.Flagged, defaultChecked: false,
                condition: () => PhysicalPrinters(ctx.Registry) is { Count: > 0 } p ? $"Imprimante installée ({string.Join(", ", p)}) : le spouleur est nécessaire." : null),
            Service(StorSvcId, "StorSvc", "Service de stockage (StorSvc) en manuel", Manual, MaximalRisk.Safe,
                "Ne démarre plus avec Windows : il démarre tout seul quand Paramètres → Stockage ou une appli en a besoin.",
                "Rien : Windows le relance à la demande.", UserDiagStatus.Flagged, defaultChecked: true),
            Service(SharedAccessId, "SharedAccess", "Partage de connexion Internet (SharedAccess) désactivé", Disabled, MaximalRisk.Breaks,
                "Plus de service de partage de connexion en arrière-plan.",
                "Le point d'accès mobile du PC (Paramètres → Réseau → Point d'accès mobile) ne marche plus.", UserDiagStatus.Flagged, defaultChecked: false),
            Service(WSearchId, "WSearch", "Indexation de Windows Search (WSearch) désactivée", Disabled, MaximalRisk.Risky,
                "Windows n'indexe plus tes fichiers : moins d'activité disque en arrière-plan, surtout sur un disque dur.",
                "La recherche de fichiers dans l'Explorateur et le menu Démarrer devient très lente, et Outlook ne trouve plus rien dans tes e-mails. " +
                "Sur un SSD, aucun gain de FPS mesurable.", UserDiagStatus.Flagged, defaultChecked: false),
            Service(SysMainId, "SysMain", "SysMain (préchargement des applis) désactivé", Disabled, MaximalRisk.Breaks,
                "Windows ne précharge plus en mémoire les programmes que tu utilises souvent : un peu moins d'activité disque et de mémoire au repos, " +
                "surtout visible avec 8 Go de RAM ou un disque dur.",
                "Les programmes et Windows démarrent plus lentement. Aucun gain de FPS mesurable sur un SSD : Unpark le déconseille ailleurs.",
                UserDiagStatus.Flagged, defaultChecked: false),

            new MaximalUpdatersSetting(withServices, UpdatersId),

            // ---- Alimentation, PC fixe seulement (plan Unpark Performance) ----
            new MaximalPowerSetting(ctx, power, commands, NvmeId, "SSD NVMe toujours prêt",
                "Tolérance de latence NVMe à 0 (principale et secondaire) dans le plan Unpark Performance : le SSD ne descend plus dans ses états " +
                "d'économie d'énergie. Gain possible sur les temps de chargement après un moment calme, pas sur les FPS.",
                [(SubDisk, "SUB_DISK", NvmePrimaryLatencyTolerance, 0u), (SubDisk, "SUB_DISK", NvmeSecondaryLatencyTolerance, 0u)],
                MaximalRisk.Breaks, "Quelques watts de plus au repos et un SSD plus chaud de plusieurs degrés sur certains modèles.", env),
            new MaximalPowerSetting(ctx, power, commands, UsbSuspendId, "Veille sélective USB désactivée",
                "Dans le plan Unpark Performance, Windows ne met plus en veille les périphériques USB inutilisés. " + UsbText,
                [(SubUsb, SubUsb.ToString(), UsbSelectiveSuspend, 0u)],
                MaximalRisk.Breaks, "Un peu plus de consommation au repos. " + UsbText, env),
        };
        if (ui is not null) items.Insert(items.FindIndex(s => s.Id == ReservedStorageId), new MaximalVisualEffectsSetting(ctx, ui, VisualFxId));
        return items;
    }

    /// <summary>
    /// Pour le plan Unpark (<see cref="UnparkPowerPlan.KeepValue"/>) : la veille USB désactivée est gardée tant que l'option du mode Maximal
    /// est appliquée (sauvegarde présente). Sinon, le plan remet sa valeur.
    /// </summary>
    public static bool KeepPowerValue(PowerSettingDef def, uint value, BackupStore backup) =>
        def.Setting == UsbSelectiveSuspend && value == 0 && backup.Get(UsbSuspendId) is not null;

    private static RegistryChange Edge(string name, int value) => new(new RegPath(RegHive.LocalMachine, EdgePolicies, name), RegValue.DWord(value));

    private static RegistryChange Brave(string name, int value) => new(new RegPath(RegHive.LocalMachine, BravePolicies, name), RegValue.DWord(value));

    /// <summary>PowerShell 7 installé (versions inscrites par son installateur).</summary>
    public static bool PwshInstalled(IRegistry registry) =>
        registry.SubKeyNames(RegHive.LocalMachine, @"SOFTWARE\Microsoft\PowerShellCore\InstalledVersions").Count > 0;

    /// <summary>Brave installé (pour tous les comptes ou pour le compte connecté).</summary>
    public static bool BraveInstalled(IRegistry registry)
    {
        const string uninstall = @"Microsoft\Windows\CurrentVersion\Uninstall\BraveSoftware Brave-Browser";
        return registry.SubKeyNames(RegHive.LocalMachine, $@"SOFTWARE\{uninstall}").Count > 0
            || registry.Get(new RegPath(RegHive.LocalMachine, $@"SOFTWARE\{uninstall}", "DisplayName")) is not null
            || registry.Get(new RegPath(RegHive.LocalMachine, $@"SOFTWARE\WOW6432Node\{uninstall}", "DisplayName")) is not null
            || registry.Get(new RegPath(RegHive.CurrentUser, $@"Software\{uninstall}", "DisplayName")) is not null;
    }

    /// <summary>Ports des imprimantes virtuelles de Windows et d'Office (PDF, XPS, Fax, OneNote, fichier).</summary>
    private static readonly string[] VirtualPorts = ["PORTPROMPT:", "NUL:", "SHRFAX:", "XPSPORT:", "FILE:"];

    /// <summary>
    /// Imprimantes physiques installées (noms). Une imprimante dont le port est inconnu compte comme physique : dans le doute,
    /// le spouleur n'est pas proposé.
    /// </summary>
    public static IReadOnlyList<string> PhysicalPrinters(IRegistry registry) =>
        registry.SubKeyNames(RegHive.LocalMachine, PrintersKey)
            .Where(name =>
            {
                var port = registry.Get(new RegPath(RegHive.LocalMachine, $@"{PrintersKey}\{name}", "Port"))?.Text?.Trim() ?? "";
                var isVirtual = VirtualPorts.Contains(port, StringComparer.OrdinalIgnoreCase)
                                || port.StartsWith("Microsoft.Office.OneNote", StringComparison.OrdinalIgnoreCase)
                                || port.StartsWith("OneNote", StringComparison.OrdinalIgnoreCase);
                return !isVirtual;
            })
            .ToList();
}

/// <summary>Élément du mode Maximal fait de valeurs de registre (jamais contre une stratégie déjà en place avec une autre valeur).</summary>
public sealed class MaximalRegistrySetting(
    SettingContext ctx, string id, string name, string description, bool requiresRestart, IReadOnlyList<RegistryChange> changes,
    MaximalGroup group, MaximalRisk risk, string breaks, bool defaultChecked = true, Func<string?>? condition = null,
    UserDiagStatus userDiag = UserDiagStatus.None)
    : RegistrySetting(ctx, id, name, description, requiresRestart, changes), IConditionalSetting, IMaximalItem
{
    private readonly SettingContext _ctx = ctx;
    public MaximalGroup Group => group;
    public MaximalRisk Risk => risk;
    public string Effect => Description;
    public string Breaks => breaks;
    public UserDiagStatus UserDiag => userDiag;
    public bool Definitive => false;
    public bool DefaultChecked => defaultChecked;

    /// <summary>Fonction absente, ou stratégie déjà en place avec une autre valeur (organisation, autre outil) : jamais écrasée.</summary>
    public string? UnavailableReason()
    {
        if (_ctx.Backup.Get(Id) is not null) return null;
        if (condition?.Invoke() is { } reason) return reason;
        var managed = Changes.Any(c => c.Path.Key.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase)
                                       && _ctx.Registry.Get(c.Path) is { } now && !c.Desired.SameAs(now));
        return managed ? "Déjà réglé autrement par une stratégie (organisation ou autre outil) : Unpark n'y touche pas." : null;
    }

    public override void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        base.Apply();
    }
}

/// <summary>
/// Service passé en manuel ou désactivé, par le gestionnaire de services (ChangeServiceConfig), jamais par le registre. Proposé seulement
/// s'il démarre automatiquement (sinon le changer ne ferait rien) et s'il n'est pas dans la liste protégée. Sauvegarde du type d'origine,
/// relecture après, « Tout annuler » le remet.
/// </summary>
public sealed class MaximalServiceSetting : RegistrySetting, IConditionalSetting, IMaximalItem
{
    private readonly SettingContext _ctx;
    private readonly Func<string?>? _condition;
    private readonly RegPath _start;

    public MaximalServiceSetting(SettingContext ctx, string id, string service, string name, int target, MaximalRisk risk, string effect,
        string breaks, UserDiagStatus userDiag, bool defaultChecked, Func<string?>? condition = null)
        : base(ctx, id, name, effect + " Redémarrage nécessaire.", requiresRestart: true,
            [new(new RegPath(RegHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{service}", "Start"), RegValue.DWord(target))])
    {
        if (MaximalMode.IsProtectedService(service)) throw new ArgumentException($"Le service {service} est protégé : jamais modifié.", nameof(service));
        if (target is not (MaximalSettings.Manual or MaximalSettings.Disabled)) throw new ArgumentOutOfRangeException(nameof(target));
        if (ctx.Registry is not ServiceStartRegistry) throw new ArgumentException("Les services passent par le gestionnaire de services.", nameof(ctx));
        _ctx = ctx;
        _condition = condition;
        _start = Changes[0].Path;
        Service = service;
        Target = target;
        Risk = risk;
        Effect = effect;
        Breaks = breaks;
        UserDiag = userDiag;
        DefaultChecked = defaultChecked;
    }

    public string Service { get; }
    public int Target { get; }
    public MaximalGroup Group => MaximalGroup.Services;
    public MaximalRisk Risk { get; }
    public string Effect { get; }
    public string Breaks { get; }
    public UserDiagStatus UserDiag { get; }
    public bool Definitive => false;
    public bool DefaultChecked { get; }

    /// <summary>
    /// Manuel : seulement depuis Automatique (sinon rien ne change). Désactivé : depuis Automatique ou Manuel, car un service manuel
    /// démarre encore à la demande (SharedAccess, lfsvc : démarrage sur déclencheur) ; le désactiver l'en empêche vraiment.
    /// </summary>
    public string? UnavailableReason()
    {
        if (_ctx.Backup.Get(Id) is not null) return null;
        var start = _ctx.Registry.Get(_start);
        if (start is null) return $"Le service {Service} n'existe pas sur ce PC.";
        if (start.Number == Target) return null; // déjà dans l'état voulu : affiché « Déjà en place »
        var allowed = Target == MaximalSettings.Disabled ? start.Number is 2 or 3 : start.Number == 2;
        if (!allowed)
            return Target == MaximalSettings.Disabled
                ? $"Le service {Service} est déjà désactivé ou réservé au système sur ce PC."
                : $"Le service {Service} ne démarre pas automatiquement sur ce PC : le passer en manuel ne ferait rien.";
        return _condition?.Invoke();
    }

    public override void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        base.Apply();
    }
}

/// <summary>
/// Valeurs du plan Unpark Performance (PC fixe seulement), réglées par powercfg par-dessus le plan, avec leur propre sauvegarde :
/// « Tout annuler » remet les valeurs d'avant. Si le plan Unpark a été supprimé entre-temps, il n'y a plus rien à remettre.
/// </summary>
public sealed class MaximalPowerSetting(
    SettingContext ctx, IPowerApi power, ICommandRunner commands, string id, string name, string description,
    IReadOnlyList<(Guid Sub, string SubArg, Guid Setting, uint Value)> values, MaximalRisk risk, string breaks, MaximalEnvironment env)
    : ISetting, IConditionalSetting, IMaximalItem, IExplainsState
{
    private static Guid Plan => PowerSettings.Unpark;

    public string Id => id;
    public string Name => name;
    public string Description => description;
    public bool RequiresRestart => false;
    public MaximalGroup Group => MaximalGroup.Power;
    public MaximalRisk Risk => risk;
    public string Effect => description;
    public string Breaks => breaks;
    public UserDiagStatus UserDiag => UserDiagStatus.None;
    public bool Definitive => false;
    public bool DefaultChecked => false;
    public IReadOnlyList<(Guid Sub, string SubArg, Guid Setting, uint Value)> Values => values;

    private static string Key(Guid sub, Guid setting) => $"powercfg:{Plan}/{sub}/{setting}";

    /// <summary>
    /// Disponible sur un PC fixe sans veille moderne, même si le plan Unpark Performance n'est pas encore actif : le mode Maximal applique
    /// d'abord le mode Recommandé, qui l'installe et l'active, puis ces options dans le même lot. Le réglage doit exister (lu sur le plan
    /// Unpark s'il existe, sinon sur le plan actif, dont il sera copié).
    /// </summary>
    public string? UnavailableReason()
    {
        if (ctx.Backup.Get(Id) is not null) return null;
        if (env.IsLaptop()) return "Seulement sur un PC fixe : sur un portable, la batterie et la chaleur passent avant.";
        if (env.ModernStandby?.Invoke() == true) return "PC en veille moderne : il n'utilise pas le plan Unpark Performance.";
        var source = power.ReadAc(Plan, values[0].Sub, values[0].Setting) is not null ? Plan : power.GetActiveScheme();
        if (values.Any(v => power.ReadAc(source, v.Sub, v.Setting) is null)) return "Ce réglage d'alimentation n'existe pas sur ce PC.";
        return null;
    }

    public bool IsApplied() => values.All(v => power.ReadAc(Plan, v.Sub, v.Setting) == v.Value);

    public string? NotAppliedDetail()
    {
        var wrong = values.Where(v => power.ReadAc(Plan, v.Sub, v.Setting) != v.Value)
            .Select(v => $"{v.Setting} vaut {power.ReadAc(Plan, v.Sub, v.Setting)?.ToString(CultureInfo.InvariantCulture) ?? "(absent)"} au lieu de {v.Value}")
            .ToList();
        return wrong.Count == 0 ? null : string.Join(" ; ", wrong);
    }

    public void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        if (power.GetActiveScheme() != Plan)
            throw new InvalidOperationException("Le plan Unpark Performance n'est pas actif : applique le mode Recommandé, puis réessaie.");
        foreach (var v in values)
        {
            var current = power.ReadAc(Plan, v.Sub, v.Setting) ?? throw new InvalidOperationException("Réglage d'alimentation absent du plan Unpark Performance.");
            // Sauvegarde AVANT toute modification (jamais écrasée si déjà présente).
            ctx.Backup.RecordOriginal(Id, Name, Key(v.Sub, v.Setting), BackupValue.OfText(current.ToString(CultureInfo.InvariantCulture)));
            if (current == v.Value) continue;
            Powercfg($"/setacvalueindex {Plan} {v.SubArg} {v.Setting} {v.Value}");
        }
        Powercfg($"/setactive {Plan}"); // nouvelles valeurs du plan actif prises en compte
    }

    public void Revert()
    {
        var entry = ctx.Backup.Get(Id);
        if (entry is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        if (power.ReadAc(Plan, values[0].Sub, values[0].Setting) is null)
            ctx.Log.Info($"[{Name}] plan Unpark absent : rien à remettre");
        else
        {
            foreach (var v in values)
            {
                if (ctx.Backup.GetOriginal(Id, Key(v.Sub, v.Setting))?.Text is not { } text || !uint.TryParse(text, CultureInfo.InvariantCulture, out var original)) continue;
                if (power.ReadAc(Plan, v.Sub, v.Setting) != original)
                    Powercfg($"/setacvalueindex {Plan} {v.SubArg} {v.Setting} {original}");
            }
            if (power.GetActiveScheme() == Plan) Powercfg($"/setactive {Plan}");
        }
        ctx.Backup.RemoveEntry(Id);
    }

    private void Powercfg(string args)
    {
        var result = commands.Run("powercfg.exe", args);
        ctx.Log.Info($"[{Name}] powercfg {args} → {(result.Ok ? "OK" : $"code {result.ExitCode} {result.Text}")}");
        if (!result.Ok) throw new InvalidOperationException($"powercfg {args} a échoué : {result.Text}");
    }
}

/// <summary>
/// Programmes de mise à jour tiers (Google, Adobe, Edge) passés de « automatique » à « manuel », par le gestionnaire de services, jamais
/// désactivés ni désinstallés : leurs tâches planifiées et les applis elles-mêmes continuent de chercher les mises à jour. Les noms des
/// services de Google changent avec chaque version (GoogleUpdaterService131…) : la liste est lue au moment d'appliquer. Chaque type de
/// démarrage d'origine est sauvegardé ; « Tout annuler » le remet.
/// </summary>
public sealed class MaximalUpdatersSetting(SettingContext withServices, string id) : ISetting, IConditionalSetting, IMaximalItem, IExplainsState
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    /// <summary>Noms exacts, puis débuts de noms (services de Google numérotés par version).</summary>
    public static readonly IReadOnlyList<string> Names = ["gupdate", "gupdatem", "AdobeARMservice", "edgeupdate"];
    public static readonly IReadOnlyList<string> Prefixes = ["GoogleUpdaterService", "GoogleUpdaterInternalService"];

    public static bool IsUpdater(string service) =>
        (Names.Contains(service, StringComparer.OrdinalIgnoreCase) || Prefixes.Any(p => service.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        && !MaximalMode.IsProtectedService(service);

    public string Id => id;
    public string Name => "Programmes de mise à jour tiers en manuel (Google, Adobe, Edge)";
    public string Description =>
        "Les services de mise à jour de Google, d'Adobe Acrobat et d'Edge ne démarrent plus avec Windows. Les mises à jour continuent : " +
        "leurs tâches planifiées et les applis elles-mêmes les cherchent. Jamais désactivés ni désinstallés. Redémarrage nécessaire.";
    public bool RequiresRestart => true;
    public MaximalGroup Group => MaximalGroup.Services;
    public MaximalRisk Risk => MaximalRisk.Safe;
    public string Effect => Description;
    public string Breaks => "Rien : les mises à jour peuvent arriver un peu plus tard, à l'ouverture de l'appli.";
    /// <summary>
    /// Test UserDiag de l'utilisateur (10/12/2026) : edgeupdate en manuel est signalé. Google et Adobe n'étaient pas sur son PC :
    /// « Peut être signalé » quand seul l'un d'eux est présent.
    /// </summary>
    public UserDiagStatus UserDiag =>
        Found().Contains("edgeupdate", StringComparer.OrdinalIgnoreCase) ? UserDiagStatus.Flagged
        : Found().Count > 0 ? UserDiagStatus.Probable : UserDiagStatus.None;
    public bool Definitive => false;
    public bool DefaultChecked => true;

    private static RegPath Start(string service) => new(RegHive.LocalMachine, $@"{ServicesKey}\{service}", "Start");

    /// <summary>Programmes de mise à jour présents sur ce PC.</summary>
    public IReadOnlyList<string> Found() => withServices.Registry.SubKeyNames(RegHive.LocalMachine, ServicesKey).Where(IsUpdater).ToList();

    /// <summary>Ceux qui démarrent encore automatiquement.</summary>
    public IReadOnlyList<string> Automatic() => Found().Where(s => withServices.Registry.Get(Start(s)) is { Number: 2 }).ToList();

    public string? UnavailableReason()
    {
        if (withServices.Backup.Get(Id) is not null) return null;
        return Automatic().Count == 0 ? "Aucun programme de mise à jour de Google, d'Adobe ou d'Edge ne démarre automatiquement sur ce PC." : null;
    }

    public bool IsApplied() => withServices.Backup.Get(Id) is not null && Automatic().Count == 0;

    public string? NotAppliedDetail() => Automatic() is { Count: > 0 } a ? "Encore en automatique : " + string.Join(", ", a) : null;

    public void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        foreach (var service in Automatic())
        {
            var path = Start(service);
            // Sauvegarde AVANT toute modification (jamais écrasée si déjà présente).
            withServices.Backup.RecordOriginal(Id, Name, path.BackupKey, BackupValue.Of(withServices.Registry.Get(path)));
            withServices.Registry.Set(path, RegValue.DWord(MaximalSettings.Manual));
            withServices.Log.Info($"[{Name}] {service} : automatique → manuel");
        }
    }

    /// <summary>Remet chaque type de démarrage sauvegardé (par le gestionnaire de services), puis efface la sauvegarde.</summary>
    public void Revert() => RegistrySetting.RevertFromBackup(withServices, Id, Name);
}

/// <summary>
/// Stockage réservé de Windows désactivé, par la commande DISM documentée par Microsoft (DISM Storage reserve command-line options) :
/// DISM /Online /Set-ReservedStorageState. L'état est lu avec /Get-ReservedStorageState en anglais (/English) pour ne pas dépendre de la
/// langue de Windows. « Tout annuler » le réactive s'il était actif.
/// </summary>
public sealed class MaximalReservedStorageSetting(SettingContext ctx, ICommandRunner commands, string id)
    : ISetting, IConditionalSetting, IMaximalItem
{
    private const string BackupKey = "text:reserved-storage";

    public string Id => id;
    public string Name => "Stockage réservé désactivé";
    public string Description =>
        "Windows garde environ 7 Go de côté pour ses mises à jour. Désactivé, cet espace redevient libre (commande DISM officielle de Microsoft).";
    public bool RequiresRestart => false;
    public MaximalGroup Group => MaximalGroup.WinUtil;
    public MaximalRisk Risk => MaximalRisk.Breaks;
    public string Effect => Description;
    public string Breaks =>
        "Une grosse mise à jour de Windows peut échouer si le disque est presque plein. Utile seulement sur un petit SSD.";
    public UserDiagStatus UserDiag => UserDiagStatus.None;
    public bool Definitive => false;
    public bool DefaultChecked => false;

    /// <summary>true = activé, false = désactivé, null = illisible (DISM absent ou Windows trop ancien).</summary>
    /// <summary>Arguments de DISM : /Online d'abord, puis l'option globale /English, comme dans la syntaxe documentée.</summary>
    public const string GetArgs = "/Online /English /Get-ReservedStorageState";

    public bool? Enabled() => Parse(commands.Run("DISM.exe", GetArgs), ctx.Log);

    /// <summary>
    /// « Reserved storage is enabled. » / « disabled. » (sortie en anglais). Lecture tolérante : la ligne qui parle du stockage réservé,
    /// puis « enabled » ou « disabled ». Sortie illisible : notée dans le journal (pour la corriger), et null.
    /// </summary>
    public static bool? Parse(CommandResult result, Logging.IActionLog? log = null)
    {
        foreach (var line in result.Output.Split('\n'))
        {
            if (!line.Contains("reserved storage", StringComparison.OrdinalIgnoreCase) && !line.Contains("state", StringComparison.OrdinalIgnoreCase)) continue;
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\bdisabled\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return false;
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\benabled\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
        }
        log?.Warn($"[Stockage réservé] sortie de DISM illisible (code {result.ExitCode}) : {result.Text}");
        return null;
    }

    public string? UnavailableReason()
    {
        if (ctx.Backup.Get(Id) is not null) return null;
        return Enabled() is null
            ? "État du stockage réservé illisible (DISM a répondu autrement que prévu ; détails dans le journal). Windows 10 2004 ou plus récent nécessaire."
            : null;
    }

    public bool IsApplied() => Enabled() == false;

    public void Apply()
    {
        var enabled = Enabled() ?? throw new InvalidOperationException("État du stockage réservé illisible.");
        ctx.Backup.RecordOriginal(Id, Name, BackupKey, BackupValue.OfText(enabled ? "enabled" : "disabled"));
        if (!enabled) return;
        Set("Disabled");
    }

    public void Revert()
    {
        if (ctx.Backup.Get(Id) is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        if (ctx.Backup.GetOriginal(Id, BackupKey)?.Text == "enabled" && Enabled() == false) Set("Enabled");
        ctx.Backup.RemoveEntry(Id);
    }

    private void Set(string state)
    {
        var result = commands.Run("DISM.exe", $"/Online /English /Set-ReservedStorageState /State:{state}");
        ctx.Log.Info($"[{Name}] DISM /Set-ReservedStorageState /State:{state} → {(result.Ok ? "OK" : $"code {result.ExitCode} {result.Text}")}");
        if (!result.Ok) throw new InvalidOperationException(RefusalMessage(result));
    }

    /// <summary>0x800f0975 (CBS_E_RESERVED_STORAGE_IN_USE) : « This operation is not supported when reserved storage is in use ».</summary>
    public const int InUseCode = unchecked((int)0x800F0975);

    /// <summary>
    /// Message affiché quand DISM refuse. 0x800f0975 : Windows se sert du stockage réservé pour une mise à jour pas terminée ; DISM dit
    /// d'attendre la fin des opérations de maintenance. La sortie complète de DISM reste dans le journal, pas dans le message.
    /// </summary>
    public static string RefusalMessage(CommandResult result) =>
        result.ExitCode == InUseCode || result.Text.Contains("0x800f0975", StringComparison.OrdinalIgnoreCase)
            ? "Windows utilise en ce moment le stockage réservé pour une mise à jour pas terminée (erreur DISM 0x800f0975). " +
              "Ouvre Windows Update, installe les mises à jour en attente, redémarre le PC, puis réessaie. Rien n'a été changé."
            : $"DISM a refusé le changement (code {result.ExitCode} ; sortie complète dans le journal). Rien n'a été changé.";
}

/// <summary>
/// Effets visuels du mode Maximal (choix de l'utilisateur, 10/12/2026) : « Paramètres personnalisés » des Options de performances de
/// Windows, tout désactivé SAUF quatre effets jamais touchés : miniatures au lieu d'icônes, contenu des fenêtres pendant leur déplacement,
/// animations de la barre des tâches, lissage des polices. Pas « Ajuster afin d'obtenir les meilleures performances » (tout décoché) : trop laid.
/// Effets par SystemParametersInfo (documenté par Microsoft) ; Peek, aperçus enregistrés de la barre des tâches, rectangle de sélection
/// translucide et ombres des icônes du Bureau n'ont pas de fonction SystemParametersInfo : leurs valeurs de registre (celles des cases de
/// Windows) sont écrites, sans page Microsoft qui les documente. Chaque état d'origine est sauvegardé ; « Tout annuler » remet exactement
/// les effets d'avant.
/// </summary>
public sealed class MaximalVisualEffectsSetting(SettingContext ctx, ISystemUiApi ui, string id) : ISetting, IConditionalSetting, IMaximalItem, IExplainsState
{
    private const string FxPrefix = "text:fx:";
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Dwm = @"Software\Microsoft\Windows\DWM";

    /// <summary>« Paramètres personnalisés » dans la fenêtre Options de performances.</summary>
    public static readonly RegPath FxMode = new(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting");

    /// <summary>Contenu des fenêtres pendant leur déplacement : gardé (choix de l'utilisateur).</summary>
    public const uint DragFullWindowsGet = 0x0026;

    /// <summary>Effets coupés par SystemParametersInfo : ceux de l'ancien réglage, sauf le déplacement des fenêtres.</summary>
    public static IReadOnlyList<VisualEffect> Effects { get; } =
        VisualEffectsSetting.Effects.Where(e => e.GetAction != DragFullWindowsGet).ToList();

    /// <summary>Cases sans fonction SystemParametersInfo : valeur de registre à 0 (désactivé).</summary>
    public static IReadOnlyList<(string Label, RegPath Path)> RegistryEffects { get; } =
    [
        ("Activer Peek", new(RegHive.CurrentUser, Dwm, "EnableAeroPeek")),
        ("Enregistrer les aperçus des miniatures de la barre des tâches", new(RegHive.CurrentUser, Dwm, "AlwaysHibernateThumbnails")),
        ("Afficher un rectangle de sélection translucide", new(RegHive.CurrentUser, Advanced, "ListviewAlphaSelect")),
        ("Utiliser des ombres pour le nom des icônes du Bureau", new(RegHive.CurrentUser, Advanced, "ListviewShadow")),
    ];

    /// <summary>Les quatre effets gardés, jamais écrits (pour les tests et l'explication).</summary>
    public static IReadOnlyList<RegPath> NeverTouched { get; } =
    [
        new(RegHive.CurrentUser, Advanced, "IconsOnly"),          // miniatures au lieu d'icônes
        new(RegHive.CurrentUser, Advanced, "TaskbarAnimations"),  // animations de la barre des tâches
        new(RegHive.CurrentUser, @"Control Panel\Desktop", "FontSmoothing"),
        new(RegHive.CurrentUser, @"Control Panel\Desktop", "DragFullWindows"),
    ];

    public string Id => id;
    public string Name => "Effets visuels allégés";
    public string Description =>
        "« Paramètres personnalisés » des Options de performances : animations, fondus, ombres et Peek coupés. Garde les miniatures, " +
        "le lissage des polices, le déplacement fluide des fenêtres et les animations de la barre des tâches.";
    public bool RequiresRestart => true;
    public MaximalGroup Group => MaximalGroup.WinUtil;
    public MaximalRisk Risk => MaximalRisk.Breaks;
    public string Effect => Description;
    public string Breaks =>
        "Windows paraît un peu plus sec (menus et fenêtres sans animation ni ombre). Gain réel seulement sur un PC modeste ; aucun gain de FPS en jeu sur un PC récent.";
    public UserDiagStatus UserDiag => UserDiagStatus.None;
    public bool Definitive => false;
    public bool DefaultChecked => false;

    public string? UnavailableReason() => null;

    public bool IsApplied() => Effects.All(e => !ui.GetEffect(e)) && RegistryEffects.All(r => ctx.Registry.Get(r.Path) is { Number: 0 });

    public string? NotAppliedDetail()
    {
        var on = Effects.Where(ui.GetEffect).Select(e => e.Label)
            .Concat(RegistryEffects.Where(r => ctx.Registry.Get(r.Path) is not { Number: 0 }).Select(r => r.Label)).ToList();
        return on.Count == 0 ? null : "Encore activé : " + string.Join(", ", on);
    }

    public void Apply()
    {
        // Sauvegarde AVANT toute modification (jamais écrasée si déjà présente).
        ctx.Backup.RecordOriginal(Id, Name, FxMode.BackupKey, BackupValue.Of(ctx.Registry.Get(FxMode)));
        foreach (var e in Effects)
            ctx.Backup.RecordOriginal(Id, Name, FxPrefix + e.SetAction.ToString("X4"), BackupValue.OfText(ui.GetEffect(e) ? "1" : "0"));
        foreach (var (_, path) in RegistryEffects)
            ctx.Backup.RecordOriginal(Id, Name, path.BackupKey, BackupValue.Of(ctx.Registry.Get(path)));

        ctx.Registry.Set(FxMode, RegValue.DWord(3));
        foreach (var e in Effects)
        {
            if (!ui.GetEffect(e)) continue;
            ui.SetEffect(e, false);
            ctx.Log.Info($"[{Name}] « {e.Label} » : activé → désactivé");
        }
        foreach (var (label, path) in RegistryEffects)
        {
            if (ctx.Registry.Get(path) is { Number: 0 }) continue;
            ctx.Registry.Set(path, RegValue.DWord(0));
            ctx.Log.Info($"[{Name}] « {label} » : désactivé");
        }
    }

    public void Revert()
    {
        if (ctx.Backup.Get(Id) is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        // Effets SystemParametersInfo d'après la sauvegarde (même si la liste change dans une version future).
        foreach (var e in VisualEffectsSetting.Effects)
        {
            var original = ctx.Backup.GetOriginal(Id, FxPrefix + e.SetAction.ToString("X4"))?.Text;
            if (original is null) continue;
            var on = original == "1";
            if (ui.GetEffect(e) != on) ui.SetEffect(e, on);
            ctx.Log.Info($"[{Name}] « {e.Label} » remis à l'origine : {(on ? "activé" : "désactivé")}");
        }
        RegistrySetting.RevertFromBackup(ctx, Id, Name); // VisualFXSetting et les quatre valeurs (ou leur absence), puis la sauvegarde effacée
    }
}
