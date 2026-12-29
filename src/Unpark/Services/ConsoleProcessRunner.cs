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
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"{program} n'a pas démarré");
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
}
