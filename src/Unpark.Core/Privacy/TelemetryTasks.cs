using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Unpark.Core.Backup;
using Unpark.Core.Gaming;
using Unpark.Core.Settings;

namespace Unpark.Core.Privacy;

/// <summary>Tâches planifiées de Windows (Planificateur de tâches). Remplacé par une fausse version dans les tests.</summary>
public interface IScheduledTaskApi
{
    /// <summary>true si la tâche est activée, false si désactivée, null si elle n'existe pas sur ce PC.</summary>
    bool? IsEnabled(string path);
    /// <summary>Active ou désactive la tâche (jamais de suppression).</summary>
    void SetEnabled(string path, bool enabled);
}

/// <summary>Groupe de tâches planifiées désactivées ensemble (un réglage de la section Confidentialité).</summary>
public sealed record TaskGroupDef(
    string Id, string Group, string Name, string Description, IReadOnlyList<string> Tasks,
    bool DefaultChecked = true, string? Note = null, PrivacySection Section = PrivacySection.Privacy);

/// <summary>
/// Tâches planifiées de télémétrie de Windows. Désactivées, jamais supprimées : leur état d'origine est sauvegardé, et « Annuler » ou
/// « Tout annuler » réactive exactement celles qui étaient activées. Seules les tâches présentes sur le PC sont touchées.
/// Les identifiants servent de clés dans backup.json : ne jamais les renommer.
/// </summary>
public static class TelemetryTasks
{
    public const string Appraiser = @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser";

    public static IReadOnlyList<TaskGroupDef> Definitions { get; } =
    [
        new("privacy.tasks.telemetry", "Diagnostics et commentaires", "Tâches planifiées de télémétrie désactivées",
            "Windows ne lance plus ses tâches de collecte de données : programme d'amélioration de l'expérience utilisateur, inventaire des programmes, " +
            "données de diagnostic des disques, commentaires et vérification de disque pour Microsoft. Les tâches sont désactivées, jamais supprimées.",
            [
                @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
                @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
                @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
                @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
                @"\Microsoft\Windows\Feedback\Siuf\DmClient",
                @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
                @"\Microsoft\Windows\Autochk\Proxy",
            ]),
        new("privacy.tasks.appraiser", "Diagnostics et commentaires", "Tâche « Microsoft Compatibility Appraiser » désactivée",
            "Évite les pics de processeur de CompatTelRunner.exe, qui inventorie les programmes et pilotes pour Microsoft. " +
            "Windows refait cette vérification lui-même avant une grosse mise à jour.",
            [Appraiser],
            DefaultChecked: false, Note: "Décoché par défaut. La tâche est désactivée, jamais supprimée."),
    ];
}

/// <summary>Désactive un groupe de tâches planifiées, en sauvegardant l'état de chacune.</summary>
public sealed class ScheduledTasksSetting(SettingContext ctx, IScheduledTaskApi api, TaskGroupDef def)
    : ISetting, IConditionalSetting, IPrivacyItem, IExplainsState
{
    private const string Prefix = "text:task:";

    public TaskGroupDef Definition => def;
    public string Id => def.Id;
    public string Name => def.Name;
    public string Description => def.Description;
    public bool RequiresRestart => false;
    public PrivacySection Section => def.Section;
    public string Group => def.Group;
    public bool DefaultChecked => def.DefaultChecked;
    public string? Note => def.Note;

    /// <summary>Tâches présentes sur ce PC, avec leur état (activée ou non).</summary>
    private IReadOnlyList<(string Path, bool Enabled)> Present() =>
        def.Tasks.Select(t => (t, State: Read(t))).Where(x => x.State is not null).Select(x => (x.t, x.State!.Value)).ToList();

    private bool? Read(string path)
    {
        try { return api.IsEnabled(path); }
        catch (Exception e)
        {
            ctx.Log.Warn($"[{Name}] tâche {path} illisible : {e.Message}");
            return null;
        }
    }

    public string? UnavailableReason() =>
        ctx.Backup.Get(Id) is null && Present().Count == 0 ? "Ces tâches planifiées n'existent pas sur ce PC." : null;

    public bool IsApplied()
    {
        var present = Present();
        return present.Count > 0 && present.All(t => !t.Enabled);
    }

    public string? NotAppliedDetail()
    {
        var enabled = Present().Where(t => t.Enabled).Select(t => t.Path).ToList();
        return enabled.Count == 0 ? null : "Encore activées : " + string.Join(", ", enabled);
    }

    public void Apply()
    {
        var present = Present();
        if (present.Count == 0) throw new InvalidOperationException("Ces tâches planifiées n'existent pas sur ce PC.");
        // 1. Sauvegarde de l'état de chaque tâche AVANT toute modification.
        foreach (var (path, enabled) in present)
            ctx.Backup.RecordOriginal(Id, Name, Prefix + path, BackupValue.OfText(enabled ? "oui" : "non"));
        // 2. Désactivation (jamais de suppression).
        foreach (var (path, enabled) in present)
        {
            if (!enabled)
            {
                ctx.Log.Info($"[{Name}] {path} déjà désactivée");
                continue;
            }
            api.SetEnabled(path, false);
            ctx.Log.Info($"[{Name}] {path} : activée → désactivée");
        }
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
            if (!key.StartsWith(Prefix, StringComparison.Ordinal) || original.Text != "oui") continue;
            var path = key[Prefix.Length..];
            if (Read(path) is null)
            {
                ctx.Log.Info($"[{Name}] {path} n'existe plus : rien à remettre");
                continue;
            }
            api.SetEnabled(path, true);
            ctx.Log.Info($"[{Name}] {path} réactivée, comme avant");
        }
        ctx.Backup.RemoveEntry(Id);
    }
}

/// <summary>Planificateur de tâches de Windows (objet COM « Schedule.Service », API documentée).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsScheduledTaskApi : IScheduledTaskApi
{
    public bool? IsEnabled(string path)
    {
        dynamic service = Connect();
        try
        {
            var (folder, name) = Split(path);
            try { return (bool)service.GetFolder(folder).GetTask(name).Enabled; }
            catch (Exception e) when (e is COMException or FileNotFoundException or DirectoryNotFoundException) { return null; }
        }
        finally { Marshal.FinalReleaseComObject(service); }
    }

    public void SetEnabled(string path, bool enabled)
    {
        dynamic service = Connect();
        try
        {
            var (folder, name) = Split(path);
            service.GetFolder(folder).GetTask(name).Enabled = enabled;
        }
        finally { Marshal.FinalReleaseComObject(service); }
    }

    private static (string Folder, string Name) Split(string path)
    {
        var i = path.LastIndexOf('\\');
        return (i <= 0 ? "\\" : path[..i], path[(i + 1)..]);
    }

    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Planificateur de tâches indisponible.");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }
}
