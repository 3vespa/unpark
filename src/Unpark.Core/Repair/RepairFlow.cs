using System.Diagnostics;
using System.Text;
using Unpark.Core.Logging;

namespace Unpark.Core.Repair;

/// <summary>
/// Lance une commande de Windows sans fenêtre et transmet sa sortie brute au fil de l'eau. Si <c>onOutput</c> renvoie un texte, il est
/// écrit une fois sur l'entrée standard (réponse à la question O/N de chkdsk /f). Aucune annulation : on ne coupe pas une réparation.
/// </summary>
public interface IConsoleRunner
{
    /// <param name="answersQuestion">L'entrée standard reste ouverte pour une réponse ; sinon elle est fermée tout de suite.</param>
    Task<int> RunAsync(string program, string arguments, Func<byte[], string?> onOutput, bool answersQuestion);
}

public enum RepairStepKind { CheckHealth, RestoreHealth, Sfc, ChkdskScan, ChkdskSchedule }

/// <summary>Une commande de Windows : programme de System32 et arguments, toujours les mêmes (rien d'autre n'est lancé).</summary>
public sealed record RepairCommand(string Program, string Arguments)
{
    public override string ToString() => $"{Path.GetFileNameWithoutExtension(Program)} {Arguments}";
}

/// <summary>Les seules commandes de « Réparer Windows » (un test le vérifie).</summary>
public static class RepairCommands
{
    public static readonly IReadOnlyList<string> Programs = ["dism.exe", "sfc.exe", "chkdsk.exe"];

    public static RepairCommand For(RepairStepKind kind, string drive) => kind switch
    {
        RepairStepKind.CheckHealth => new("dism.exe", "/Online /Cleanup-Image /CheckHealth /English"),
        RepairStepKind.RestoreHealth => new("dism.exe", "/Online /Cleanup-Image /RestoreHealth /English"),
        RepairStepKind.Sfc => new("sfc.exe", "/scannow"),
        RepairStepKind.ChkdskScan => new("chkdsk.exe", $"{drive} /scan"),
        RepairStepKind.ChkdskSchedule => new("chkdsk.exe", $"{drive} /f"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Lettre du disque de Windows (« C: ») ; toute autre forme est refusée.</summary>
    public static string SafeDrive(string? systemDrive) =>
        systemDrive is { Length: 2 } d && char.IsAsciiLetter(d[0]) && d[1] == ':' ? char.ToUpperInvariant(d[0]) + ":" : "C:";
}

/// <summary>Une étape affichée : état, résultat, sortie de la commande et temps.</summary>
public sealed class RepairStep(RepairStepKind kind, int number, string title)
{
    public RepairStepKind Kind { get; } = kind;
    public int Number { get; } = number;
    public string Title { get; } = title;
    public RepairOutcome Outcome { get; internal set; } = RepairOutcome.Waiting;
    public int? ExitCode { get; internal set; }
    public TimeSpan Duration { get; internal set; }
    public string Text { get; internal set; } = "";
    public string? Command { get; internal set; }
    public double? Percent { get; internal set; }
    /// <summary>Résumé en langage simple (« Rien trouvé »…).</summary>
    public string Summary => RepairTexts.Summary(this);
    /// <summary>Quoi faire ensuite, ou null.</summary>
    public string? Advice => RepairTexts.Advice(this);
}

/// <summary>Ce qui se passe, pour l'interface (appelé hors du fil de l'interface).</summary>
public interface IRepairListener
{
    void StepStarted(RepairStep step);
    void Output(RepairStep step, IReadOnlyList<string> lines);
    void StepFinished(RepairStep step);
}

/// <summary>
/// « Réparer Windows » (v1.7.1) : DISM /CheckHealth, DISM /RestoreHealth seulement si l'image est réparable, sfc /scannow, puis
/// chkdsk /scan (lecture en ligne, sans redémarrage). Les commandes ne sont jamais coupées ; un arrêt demandé prend effet entre deux
/// étapes. Réparation du disque (chkdsk /f au prochain redémarrage) seulement sur demande, après confirmation.
/// </summary>
public sealed class RepairFlow(IConsoleRunner runner, IActionLog log, int oemCodePage, string? systemDrive)
{
    public string Drive { get; } = RepairCommands.SafeDrive(systemDrive);

    public IReadOnlyList<RepairStep> Steps { get; } =
    [
        new(RepairStepKind.CheckHealth, 1, "Vérification rapide"),
        new(RepairStepKind.RestoreHealth, 2, "Réparation de l'image"),
        new(RepairStepKind.Sfc, 3, "Fichiers système"),
        new(RepairStepKind.ChkdskScan, 4, "Disque"),
    ];

    private volatile bool _stop;
    /// <summary>« Arrêter après cette étape » : l'étape en cours va jusqu'au bout, les suivantes ne sont pas lancées.</summary>
    public void StopAfterStep() => _stop = true;
    public bool StopRequested => _stop;

    private RepairStep Step(RepairStepKind kind) => Steps.First(s => s.Kind == kind);

    public async Task RunAsync(IRepairListener listener)
    {
        _stop = false;
        log.Info($"[Réparer Windows] début (disque {Drive})");
        var check = await RunStepAsync(Step(RepairStepKind.CheckHealth), listener, RepairOutput.CheckHealth);

        var restore = Step(RepairStepKind.RestoreHealth);
        if (check.Outcome == RepairOutcome.NeedsRepair && !Stopping(listener))
            await RunStepAsync(restore, listener, RepairOutput.RestoreHealth);
        else if (check.Outcome != RepairOutcome.NeedsRepair) Finish(restore, RepairOutcome.Skipped, listener);

        if (!Stopping(listener)) await RunStepAsync(Step(RepairStepKind.Sfc), listener, RepairOutput.Sfc);
        if (!Stopping(listener)) await RunStepAsync(Step(RepairStepKind.ChkdskScan), listener, RepairOutput.ChkdskScan);
        log.Info("[Réparer Windows] fin : " + string.Join(" ; ", Steps.Select(s => $"{s.Title} = {s.Summary}")));
    }

    /// <summary>sfc n'a pas pu tout réparer alors que l'image n'a pas été réparée : proposer RestoreHealth puis sfc à nouveau.</summary>
    public bool CanRestoreThenSfc =>
        Step(RepairStepKind.Sfc).Outcome == RepairOutcome.Failed && Step(RepairStepKind.RestoreHealth).Outcome is RepairOutcome.Skipped or RepairOutcome.Stopped;

    public async Task RunRestoreThenSfcAsync(IRepairListener listener)
    {
        _stop = false;
        log.Info("[Réparer Windows] réparation de l'image puis nouvelle vérification des fichiers, à la demande");
        var restore = await RunStepAsync(Step(RepairStepKind.RestoreHealth), listener, RepairOutput.RestoreHealth);
        if (restore.Outcome is RepairOutcome.Repaired or RepairOutcome.Unknown && !Stopping(listener))
            await RunStepAsync(Step(RepairStepKind.Sfc), listener, RepairOutput.Sfc);
    }

    /// <summary>chkdsk a trouvé des erreurs : « Réparer au prochain redémarrage » est proposé (jamais automatique).</summary>
    public bool CanScheduleDiskRepair => Step(RepairStepKind.ChkdskScan).Outcome == RepairOutcome.NeedsRepair;

    /// <summary>
    /// chkdsk /f sur le disque de Windows : il est utilisé, chkdsk demande s'il faut le vérifier au prochain redémarrage. La réponse
    /// « oui » est lue dans la question (lettre de la langue de Windows). Rien ne redémarre maintenant.
    /// </summary>
    public async Task<bool> ScheduleDiskRepairAsync(IRepairListener listener)
    {
        var step = new RepairStep(RepairStepKind.ChkdskSchedule, 5, "Réparation du disque au redémarrage");
        var answered = false;
        await RunStepAsync(step, listener, (text, code) => RepairOutput.Scheduled(text) ? RepairOutcome.Repaired : RepairOutcome.Failed, text =>
        {
            if (answered || RepairOutput.ScheduleAnswer(text) is not { } yes) return null;
            answered = true;
            log.Info($"[Réparer Windows] chkdsk demande la vérification au redémarrage : réponse « {yes} »");
            return yes + "\r\n";
        });
        LastSchedule = step;
        return step.Outcome == RepairOutcome.Repaired;
    }

    /// <summary>Dernière demande de réparation du disque (pour le journal copié).</summary>
    public RepairStep? LastSchedule { get; private set; }

    private bool Stopping(IRepairListener listener)
    {
        if (!_stop) return false;
        foreach (var s in Steps.Where(s => s.Outcome == RepairOutcome.Waiting)) Finish(s, RepairOutcome.Stopped, listener);
        return true;
    }

    private void Finish(RepairStep step, RepairOutcome outcome, IRepairListener listener)
    {
        step.Outcome = outcome;
        listener.StepFinished(step);
    }

    private async Task<RepairStep> RunStepAsync(RepairStep step, IRepairListener listener, Func<string, int, RepairOutcome> read, Func<string, string?>? respond = null)
    {
        var command = RepairCommands.For(step.Kind, Drive);
        step.Command = command.ToString();
        step.Outcome = RepairOutcome.Running;
        step.Text = "";
        step.Percent = null;
        step.ExitCode = null;
        listener.StepStarted(step);
        log.Info($"[Réparer Windows] étape {step.Number} ({step.Title}) : {command}");

        var bytes = new MemoryStream();
        var clock = Stopwatch.StartNew();
        TimeSpan? lastShown = null;
        string Decode() => ConsoleText.Decode(bytes.GetBuffer().AsSpan(0, (int)bytes.Length), oemCodePage);
        try
        {
            var code = await runner.RunAsync(command.Program, command.Arguments, chunk =>
            {
                string text;
                lock (bytes)
                {
                    bytes.Write(chunk);
                    text = Decode();
                }
                step.Percent = ConsoleText.LastPercent(text) ?? step.Percent;
                if (lastShown is null || clock.Elapsed - lastShown.Value > TimeSpan.FromMilliseconds(150))
                {
                    lastShown = clock.Elapsed;
                    listener.Output(step, ConsoleText.Lines(text));
                }
                return respond?.Invoke(text);
            }, respond is not null);
            string final;
            lock (bytes) final = Decode();
            step.Text = final;
            step.ExitCode = code;
            step.Outcome = read(final, code);
            if (step.Outcome is RepairOutcome.NothingFound or RepairOutcome.Repaired) step.Percent = 100;
            listener.Output(step, ConsoleText.Lines(final));
        }
        catch (Exception e) when (RepairBlock.IsChkdsk(step.Kind) && RepairBlock.IsAccessDenied(e))
        {
            step.Text += (step.Text.Length > 0 ? "\n" : "") + $"Windows refuse de lancer {command} sur ce PC (accès refusé) : étape ignorée. {e.Message}";
            step.Outcome = RepairOutcome.Blocked;
            log.Warn($"[Réparer Windows] {command} : bloqué par Windows sur ce PC, étape ignorée ({e.Message})");
        }
        catch (Exception e)
        {
            step.Text += (step.Text.Length > 0 ? "\n" : "") + $"Impossible de lancer {command} : {e.Message}";
            step.Outcome = RepairOutcome.Failed;
            log.Error($"[Réparer Windows] {command} : lancement impossible", e);
        }
        step.Duration = clock.Elapsed;
        var lines = ConsoleText.Lines(step.Text);
        log.Info($"[Réparer Windows] {command} → code {step.ExitCode?.ToString() ?? "?"} en {RepairTexts.Duration(step.Duration)} : {step.Summary}\n" +
                 string.Join("\n", lines.TakeLast(40)));
        listener.StepFinished(step);
        return step;
    }

    /// <summary>Journal complet pour « Copier le journal » : commandes, sorties, codes de sortie, durées et résumé.</summary>
    public string LogText()
    {
        var sb = new StringBuilder($"Unpark {AppInfo.Version} · Réparer Windows · {DateTime.Now:dd/MM/yyyy HH:mm}\n");
        foreach (var s in Steps.Append(LastSchedule).OfType<RepairStep>())
        {
            sb.Append($"\n=== {s.Number}. {s.Title} : {s.Summary}");
            if (s.Command is not null) sb.Append($"\n> {s.Command}   (code {s.ExitCode?.ToString() ?? "?"}, {RepairTexts.Duration(s.Duration)})");
            if (s.Advice is { } a) sb.Append($"\n{a}");
            var lines = ConsoleText.Lines(s.Text);
            if (lines.Count > 0) sb.Append('\n').Append(string.Join("\n", lines));
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>Résumés et conseils en langage simple.</summary>
/// <summary>Lancement refusé par Windows (« Accès refusé », code 5), pour chkdsk seulement.</summary>
internal static class RepairBlock
{
    public static bool IsChkdsk(RepairStepKind kind) => kind is RepairStepKind.ChkdskScan or RepairStepKind.ChkdskSchedule;

    public static bool IsAccessDenied(Exception e)
    {
        for (Exception? x = e; x is not null; x = x.InnerException)
            if (x is System.ComponentModel.Win32Exception { NativeErrorCode: 5 } || x is UnauthorizedAccessException) return true;
        return false;
    }
}

public static class RepairTexts
{
    public const string Reinstall =
        "réinstalle Windows en gardant tes fichiers (Windows 11 : Paramètres → Système → Récupération → « Résoudre les problèmes à l'aide de Windows Update »).";

    public const string Warning =
        "Durée : 5 à 30 minutes, et jusqu'à 20 minutes de plus si Windows doit réparer ses fichiers (il les télécharge alors depuis Windows Update, " +
        "il faut Internet). N'éteins pas le PC pendant la réparation. Tu peux continuer à l'utiliser, mais pas jouer. " +
        "Une étape lancée va jusqu'au bout : tu peux seulement masquer la fenêtre, ou arrêter après l'étape en cours.";

    public const string GameOpen = "Ferme ton jeu avant de lancer la réparation : elle charge le processeur et le disque pendant plusieurs minutes.";

    public static string Summary(RepairStep s) => s.Outcome switch
    {
        RepairOutcome.Waiting => "En attente",
        RepairOutcome.Running => "En cours…",
        RepairOutcome.NothingFound => "Rien trouvé",
        RepairOutcome.Repaired when s.Kind == RepairStepKind.ChkdskSchedule => "Réparation programmée au prochain redémarrage",
        RepairOutcome.Repaired => "Problèmes réparés",
        RepairOutcome.NeedsRepair when s.Kind == RepairStepKind.ChkdskScan => "Erreurs trouvées",
        RepairOutcome.NeedsRepair => "Problèmes trouvés : réparation à l'étape suivante",
        RepairOutcome.PendingRestart => "Une réparation attend un redémarrage",
        RepairOutcome.Skipped => "Pas nécessaire",
        RepairOutcome.Blocked => "Ignorée : Windows bloque chkdsk sur ce PC",
        RepairOutcome.Stopped => "Pas lancée (arrêt demandé)",
        RepairOutcome.Unknown => "Résultat illisible",
        _ when s.Kind == RepairStepKind.ChkdskSchedule => "Réparation non programmée",
        _ when s.Kind is RepairStepKind.CheckHealth or RepairStepKind.ChkdskScan => "Vérification impossible",
        _ => "Impossible de réparer",
    };

    public static string? Advice(RepairStep s) => (s.Kind, s.Outcome) switch
    {
        (RepairStepKind.Sfc, RepairOutcome.Repaired) or (RepairStepKind.RestoreHealth, RepairOutcome.Repaired) => "Redémarre le PC pour finir la réparation.",
        (_, RepairOutcome.PendingRestart) => "Redémarre le PC, puis relance Réparer Windows.",
        (_, RepairOutcome.Unknown) => "Copie le journal et envoie-le sur le Discord : quelqu'un t'aidera à le lire.",
        (RepairStepKind.CheckHealth, RepairOutcome.Failed) =>
            "Windows ne peut pas réparer son image ici. Redémarre, puis relance. Si ça échoue encore : " + Reinstall,
        (RepairStepKind.RestoreHealth, RepairOutcome.Failed) =>
            "Vérifie ta connexion Internet, redémarre, puis relance. Si ça échoue encore : " + Reinstall,
        (RepairStepKind.Sfc, RepairOutcome.Failed) => "Redémarre, puis relance Réparer Windows. Si ça échoue encore : " + Reinstall,
        (RepairStepKind.ChkdskScan, RepairOutcome.NeedsRepair) =>
            "Windows peut les réparer au prochain redémarrage (quelques minutes, écran noir avec un pourcentage, ne pas éteindre le PC).",
        (_, RepairOutcome.Blocked) =>
            "Windows refuse de lancer chkdsk sur ce PC, même à la main (souvent à cause du pilote d'un autre logiciel). Les autres étapes ne " +
            "sont pas touchées. Pour remettre Windows en état sans chkdsk : " + Reinstall,
        (RepairStepKind.ChkdskScan, RepairOutcome.Failed) when s.ExitCode is null =>
            "Windows a refusé de lancer chkdsk (le disque n'a pas été vérifié). Essaie toi-même : clic droit sur Démarrer → Terminal (administrateur), " +
            "tape « chkdsk C: /scan ». S'il refuse aussi, un autre outil l'a sans doute bloqué : copie le journal et envoie-le sur le Discord.",
        (RepairStepKind.ChkdskScan, RepairOutcome.Failed) =>
            "Le disque n'a pas pu être vérifié. Redémarre, puis relance. Si ça recommence, sauvegarde tes fichiers importants.",
        (RepairStepKind.ChkdskSchedule, RepairOutcome.Repaired) =>
            "Redémarre quand tu veux : Windows vérifiera et réparera le disque avant de s'ouvrir. Ne l'éteins pas pendant ce temps.",
        (RepairStepKind.ChkdskSchedule, RepairOutcome.Failed) => "Copie le journal et envoie-le sur le Discord.",
        _ => null,
    };

    public static string Duration(TimeSpan d) => d.TotalHours >= 1 ? d.ToString(@"h\:mm\:ss") : d.ToString(@"m\:ss");
}
