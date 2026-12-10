using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;

namespace Unpark.Core.Settings;

/// <summary>
/// Texte de confirmation de « Tout annuler ». Les « Valeurs de Windows » remises par le Diagnostic (« Remettre par défaut », après un
/// autre optimiseur) sont gardées par « Tout annuler » (choix de l'utilisateur, 10/12/2026) : elles sont listées à part.
/// </summary>
public static class RevertAllText
{
    public static bool IsDefaultRepair(BackupEntry entry) => entry.SettingId.StartsWith(WindowsDefaults.IdPrefix, StringComparison.Ordinal);

    public static string Confirm(IReadOnlyList<BackupEntry> entries)
    {
        var own = entries.Where(e => !IsDefaultRepair(e)).ToList();
        var repairs = entries.Where(IsDefaultRepair).ToList();
        var text = "Remettre l'état d'origine pour :\n\n" + string.Join("\n", own.Select(e => "• " + e.SettingName));
        if (repairs.Count > 0)
            text += (own.Count > 0 ? "\n\n" : "") +
                    "Gardées : ces valeurs avaient été changées par un autre outil, puis remises à la valeur de Windows par Unpark " +
                    "(« Remettre par défaut » du Diagnostic). « Tout annuler » les laisse comme Windows les règle :\n\n" +
                    string.Join("\n", repairs.Select(e => "• " + e.SettingName));
        return text + "\n\nContinuer ?";
    }
}
