using Unpark.Core.Backup;
using Unpark.Core.Commands;
using Unpark.Core.Gaming;
using Unpark.Core.Registry;
using Unpark.Core.Settings;

namespace Unpark.Core.Power;

/// <summary>
/// « Vrai arrêt du PC ». Avec le démarrage rapide, « Arrêter » met en fait le cœur de Windows en veille prolongée : le démarrage suivant
/// reprend cet état au lieu de repartir de zéro. Ce réglage rend l'arrêt complet.
/// - PC fixe : veille prolongée désactivée (powercfg /hibernate off), ce qui coupe aussi le démarrage rapide et supprime hiberfil.sys.
/// - Portable : seulement le démarrage rapide coupé (comme la case du Panneau de configuration) ; la veille prolongée reste, utile sur batterie.
/// Aucun gain de FPS. Tout est sauvegardé et remis par « Annuler » / « Tout annuler ».
/// </summary>
public sealed class TrueShutdownSetting(SettingContext ctx, IPowerApi power, ICommandRunner commands) : ISetting, IConditionalSetting
{
    public const string SettingId = "power.trueshutdown";

    /// <summary>Veille prolongée activée (écrit par powercfg /hibernate).</summary>
    public static readonly RegPath HibernateEnabled = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
    /// <summary>Type de fichier de veille prolongée (1 = réduit, 2 = complet), à remettre si on la réactive.</summary>
    public static readonly RegPath HiberFileType = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HiberFileType");
    /// <summary>Démarrage rapide (case « Activer le démarrage rapide » du Panneau de configuration).</summary>
    public static readonly RegPath FastStartup = new(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled");
    /// <summary>Stratégie d'organisation qui impose le démarrage rapide.</summary>
    public static readonly RegPath FastStartupPolicy = new(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "HiberbootEnabled");

    private const string ModeKey = "text:shutdown.mode";
    private const string HibernateKey = "text:shutdown.hibernate";
    private const string FileTypeKey = "text:shutdown.filetype";

    public string Id => SettingId;
    public string Name => "Vrai arrêt du PC";
    public string Description =>
        "« Arrêter » éteint vraiment Windows : le démarrage suivant repart de zéro au lieu de reprendre un état sauvegardé (démarrage rapide). " +
        "Démarrage propre, utile après une mise à jour de pilote. Sur un PC fixe, la veille prolongée est aussi coupée et son fichier hiberfil.sys supprimé " +
        "(plusieurs Go libérés) ; sur un portable, elle est gardée. Démarrage un peu plus long. Aucun gain de FPS.";
    public bool RequiresRestart => false;

    private bool IsLaptop()
    {
        try { return power.HasBattery(); }
        catch { return false; }
    }

    private bool HibernateOn() => ctx.Registry.Get(HibernateEnabled) is not { Number: 0 };
    private bool FastStartupOn() => HibernateOn() && ctx.Registry.Get(FastStartup) is not { Number: 0 };

    public string? UnavailableReason() =>
        ctx.Backup.Get(Id) is null && ctx.Registry.Get(FastStartupPolicy) is not null
            ? "Démarrage rapide imposé par une stratégie de groupe (PC d'entreprise ou d'école) : Unpark n'y touche pas."
            : null;

    /// <summary>PC fixe : veille prolongée coupée. Portable : démarrage rapide coupé.</summary>
    public bool IsApplied() => IsLaptop() ? !FastStartupOn() : !HibernateOn();

    public void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        var laptop = IsLaptop();
        // 1. Sauvegarde AVANT toute modification.
        ctx.Backup.RecordOriginal(Id, Name, ModeKey, BackupValue.OfText(laptop ? "portable" : "fixe"));
        ctx.Backup.RecordOriginal(Id, Name, FastStartup.BackupKey, BackupValue.Of(ctx.Registry.Get(FastStartup)));
        if (laptop)
        {
            // 2. Portable : démarrage rapide seulement.
            ctx.Registry.Set(FastStartup, RegValue.DWord(0));
            ctx.Log.Info($"[{Name}] démarrage rapide désactivé (veille prolongée gardée, portable)");
            return;
        }
        ctx.Backup.RecordOriginal(Id, Name, HibernateKey, BackupValue.OfText(HibernateOn() ? "on" : "off"));
        if (ctx.Registry.Get(HiberFileType) is { } type)
            ctx.Backup.RecordOriginal(Id, Name, FileTypeKey, BackupValue.OfText(type.Number == 1 ? "reduced" : "full"));
        // 2. PC fixe : veille prolongée coupée (et avec elle le démarrage rapide ; hiberfil.sys est supprimé par Windows).
        Powercfg("/hibernate off");
        ctx.Log.Info($"[{Name}] veille prolongée désactivée (démarrage rapide coupé, hiberfil.sys supprimé)");
    }

    public void Revert()
    {
        var entry = ctx.Backup.Get(Id);
        if (entry is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        if (ctx.Backup.GetOriginal(Id, HibernateKey)?.Text == "on")
        {
            Powercfg("/hibernate on");
            if (ctx.Backup.GetOriginal(Id, FileTypeKey)?.Text is { } type) Powercfg($"/hibernate /type {type}");
            ctx.Log.Info($"[{Name}] veille prolongée réactivée (comme avant)");
        }
        // Démarrage rapide : valeur d'origine exacte (ou absence), puis fin de la sauvegarde.
        RegistrySetting.RevertFromBackup(ctx, Id, Name);
    }

    private void Powercfg(string arguments)
    {
        var result = commands.Run("powercfg.exe", arguments);
        if (!result.Ok) throw new InvalidOperationException($"powercfg {arguments} a échoué : {result.Text}");
    }
}
