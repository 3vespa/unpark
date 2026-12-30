using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;

namespace Unpark.Core.Tray;

/// <summary>Tâche planifiée de l'icône près de l'horloge (v1.8.0).</summary>
public interface ITrayTaskApi
{
    bool Exists();
    /// <summary>Crée (ou remplace) la tâche : à l'ouverture de session de <paramref name="userSid"/>, privilèges les plus élevés, lance <paramref name="exePath"/> --icone.</summary>
    void Create(string exePath, string userSid);
    /// <summary>Supprime la tâche (et le dossier \Unpark s'il est vide). Rien si elle n'existe pas.</summary>
    void Delete();
}

/// <summary>
/// v1.8.0 : icône près de l'horloge, OPTIONNELLE (désactivée par défaut, question claire au premier lancement). Unpark doit tourner en
/// administrateur : une entrée « Démarrage » afficherait la demande de Windows à chaque session. On passe donc par une tâche planifiée
/// « à l'ouverture de session, privilèges les plus élevés », créée seulement sur l'accord de l'utilisateur, supprimée s'il décoche et à la
/// désinstallation (<c>Unpark.exe --retirer-icone</c>). Seule cette tâche-là est créée ou supprimée.
/// </summary>
public static class TrayAutostart
{
    public const string FolderName = "Unpark";
    public const string TaskName = "Icone";
    public const string TaskPath = @"\Unpark\Icone";
    /// <summary>Argument de lancement par la tâche : icône seulement, sans fenêtre.</summary>
    public const string Arg = "--icone";
    /// <summary>Argument du désinstalleur : ferme l'icône en cours et supprime la tâche.</summary>
    public const string RemoveArg = "--retirer-icone";

    /// <summary>
    /// v1.8.0 : fenêtre fermée en mode icône. Une fois WPF chargé pour afficher la fenêtre, sa mémoire reste prise jusqu'à la fin du
    /// processus (mesure de l'utilisateur : 106 Mo de mémoire privée fenêtre fermée, contre 53 Mo pour l'icône seule). Unpark relance donc
    /// « Unpark.exe --icone --apres-fenetre &lt;pid&gt; » puis se ferme : la nouvelle instance attend la fin de l'ancienne et ne charge jamais la fenêtre.
    /// </summary>
    public const string AfterWindowArg = "--apres-fenetre";

    public static string RelaunchArguments(int oldPid) => $"{Arg} {AfterWindowArg} {oldPid}";

    /// <summary>PID de l'ancienne instance à attendre (null si ce n'est pas une relance après la fermeture de la fenêtre).</summary>
    public static int? AfterWindowPid(IReadOnlyList<string> args)
    {
        var i = args.ToList().FindIndex(a => a.Equals(AfterWindowArg, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Count && int.TryParse(args[i + 1], out var pid) && pid > 0 ? pid : null;
    }

    /// <summary>XML de la tâche (schéma 1.2 du Planificateur de tâches). Toutes les valeurs sont échappées.</summary>
    public static string TaskXml(string exePath, string userSid)
    {
        string X(string v) => SecurityElement.Escape(v);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>Unpark</Author>
                <Description>Unpark : icône près de l'horloge (Avant de jouer en un clic, alerte si un vrai problème apparaît). Choix de l'utilisateur dans Paramètres.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{X(userSid)}</UserId>
                  <Delay>PT30S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{X(userSid)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>"{X(exePath)}"</Command>
                  <Arguments>{Arg}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}

/// <summary>Planificateur de tâches par son interface COM documentée (Schedule.Service). Seulement la tâche \Unpark\Icone.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsTrayTaskApi : ITrayTaskApi
{
    private const int CreateOrUpdate = 6;
    private const int LogonInteractiveToken = 3;

    public bool Exists() => Use(service =>
    {
        try
        {
            service.GetFolder("\\" + TrayAutostart.FolderName).GetTask(TrayAutostart.TaskName);
            return true;
        }
        catch (Exception e) when (e is COMException or FileNotFoundException) { return false; }
    });

    public void Create(string exePath, string userSid) => Use<object?>(service =>
    {
        dynamic folder;
        try { folder = service.GetFolder("\\" + TrayAutostart.FolderName); }
        catch (Exception e) when (e is COMException or FileNotFoundException) { folder = service.GetFolder("\\").CreateFolder(TrayAutostart.FolderName); }
        folder.RegisterTask(TrayAutostart.TaskName, TrayAutostart.TaskXml(exePath, userSid), CreateOrUpdate, null, null, LogonInteractiveToken);
        return null;
    });

    public void Delete() => Use<object?>(service =>
    {
        try { service.GetFolder("\\" + TrayAutostart.FolderName).DeleteTask(TrayAutostart.TaskName, 0); }
        catch (Exception e) when (e is COMException or FileNotFoundException) { }
        try { service.GetFolder("\\").DeleteFolder(TrayAutostart.FolderName, 0); } // seulement s'il est vide
        catch (Exception e) when (e is COMException or FileNotFoundException or IOException) { }
        return null;
    });

    private static T Use<T>(Func<dynamic, T> action)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Planificateur de tâches indisponible.");
        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            return action(service);
        }
        finally { Marshal.FinalReleaseComObject(service); }
    }
}
