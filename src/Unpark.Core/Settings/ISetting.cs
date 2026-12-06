using Unpark.Core.Backup;
using Unpark.Core.Logging;
using Unpark.Core.Registry;

namespace Unpark.Core.Settings;

/// <summary>
/// Un réglage réversible. Règle d'or : Apply() sauvegarde la valeur d'origine AVANT de modifier quoi que ce soit,
/// et Revert() remet exactement cette valeur (jamais une valeur par défaut supposée).
/// </summary>
public interface ISetting
{
    /// <summary>Identifiant stable (sert de clé dans backup.json : ne jamais le renommer).</summary>
    string Id { get; }
    string Name { get; }
    string Description { get; }
    bool RequiresRestart { get; }

    /// <summary>Le réglage est-il déjà dans l'état voulu ?</summary>
    bool IsApplied();
    void Apply();
    /// <summary>Remet l'état sauvegardé. Ne fait rien s'il n'y a pas de sauvegarde.</summary>
    void Revert();
}

/// <summary>Services dont les réglages ont besoin (remplacés par des fausses versions dans les tests).</summary>
/// <param name="Users">Compte d'Unpark et compte connecté (null dans les tests : même compte).</param>
public sealed record SettingContext(IRegistry Registry, BackupStore Backup, IActionLog Log, SessionUsers? Users = null)
{
    /// <summary>Emplacement lisible d'une valeur : HKCU devient HKEY_USERS\SID quand Unpark écrit dans le profil d'un autre compte.</summary>
    public string Describe(RegPath path) =>
        path.Hive == RegHive.CurrentUser && path.UserSid is null && Users is { Differs: true } u ? (path with { UserSid = u.Target.Sid }).ToString() : path.ToString();
}

/// <summary>Réglage capable de dire pourquoi il n'est pas en place (valeur relue, valeur attendue), pour le journal et le message d'erreur.</summary>
public interface IExplainsState
{
    /// <summary>Ce qui diffère de l'état voulu, ou null si tout est en place.</summary>
    string? NotAppliedDetail();
}
