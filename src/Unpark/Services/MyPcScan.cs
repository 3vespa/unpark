using Unpark.Core.Bilan;
using Unpark.Core.Diagnostics;
using Unpark.Core.Gaming;
using Unpark.Core.Modes;
using Unpark.Core.Power;
using Unpark.Core.Settings;

namespace Unpark.Services;

/// <summary>
/// v1.8.0 : lecture complète de « Mon PC » (LECTURE SEULE) : le Bilan (écran, XMP, pilotes, BIOS, jeux, disque…) plus les lignes qui viennent
/// des réglages d'Unpark (alimentation, réglages de jeu, valeurs de Windows changées par un autre outil, anciens réglages, applis retirées).
/// Sert à la page Mon PC et à la vérification du jour de l'icône près de l'horloge.
/// </summary>
public static class MyPcScan
{
    public static async Task<IReadOnlyList<BilanCheck>> RunAsync(AppServices s, CancellationToken cancel = default)
    {
        var device = await s.DeviceFormAsync();
        var source = new WindowsBilanSource(s.Registry, s.Startup, () => device.IsLaptop, s.Network);
        var data = await BilanScanner.ScanAsync(source, s.Log, cancel: cancel);
        var checks = BilanAnalyzer.Analyze(data, DateTime.Now).ToList();
        var extra = await Task.Run(() => SettingRows(s, device), cancel);
        // Alimentation juste avant le Mode Jeu, puis les réglages de jeu, les valeurs de Windows et les anciens réglages à la fin.
        var gameMode = checks.FindIndex(c => c.Title == BilanAnalyzer.GameModeTitle);
        checks.Insert(gameMode < 0 ? checks.Count : gameMode, extra.Power);
        checks.Add(extra.Recommended);
        checks.AddRange(extra.Others);
        return checks;
    }

    private static (BilanCheck Power, BilanCheck Recommended, IReadOnlyList<BilanCheck> Others) SettingRows(AppServices s, DeviceForm device)
    {
        bool Applied(ISetting x)
        {
            try { return x.IsApplied() && s.Engine.LastFailure(x.Id) is null; }
            catch { return false; }
        }
        var power = s.PowerMode;
        var powerRow = MyPcRules.Power(new RecommendedState(power.Id, power.Name, Applied(power), power.RequiresRestart), device.IsLaptop);

        var hags = s.HagsAdviceAsync().GetAwaiter().GetResult().Recommended;
        var recommended = HealthyMode.FixAll(SettingCatalog.Build(s.Engine.Catalog, power.Id, hags, device))
            .Where(e => e.Theme == SettingTheme.Games && e.Setting.Id is not (GamingSettings.GameModeId or GamingSettings.HagsId))
            .Where(e => e.Setting is not IConditionalSetting c || c.UnavailableReason() is null)
            .Select(e => new RecommendedState(e.Setting.Id, e.Setting.Name, Applied(e.Setting), e.Setting.RequiresRestart))
            .ToList();

        var others = new List<BilanCheck>();
        var changed = s.Engine.Catalog
            .Where(x => x.Id.StartsWith(WindowsDefaults.IdPrefix, StringComparison.Ordinal))
            .Where(x => x is not IConditionalSetting c || c.UnavailableReason() is null)
            .Where(x => !Applied(x))
            .Select(x => WindowsDefaults.Label(x.Id) is { } l ? new Unpark.Core.Bilan.ChangedDefault(x.Id, l.Title, l.Effect) : new Unpark.Core.Bilan.ChangedDefault(x.Id, x.Name, x.Description))
            .ToList();
        others.AddRange(MyPcRules.Defaults(changed));
        bool? scheduled;
        try { scheduled = s.ScheduledOptimization.IsApplied(); }
        catch { scheduled = null; }
        if (MyPcRules.Drives(scheduled, s.ScheduledOptimization.Id) is { } drives) others.Add(drives);
        IReadOnlyList<LegacySettingData> legacy;
        try { legacy = s.LegacySettings(); }
        catch (Exception e)
        {
            s.Log.Warn($"Mon PC : anciens réglages illisibles ({e.Message})");
            legacy = [];
        }
        others.AddRange(MyPcRules.Legacy(legacy));
        var removed = s.RemovedApps.History().OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => (a.DisplayName.Length > 0 ? a.DisplayName : a.Name, a.StoreUrl)).ToList();
        if (MyPcRules.RemovedApps(removed) is { } apps) others.Add(apps);
        return (powerRow, MyPcRules.Recommended(recommended), others);
    }
}
