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
public sealed record PrivacyDef(
    string Id, string Group, string Name, string Description, IReadOnlyList<RegistryChange> Changes,
    RegPath? ManagedPolicy = null, bool DefaultChecked = true, string? Note = null, string? Warning = null);

/// <summary>
/// Confidentialité : vie privée, pas de gain de FPS. Les identifiants servent de clés dans backup.json : ne jamais les renommer.
/// </summary>
public static class PrivacySettings
{
    private const string Consent = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const string CdmKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    /// <summary>Avertissement des autorisations utilisées par Courrier, Calendrier, Outlook ou Teams (décochées par défaut).</summary>
    public const string MailCalendarWarning =
        "Courrier, Calendrier, Outlook, Teams ou Contacts peuvent ne plus afficher ces informations tant que l'accès est coupé. " +
        "Ne le coupe que si tu n'utilises pas ces applis. « Annuler » le rétablit. Continuer ?";

    /// <summary>Limite des éditions Famille et Professionnel, rappelée sous le réglage des données de diagnostic.</summary>
    public const string HomeEditionNote =
        "Windows envoie toujours les données de diagnostic obligatoires : sur Windows Famille (et Professionnel), c'est le minimum possible, " +
        "seules les éditions Entreprise et Éducation peuvent descendre plus bas. Unpark ne force rien au-delà de ce que Windows autorise.";

    private static RegistryChange Dword(RegHive hive, string key, string name, int value) => new(new RegPath(hive, key, name), RegValue.DWord(value));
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

        // ---- Historique des activités ----
        new("privacy.activityhistory", "Historique des activités", "Historique des activités désactivé",
            "Windows ne garde plus l'historique des applis, fichiers et sites que tu ouvres. Stratégie officielle de Windows : Paramètres peut afficher " +
            "« géré par votre organisation » sur cette page tant que ce réglage est actif, c'est normal.",
            [
                Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                Dword(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0),
            ]),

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
    ];

    /// <summary>Réglages de la section Confidentialité (l'Optimisation de la distribution, déjà dans Gaming, y est ajoutée par l'interface).</summary>
    public static IReadOnlyList<ISetting> Create(SettingContext ctx) =>
        Definitions.Select(d => d.Warning is null ? (ISetting)new PrivacySetting(ctx, d) : new WarnedPrivacySetting(ctx, d)).ToList();

    /// <summary>Le réglage est-il déjà en place (lecture seule, pour le Diagnostic) ?</summary>
    public static bool IsApplied(IRegistry registry, PrivacyDef def) => PrivacySetting.IsAppliedIn(registry, def);
}

/// <summary>Un réglage de confidentialité (valeurs de registre de Paramètres), jamais contre une stratégie d'organisation.</summary>
public sealed class PrivacySetting(SettingContext ctx, PrivacyDef def)
    : RegistrySetting(ctx, def.Id, def.Name, def.Description, requiresRestart: false, def.Changes), IConditionalSetting
{
    private readonly SettingContext _ctx = ctx;
    public PrivacyDef Definition { get; } = def;

    /// <summary>Autorisations : coupées aussi si l'accès est déjà coupé pour tout le PC (Paramètres, partie « appareil »).</summary>
    internal static bool IsAppliedIn(IRegistry r, PrivacyDef d)
    {
        if (d.Changes.All(c => c.Desired.SameAs(r.Get(c.Path)))) return true;
        var deny = d.Changes.FirstOrDefault(c => c.Path.Key.Contains(@"CapabilityAccessManager\ConsentStore", StringComparison.Ordinal));
        return deny is not null && r.Get(deny.Path with { Hive = RegHive.LocalMachine })?.Text == "Deny"; // même clé dans HKLM (le registre ignore la casse)
    }

    public string? UnavailableReason() =>
        _ctx.Backup.Get(Id) is null && Definition.ManagedPolicy is { } policy && _ctx.Registry.Get(policy) is not null
            ? "Imposé par une stratégie de groupe (PC d'entreprise ou d'école) : Unpark n'y touche pas."
            : null;

    public override bool IsApplied() => IsAppliedIn(_ctx.Registry, Definition);

    public override void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        base.Apply();
    }
}

/// <summary>Variante avec confirmation (autorisations utilisées par Courrier, Calendrier, Teams…).</summary>
public sealed class WarnedPrivacySetting(SettingContext ctx, PrivacyDef def) : ISetting, IConditionalSetting, IWarnedSetting
{
    private readonly PrivacySetting _inner = new(ctx, def);
    public PrivacyDef Definition => def;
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
