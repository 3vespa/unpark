using Unpark.Core.Gaming;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Core.Privacy;

/// <summary>
/// Un réglage de Paramètres → Confidentialité et sécurité : valeurs écrites par Paramètres (ou stratégie officielle documentée),
/// sauvegardées avant d'être changées et remises par « Annuler » / « Tout annuler ».
/// </summary>
/// <param name="ManagedPolicy">Stratégie de groupe qui, si elle existe, impose ce réglage (PC d'entreprise ou d'école) : Unpark n'y touche pas.</param>
/// <param name="DefaultChecked">Coché par défaut dans la section Confidentialité.</param>
/// <param name="Note">Remarque affichée sous le réglage (ce qu'on perd, limite de Windows Famille…).</param>
/// <param name="Section">Section de la page Debloat : Confidentialité, ou « Désactiver sans désinstaller ».</param>
/// <param name="Requires">Fonction de Windows sans laquelle le réglage n'est pas proposé (Edge, Recall, Windows 10 ou 11).</param>
/// <param name="WindowsDefaults">
/// Valeur de chaque changement dans un Windows neuf (même ordre que <paramref name="Changes"/>), null = valeur absente. Renseignée à partir
/// de la v1.4.5 : les tests vérifient que « Tout annuler » remet exactement ces valeurs sur un PC neuf.
/// </param>
public sealed record PrivacyDef(
    string Id, string Group, string Name, string Description, IReadOnlyList<RegistryChange> Changes,
    RegPath? ManagedPolicy = null, bool DefaultChecked = true, string? Note = null, string? Warning = null,
    PrivacySection Section = PrivacySection.Privacy, PrivacyRequirement Requires = PrivacyRequirement.None,
    IReadOnlyList<RegValue?>? WindowsDefaults = null);

/// <summary>Une ligne des sections Confidentialité et « Désactiver sans désinstaller » de la page Debloat.</summary>
public interface IPrivacyItem
{
    PrivacySection Section { get; }
    string Group { get; }
    bool DefaultChecked { get; }
    string? Note { get; }
}

/// <summary>Section de la page Debloat où le réglage est affiché.</summary>
public enum PrivacySection { Privacy, DisableWithoutUninstall }

/// <summary>Fonction de Windows nécessaire pour proposer un réglage.</summary>
/// <summary>
/// <see cref="WidgetsPolicy"/> (v1.7.0) : Windows 11 avant 26H2. Sur 26H2 (build 26300), Windows refuse la stratégie des Widgets
/// (constaté en VM pour Park OS, et signalé par d'autres outils) : le réglage est « non disponible » au lieu d'échouer.
/// </summary>
public enum PrivacyRequirement { None, Windows10, Windows11, Edge, Recall, CopilotPlus, WidgetsPolicy }

/// <summary>Ce que le PC contient, pour ne proposer que les réglages qui ont un effet.</summary>
/// <param name="Build">Numéro de build de Windows (0 : inconnu). 26300 = Windows 11 26H2.</param>
public sealed record PrivacyEnvironment(bool IsWindows11, bool EdgeInstalled, bool RecallPresent, int Build = 0)
{
    /// <summary>Tout présent (tests, et anciennes signatures sans détection).</summary>
    public static PrivacyEnvironment All { get; } = new(true, true, true);

    public string? Missing(PrivacyRequirement requirement) => requirement switch
    {
        PrivacyRequirement.Windows10 when IsWindows11 => "Réglage de Windows 10 seulement.",
        PrivacyRequirement.Windows11 when !IsWindows11 => "Réglage de Windows 11 seulement.",
        PrivacyRequirement.WidgetsPolicy when !IsWindows11 => "Réglage de Windows 11 seulement.",
        PrivacyRequirement.WidgetsPolicy when Build >= WidgetsPolicyRefusedBuild => WidgetsRefusedText,
        PrivacyRequirement.Edge when !EdgeInstalled => "Microsoft Edge n'est pas installé.",
        PrivacyRequirement.Recall when !RecallPresent => "Recall n'est pas présent sur ce PC.",
        // Click to Do fait partie des fonctions IA des PC Copilot+, livrées dans le même paquet système que Recall.
        PrivacyRequirement.CopilotPlus when !RecallPresent => "Les fonctions IA des PC Copilot+ (Click to Do) ne sont pas présentes sur ce PC.",
        _ => null,
    };

    /// <summary>
    /// Lecture seule : Windows 11 (build 22000 et plus), Edge (désinstallation ou mise à jour d'Edge inscrites dans le registre),
    /// Recall (paquet système MicrosoftWindows.Client.AIX, présent seulement sur les PC qui le proposent).
    /// </summary>
    public static PrivacyEnvironment Detect(IRegistry registry, int build, Func<string, bool> directoryExists)
    {
        RegPath Uninstall(string root) => new(RegHive.LocalMachine, $@"{root}\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge", "DisplayVersion");
        RegPath Update(string root) => new(RegHive.LocalMachine, $@"{root}\Microsoft\EdgeUpdate\Clients\{{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}}", "pv");
        var edge = new[] { @"SOFTWARE\WOW6432Node", "SOFTWARE" }.Any(root => registry.Get(Uninstall(root)) is not null || registry.Get(Update(root)) is not null);
        bool recall;
        try { recall = directoryExists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps", RecallPackageFolder)); }
        catch { recall = false; }
        return new(build >= 22000, edge, recall, build);
    }

    /// <summary>Windows 11 26H2 : la stratégie des Widgets y est refusée.</summary>
    public const int WidgetsPolicyRefusedBuild = 26300;

    public const string WidgetsRefusedText =
        "Non disponible sur cette version de Windows (26H2) : Windows y refuse la stratégie des Widgets. " +
        "Tu peux les cacher dans Paramètres → Personnalisation → Barre des tâches → Widgets.";

    public const string RecallPackageFolder = "MicrosoftWindows.Client.AIX_cw5n1h2txyewy";
}

/// <summary>
/// Confidentialité : vie privée, pas de gain de FPS. Les identifiants servent de clés dans backup.json : ne jamais les renommer.
/// </summary>
public static class PrivacySettings
{
    private const string Consent = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const string CdmKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string EdgePolicies = @"SOFTWARE\Policies\Microsoft\Edge";

    /// <summary>Explication des stratégies d'Edge (décochées par défaut).</summary>
    public const string EdgeManagedNote =
        "Stratégie officielle d'Edge : tant qu'elle est active, Edge affiche « Votre navigateur est géré par votre organisation » " +
        "(menu et edge://management). C'est normal, ce n'est pas un logiciel malveillant ; « Annuler » ou « Tout annuler » retire la stratégie et la mention.";

    /// <summary>Avertissement des fichiers récents du menu Démarrer.</summary>
    public const string RecentFilesWarning =
        "Ce réglage de Windows coupe aussi les fichiers récents de l'Explorateur (Accès rapide) et les listes de raccourcis de la barre des tâches. " +
        "« Annuler » les rétablit. Continuer ?";

    /// <summary>Avertissement de la reconnaissance vocale en ligne.</summary>
    public const string OnlineSpeechWarning =
        "La saisie vocale (Windows + H) et la dictée ne marcheront plus pour la plupart des langues, et Voice Access peut être limité. " +
        "« Annuler » les rétablit. Continuer ?";

    /// <summary>Avertissement des autorisations utilisées par Courrier, Calendrier, Outlook ou Teams (décochées par défaut).</summary>
    public const string MailCalendarWarning =
        "Courrier, Calendrier, Outlook, Teams ou Contacts peuvent ne plus afficher ces informations tant que l'accès est coupé. " +
        "Ne le coupe que si tu n'utilises pas ces applis. « Annuler » le rétablit. Continuer ?";

    /// <summary>Limite des éditions Famille et Professionnel, rappelée sous le réglage des données de diagnostic.</summary>
    public const string HomeEditionNote =
        "Windows envoie toujours les données de diagnostic obligatoires : sur Windows Famille (et Professionnel), c'est le minimum possible, " +
        "seules les éditions Entreprise et Éducation peuvent descendre plus bas. Unpark ne force rien au-delà de ce que Windows autorise.";

    private static RegistryChange Dword(RegHive hive, string key, string name, int value) => new(new RegPath(hive, key, name), RegValue.DWord(value));
    private static RegistryChange Edge(string name) => Dword(RegHive.LocalMachine, EdgePolicies, name, 0);
    private static RegValue On => RegValue.DWord(1);

    /// <summary>Avertissement des applications en arrière-plan.</summary>
    public const string BackgroundAppsWarning =
        "Les applis du Microsoft Store (WhatsApp, Teams, Courrier, Horloge…) ne pourront plus tourner en arrière-plan : plus de notifications " +
        "ni d'alarmes quand elles sont fermées. Les programmes classiques (Discord, Steam…) ne sont pas concernés. « Réactiver » rétablit tout. Continuer ?";
    private static RegistryChange Deny(string capability) => new(new RegPath(RegHive.CurrentUser, $@"{Consent}\{capability}", "Value"), RegValue.String("Deny"));
    private static RegPath AppPolicy(string name) => new(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", name);

    private static PrivacyDef App(string id, string capability, string policy, string label, string description, bool defaultChecked = true, string? note = null, string? warning = null) =>
        new($"privacy.app.{id}", "Autorisations des applis", $"Accès des applis : {label} coupé", description, [Deny(capability)],
            AppPolicy(policy), defaultChecked, note, warning);

    public static IReadOnlyList<PrivacyDef> Definitions { get; } =
    [
        // ---- Général ----
        new("privacy.advertisingid", "Général", "Identifiant de publicité désactivé",
            "Les applis ne peuvent plus utiliser ton identifiant de publicité pour des publicités ciblées. Les publicités restent, moins personnalisées.",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0)],
            new RegPath(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy")),
        new("privacy.settingssuggestions", "Général", "Contenu suggéré dans Paramètres désactivé",
            "Paramètres n'affiche plus de suggestions ni de publicités pour des applis et services Microsoft.",
            [
                Dword(RegHive.CurrentUser, CdmKey, "SubscribedContent-338393Enabled", 0),
                Dword(RegHive.CurrentUser, CdmKey, "SubscribedContent-353694Enabled", 0),
                Dword(RegHive.CurrentUser, CdmKey, "SubscribedContent-353696Enabled", 0),
            ]),
        new("privacy.sponsoredapps", "Général", "Installation automatique d'applis sponsorisées désactivée",
            "Windows n'installe plus tout seul des applis et jeux mis en avant (Candy Crush, TikTok…) ni les applis proposées par le fabricant du PC. " +
            "Les applis déjà installées restent (elles se retirent plus haut, dans le Debloat).",
            [
                Dword(RegHive.CurrentUser, CdmKey, "SilentInstalledAppsEnabled", 0),
                Dword(RegHive.CurrentUser, CdmKey, "OemPreInstalledAppsEnabled", 0),
                Dword(RegHive.CurrentUser, CdmKey, "PreInstalledAppsEnabled", 0),
            ], WindowsDefaults: [On, On, On]),
        new("privacy.applaunchtracking", "Général", "Suivi des lancements d'applis désactivé",
            "Windows ne note plus quelles applis tu lances. Tu perds seulement la liste « Les plus utilisées » du menu Démarrer et de la recherche.",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", 0)]),
        new("privacy.languagelist", "Général", "Liste des langues cachée aux sites web",
            "Les sites ne lisent plus ta liste de langues pour choisir la langue des pages : ils se basent sur celle du navigateur.",
            [Dword(RegHive.CurrentUser, @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1)]),

        // ---- Entrée manuscrite et personnalisation de la saisie ----
        new("privacy.inking", "Entrée manuscrite et saisie", "Dictionnaire personnel de saisie désactivé",
            "Windows ne se sert plus de ce que tu tapes ou écris au stylet pour construire un dictionnaire personnel. Les suggestions de saisie sont moins personnalisées.",
            [
                Dword(RegHive.CurrentUser, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1),
                Dword(RegHive.CurrentUser, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1),
                Dword(RegHive.CurrentUser, @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0),
                Dword(RegHive.CurrentUser, @"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0),
            ]),

        // ---- Diagnostics et commentaires ----
        new("privacy.optionaldiagnostics", "Diagnostics et commentaires", "Données de diagnostic facultatives désactivées",
            "Windows n'envoie plus que les données de diagnostic obligatoires (comme le réglage « Envoyer des données de diagnostic facultatives » désactivé).",
            [Dword(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 1)],
            new RegPath(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"), Note: HomeEditionNote),
        new("privacy.tailoredexperiences", "Diagnostics et commentaires", "Expériences personnalisées désactivées",
            "Microsoft n'utilise plus tes données de diagnostic pour personnaliser conseils, publicités et recommandations.",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)]),
        new("privacy.feedbackfrequency", "Diagnostics et commentaires", "Demandes de commentaires : jamais",
            "Windows ne te demande plus ton avis par des notifications.",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)]),
        new("privacy.ceip", "Diagnostics et commentaires", "Programme d'amélioration de l'expérience utilisateur désactivé",
            "Stratégie officielle « Désactiver le programme d'amélioration de l'expérience utilisateur Windows ». Ancien programme : sur Windows 10 et 11, " +
            "l'essentiel passe déjà par les données de diagnostic, l'effet est donc faible.",
            [Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0)]),
        new("privacy.improveinking", "Diagnostics et commentaires", "Envoi de ce que tu écris et tapes désactivé",
            "Windows n'envoie plus à Microsoft ce que tu tapes ou écris au stylet pour améliorer la reconnaissance (Paramètres → Confidentialité et sécurité → " +
            "Diagnostics et commentaires → Améliorer l'écriture manuscrite et la saisie).",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Input\TIPC", "Enabled", 0)], WindowsDefaults: [On]),

        // ---- Historique des activités ----
        new("privacy.activityhistory", "Historique des activités", "Historique des activités désactivé",
            "Windows ne garde plus l'historique des applis, fichiers et sites que tu ouvres. Stratégie officielle de Windows : Paramètres peut afficher " +
            "« géré par votre organisation » sur cette page tant que ce réglage est actif, c'est normal.",
            [
                Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0),
            ]),

        // ---- Recherche ----
        new("privacy.searchweb", "Recherche", "Recherche web (Bing) coupée dans le menu Démarrer",
            "La recherche du menu Démarrer ne montre plus de résultats web Bing et n'envoie plus ce que tu tapes à Bing : elle cherche seulement dans le PC. " +
            "Stratégie officielle « Désactiver l'affichage des entrées de recherche récentes dans la zone de recherche de l'Explorateur ».",
            [Dword(RegHive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)],
            Note: "Les recherches récentes de la barre de recherche de l'Explorateur ne sont plus affichées non plus."),
        new("privacy.searchhighlights", "Recherche", "Points forts de la recherche désactivés",
            "Plus d'illustrations ni de contenus du jour (fêtes, actualités) dans la zone de recherche (Paramètres → Recherche → Afficher les points forts de la recherche).",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0)]),
        new("privacy.cloudsearch", "Recherche", "Recherche dans le cloud coupée dans le menu Démarrer",
            "La recherche du menu Démarrer ne cherche plus dans tes fichiers OneDrive, Outlook ou Bing liés à ton compte Microsoft ou à ton compte professionnel " +
            "(Paramètres → Confidentialité et sécurité → Autorisations de recherche → Recherche de contenu dans le cloud).",
            [
                Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsMSACloudSearchEnabled", 0),
                Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsAADCloudSearchEnabled", 0),
            ], Note: "Tes fichiers OneDrive et tes mails Outlook n'apparaissent plus dans la recherche du menu Démarrer (ils restent dans l'Explorateur et dans Outlook).",
            WindowsDefaults: [On, On]),

        // ---- Menu Démarrer et écran de verrouillage ----
        new("privacy.startrecommendations", "Menu Démarrer et écran de verrouillage", "Recommandations du menu Démarrer désactivées",
            "Plus de conseils, d'applis mises en avant ni de notifications du compte Microsoft dans le menu Démarrer (Paramètres → Personnalisation → Démarrer).",
            [
                Dword(RegHive.CurrentUser, AdvancedKey, "Start_IrisRecommendations", 0),
                Dword(RegHive.CurrentUser, AdvancedKey, "Start_AccountNotifications", 0),
            ], Requires: PrivacyRequirement.Windows11),
        new("privacy.startsuggestions", "Menu Démarrer et écran de verrouillage", "Suggestions d'applis dans le menu Démarrer désactivées",
            "Le menu Démarrer n'affiche plus de suggestions d'applis à installer (Windows 10 : « Afficher occasionnellement des suggestions dans le menu Démarrer »).",
            [Dword(RegHive.CurrentUser, CdmKey, "SystemPaneSuggestionsEnabled", 0)], WindowsDefaults: [On]),
        new("privacy.startrecentfiles", "Menu Démarrer et écran de verrouillage", "Fichiers récents cachés dans le menu Démarrer",
            "Le menu Démarrer n'affiche plus les fichiers que tu as ouverts récemment (Paramètres → Personnalisation → Démarrer).",
            [Dword(RegHive.CurrentUser, AdvancedKey, "Start_TrackDocs", 0)],
            DefaultChecked: false, Note: "Décoché par défaut : coupe aussi les fichiers récents de l'Explorateur et les listes de raccourcis de la barre des tâches.",
            Warning: RecentFilesWarning),
        new("privacy.lockscreentips", "Menu Démarrer et écran de verrouillage", "Astuces et publicités de l'écran de verrouillage désactivées",
            "Plus d'« informations amusantes, astuces et autres » ni de suggestions sur l'écran de verrouillage. Ton fond d'écran (y compris « Windows à la une ») ne change pas.",
            [
                Dword(RegHive.CurrentUser, CdmKey, "RotatingLockScreenOverlayEnabled", 0),
                Dword(RegHive.CurrentUser, CdmKey, "SubscribedContent-338387Enabled", 0),
            ]),
        new("privacy.tips", "Menu Démarrer et écran de verrouillage", "Astuces et suggestions de Windows désactivées",
            "Plus d'astuces en notification, d'écran de bienvenue après les mises à jour ni de rappels « Termine la configuration de ton PC » (Paramètres → Système → Notifications).",
            [
                Dword(RegHive.CurrentUser, CdmKey, "SubscribedContent-338389Enabled", 0),
                Dword(RegHive.CurrentUser, CdmKey, "SubscribedContent-310093Enabled", 0),
                Dword(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0),
            ]),

        // ---- Recall ----
        new("privacy.recall", "Recall", "Captures d'écran de Recall désactivées",
            "Recall n'enregistre plus de captures de ton écran. Stratégie officielle « Désactiver l'enregistrement des captures pour Recall » ; Recall n'est pas désinstallé.",
            [
                Dword(RegHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
            ], Requires: PrivacyRequirement.Recall),

        // ---- Voix ----
        new("privacy.onlinespeech", "Voix", "Reconnaissance vocale en ligne désactivée",
            "Ta voix n'est plus envoyée aux services de reconnaissance vocale de Microsoft (Paramètres → Confidentialité et sécurité → Voix).",
            [Dword(RegHive.CurrentUser, @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0)],
            DefaultChecked: false, Note: "Décoché par défaut : la saisie vocale (Windows + H) ne marchera plus pour la plupart des langues. Rien n'est envoyé tant que tu n'utilises pas la voix.",
            Warning: OnlineSpeechWarning),

        // ---- Microsoft Edge ----
        new("privacy.edgetelemetry", "Microsoft Edge", "Données de diagnostic et recommandations d'Edge désactivées",
            "Edge n'envoie plus de données de diagnostic facultatives ni ton historique pour personnaliser publicités et actualités, et n'affiche plus de recommandations ni de demandes d'avis.",
            [Edge("DiagnosticData"), Edge("PersonalizationReportingEnabled"), Edge("UserFeedbackAllowed"), Edge("ShowRecommendationsEnabled")],
            DefaultChecked: false, Note: "Décoché par défaut. " + EdgeManagedNote, Requires: PrivacyRequirement.Edge),

        // ---- Autorisations des applis ----
        App("accountinfo", "userAccountInformation", "LetAppsAccessAccountInfo", "informations de compte",
            "Les applis ne lisent plus ton nom, ta photo et les infos de ton compte."),
        App("contacts", "contacts", "LetAppsAccessContacts", "contacts",
            "Les applis ne lisent plus tes contacts.", defaultChecked: false,
            note: "Décoché par défaut : Courrier, Outlook, Teams ou Contacts peuvent en avoir besoin.", warning: MailCalendarWarning),
        App("calendar", "appointments", "LetAppsAccessCalendar", "calendrier",
            "Les applis ne lisent plus ton calendrier.", defaultChecked: false,
            note: "Décoché par défaut : Calendrier, Outlook ou Teams peuvent en avoir besoin.", warning: MailCalendarWarning),
        App("callhistory", "phoneCallHistory", "LetAppsAccessCallHistory", "historique des appels",
            "Les applis ne lisent plus l'historique des appels.", note: "Si tu utilises « Lien avec le téléphone » pour tes appels, laisse-le."),
        App("tasks", "userDataTasks", "LetAppsAccessTasks", "tâches",
            "Les applis ne lisent plus tes tâches.", defaultChecked: false,
            note: "Décoché par défaut : To Do, Outlook ou Teams peuvent en avoir besoin.", warning: MailCalendarWarning),
        App("appdiagnostics", "appDiagnostics", "LetAppsGetDiagnosticInfo", "diagnostics d'application",
            "Les applis ne lisent plus les informations de diagnostic des autres applis."),

        // ==== Page Réglages → Applis Microsoft, « Désactiver sans désinstaller » : stratégies officielles, rien n'est désinstallé ====
        new("debloat.widgets", "Windows 11", "Widgets désactivés",
            "Plus de panneau Widgets : ni météo dans la barre des tâches, ni Windows + W, ni processus Widgets en arrière-plan. " +
            "Stratégie officielle « Autoriser les widgets » désactivée ; l'appli reste installée.",
            [Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)],
            DefaultChecked: false, Note: "Décoché par défaut. Rien n'est désinstallé : il se défait d'un clic.",
            Section: PrivacySection.DisableWithoutUninstall, Requires: PrivacyRequirement.WidgetsPolicy),
        new("debloat.newsinterests", "Windows 10", "Actualités et centres d'intérêt désactivés",
            "Plus de météo ni d'actualités dans la barre des tâches. Stratégie officielle « Activer les actualités et les centres d'intérêt dans la barre des tâches » désactivée.",
            [Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0)],
            DefaultChecked: false, Note: "Décoché par défaut.",
            Section: PrivacySection.DisableWithoutUninstall, Requires: PrivacyRequirement.Windows10),
        new("debloat.edgebackground", "Microsoft Edge", "Edge en arrière-plan désactivé",
            "Edge s'arrête vraiment quand tu le fermes : plus de processus Edge qui restent ouverts.",
            [Edge("BackgroundModeEnabled")],
            DefaultChecked: false, Note: "Décoché par défaut. Les extensions et notifications de sites ne tournent plus quand Edge est fermé. " + EdgeManagedNote,
            Section: PrivacySection.DisableWithoutUninstall, Requires: PrivacyRequirement.Edge),
        new("debloat.edgestartupboost", "Microsoft Edge", "Démarrage rapide d'Edge désactivé",
            "Edge n'est plus préchargé à l'ouverture de ta session : moins de processus au démarrage du PC.",
            [Edge("StartupBoostEnabled")],
            DefaultChecked: false, Note: "Décoché par défaut. La première ouverture d'Edge prend un peu plus de temps. " + EdgeManagedNote,
            Section: PrivacySection.DisableWithoutUninstall, Requires: PrivacyRequirement.Edge),
        new("debloat.edgesidebar", "Microsoft Edge", "Barre latérale d'Edge (Copilot) désactivée",
            "Edge n'affiche plus sa barre latérale ni le bouton Copilot. L'appli Copilot de Windows n'est pas touchée (elle se retire plus haut, si tu veux).",
            [Edge("HubsSidebarEnabled")],
            DefaultChecked: false, Note: "Décoché par défaut. " + EdgeManagedNote,
            Section: PrivacySection.DisableWithoutUninstall, Requires: PrivacyRequirement.Edge),
        new("debloat.backgroundapps", "Applications du Store", "Applications du Store en arrière-plan désactivées",
            "Les applis du Microsoft Store ne tournent plus quand elles sont fermées : moins de processus en arrière-plan. " +
            "Stratégie officielle « Autoriser les applications Windows à s'exécuter en arrière-plan » réglée sur « Forcer le refus ».",
            [Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2)],
            DefaultChecked: false, Note: "Décoché par défaut : les applis du Store (WhatsApp, Teams…) ne notifient plus quand elles sont fermées, et les alarmes de l'Horloge ne sonnent plus.",
            Warning: BackgroundAppsWarning, Section: PrivacySection.DisableWithoutUninstall, WindowsDefaults: [null]),
        new("debloat.clicktodo", "IA de Windows", "Click to Do désactivé",
            "Plus de Click to Do (Windows + clic, ou Windows + Q) qui analyse ce qui est affiché à l'écran pour proposer des actions et des suggestions de Copilot. " +
            "Stratégie officielle « Désactiver Click to Do » ; rien n'est désinstallé.",
            [
                Dword(RegHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1),
                Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1),
            ], DefaultChecked: false, Note: "Décoché par défaut. Seulement sur les PC Copilot+, où Click to Do existe.",
            Section: PrivacySection.DisableWithoutUninstall, Requires: PrivacyRequirement.CopilotPlus, WindowsDefaults: [null, null]),
    ];

    /// <summary>
    /// Réglages des sections Confidentialité et « Désactiver sans désinstaller » (l'Optimisation de la distribution, déjà dans Gaming,
    /// est ajoutée par l'interface). Tous sont créés, même absents de ce PC, pour que « Tout annuler » les défasse toujours.
    /// </summary>
    public static IReadOnlyList<ISetting> Create(SettingContext ctx, PrivacyEnvironment? environment = null, IScheduledTaskApi? tasks = null) =>
        Definitions.Select(d => d.Warning is null
                ? (ISetting)new PrivacySetting(ctx, d, environment)
                : new WarnedPrivacySetting(ctx, d, environment))
            .Concat(tasks is null ? [] : TelemetryTasks.Definitions.Select(d => (ISetting)new ScheduledTasksSetting(ctx, tasks, d)))
            .ToList();

    /// <summary>Le réglage est-il déjà en place (lecture seule, pour le Diagnostic) ?</summary>
    public static bool IsApplied(IRegistry registry, PrivacyDef def) => PrivacySetting.IsAppliedIn(registry, def);

    /// <summary>Le réglage a-t-il un effet sur ce PC (fonction présente) ?</summary>
    public static bool IsRelevant(PrivacyDef def, PrivacyEnvironment environment) => environment.Missing(def.Requires) is null;

    /// <summary>Stratégie de groupe : clé sous Software\Policies (HKLM ou HKCU).</summary>
    internal static bool IsPolicy(RegPath path) => path.Key.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Un réglage de confidentialité (valeurs de registre de Paramètres), jamais contre une stratégie d'organisation.</summary>
public sealed class PrivacySetting(SettingContext ctx, PrivacyDef def, PrivacyEnvironment? environment = null)
    : RegistrySetting(ctx, def.Id, def.Name, def.Description, requiresRestart: false, def.Changes), IConditionalSetting, IPrivacyItem
{
    private readonly SettingContext _ctx = ctx;
    private readonly PrivacyEnvironment _env = environment ?? PrivacyEnvironment.All;
    public PrivacyDef Definition { get; } = def;
    public PrivacySection Section => Definition.Section;
    public string Group => Definition.Group;
    public bool DefaultChecked => Definition.DefaultChecked;
    public string? Note => Definition.Note;

    /// <summary>Autorisations : coupées aussi si l'accès est déjà coupé pour tout le PC (Paramètres, partie « appareil »).</summary>
    internal static bool IsAppliedIn(IRegistry r, PrivacyDef d)
    {
        if (d.Changes.All(c => c.Desired.SameAs(r.Get(c.Path)))) return true;
        var deny = d.Changes.FirstOrDefault(c => c.Path.Key.Contains(@"CapabilityAccessManager\ConsentStore", StringComparison.Ordinal));
        return deny is not null && r.Get(deny.Path with { Hive = RegHive.LocalMachine })?.Text == "Deny"; // même clé dans HKLM (le registre ignore la casse)
    }

    /// <summary>
    /// Raison de ne pas proposer le réglage : fonction absente de ce PC, ou stratégie de groupe déjà en place avec une autre valeur
    /// (PC d'entreprise ou d'école, ou autre outil) : Unpark ne l'écrase jamais. Toujours null si Unpark l'a appliqué (annulable).
    /// </summary>
    public string? UnavailableReason()
    {
        if (_ctx.Backup.Get(Id) is not null) return null;
        if (_env.Missing(Definition.Requires) is { } missing) return missing;
        var managed = Definition.ManagedPolicy is { } policy && _ctx.Registry.Get(policy) is not null
            || Definition.Changes.Any(c => PrivacySettings.IsPolicy(c.Path) && _ctx.Registry.Get(c.Path) is { } now && !c.Desired.SameAs(now));
        return managed ? "Imposé par une stratégie de groupe (PC d'entreprise ou d'école) : Unpark n'y touche pas." : null;
    }

    public override bool IsApplied() => IsAppliedIn(_ctx.Registry, Definition);

    public override void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        base.Apply();
    }
}

/// <summary>Variante avec confirmation (autorisations utilisées par Courrier, Calendrier, Teams…).</summary>
public sealed class WarnedPrivacySetting(SettingContext ctx, PrivacyDef def, PrivacyEnvironment? environment = null)
    : ISetting, IConditionalSetting, IWarnedSetting, IPrivacyItem
{
    private readonly PrivacySetting _inner = new(ctx, def, environment);
    public PrivacyDef Definition => def;
    public PrivacySection Section => def.Section;
    public string Group => def.Group;
    public bool DefaultChecked => def.DefaultChecked;
    public string? Note => def.Note;
    public string Id => _inner.Id;
    public string Name => _inner.Name;
    public string Description => _inner.Description;
    public bool RequiresRestart => false;
    public string Warning => def.Warning ?? "";
    public bool IsApplied() => _inner.IsApplied();
    public void Apply() => _inner.Apply();
    public void Revert() => _inner.Revert();
    public string? UnavailableReason() => _inner.UnavailableReason();
}
