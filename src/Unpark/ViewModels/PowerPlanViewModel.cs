using CommunityToolkit.Mvvm.ComponentModel;
using Unpark.Core.Power;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>
/// Page « Alimentation » (v1.7.0) : le réglage officiel de Windows sur tous les PC, plan Équilibré + mode « Meilleures performances » sur
/// secteur ; Mode frais en option sur portable. Plus aucun plan Unpark : un ancien plan encore installé est signalé (il se retire depuis
/// « Anciens réglages d'Unpark » ou « Tout annuler »). Logiciel du constructeur détecté : conseil (Unpark ne lutte jamais contre lui).
/// </summary>
public sealed partial class PowerPlanViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public PowerPlanViewModel() : base("Alimentation", "")
    {
        S.StateChanged += () => _ = RefreshAsync();
        _ = RefreshAsync();
    }

    public const string IntroText =
        "Unpark utilise le réglage que recommande Windows : le plan Équilibré, avec le mode d'alimentation « Meilleures performances » " +
        "quand le PC est branché (Paramètres → Système → Alimentation). Le processeur monte à fond dès qu'un jeu le demande et se repose " +
        "le reste du temps. Sur batterie, un portable garde le mode choisi par Windows. Unpark ne crée plus de plan personnalisé : " +
        "désactiver le parcage des cœurs n'a pas de gain prouvé en jeu.";

    public string Intro => IntroText;

    [ObservableProperty] private string _activeText = "Lecture…";
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _isLaptop;

    /// <summary>Logiciel du constructeur détecté : conseil, sinon null.</summary>
    [ObservableProperty] private string? _oemAdvice;

    /// <summary>Ancien plan Unpark encore installé (passage automatique impossible) : explication, sinon null.</summary>
    [ObservableProperty] private string? _oldPlanNote;

    public SettingItemViewModel PowerModeItem { get; } = new(S.PowerMode,
        "Unpark ne lutte jamais contre Windows : si tu changes ce mode toi-même, ton choix est respecté.");
    public SettingItemViewModel CoolModeItem { get; } = new(S.CoolMode,
        "Plafonne l'état maximal du processeur à 99 % sur secteur et sur batterie, ce qui coupe le turbo sur la plupart des processeurs. " +
        "S'applique au plan actif.");

    private async Task RefreshAsync()
    {
        try
        {
            var device = await S.DeviceFormAsync();
            IsLaptop = device.IsLaptop;
            OemAdvice = device.OemSoftware.Count == 0 ? null
                : $"{string.Join(", ", device.OemSoftware)} détecté. Ce logiciel gère souvent les ventilateurs et les profils de puissance de ton portable : " +
                  "règle aussi le profil dans ce logiciel (mode « Performance » ou « Turbo » pour jouer, « Silencieux » pour moins de bruit). " +
                  "Unpark ne lutte pas contre lui et ne réapplique jamais rien dans ton dos : si ce logiciel change le plan ou le mode, son choix l'emporte.";

            PowerModeItem.Refresh();
            CoolModeItem.Refresh();

            var (active, old) = await Task.Run(() =>
            {
                var a = S.Power.GetActiveScheme();
                var names = new[] { S.PowerPlan, S.PortablePlan }.Where(p => p.IsInstalled()).Select(p => p.Profile.PlanName).ToList();
                return (S.Power.GetSchemeName(a) ?? a.ToString(), names);
            });
            ActiveText = $"Plan actif : {active}";
            OldPlanNote = old.Count == 0 ? null
                : $"{string.Join(" et ", old)} (ancienne version d'Unpark) est encore installé. Retire-le depuis Réglages recommandés → « Anciens réglages d'Unpark » " +
                  "(« Remettre comme avant ») ou avec « Tout annuler » : ton plan d'avant revient.";
            Error = null;
        }
        catch (Exception e)
        {
            S.Log.Error("Lecture de l'état de l'alimentation impossible", e);
            Error = $"Impossible de lire l'état de l'alimentation : {e.Message}";
        }
    }
}
