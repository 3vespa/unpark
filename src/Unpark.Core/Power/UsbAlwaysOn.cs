using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Settings;

namespace Unpark.Core.Power;

/// <summary>
/// « Périphériques USB toujours actifs » (section « Garder actif » de Réglages manuels, v1.7.0) : coupe la veille sélective USB du plan
/// d'alimentation actif (sur secteur et sur batterie), par powercfg, comme Options d'alimentation → Paramètres USB. Le plan de Windows
/// n'est pas copié : seule cette valeur change, et la valeur d'origine de chaque plan modifié est sauvegardée pour « Tout annuler ».
/// Évite qu'une souris, un clavier ou un micro se déconnecte ; aucun gain de FPS. Jamais dans le mode Recommandé ; décoché par défaut
/// sur portable (batterie).
/// </summary>
public sealed class UsbAlwaysOnSetting(SettingContext ctx, IPowerApi power, ICommandRunner commands) : ISetting, Unpark.Core.Gaming.IConditionalSetting
{
    public const string SettingId = "keepactive.usb";
    public static readonly Guid SubUsb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    public static readonly Guid SelectiveSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
    private const string Prefix = "text:usb.suspend:";

    public string Id => SettingId;
    public string Name => "Périphériques USB toujours actifs";
    public string Description =>
        "Évite qu'une souris, un clavier ou un micro se déconnecte. Aucun gain de FPS. Windows ne met plus en veille les périphériques USB " +
        "inutilisés (veille sélective USB du plan d'alimentation actif).";
    public bool RequiresRestart => false;

    public string? UnavailableReason() =>
        power.ReadAc(power.GetActiveScheme(), SubUsb, SelectiveSuspend) is null && ctx.Backup.Get(Id) is null
            ? "Le plan d'alimentation actif ne propose pas la veille sélective USB."
            : null;

    public bool IsApplied()
    {
        var scheme = power.GetActiveScheme();
        return power.ReadAc(scheme, SubUsb, SelectiveSuspend) == 0 && power.ReadDc(scheme, SubUsb, SelectiveSuspend) is null or 0;
    }

    public void Apply()
    {
        var scheme = power.GetActiveScheme();
        var ac = power.ReadAc(scheme, SubUsb, SelectiveSuspend) ?? throw new InvalidOperationException("Le plan d'alimentation actif ne propose pas la veille sélective USB.");
        var dc = power.ReadDc(scheme, SubUsb, SelectiveSuspend);
        ctx.Backup.RecordOriginal(Id, Name, Prefix + scheme, BackupValue.OfText($"{ac}/{dc?.ToString() ?? "-"}"));
        Powercfg($"/setacvalueindex {scheme} {SubUsb} {SelectiveSuspend} 0");
        if (dc is not null) Powercfg($"/setdcvalueindex {scheme} {SubUsb} {SelectiveSuspend} 0");
        Powercfg($"/setactive {scheme}"); // prise en compte immédiate
        ctx.Log.Info($"[{Name}] veille sélective USB désactivée sur « {power.GetSchemeName(scheme) ?? scheme.ToString()} » (avant : {ac}/{dc?.ToString() ?? "-"})");
    }

    public void Revert()
    {
        var entry = ctx.Backup.Get(Id);
        if (entry is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        foreach (var (key, original) in entry.Originals)
        {
            if (!key.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParse(key[Prefix.Length..], out var scheme)
                || original.Text?.Split('/') is not [var ac, var dc]) continue;
            if (power.ReadAc(scheme, SubUsb, SelectiveSuspend) is null)
            {
                ctx.Log.Info($"[{Name}] plan {scheme} absent : rien à remettre");
                continue;
            }
            Powercfg($"/setacvalueindex {scheme} {SubUsb} {SelectiveSuspend} {ac}");
            if (dc != "-") Powercfg($"/setdcvalueindex {scheme} {SubUsb} {SelectiveSuspend} {dc}");
            ctx.Log.Info($"[{Name}] « {power.GetSchemeName(scheme) ?? scheme.ToString()} » : veille sélective USB remise à {ac}/{dc}");
        }
        Powercfg($"/setactive {power.GetActiveScheme()}");
        ctx.Backup.RemoveEntry(Id);
    }

    private void Powercfg(string args)
    {
        var result = commands.Run("powercfg.exe", args);
        ctx.Log.Info($"[{Name}] powercfg {args} → {(result.Ok ? "OK" : $"code {result.ExitCode} {result.Text}")}");
        if (!result.Ok) throw new InvalidOperationException($"powercfg {args} a échoué : {result.Text}");
    }
}
