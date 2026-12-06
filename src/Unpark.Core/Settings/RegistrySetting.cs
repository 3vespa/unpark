using Unpark.Core.Backup;
using Unpark.Core.Registry;

namespace Unpark.Core.Settings;

/// <summary>Une valeur de registre à mettre dans un état voulu.</summary>
public sealed record RegistryChange(RegPath Path, RegValue Desired);

/// <summary>Réglage fait d'une ou plusieurs valeurs de registre. Sauvegarde chaque valeur (ou son absence) avant de l'écrire.</summary>
public class RegistrySetting(
    SettingContext ctx,
    string id,
    string name,
    string description,
    bool requiresRestart,
    IReadOnlyList<RegistryChange> changes) : ISetting, IExplainsState
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public bool RequiresRestart { get; } = requiresRestart;
    public IReadOnlyList<RegistryChange> Changes { get; } = changes;

    public virtual bool IsApplied() => Changes.All(c => c.Desired.SameAs(ctx.Registry.Get(c.Path)));

    /// <summary>Valeurs relues qui ne sont pas celles voulues (pour le journal et le message d'erreur).</summary>
    public virtual string? NotAppliedDetail() => DescribeMismatches(ctx, Changes);

    internal static string? DescribeMismatches(SettingContext ctx, IEnumerable<RegistryChange> changes)
    {
        var wrong = changes
            .Select(c => (c, Now: ctx.Registry.Get(c.Path)))
            .Where(x => !x.c.Desired.SameAs(x.Now))
            .Select(x => $"{ctx.Describe(x.c.Path)} vaut {x.Now?.ToString() ?? "(absente)"} au lieu de {x.c.Desired}")
            .ToList();
        return wrong.Count == 0 ? null : string.Join(" ; ", wrong);
    }

    public virtual void Apply()
    {
        foreach (var change in Changes)
        {
            var current = ctx.Registry.Get(change.Path);
            // 1. Sauvegarde (écrite sur disque) AVANT toute modification.
            ctx.Backup.RecordOriginal(Id, Name, change.Path.BackupKey, BackupValue.Of(current));
            if (change.Desired.SameAs(current))
            {
                ctx.Log.Info($"[{Name}] {ctx.Describe(change.Path)} déjà à {change.Desired}");
                continue;
            }
            // 2. Modification.
            ctx.Registry.Set(change.Path, change.Desired);
            ctx.Log.Info($"[{Name}] {ctx.Describe(change.Path)} : {(current is null ? "(absente)" : current.ToString())} → {change.Desired}");
        }
    }

    public virtual void Revert() => RevertFromBackup(ctx, Id, Name);

    /// <summary>
    /// Remet toutes les valeurs de registre sauvegardées pour ce réglage, puis efface sa sauvegarde.
    /// Utilisable aussi pour un réglage inconnu de cette version (la sauvegarde contient le chemin complet).
    /// </summary>
    internal static void RevertFromBackup(SettingContext ctx, string id, string name)
    {
        var entry = ctx.Backup.Get(id);
        if (entry is null)
        {
            ctx.Log.Info($"[{name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        var userSid = UserSidForRevert(ctx, entry);
        foreach (var (key, original) in entry.Originals)
        {
            var path = RegPath.FromBackupKey(key);
            if (path is null) continue; // valeur non registre : gérée par le réglage lui-même
            if (path.Hive == RegHive.CurrentUser && userSid is not null) path = path with { UserSid = userSid };
            var current = ctx.Registry.Get(path);
            if (!original.Exists)
            {
                if (current is not null) ctx.Registry.Delete(path);
                ctx.Log.Info($"[{name}] {ctx.Describe(path)} : {current?.ToString() ?? "(absente)"} → (supprimée, comme avant)");
            }
            else if (original.Registry is { } value)
            {
                if (!value.SameAs(current)) ctx.Registry.Set(path, value);
                ctx.Log.Info($"[{name}] {ctx.Describe(path)} : {current?.ToString() ?? "(absente)"} → {value} (valeur d'origine)");
            }
        }
        ctx.Backup.RemoveEntry(id);
    }

    /// <summary>
    /// Profil où remettre les valeurs HKCU d'une sauvegarde, ou null pour le profil du compte connecté (cas normal).
    /// - Sauvegarde d'avant la v1.4.1 (sans SID) avec Unpark élevé sous un autre compte : ces versions écrivaient dans le profil du compte
    ///   d'Unpark, c'est donc là qu'il faut remettre les valeurs (jamais dans le profil de l'utilisateur, qu'elles n'ont pas touché).
    /// - Sauvegarde faite pour un autre compte que celui connecté : son profil, s'il est chargé ; sinon refus clair, avant toute modification.
    /// </summary>
    internal static string? UserSidForRevert(SettingContext ctx, BackupEntry entry)
    {
        if (ctx.Users is not { } users) return null;
        if (!entry.Originals.Keys.Any(k => RegPath.FromBackupKey(k)?.Hive == RegHive.CurrentUser)) return null;
        if (entry.UserSid is null) return users.Differs ? users.Process.Sid : null;
        if (string.Equals(entry.UserSid, users.Target.Sid, StringComparison.OrdinalIgnoreCase)) return null;
        if (!ctx.Registry.IsUserHiveLoaded(entry.UserSid))
            throw new InvalidOperationException(
                $"« {entry.SettingName} » a été appliqué pour un autre compte Windows ({entry.UserSid}). Ouvre une session sur ce compte et lance Unpark pour l'annuler.");
        return entry.UserSid;
    }
}
