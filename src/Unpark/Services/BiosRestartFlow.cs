using System.Diagnostics;
using System.Runtime.InteropServices;
using Unpark.Core.Power;

namespace Unpark.Services;

/// <summary>Confirmation, puis <c>shutdown /r /fw /t 0</c> ; message simple si le PC ne le permet pas. Utilisé par le Diagnostic (XMP) et Réglages.</summary>
public static class BiosRestartFlow
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFirmwareType(out int firmwareType);

    private static int? FirmwareType()
    {
        try { return GetFirmwareType(out var t) ? t : null; }
        catch { return null; }
    }

    public static void Run()
    {
        if (!Dialogs.Confirm(BiosRestart.ConfirmText, danger: true)) return;
        var log = AppServices.Current.Log;
        var firmware = FirmwareType();
        if (!BiosRestart.ShouldTry(firmware))
        {
            log.Warn($"Redémarrage dans le BIOS impossible : micrologiciel de type {firmware} (pas UEFI)");
            Dialogs.Info(BiosRestart.UnsupportedText);
            return;
        }
        int? code = null;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(BiosRestart.Exe, BiosRestart.Args) { UseShellExecute = false, CreateNoWindow = true });
            if (p is not null && p.WaitForExit(10_000)) code = p.ExitCode;
        }
        catch (Exception e) { log.Warn($"Redémarrage dans le BIOS : lancement impossible ({e.Message})"); }
        if (BiosRestart.Succeeded(code))
        {
            log.Info("Redémarrage dans le BIOS demandé par l'utilisateur");
            return;
        }
        log.Warn($"Redémarrage dans le BIOS refusé par Windows (code {code?.ToString() ?? "aucun"})");
        Dialogs.Info(BiosRestart.UnsupportedText);
    }
}
