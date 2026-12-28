using Unpark.Core.Backup;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Core.Network;

/// <summary>Accès aux cartes réseau. Remplacé par une fausse version dans les tests.</summary>
public interface INetworkApi
{
    IReadOnlyList<NetAdapterInfo> Adapters();
    IReadOnlyList<NetAdvancedProperty> AdvancedProperties();
    /// <summary>Liaison Wi-Fi en cours, ou null (pas de Wi-Fi connecté).</summary>
    WifiLink? Wifi();
    /// <summary>Connexion marquée comme limitée par Windows (forfait mobile, « connexion limitée ») ; null si illisible.</summary>
    bool? IsMetered();
    /// <summary>
    /// Change des propriétés avancées d'une carte par l'outil officiel de Windows (Set-NetAdapterAdvancedProperty), puis redémarre
    /// la carte une seule fois pour qu'elles prennent effet (la connexion coupe quelques secondes).
    /// </summary>
    /// <param name="allowTurnOff">
    /// v1.7.0 : « Autoriser l'ordinateur à éteindre ce périphérique pour économiser l'énergie » (Set-NetAdapterPowerManagement
    /// -AllowComputerToTurnOffDevice), changé dans le même redémarrage de la carte ; null = inchangé.
    /// </param>
    void SetAdvancedProperties(string adapterGuid, IReadOnlyList<(string Keyword, string Value)> values, bool? allowTurnOff = null);
    /// <summary>
    /// Par carte (InterfaceGuid) : true si Windows peut l'éteindre pour économiser l'énergie, false sinon ; absente si la carte ne le
    /// propose pas. Lecture par Get-NetAdapterPowerManagement, l'outil officiel de Windows.
    /// </summary>
    IReadOnlyDictionary<string, bool> TurnOffAllowed() => new Dictionary<string, bool>();
}

/// <summary>
/// Réglages réseau du module Gaming (et du Gaming en 1 clic). Seulement des réglages officiels de Windows ou de la carte réseau :
/// aucun réglage TCP caché (Nagle, TcpAckFrequency, NetworkThrottlingIndex…), aucun pilote. Aucun lien avec les anti-triche.
/// Les identifiants servent de clés dans backup.json : ne jamais les renommer.
/// </summary>
public static class NetworkSettings
{
    public const string NicPowerSavingId = "network.nicpowersaving";
    public const string WifiRoamingId = "network.wifiroaming";
    public const string DeliveryOptimizationId = "network.deliveryoptimization";

    public static IReadOnlyList<ISetting> Create(SettingContext ctx, INetworkApi api) =>
    [
        new NicPowerSavingSetting(ctx, api),
        new WifiRoamingSetting(ctx, api),
        new DeliveryOptimizationSetting(ctx),
    ];

    /// <summary>Clé de sauvegarde d'une propriété : « text:nic:{guid}:{mot-clé} ».</summary>
    internal static string BackupKey(string adapterGuid, string keyword) => $"text:nic:{adapterGuid}:{keyword}";
    /// <summary>Mot-clé de sauvegarde de « Autoriser l'ordinateur à éteindre ce périphérique » (jamais une propriété avancée : « # » interdit).</summary>
    internal const string TurnOffKeyword = "#AllowTurnOff";

    internal static (string Guid, string Keyword)? ParseBackupKey(string key)
    {
        if (!key.StartsWith("text:nic:", StringComparison.Ordinal)) return null;
        var rest = key["text:nic:".Length..];
        var end = rest.IndexOf("}:", StringComparison.Ordinal);
        return end <= 0 ? null : (rest[..(end + 1)], rest[(end + 2)..]);
    }
}

/// <summary>
/// Réglage fait de propriétés avancées des cartes réseau connectées : chaque valeur d'origine est sauvegardée avant d'être changée,
/// et « Annuler » la remet exactement (carte par carte, un seul redémarrage de la carte à chaque fois).
/// </summary>
public abstract class NetAdapterPropertiesSetting(SettingContext ctx, INetworkApi api) : ISetting, IConditionalSetting
{
    protected SettingContext Ctx { get; } = ctx;
    protected INetworkApi Api { get; } = api;

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public bool RequiresRestart => false;

    /// <summary>Cartes concernées (connectées, physiques, du bon type).</summary>
    protected abstract bool Concerns(NetAdapterInfo adapter);
    /// <summary>La propriété fait-elle partie de ce réglage (même si elle est déjà dans l'état voulu) ?</summary>
    protected abstract bool Covers(NetAdvancedProperty property);
    /// <summary>Valeur voulue pour une propriété, ou null si rien à changer.</summary>
    protected abstract string? Fix(NetAdvancedProperty property);
    /// <summary>Raison affichée quand aucune carte connectée ne propose ce réglage.</summary>
    protected abstract string NothingToSetReason { get; }

    /// <summary>true : le réglage empêche aussi Windows d'éteindre la carte pour économiser l'énergie (« Carte réseau toujours active »).</summary>
    protected virtual bool KeepsAdapterOn => false;

    private HashSet<string> RelevantAdapters()
    {
        // Cartes connectées, et celles déjà modifiées par Unpark même si elles redémarrent encore (sinon l'état relu juste après serait faux).
        var saved = Ctx.Backup.Get(Id)?.Originals.Keys.Select(NetworkSettings.ParseBackupKey).Where(k => k is not null).Select(k => k!.Value.Guid)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        return Api.Adapters().Where(a => (a.Up || saved.Contains(a.Guid)) && a.Physical && Concerns(a)).Select(a => a.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private IReadOnlyList<NetAdvancedProperty> Relevant()
    {
        var adapters = RelevantAdapters();
        return Api.AdvancedProperties().Where(p => adapters.Contains(p.AdapterGuid)).ToList();
    }

    /// <summary>Cartes que Windows peut encore éteindre pour économiser l'énergie (seulement si <see cref="KeepsAdapterOn"/>).</summary>
    public IReadOnlyList<string> PendingTurnOff()
    {
        if (!KeepsAdapterOn) return [];
        var allowed = Api.TurnOffAllowed();
        return RelevantAdapters().Where(g => allowed.TryGetValue(g, out var on) && on).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Lecture d'un état complémentaire avant de choisir les valeurs (ex. bande Wi-Fi en cours).</summary>
    protected virtual void Prepare() { }

    /// <summary>Changements à faire maintenant : (propriété, valeur voulue).</summary>
    public IReadOnlyList<(NetAdvancedProperty Property, string Value)> PendingChanges()
    {
        Prepare();
        return Relevant().Select(p => (Property: p, Value: Fix(p))).Where(x => x.Value is not null).Select(x => (x.Property, x.Value!)).ToList();
    }

    public string? UnavailableReason() =>
        Ctx.Backup.Get(Id) is not null || Relevant().Any(Covers) || (KeepsAdapterOn && RelevantAdapters().Any(Api.TurnOffAllowed().ContainsKey))
            ? null : NothingToSetReason;

    public bool IsApplied() => PendingChanges().Count == 0 && PendingTurnOff().Count == 0;

    public void Apply()
    {
        var changes = PendingChanges();
        var turnOff = PendingTurnOff();
        if (changes.Count == 0 && turnOff.Count == 0)
        {
            Ctx.Log.Info($"[{Name}] rien à changer");
            return;
        }
        // 1. Sauvegarde de chaque valeur d'origine (écrite sur disque) AVANT toute modification.
        foreach (var (p, _) in changes)
            Ctx.Backup.RecordOriginal(Id, Name, NetworkSettings.BackupKey(p.AdapterGuid, p.Keyword), BackupValue.OfText(p.RegistryValue));
        foreach (var guid in turnOff)
            Ctx.Backup.RecordOriginal(Id, Name, NetworkSettings.BackupKey(guid, NetworkSettings.TurnOffKeyword), BackupValue.OfText("oui"));
        // 2. Modification, carte par carte (un seul redémarrage de la carte chacune).
        var names = Api.Adapters().ToDictionary(a => a.Guid, a => a.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var guid in changes.Select(c => c.Property.AdapterGuid).Concat(turnOff).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var group = changes.Where(c => string.Equals(c.Property.AdapterGuid, guid, StringComparison.OrdinalIgnoreCase)).ToList();
            var off = turnOff.Contains(guid, StringComparer.OrdinalIgnoreCase);
            Api.SetAdvancedProperties(guid, group.Select(c => (c.Property.Keyword, c.Value)).ToList(), off ? false : null);
            var adapter = names.GetValueOrDefault(guid, guid);
            foreach (var (p, value) in group)
                Ctx.Log.Info($"[{Name}] {adapter} : « {p.DisplayName} » {p.DisplayValue} → {p.DisplayFor(value)}");
            if (off) Ctx.Log.Info($"[{Name}] {adapter} : « Autoriser l'ordinateur à éteindre ce périphérique » Activé → Désactivé");
        }
    }

    public void Revert()
    {
        var entry = Ctx.Backup.Get(Id);
        if (entry is null)
        {
            Ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        var present = Api.Adapters().ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);
        var originals = entry.Originals
            .Select(kv => (Key: NetworkSettings.ParseBackupKey(kv.Key), kv.Value.Text))
            .Where(x => x.Key is not null && x.Text is not null)
            .GroupBy(x => x.Key!.Value.Guid, StringComparer.OrdinalIgnoreCase);
        foreach (var group in originals)
        {
            if (!present.TryGetValue(group.Key, out var adapter))
            {
                // Carte retirée du PC : il n'y a plus rien à remettre sur elle.
                Ctx.Log.Warn($"[{Name}] carte {group.Key} absente : ses réglages ne peuvent plus être remis (elle n'est plus sur ce PC)");
                continue;
            }
            var turnOn = group.Any(x => x.Key!.Value.Keyword == NetworkSettings.TurnOffKeyword);
            var values = group.Where(x => x.Key!.Value.Keyword != NetworkSettings.TurnOffKeyword).Select(x => (x.Key!.Value.Keyword, x.Text!)).ToList();
            Api.SetAdvancedProperties(group.Key, values, turnOn ? true : null);
            foreach (var x in group)
                Ctx.Log.Info(x.Key!.Value.Keyword == NetworkSettings.TurnOffKeyword
                    ? $"[{Name}] {adapter.Name} : « Autoriser l'ordinateur à éteindre ce périphérique » remis à Activé (valeur d'origine)"
                    : $"[{Name}] {adapter.Name} : {x.Key!.Value.Keyword} → {x.Text} (valeur d'origine)");
        }
        Ctx.Backup.RemoveEntry(Id);
    }
}

/// <summary>
/// « Carte réseau toujours active » (section « Garder actif » de Réglages manuels, v1.7.0) : Windows ne peut plus éteindre la carte pour
/// économiser l'énergie (Set-NetAdapterPowerManagement -AllowComputerToTurnOffDevice), et les économies d'énergie de la liaison sont
/// coupées (Energy Efficient Ethernet, Green Ethernet, Power Saving Mode…). Aucun gain de FPS ni de ping prouvé : ça évite seulement de
/// rares coupures liées à la veille. Jamais dans le mode Recommandé ; décoché par défaut sur portable (batterie).
/// L'identifiant reste celui des versions précédentes (sauvegardes existantes).
/// </summary>
public sealed class NicPowerSavingSetting(SettingContext ctx, INetworkApi api) : NetAdapterPropertiesSetting(ctx, api)
{
    public override string Id => NetworkSettings.NicPowerSavingId;
    public override string Name => "Carte réseau toujours active";
    public override string Description =>
        "Windows ne peut plus mettre ta carte réseau en veille. Aucun gain de FPS ni de ping prouvé, mais ça évite les rares coupures liées à la veille. " +
        "Coupe aussi les économies d'énergie de la liaison (Energy Efficient Ethernet, Green Ethernet…). La connexion coupe quelques secondes pendant l'application.";
    protected override bool KeepsAdapterOn => true;
    protected override string NothingToSetReason => "Aucune carte réseau connectée ne propose de mise en veille ni d'économie d'énergie réglable.";
    protected override bool Concerns(NetAdapterInfo adapter) => adapter.Kind is NetKind.Ethernet or NetKind.Wifi;
    protected override bool Covers(NetAdvancedProperty property) => NetworkRules.IsPowerSaving(property) && NetworkRules.DisabledValue(property) is not null;
    protected override string? Fix(NetAdvancedProperty property) => NetworkRules.PowerSavingFix(property);
}

/// <summary>
/// Wi-Fi : agressivité du roaming au plus bas (la carte cherche moins souvent une autre borne, ce qui coupe brièvement la liaison)
/// et bande 5 GHz préférée. Propriétés officielles du pilote ; jamais appliqué si la carte est connectée en 6 GHz.
/// </summary>
public sealed class WifiRoamingSetting(SettingContext ctx, INetworkApi api) : NetAdapterPropertiesSetting(ctx, api)
{
    public override string Id => NetworkSettings.WifiRoamingId;
    public override string Name => "Wi-Fi : roaming réduit et bande 5 GHz préférée";
    public override string Description =>
        "La carte Wi-Fi cherche moins souvent une autre borne (chaque recherche peut faire grimper le ping un instant) et préfère la bande 5 GHz, " +
        "moins encombrée. Utile si ton PC ne bouge pas et capte bien le 5 GHz. La connexion coupe quelques secondes pendant l'application.";
    protected override string NothingToSetReason => "Pas de carte Wi-Fi connectée qui propose ces réglages.";
    protected override bool Concerns(NetAdapterInfo adapter) => adapter.Kind == NetKind.Wifi;
    protected override bool Covers(NetAdvancedProperty property) =>
        (NetworkRules.IsRoaming(property) && NetworkRules.LowestRoamingValue(property) is not null)
        || (NetworkRules.IsPreferredBand(property) && NetworkRules.Prefer5GhzValue(property) is not null);

    private WifiBand _band;

    protected override string? Fix(NetAdvancedProperty property) => NetworkRules.WifiFix(property, _band);

    // La bande en cours est lue à chaque lecture (API Wi-Fi), avant de choisir les valeurs.
    protected override void Prepare()
    {
        try { _band = Api.Wifi()?.Band ?? WifiBand.Unknown; }
        catch { _band = WifiBand.Unknown; }
    }
}

/// <summary>
/// Optimisation de la distribution : Windows n'envoie plus de morceaux de mises à jour à d'autres PC (ni sur Internet, ni sur le réseau local),
/// et télécharge les siennes directement chez Microsoft. Stratégie officielle documentée (DODownloadMode = 0, « HTTP seulement »).
/// Paramètres affiche alors « géré par ton organisation » sur cette page : c'est normal, « Annuler » retire la stratégie.
/// </summary>
public sealed class DeliveryOptimizationSetting(SettingContext ctx) : RegistrySetting(
    ctx,
    NetworkSettings.DeliveryOptimizationId,
    "Envoi des mises à jour à d'autres PC désactivé",
    "Windows n'envoie plus de morceaux de ses mises à jour à d'autres PC (Optimisation de la distribution) : ta connexion montante reste libre pendant " +
    "les parties. Les mises à jour arrivent toujours, directement de Microsoft. Paramètres affichera « géré par ton organisation » sur cette page tant que ce réglage est actif.",
    requiresRestart: false,
    [new(PolicyPath, RegValue.DWord(0))]), IConditionalSetting
{
    public static readonly RegPath PolicyPath = new(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode");

    /// <summary>Remarque affichée sous le réglage (page Gaming et Gaming en 1 clic, où il est décoché par défaut).</summary>
    public const string ManagedNote =
        "Optionnel. Tant que ce réglage est actif, Paramètres → Windows Update → Optimisation de la distribution affiche « Certains paramètres sont gérés " +
        "par votre organisation » : c'est normal, Unpark passe par la stratégie officielle de Windows. Ton PC n'est géré par personne d'autre, et « Annuler » fait disparaître la mention.";
    /// <summary>Modes sans échange entre PC : 0 (HTTP seulement), 99 (simple), 100 (contournement).</summary>
    public static bool IsNoPeering(long mode) => mode is 0 or 99 or 100;

    private readonly SettingContext _ctx = ctx;

    /// <summary>Une organisation a déjà imposé un mode (et ce n'est pas Unpark) : on n'y touche pas.</summary>
    public string? UnavailableReason() =>
        _ctx.Backup.Get(Id) is null && _ctx.Registry.Get(PolicyPath) is { } v && !IsNoPeering(v.Number)
            ? "Imposé par une stratégie de groupe (PC d'entreprise ou d'école) : Unpark n'y touche pas."
            : null;

    public override bool IsApplied() => _ctx.Registry.Get(PolicyPath) is { Kind: RegKind.DWord } v && IsNoPeering(v.Number);

    public override void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        base.Apply();
    }
}
