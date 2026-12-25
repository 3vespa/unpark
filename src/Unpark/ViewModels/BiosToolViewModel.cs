using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Power;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Outil de la page Réglages : redémarrer directement dans le BIOS (UEFI), par exemple pour activer XMP / EXPO.</summary>
public sealed partial class BiosToolViewModel : PageViewModel
{
    public BiosToolViewModel() : base("BIOS", "\uE912") { }

    public string ButtonText => BiosRestart.ButtonText;

    [RelayCommand]
    private void RestartToBios() => BiosRestartFlow.Run();
}
