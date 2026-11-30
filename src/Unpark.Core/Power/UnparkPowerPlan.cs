using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Settings;

namespace Unpark.Core.Power;

/// <summary>État d'un paramètre du plan Unpark, pour l'affichage.</summary>
public sealed record PowerSettingState(PowerSettingDef Def, uint? CurrentAc, uint? CurrentDc)
{
    public bool Exists => CurrentAc is not null;
    public bool Ok => CurrentAc is { } v && Def.Accepts(v);
}

public sealed record PowerPlanStatus(
    Guid ActiveScheme,
    string ActiveName,
    bool UnparkInstalled,
    bool UnparkActive,
    string? PreviousName,
    bool IsLaptop,
    IReadOnlyList<PowerSettingState> Settings);

/// <summary>
/// Plan Unpark, selon son profil (PowerSettings.PerformanceProfile par défaut, ou PortableProfile).
///
/// Plan « Unpark Performance » : copie de Performances élevées, comme le plan Bitsum Highest Performance de ParkControl
/// (ou Performances optimales, ou Équilibré en dernier recours), renommée, puis réglée pour le jeu (valeurs alignées sur Bitsum). Sur portable, les valeurs agressives ne s'appliquent que sur secteur :
/// sur batterie, le plan garde les valeurs du plan Équilibré.
///
/// Plan « Unpark Portable » : copie d'Équilibré, réglée pour le compromis performances / chaleur sur secteur ;
/// sur batterie, toujours les valeurs d'Équilibré.
///
/// Sauvegarde (backup.json, réglage « power.unpark » ou « power.portable ») : le plan actif d'avant, si le plan Unpark
/// existait déjà, et la visibilité d'origine des paramètres cachés qu'on rend visibles.
/// </summary>
public sealed class UnparkPowerPlan(SettingContext ctx, IPowerApi power, ICommandRunner commands, PowerPlanProfile? profile = null) : ISetting
{
    public const string SettingId = "power.unpark";
    private readonly PowerPlanProfile _p = profile ?? PowerSettings.PerformanceProfile;
    public PowerPlanProfile Profile => _p;
    private const string PreviousKey = "text:power.previousScheme";
    private const string ExistedKey = "text:power.unparkExisted";
    private const string AttrPrefix = "text:power.hidden:";

    public string Id => _p.SettingId;
    public string Name => $"Plan d'alimentation {_p.PlanName}";
    public string Description => _p.Scheme == PowerSettings.UnparkPortable
        ? "Performances quand il faut, processeur au repos sinon : meilleur compromis performances / chaleur sur secteur. Sur batterie, valeurs du plan Équilibré."
        : "Gain réel mais modeste : surtout de meilleurs 1 % low dans les jeux limités par le processeur ; souvent nul si la carte graphique limite.";
    public bool RequiresRestart => false;

    private Guid U => _p.Scheme;

    /// <summary>
    /// Plan présent sur le PC. La liste des plans ne suffit pas : en veille moderne, Windows peut y cacher les plans autres
    /// qu'Équilibré ; le nom du plan, lui, se lit toujours s'il existe.
    /// </summary>
    public bool IsInstalled() => power.ListSchemes().Contains(U) || power.GetSchemeName(U) is not null;

    /// <summary>Le plan Unpark est installé, actif, et tous ses réglages sont en place.</summary>
    public bool IsApplied() =>
        power.GetActiveScheme() == U &&
        _p.Settings.All(d => power.ReadAc(U, d.SubGroup, d.Setting) is not { } v || d.Accepts(v));

    public PowerPlanStatus GetStatus()
    {
        var active = power.GetActiveScheme();
        var installed = IsInstalled();
        var previous = ctx.Backup.GetOriginal(Id, PreviousKey)?.Text is { } p && Guid.TryParse(p, out var g) ? g : (Guid?)null;
        var states = _p.Settings
            .Select(d => installed
                ? new PowerSettingState(d, power.ReadAc(U, d.SubGroup, d.Setting), power.ReadDc(U, d.SubGroup, d.Setting))
                : new PowerSettingState(d, null, null))
            .Where(s => !s.Def.Optional || s.Exists)
            .ToList();
        return new PowerPlanStatus(
            active,
            power.GetSchemeName(active) ?? active.ToString(),
            installed,
            active == U,
            previous is { } pg ? power.GetSchemeName(pg) ?? pg.ToString() : null,
            power.HasBattery(),
            states);
    }

    /// <summary>« Installer et activer ».</summary>
    public void Apply()
    {
        var active = power.GetActiveScheme();
        // 1. Sauvegardes AVANT toute modification (jamais écrasées si déjà présentes).
        if (active != U)
            ctx.Backup.RecordOriginal(Id, Name, PreviousKey, BackupValue.OfText(active.ToString()));
        var installed = IsInstalled();
        ctx.Backup.RecordOriginal(Id, Name, ExistedKey, BackupValue.OfText(installed ? "oui" : "non"));

        // 2. Création du plan.
        if (!installed)
        {
            var source = Duplicate();
            Powercfg($"/changename {U} \"{_p.PlanName}\" \"{_p.PlanDescription}\"");
            ctx.Log.Info($"[{Name}] plan créé à partir de « {power.GetSchemeName(source) ?? source.ToString()} »");
        }

        // 3. Réglages.
        var laptop = _p.BalancedOnBattery || power.HasBattery();
        if (laptop) ctx.Log.Info($"[{Name}] réglages sur secteur seulement, valeurs du plan Équilibré sur batterie");
        foreach (var def in _p.Settings)
        {
            if (power.ReadAc(U, def.SubGroup, def.Setting) is null)
            {
                if (def.Optional) ctx.Log.Info($"[{Name}] « {def.Label} » absent de ce PC : ignoré");
                else ctx.Log.Warn($"[{Name}] « {def.Label} » introuvable sur ce PC : ignoré");
                continue;
            }

            if (def.HiddenByDefault && power.IsHidden(def.SubGroup, def.Setting))
            {
                ctx.Backup.RecordOriginal(Id, Name, AttrPrefix + $"{def.SubGroup}/{def.Setting}", BackupValue.OfText("caché"));
                Powercfg($"-attributes {def.SubArg} {def.SettingArg} -ATTRIB_HIDE");
            }

            // Valeur choisie volontairement par ailleurs (ex. 99 % du Mode frais) : jamais écrasée, ni sur secteur ni sur batterie.
            if (power.ReadAc(U, def.SubGroup, def.Setting) is { } currentAc && currentAc != def.Value && def.Accepts(currentAc))
            {
                ctx.Log.Info($"[{Name}] « {def.Label} » laissé à {def.Format(currentAc)} (Mode frais)");
                continue;
            }

            Powercfg($"/setacvalueindex {U} {def.SubArg} {def.SettingArg} {def.Value}");
            var dc = laptop ? power.ReadDc(PowerSettings.Balanced, def.SubGroup, def.Setting) : def.Value;
            if (dc is { } dcValue) Powercfg($"/setdcvalueindex {U} {def.SubArg} {def.SettingArg} {dcValue}");
        }

        // 4. Activation (nécessaire aussi pour que les nouvelles valeurs du plan actif soient prises en compte).
        Powercfg($"/setactive {U}");
        if (power.GetActiveScheme() != U) throw new InvalidOperationException($"Windows n'a pas activé le plan {_p.PlanName}.");
    }

    /// <summary>« Revenir à mon ancien plan » : réactive le plan d'avant, en gardant le plan Unpark installé.</summary>
    public string SwitchToPrevious()
    {
        var target = PreviousOrBalanced(out var fallback);
        Powercfg($"/setactive {target}");
        var name = power.GetSchemeName(target) ?? target.ToString();
        ctx.Log.Info($"[{Name}] retour au plan « {name} »{(fallback ? " (ancien plan introuvable : Équilibré)" : "")}");
        return name;
    }

    /// <summary>« Supprimer le plan Unpark » : revient à l'ancien plan, supprime le plan Unpark, recache les paramètres.</summary>
    public void Revert()
    {
        if (power.GetActiveScheme() == U) SwitchToPrevious();

        var existed = ctx.Backup.GetOriginal(Id, ExistedKey)?.Text == "oui";
        if (IsInstalled() && !existed)
        {
            Powercfg($"/delete {U}");
            ctx.Log.Info($"[{Name}] plan Unpark supprimé");
        }

        foreach (var def in _p.Settings)
        {
            if (ctx.Backup.GetOriginal(Id, AttrPrefix + $"{def.SubGroup}/{def.Setting}")?.Text == "caché")
                Powercfg($"-attributes {def.SubArg} {def.SettingArg} +ATTRIB_HIDE");
        }
        ctx.Backup.RemoveEntry(Id);
    }

    /// <summary>Plan actif d'avant Unpark s'il existe encore, sinon Équilibré.</summary>
    private Guid PreviousOrBalanced(out bool fallback)
    {
        var text = ctx.Backup.GetOriginal(Id, PreviousKey)?.Text;
        if (Guid.TryParse(text, out var previous) && previous != U && power.ListSchemes().Contains(previous))
        {
            fallback = false;
            return previous;
        }
        fallback = true;
        return PowerSettings.Balanced;
    }

    /// <summary>
    /// Copie le premier plan possible du profil. Performance : Performances élevées (base du plan Bitsum), sinon Performances
    /// optimales, sinon Équilibré (PC en veille moderne, où les deux premiers peuvent manquer). Portable : Équilibré.
    /// </summary>
    private Guid Duplicate()
    {
        // Veille moderne : Performances élevées et optimales y sont souvent absents ou refusés ; Équilibré est essayé en premier.
        var modernStandby = SafeModernStandby();
        var sources = modernStandby ? _p.Sources.OrderBy(s => s == PowerSettings.Balanced ? 0 : 1).ToList() : _p.Sources.ToList();
        string? lastError = null;
        foreach (var source in sources)
        {
            var result = Run($"/duplicatescheme {source} {U}");
            if (IsInstalled()) return source; // copie réussie (même si powercfg a mal répondu)
            lastError = result.Ok ? "plan introuvable après la copie" : result.Text.Trim();
            ctx.Log.Info($"[{Name}] copie de {source} impossible : {lastError}");
        }
        throw new InvalidOperationException(
            $"Windows a refusé de créer le plan {_p.PlanName}" + (string.IsNullOrEmpty(lastError) ? "." : $" (réponse de powercfg : {lastError}).") +
            (modernStandby
                ? " Ce PC utilise la veille moderne : Windows n'y accepte souvent que le plan Équilibré. Utilise plutôt le mode d'alimentation « Meilleures performances » proposé dans la page Plan d'alimentation."
                : ""));
    }

    private bool SafeModernStandby()
    {
        try { return power.IsModernStandby(); }
        catch { return false; }
    }

    private CommandResult Run(string args)
    {
        var result = commands.Run("powercfg.exe", args);
        ctx.Log.Info($"[{Name}] powercfg {args} → {(result.Ok ? "OK" : $"code {result.ExitCode} {result.Text}")}");
        return result;
    }

    private void Powercfg(string args)
    {
        var result = Run(args);
        if (!result.Ok) throw new InvalidOperationException($"powercfg {args} a échoué : {result.Text}");
    }
}
