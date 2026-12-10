using Unpark.Core.Gaming;
using Unpark.Core.Settings;
using Unpark.Core.Startup;

namespace Unpark.Core.Modes;

/// <summary>
/// Applis au démarrage dans le mode Maximal : une liste à cocher (nom, éditeur), rien de coché d'office. Même mécanisme que la page
/// Démarrage (<see cref="StartupToggle"/> : valeur StartupApproved, comme le Gestionnaire des tâches), sauvegardé et annulable. Pas
/// d'« impact » : le Gestionnaire des tâches le calcule en interne et aucune API officielle ne le donne (choix de l'utilisateur, 10/12/2026).
/// Jamais proposés : les programmes des anti-triche et de Sécurité Windows, et les logiciels RGB et de périphériques (affichés indisponibles).
/// </summary>
public static class MaximalStartup
{
    /// <summary>
    /// Une ligne par programme lancé au démarrage, plus ceux que le mode Maximal ou la page Démarrage ont déjà coupés (pour « Annuler »).
    /// <paramref name="publisherOf"/> : éditeur lu dans les informations du fichier (null si inconnu).
    /// </summary>
    public static IReadOnlyList<ISetting> Items(SettingContext ctx, StartupService startup, Func<string, string?> publisherOf)
    {
        var list = new List<ISetting>();
        foreach (var entry in startup.List())
        {
            if (!entry.Enabled && ctx.Backup.Get(entry.Id) is null) continue; // déjà coupé par l'utilisateur : rien à proposer
            string? publisher;
            try { publisher = ExecutablePath(entry.Command) is { } exe ? publisherOf(exe) : null; }
            catch { publisher = null; }
            list.Add(new MaximalStartupItem(startup.Toggle(entry, enable: false).Setting, entry, publisher));
        }
        return list;
    }

    /// <summary>Chemin du programme dans une commande de démarrage (entre guillemets, ou jusqu'à « .exe »), null si introuvable.</summary>
    public static string? ExecutablePath(string command)
    {
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.Length == 0) return null;
        if (c[0] == '"')
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        var exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return c[..(exe + 4)];
        var space = c.IndexOf(' ');
        return space > 0 ? c[..space] : c;
    }
}

/// <summary>Un programme au démarrage, dans la liste du mode Maximal : coupé par <see cref="StartupToggle"/> (même identifiant de sauvegarde).</summary>
public sealed class MaximalStartupItem(ISetting toggle, StartupEntry entry, string? publisher) : ISetting, IConditionalSetting, IMaximalItem
{
    public StartupEntry Entry => entry;
    public string? Publisher => publisher;
    public string Id => toggle.Id;
    public string Name => entry.DisplayName;
    public string Description => $"Éditeur : {publisher ?? "inconnu"}. Ne se lance plus avec Windows. Source : {entry.SourceText}.";
    public bool RequiresRestart => false;
    public MaximalGroup Group => MaximalGroup.Startup;
    public MaximalRisk Risk => MaximalRisk.Safe;
    public string Effect => Description;
    public string Breaks => "Le programme ne démarre plus tout seul : ouvre-le à la main quand tu en as besoin.";
    public UserDiagStatus UserDiag => UserDiagStatus.None;
    public bool Definitive => false;
    public bool DefaultChecked => false;

    public string? UnavailableReason() =>
        (toggle as IConditionalSetting)?.UnavailableReason()
        ?? PeripheralSoftware.Protection(publisher, entry.Name, entry.DisplayName, entry.Command);

    public bool IsApplied() => toggle.IsApplied();

    public void Apply()
    {
        if (UnavailableReason() is { } reason) throw new InvalidOperationException(reason);
        toggle.Apply();
    }

    public void Revert() => toggle.Revert();
}
