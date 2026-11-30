using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Power;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une ligne du tableau des réglages du plan.</summary>
public sealed record PowerSettingRow(string Label, string Target, string Current, bool Ok, bool Installed)
{
    public string StateIcon => !Installed ? "" : Ok ? "" : "";
}

/// <summary>
/// Page « Plan d'alimentation », selon le PC :
/// - PC fixe : plan Unpark Performance (inchangé) ;
/// - portable : plan Unpark Portable, Mode frais en option, et proposition de remplacer Unpark Performance s'il est installé ;
/// - PC en veille moderne (portable ou fixe) : aucun plan forcé, mode d'alimentation de Windows « Meilleures performances » sur secteur.
/// Logiciel du constructeur détecté : conseil de régler le profil dans ce logiciel (Unpark ne lutte jamais contre lui).
/// </summary>
public sealed partial class PowerPlanViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public PowerPlanViewModel() : base("Plan d'alimentation", "")
    {
        S.StateChanged += () => _ = RefreshAsync();
        _ = RefreshAsync();
    }

    public ObservableCollection<PowerSettingRow> Rows { get; } = [];

    [ObservableProperty] private string _activeText = "Lecture…";
    [ObservableProperty] private string _unparkText = "";
    [ObservableProperty] private string _previousText = "";
    [ObservableProperty] private bool _installed;
    [ObservableProperty] private bool _unparkActive;
    [ObservableProperty] private string? _error;

    // ---------- Selon le PC ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlan), nameof(ShowPowerMode), nameof(IsLaptop), nameof(ShowLaptopNote), nameof(Intro),
        nameof(InstallText), nameof(RemoveText), nameof(TableNote))]
    private DeviceForm? _device;

    public bool IsLaptop => Device?.IsLaptop == true;
    private PowerChoice Choice => Device?.Choice ?? PowerChoice.Performance;
    /// <summary>Plan proposé sur ce PC (PC fixe : Unpark Performance ; portable : Unpark Portable).</summary>
    private UnparkPowerPlan Plan => Choice == PowerChoice.PortablePlan ? S.PortablePlan : S.PowerPlan;
    private string PlanName => Plan.Profile.PlanName;

    public bool ShowPlan => Device is not null && Choice != PowerChoice.PowerMode;
    public bool ShowPowerMode => Choice == PowerChoice.PowerMode;
    public bool ShowLaptopNote => Choice == PowerChoice.PortablePlan;

    public string Intro => Choice switch
    {
        PowerChoice.PortablePlan =>
            "« Unpark Portable » : le meilleur compromis performances / chaleur pour un portable. Sur secteur, le processeur monte à 100 % " +
            "dès qu'un jeu le demande et redescend au repos le reste du temps ; sur batterie, le plan garde les valeurs du plan Équilibré.",
        PowerChoice.PowerMode =>
            "Ton PC utilise la veille moderne (S0 faible consommation) : Windows n'y accepte souvent que le plan Équilibré, et forcer un autre plan peut être refusé " +
            "ou annulé par Windows. Unpark ne crée donc aucun plan : il règle le mode d'alimentation de Windows sur « Meilleures performances » " +
            "quand le PC est branché (Paramètres → Système → Alimentation). Sur batterie, rien ne change.",
        _ =>
            "« Unpark Performance » garde tous les cœurs du processeur actifs et prêts à pleine vitesse. Gain réel mais modeste : surtout de meilleurs " +
            "1 % low dans les jeux limités par le processeur ; souvent nul si c'est la carte graphique qui limite.",
    };

    public string InstallText => "Installer et activer";
    public string RemoveText => $"Supprimer le plan {PlanName}";
    public string TableNote => Choice == PowerChoice.PortablePlan
        ? "Valeurs « sur secteur » ; sur batterie, le plan garde les valeurs du plan Équilibré. Tout ce qui n'est pas listé (ASPM, USB, affichage, " +
          "luminosité, batterie) garde la valeur d'Équilibré, réglée par le constructeur. La préférence performances / énergie n'existe que sur les processeurs récents."
        : "Valeurs « sur secteur » (sur batterie, un portable garde les valeurs du plan Équilibré). Affichage, luminosité, multimédia et batterie ne sont pas modifiés : " +
          "ce sont ceux de Windows. Les réglages « cœurs efficaces » n'apparaissent que sur les processeurs Intel hybrides (12e génération et plus).";

    /// <summary>Logiciel du constructeur détecté : conseil, sinon null.</summary>
    [ObservableProperty] private string? _oemAdvice;

    /// <summary>Portable avec Unpark Performance installé : « Un plan plus adapté aux portables existe ».</summary>
    [ObservableProperty] private bool _showUpgrade;

    /// <summary>Carte du mode d'alimentation (veille moderne) et du Mode frais (portables).</summary>
    public SettingItemViewModel PowerModeItem { get; } = new(S.PowerMode,
        "Unpark ne lutte jamais contre Windows : si tu changes ce mode toi-même, ton choix est respecté.");
    public SettingItemViewModel CoolModeItem { get; } = new(S.CoolMode,
        "Plafonne l'état maximal du processeur à 99 % sur secteur et sur batterie, ce qui coupe le turbo sur la plupart des processeurs. " +
        "S'applique au plan actif.");

    private async Task RefreshAsync()
    {
        try
        {
            Device ??= await S.DeviceFormAsync();
            OemAdvice = Device.OemSoftware.Count == 0 ? null
                : $"{string.Join(", ", Device.OemSoftware)} détecté. Ce logiciel gère souvent les ventilateurs et les profils de puissance de ton portable : " +
                  "règle aussi le profil dans ce logiciel (mode « Performance » ou « Turbo » pour jouer, « Silencieux » pour moins de bruit). " +
                  "Unpark ne lutte pas contre lui et ne réapplique jamais rien dans ton dos : si ce logiciel change le plan ou le mode, son choix l'emporte.";

            PowerModeItem.Refresh();
            CoolModeItem.Refresh();

            var status = await Task.Run(Plan.GetStatus);
            ShowUpgrade = Choice == PowerChoice.PortablePlan && await Task.Run(S.PowerPlan.IsInstalled);
            ActiveText = $"Plan actif : {status.ActiveName}";
            Installed = status.UnparkInstalled;
            UnparkActive = status.UnparkActive;
            UnparkText = status.UnparkActive ? $"{PlanName} est installé et actif."
                : status.UnparkInstalled ? $"{PlanName} est installé mais pas actif."
                : $"{PlanName} n'est pas installé.";
            PreviousText = status.PreviousName is { } p ? $"Ton ancien plan mémorisé : {p}" : "";
            Rows.Clear();
            foreach (var s in status.Settings)
                Rows.Add(new PowerSettingRow(s.Def.Label, s.Def.ValueText, status.UnparkInstalled ? s.Def.Format(s.CurrentAc) : "—", s.Ok, status.UnparkInstalled));
            Error = null;
        }
        catch (Exception e)
        {
            S.Log.Error("Lecture de l'état de l'alimentation impossible", e);
            Error = $"Impossible de lire l'état de l'alimentation : {e.Message}";
        }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        var plan = Plan;
        await SafetyFlow.ApplyAsync(plan);
        if (await Task.Run(plan.IsApplied)) Dialogs.Success($"{plan.Profile.PlanName} est installé et actif. Pas besoin de redémarrer.");
    }

    /// <summary>
    /// Portable avec Unpark Performance : on le retire proprement (ancien plan réactivé, paramètres recachés),
    /// puis on installe Unpark Portable. Jamais fait sans ce clic.
    /// </summary>
    [RelayCommand]
    private async Task UpgradeAsync()
    {
        if (!Dialogs.Confirm("Remplacer Unpark Performance par Unpark Portable ?\n\n" +
                             "Unpark Performance garde le processeur à fond en permanence sur secteur, ce qui fait chauffer un portable. " +
                             "Unpark Portable donne la même puissance quand un jeu la demande, et laisse le processeur se reposer le reste du temps.\n\n" +
                             "Unpark Performance sera supprimé (ton ancien plan est réactivé), puis Unpark Portable sera installé. Tout reste annulable."))
            return;
        await SafetyFlow.RevertAsync(S.PowerPlan);
        if (await Task.Run(S.PowerPlan.IsInstalled)) return; // échec : le récapitulatif l'a déjà expliqué
        await InstallAsync();
    }

    [RelayCommand]
    private async Task SwitchBackAsync()
    {
        var plan = Plan;
        try
        {
            var name = await S.RunBusyAsync("Retour à ton ancien plan…", plan.SwitchToPrevious);
            Dialogs.Success($"Plan « {name} » réactivé. {plan.Profile.PlanName} reste installé : tu peux le réactiver quand tu veux.");
        }
        catch (Exception e)
        {
            S.Log.Error("Retour à l'ancien plan impossible", e);
            Dialogs.Error($"Retour à l'ancien plan impossible : {e.Message}");
        }
        S.NotifyChanged();
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        var plan = Plan;
        if (!Dialogs.Confirm($"Supprimer le plan {plan.Profile.PlanName} ?\n\nTon ancien plan sera réactivé et les paramètres rendus visibles seront de nouveau cachés.")) return;
        await SafetyFlow.RevertAsync(plan);
        if (!await Task.Run(plan.IsInstalled)) Dialogs.Success($"Plan {plan.Profile.PlanName} supprimé. Ton ancien plan est actif.");
    }
}
