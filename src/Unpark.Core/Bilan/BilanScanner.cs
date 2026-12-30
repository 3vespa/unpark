using Unpark.Core.Logging;

namespace Unpark.Core.Bilan;

/// <summary>
/// Lance toutes les lectures du Bilan en même temps, chacune limitée à <see cref="ReadTimeout"/> : une lecture qui échoue
/// ou qui dépasse ce délai donne null (« Non vérifiable ») sans bloquer les autres. Le Bilan dure donc au plus ce délai.
/// </summary>
public static class BilanScanner
{
    /// <summary>4 secondes par lecture, toutes en parallèle : bien sous les 10 secondes promises.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(4);

    public static async Task<BilanData> ScanAsync(IBilanSource source, IActionLog? log = null, TimeSpan? timeout = null, CancellationToken cancel = default)
    {
        var limit = timeout ?? ReadTimeout;
        Task<T?> Read<T>(string what, Func<T> read) where T : class => Guard(what, read, limit, log, cancel);
        Task<T?> ReadValue<T>(string what, Func<T> read) where T : struct => GuardValue(what, read, limit, log, cancel);

        var displays = Read("écrans", source.Displays);
        var ram = Read("RAM", source.Ram);
        var board = Read("carte mère", source.Board);
        var gpus = Read("carte graphique", source.Gpus);
        var disks = Read("disques", source.Disks);
        var volumes = Read("lecteurs", source.Volumes);
        var systemDrive = Read("disque système", source.SystemDrive);
        var games = Read("bibliothèques de jeux", source.Games);
        var laptop = ReadValue("type de PC", source.IsLaptop);
        var startup = Read("applis au démarrage", source.Startup);
        var gameMode = ReadValue("Mode Jeu", source.GameMode);
        var hags = ReadValue("planification GPU", source.Hags);
        var vrr = ReadValue("fréquence variable", source.VariableRefreshRate);
        var bios = Read("BIOS", source.Bios);
        var system = Read("pilotes du système", source.SystemDrivers);
        var network = Read("cartes réseau", source.NetworkAdapters);
        var amdPackage = Read("paquet AMD Chipset Software", source.AmdChipsetPackage);
        await Task.WhenAll(displays, ram, board, gpus, disks, volumes, systemDrive, games, laptop, startup, gameMode, hags, vrr, bios, system, network, amdPackage);

        return new BilanData(displays.Result, ram.Result, board.Result, gpus.Result, disks.Result, volumes.Result, systemDrive.Result,
            games.Result, laptop.Result, startup.Result, gameMode.Result, hags.Result, vrr.Result, bios.Result, system.Result, network.Result, amdPackage.Result);
    }

    /// <summary>
    /// Chaque lecture sur son propre fil (LongRunning) : les lectures WMI bloquent, et sur un processeur à 4 cœurs le pool de threads
    /// les ferait attendre leur tour, au risque de dépasser le délai et d'afficher « Non vérifiable » à tort.
    /// </summary>
    private static Task<T> Start<T>(Func<T> read, CancellationToken cancel) =>
        Task.Factory.StartNew(read, cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static async Task<T?> Guard<T>(string what, Func<T> read, TimeSpan limit, IActionLog? log, CancellationToken cancel) where T : class
    {
        try { return await Start(read, cancel).WaitAsync(limit, cancel); }
        catch (TimeoutException) { log?.Warn($"Mon PC : lecture « {what} » trop longue (plus de {limit.TotalSeconds:0} s), non vérifiable"); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception e) { log?.Warn($"Mon PC : lecture « {what} » impossible ({e.Message})"); }
        return null;
    }

    private static async Task<T?> GuardValue<T>(string what, Func<T> read, TimeSpan limit, IActionLog? log, CancellationToken cancel) where T : struct
    {
        try { return await Start(read, cancel).WaitAsync(limit, cancel); }
        catch (TimeoutException) { log?.Warn($"Mon PC : lecture « {what} » trop longue (plus de {limit.TotalSeconds:0} s), non vérifiable"); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception e) { log?.Warn($"Mon PC : lecture « {what} » impossible ({e.Message})"); }
        return null;
    }
}
