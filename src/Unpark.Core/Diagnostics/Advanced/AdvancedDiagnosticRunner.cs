using Unpark.Core.Logging;

namespace Unpark.Core.Diagnostics.Advanced;

/// <summary>
/// Déroulement du diagnostic avancé : diagnostic rapide, puis (étapes suivantes) tests sous charge, puis erreurs WHEA depuis le début.
/// Une surveillance vérifie les sécurités toutes les <c>checkInterval</c> (portable débranché, jeu lancé ; plus tard température de la carte
/// graphique) et arrête tout dès qu'une sécurité se déclenche. « Arrêter » coupe aussi tout, à tout moment.
/// Un test arrêté donne quand même un résultat (partiel) avec la raison, gardé dans l'historique.
/// Tout ce qui touche Windows est passé en paramètre : ce déroulement est testé sous Linux.
/// </summary>
/// <param name="quick">Diagnostic rapide (WindowsDiagnostics.RunAsync).</param>
/// <param name="wheaSince">Nombre d'erreurs WHEA depuis une heure UTC, null si le journal est illisible.</param>
/// <param name="safetyChecks">Sécurités : chacune renvoie la raison d'arrêter, ou null si tout va bien.</param>
/// <param name="stages">Tests sous charge, dans l'ordre (processeur, RAM…). Un test qui échoue n'arrête pas les suivants.</param>
/// <param name="stageChanged">Prévenu au début de chaque test sous charge, puis avec null à la fin (même arrêté) : l'interface s'adapte
/// (rendu logiciel pendant la charge graphique).</param>
public sealed class AdvancedDiagnosticRunner(
    Func<IProgress<string>, CancellationToken, Task<DiagnosticData>> quick,
    Func<DateTime, int?> wheaSince,
    IReadOnlyList<Func<string?>> safetyChecks,
    IActionLog log,
    Func<DateTime>? utcNow = null,
    TimeSpan? checkInterval = null,
    IReadOnlyList<AdvancedStage>? stages = null,
    Action<AdvancedComponent?>? stageChanged = null)
{
    private readonly Func<DateTime> _utcNow = utcNow ?? (() => DateTime.UtcNow);
    private readonly TimeSpan _interval = checkInterval ?? TimeSpan.FromSeconds(2);

    private void Notify(AdvancedComponent? component)
    {
        try { stageChanged?.Invoke(component); }
        catch (Exception e) { log.Warn($"Diagnostic avancé : interface non adaptée ({e.Message})"); }
    }

    /// <param name="cpu">Modèle du processeur (gardé dans l'historique).</param>
    /// <param name="userStop">Annulé par le bouton « Arrêter ».</param>
    public async Task<AdvancedOutcome> RunAsync(string cpu, IProgress<string> progress, CancellationToken userStop)
    {
        var started = _utcNow();
        log.Info("Diagnostic avancé : début");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(userStop);
        string? safetyReason = null;
        // Toutes les sécurités ; à la première qui se déclenche, tout s'arrête. Une sécurité illisible est ignorée (journalisée).
        bool Tripped()
        {
            foreach (var check in safetyChecks)
            {
                string? reason;
                try { reason = check(); }
                catch (Exception e)
                {
                    log.Warn($"Diagnostic avancé : sécurité illisible ({e.Message})");
                    continue;
                }
                if (reason is null) continue;
                Interlocked.CompareExchange(ref safetyReason, reason, null);
                stop.Cancel();
                return true;
            }
            return false;
        }

        // Première vérification avant de commencer (portable débranché ou jeu lancé pendant le message de confirmation), puis en continu.
        Tripped();
        using var monitorEnd = new CancellationTokenSource();
        var monitor = Task.Run(async () =>
        {
            while (!monitorEnd.IsCancellationRequested && !stop.IsCancellationRequested)
            {
                try { await Task.Delay(_interval, monitorEnd.Token); }
                catch (OperationCanceledException) { return; }
                if (Tripped()) return;
            }
        });

        DiagnosticData? quickData = null;
        string? stopReason = null;
        var plan = stages ?? [];
        var measured = new Dictionary<AdvancedComponent, ComponentResult>();
        var total = plan.Count + 2;
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            progress.Report($"Diagnostic avancé — 1/{total} : diagnostic rapide (environ 40 secondes)…");
            // WaitAsync : « Arrêter » rend la main tout de suite, même si une lecture de Windows en cours finit en arrière-plan (sans effet).
            quickData = await quick(progress, stop.Token).WaitAsync(stop.Token);

            for (var i = 0; i < plan.Count; i++)
            {
                stop.Token.ThrowIfCancellationRequested();
                var stage = plan[i];
                var n = i + 2; // copie : le texte d'avancement est affiché plus tard, quand i a déjà changé
                var step = new Progress<string>(t => progress.Report($"Diagnostic avancé — {n}/{total} : {t}"));
                progress.Report($"Diagnostic avancé — {n}/{total} : {stage.Label}…");
                ComponentResult result;
                Notify(stage.Component);
                try
                {
                    var data = quickData;
                    result = await Task.Run(() => stage.Run(data, step, stop.Token)).WaitAsync(stop.Token);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.Error($"Diagnostic avancé : test « {stage.Label} » impossible", e);
                    result = AdvancedRules.Failed(stage.Component, e.Message);
                }
                finally
                {
                    Notify(null);
                }
                // Une mesure interrompue par « Arrêter » ou une sécurité est incomplète : elle n'est pas gardée.
                stop.Token.ThrowIfCancellationRequested();
                measured[stage.Component] = result;
                log.Info($"Diagnostic avancé : {AdvancedRules.Title(stage.Component)} : {result.Status}, {result.Value}");
            }

            stop.Token.ThrowIfCancellationRequested();
            progress.Report($"Diagnostic avancé — {total}/{total} : lecture des erreurs matérielles pendant le test…");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            stopReason = Volatile.Read(ref safetyReason) ?? AdvancedRules.StoppedByUser;
            log.Info($"Diagnostic avancé : {stopReason}");
        }
        finally
        {
            monitorEnd.Cancel();
            await monitor;
        }

        int? whea;
        try { whea = wheaSince(started); }
        catch (Exception e)
        {
            log.Warn($"Diagnostic avancé : journal WHEA illisible ({e.Message})");
            whea = null;
        }
        var ended = _utcNow();
        var gpu = quickData?.Gpus is { Count: > 0 } gpus ? string.Join(" + ", gpus.Select(g => g.Name)) : "";
        var run = new AdvancedRun(started, ended, stopReason is null, stopReason, cpu, gpu, AdvancedRules.Results(measured, plan.Select(x => x.Component).ToList(), whea, ended - started,
            DiagnosticAnalyzer.Xmp(quickData?.Ram?.Modules, quickData?.Board)));
        log.Info($"Diagnostic avancé : {(run.Completed ? "terminé" : "arrêté")}, WHEA pendant le test : {whea?.ToString() ?? "illisible"}");
        // Diagnostic rapide terminé (même si un test sous charge a été arrêté ensuite) : il est complet, il est affiché.
        return new AdvancedOutcome(quickData, run);
    }
}
