using System.Diagnostics;
using System.IO;
using System.Text;
using Unpark.Core.Repair;

namespace Unpark.Services;

/// <summary>
/// Lance dism.exe, sfc.exe ou chkdsk.exe (System32 seulement, jamais par le PATH) sans fenêtre, et lit leur sortie brute au fil de
/// l'eau : le décodage (UTF-16 de sfc, page OEM de chkdsk) est fait par <see cref="ConsoleText"/>. Rien d'autre ne peut être lancé.
/// </summary>
public sealed class ConsoleProcessRunner : IConsoleRunner
{
    public async Task<int> RunAsync(string program, string arguments, Func<byte[], string?> onOutput, bool answersQuestion)
    {
        if (!RepairCommands.Programs.Contains(program, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Commande refusée : {program}");
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardInputEncoding = Encoding.ASCII,
            WorkingDirectory = Environment.SystemDirectory,
        };
        using var process = Start(psi, program);
        if (!answersQuestion) process.StandardInput.Close();
        var gate = new object();
        var answered = false;

        async Task Pump(Stream stream)
        {
            var buffer = new byte[4096];
            int n;
            while ((n = await stream.ReadAsync(buffer)) > 0)
            {
                string? reply;
                lock (gate) reply = onOutput(buffer[..n]);
                if (reply is null || answered || !answersQuestion) continue;
                answered = true;
                try
                {
                    await process.StandardInput.WriteAsync(reply);
                    await process.StandardInput.FlushAsync();
                    process.StandardInput.Close();
                }
                catch (IOException) { } // la commande s'est déjà arrêtée
            }
        }

        await Task.WhenAll(Pump(process.StandardOutput.BaseStream), Pump(process.StandardError.BaseStream));
        await process.WaitForExitAsync();
        if (answersQuestion && !answered)
        {
            try { process.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
        }
        return process.ExitCode;
    }

    /// <summary>
    /// v1.8.0 : Windows a refusé de lancer chkdsk.exe (« Accès refusé ») alors que dism et sfc démarraient. On réessaie une fois après
    /// 2 s (fichier encore verrouillé juste après sfc), puis on note dans le journal ce qui peut bloquer ce programme précis, en lecture
    /// seule : code d'erreur, entrée « Image File Execution Options » (débogueur ou protections forcées par un autre outil) et droits du fichier.
    /// </summary>
    private static Process Start(ProcessStartInfo psi, string program)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return Process.Start(psi) ?? throw new InvalidOperationException($"{program} n'a pas démarré");
            }
            catch (System.ComponentModel.Win32Exception e) when (attempt == 1)
            {
                AppServices.Current?.Log.Info($"[Réparer Windows] {program} : lancement refusé (code {e.NativeErrorCode}), nouvel essai dans 2 s");
                Thread.Sleep(2000);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                throw new InvalidOperationException(
                    $"Windows refuse de lancer {program} (code {e.NativeErrorCode} : {e.Message}). {StartBlockers(psi.FileName, program)}", e);
            }
        }
    }

    /// <summary>Ce qui peut empêcher Windows de lancer ce programme (lecture seule, rien n'est changé).</summary>
    public static string StartBlockers(string path, string program)
    {
        var notes = new List<string>();
        try
        {
            notes.Add(File.Exists(path) ? $"fichier présent ({new FileInfo(path).Length} octets)" : "fichier absent");
            using var ifeo = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\{program}");
            if (ifeo is null) notes.Add("aucune entrée Image File Execution Options");
            else
            {
                var values = ifeo.GetValueNames().Select(n => $"{n}={ifeo.GetValue(n)}").ToList();
                notes.Add("entrée Image File Execution Options : " + (values.Count > 0 ? string.Join(", ", values) : "vide")
                    + (ifeo.GetValue("Debugger") is not null ? " — un « Debugger » détourne ce programme (posé par un autre outil)" : ""));
            }
            var sddl = new FileInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access | System.Security.AccessControl.AccessControlSections.Owner);
            notes.Add($"droits du fichier : {sddl}");
        }
        catch (Exception e)
        {
            notes.Add($"relevé incomplet : {e.Message}");
        }
        return "Relevé : " + string.Join(" ; ", notes) + ".";
    }
}
