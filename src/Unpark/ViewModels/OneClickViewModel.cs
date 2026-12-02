using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core;
using Unpark.Core.Cleanup;
using Unpark.Core.Gaming;
using Unpark.Core.Network;
using Unpark.Core.Settings;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une ligne du récapitulatif : un réglage, coché ou non, déjà en place ou non.</summary>
public sealed partial class OneClickItemViewModel : ObservableObject
{
    public OneClickItemViewModel(ISetting setting, bool defaultChecked, string? note)
    {
        Setting = setting;
        _note = note;
        _isChecked = defaultChecked;
        Refresh();
    }

    public ISetting Setting { get; }
    public string Name => Setting.Name;
    public string Description => Setting.Description;
    /// <summary>Groupe affiché au-dessus du nom (section Confidentialité : « Général », « Autorisations des applis »…), ou null.</summary>
    public string? Group { get; init; }
    [ObservableProperty] private string? _note;
    public bool RequiresRestart => Setting.RequiresRestart;

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _alreadyApplied;
    [ObservableProperty] private string _stateText = "";

    private int _refreshVersion;

    /// <summary>Relit l'état hors du fil de l'interface (« Lecture… » le temps de la première lecture).</summary>
    public void Refresh() => _ = RefreshAsync();

    public async Task RefreshAsync()
    {
        var version = ++_refreshVersion;
        if (StateText.Length == 0) StateText = "Lecture…";
        bool applied;
        try { applied = await Task.Run(Setting.IsApplied); }
        catch { applied = false; }
        if (version != _refreshVersion) return;
        AlreadyApplied = applied;
        StateText = AlreadyApplied ? "Déjà en place" : "Sera appliqué";
    }
}

/// <summary>
/// Profil « Gaming en 1 clic » : plan Unpark Performance + module Gaming (effets visuels en option),
/// récapitulatif avant de valider, nettoyage proposé à la fin, et « Tout annuler ».
/// </summary>
public sealed partial class OneClickViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public OneClickViewModel() : base("Gaming en 1 clic", "")
    {
        S.StateChanged += Refresh;
        Refresh();
        _init = InitAsync();
    }

    /// <summary>Chargement de la liste (réglages disponibles sur ce PC, lus hors du fil de l'interface).</summary>
    private readonly Task _init;

    private async Task InitAsync()
    {
        try
        {
            // Alimentation adaptée au PC : Unpark Performance (fixe), Unpark Portable, ou mode « Meilleures performances » (veille moderne).
            Items.Add(new OneClickItemViewModel(await S.RecommendedPowerAsync(), true, null));
            // Intégrité de la mémoire exclue (compromis de sécurité : seulement depuis la page Gaming, avec avertissement).
            // HAGS jamais coché d'office : coché seulement sur RTX 40/50 (voir LoadHagsAdviceAsync). Souris décochée : confort, pas performances.
            var available = await Task.Run(() => S.Gaming
                .Where(s => s.Id != GamingSettings.MemoryIntegrityId)
                .Where(s => s is not IConditionalSetting c || c.UnavailableReason() is null)
                .ToList());
            // Réseau : économies d'énergie de la carte cochées ; Wi-Fi (roaming, 5 GHz) décoché, utile seulement si le PC ne bouge pas ;
            // envoi P2P décoché (Paramètres affiche alors « géré par votre organisation », expliqué sous la ligne).
            foreach (var s in available)
                Items.Add(new OneClickItemViewModel(s, s.Id is not (GamingSettings.HagsId or GamingSettings.MouseId or NetworkSettings.WifiRoamingId or NetworkSettings.DeliveryOptimizationId
                                 or GameFoldersIndexingSetting.SettingId or Unpark.Core.Power.TrueShutdownSetting.SettingId),
                    s.Id switch
                    {
                        GamingSettings.MouseId => "Optionnel : aucun effet sur les FPS, rend seulement la visée constante.",
                        NetworkSettings.WifiRoamingId => "Optionnel : seulement si ton PC reste au même endroit et capte bien le 5 GHz.",
                        NetworkSettings.DeliveryOptimizationId => DeliveryOptimizationSetting.ManagedNote,
                        GameFoldersIndexingSetting.SettingId => "Optionnel : effet faible, utile surtout si la Recherche Windows indexe tout le PC.",
                        Unpark.Core.Power.TrueShutdownSetting.SettingId => "Optionnel : arrêt complet et démarrage propre, aucun gain de FPS.",
                        _ => null,
                    }));
        }
        catch (Exception e)
        {
            S.Log.Error("Gaming en 1 clic : lecture des réglages disponibles impossible", e);
        }
        Refresh();
        await Task.WhenAll(DetectLaptopAsync(), LoadHagsAdviceAsync());
    }

    private async Task LoadHagsAdviceAsync()
    {
        var advice = await S.HagsAdviceAsync();
        if (Items.SingleOrDefault(i => i.Setting.Id == GamingSettings.HagsId) is not { } hags) return; // HAGS indisponible sur ce PC
        hags.Note = advice.Note;
        hags.IsChecked = advice.Recommended;
    }

    public ObservableCollection<OneClickItemViewModel> Items { get; } = [];
    [ObservableProperty] private bool _proposeCleanup = true;
    [ObservableProperty] private bool _isLaptop;
    [ObservableProperty] private string _activeChangesText = "";

    private async Task DetectLaptopAsync()
    {
        try { IsLaptop = await Task.Run(S.Power.HasBattery); }
        catch { IsLaptop = false; }
    }

    private void Refresh()
    {
        foreach (var item in Items) item.Refresh();
        var count = S.Backup.Entries.Count;
        ActiveChangesText = count == 0
            ? "Aucun réglage modifié par Unpark pour l'instant."
            : $"{count} réglage(s) modifié(s) par Unpark. « Tout annuler » remet l'état d'origine exact.";
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        await _init; // liste et états lus (quelques millisecondes après l'ouverture de la page)
        foreach (var item in Items) await item.RefreshAsync();
        var todo = Items.Where(i => i.IsChecked && !i.AlreadyApplied).ToList();
        if (todo.Count == 0 && !ProposeCleanup)
        {
            Dialogs.Info("Tout ce qui est coché est déjà en place.");
            return;
        }

        // Récapitulatif avant de valider.
        var lines = todo.Select(i => "• " + i.Name + (i.RequiresRestart ? " (redémarrage requis)" : "")).ToList();
        if (ProposeCleanup) lines.Add("• Puis : nettoyage proposé (tu verras l'espace récupérable avant de confirmer)");
        var laptop = todo.Any(i => i.Setting.Id == S.PortablePlan.Id)
            ? "\n\nPortable : Unpark Portable donne toute la puissance quand un jeu la demande et laisse le processeur se reposer le reste du temps ; sur batterie, il garde les réglages du plan Équilibré."
            : IsLaptop && todo.Any(i => i.Setting.Id == S.PowerPlan.Id)
                ? "\n\nPortable : le plan Unpark chauffe davantage le PC sur secteur ; sur batterie, il garde les réglages économes du plan Équilibré."
                : "";
        var restart = todo.Any(i => i.RequiresRestart) ? "\n\nUn redémarrage sera nécessaire à la fin." : "";
        var network = todo.Any(i => i.Setting is NetAdapterPropertiesSetting)
            ? "\n\nLa connexion réseau coupera quelques secondes, le temps de redémarrer la carte réseau." : "";
        if (!Dialogs.Confirm($"Unpark va faire :\n\n{string.Join("\n", lines)}{laptop}{network}{restart}\n\n" +
                             "Tout reste annulable avec « Tout annuler ». Continuer ?"))
            return;

        if (todo.Count > 0)
        {
            var results = await SafetyFlow.ApplyManyAsync(todo.Select(i => i.Setting).ToList());
            await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
            if (results.Count == 0) return; // abandon au moment du point de restauration
        }
        if (ProposeCleanup) await CleanupAsync();
    }

    private static async Task CleanupAsync()
    {
        var scans = await S.RunBusyAsync("Analyse des fichiers inutiles…", S.Cleanup.Scan);
        // Même sélection par défaut que la page Nettoyage : tout sauf la corbeille.
        var selected = scans.Where(s => s.Bytes > 0 && s.Target.Kind != CleanupKind.RecycleBin).ToList();
        if (selected.Count == 0)
        {
            Dialogs.Info("Rien à nettoyer : ton PC est déjà propre.");
            return;
        }
        var list = string.Join("\n", selected.Select(s => $"• {s.Target.Label} ({Format.Bytes(s.Bytes)})"));
        if (!Dialogs.Confirm($"Nettoyer maintenant ? Espace récupérable : {Format.Bytes(selected.Sum(s => s.Bytes))}\n\n{list}\n\n" +
                             "Ces fichiers ne pourront pas être récupérés (la corbeille n'est pas touchée).", danger: true))
            return;
        var results = await S.RunBusyAsync("Nettoyage en cours…", () => S.Cleanup.Clean(selected.Select(s => s.Target.Id)));
        var skipped = results.Sum(r => r.Skipped);
        Dialogs.Success($"Espace gagné : {Format.Bytes(results.Sum(r => r.FreedBytes))}." +
                     (skipped > 0 ? $"\n{skipped} fichier(s) en cours d'utilisation ignoré(s)." : ""));
    }

    [RelayCommand]
    private async Task RevertAllAsync()
    {
        await SafetyFlow.RevertAllAsync();
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
        Refresh();
    }
}
