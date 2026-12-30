using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Repair;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Une étape affichée (numéro, titre, résultat, durée).</summary>
public sealed partial class RepairStepViewModel(RepairStep step) : ObservableObject
{
    public RepairStep Step { get; } = step;
    public string Title => $"{Step.Number}. {Step.Title}";
    [ObservableProperty] private string _summary = step.Summary;
    [ObservableProperty] private string? _advice;
    [ObservableProperty] private string _duration = "";
    [ObservableProperty] private RepairOutcome _outcome = step.Outcome;
    /// <summary>Symbole de l'état : ✔ rien trouvé ou réparé, ✖ échec, ! à vérifier, ▶ en cours, – sautée, · en attente.</summary>
    public string Mark => Outcome switch
    {
        RepairOutcome.NothingFound or RepairOutcome.Repaired => "✔",
        RepairOutcome.Failed => "✖",
        RepairOutcome.NeedsRepair or RepairOutcome.PendingRestart or RepairOutcome.Unknown => "!",
        RepairOutcome.Running => "▶",
        RepairOutcome.Skipped or RepairOutcome.Stopped or RepairOutcome.Blocked => "–",
        _ => "·",
    };
    partial void OnOutcomeChanged(RepairOutcome value) => OnPropertyChanged(nameof(Mark));

    public void Update()
    {
        Outcome = Step.Outcome;
        Summary = Step.Summary;
        Advice = Step.Outcome is RepairOutcome.Running or RepairOutcome.Waiting ? null : Step.Advice;
        Duration = Step.Duration > TimeSpan.Zero ? RepairTexts.Duration(Step.Duration) : "";
    }
}

/// <summary>
/// Outil « Réparer Windows » de Réglages manuels (v1.7.1) : DISM, sfc et chkdsk avec une console intégrée. Une étape lancée n'est jamais
/// coupée : « Masquer » cache la console (un bandeau reste en haut de l'appli) et « Arrêter après cette étape » ne lance pas les suivantes.
/// </summary>
public sealed partial class RepairViewModel : PageViewModel, IRepairListener
{
    private static AppServices S => AppServices.Current;
    private const int MaxConsoleLines = 400;

    /// <summary>Réparation en cours (fermeture d'Unpark et redémarrage pour une mise à jour refusés), ou null.</summary>
    public static RepairViewModel? Running { get; private set; }
    /// <summary>Changement d'état de la réparation en cours (bandeau de la fenêtre principale).</summary>
    public static event Action? RunningChanged;
    public static void NotifyChanged() => RunningChanged?.Invoke();

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _clock = new();
    private RepairFlow? _flow;

    public RepairViewModel() : base("Réparer Windows", "\uE90F")
    {
        _timer.Tick += (_, _) => ElapsedText = Elapsed();
    }

    public string Warning => RepairTexts.Warning;
    public ObservableCollection<RepairStepViewModel> Steps { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowConsole), nameof(CanStart), nameof(CanStop))]
    private bool _isRunning;
    public bool IsIdle => !IsRunning;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    private bool _hasRun;
    public bool CanStart => !IsRunning;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConsole))]
    private bool _consoleHidden;
    public bool ShowConsole => HasRun && !ConsoleHidden;
    [ObservableProperty] private string _consoleText = "";
    [ObservableProperty] private string _stepText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PercentText))]
    private double _percent;
    [ObservableProperty] private bool _hasPercent;
    public string PercentText => HasPercent ? $"{Percent.ToString("0", CultureInfo.CurrentCulture)} %" : "";
    [ObservableProperty] private string _elapsedText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStop))]
    private bool _stopRequested;
    public bool CanStop => IsRunning && !StopRequested;
    [ObservableProperty] private bool _canScheduleDiskRepair;
    [ObservableProperty] private bool _canRestoreThenSfc;
    [ObservableProperty] private string? _resultText;

    /// <summary>Texte du bandeau de la fenêtre principale (« Réparation de Windows en cours… »).</summary>
    public string BannerText => $"Réparation de Windows en cours — {StepText}{(HasPercent ? $", {PercentText}" : "")}. N'éteins pas le PC.";

    private string Elapsed() => RepairTexts.Duration(_clock.Elapsed);

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsRunning) return;
        var games = await S.RunBusyAsync("Vérification qu'aucun jeu n'est ouvert…", () =>
            RunningGames.Match(Process.GetProcesses().Select(p => p.ProcessName), RunningGames.ScanLibraries(S.Registry, TimeSpan.FromSeconds(3))));
        if (games.Count > 0)
        {
            S.Log.Info("Réparer Windows : refusé, jeu ouvert : " + string.Join(", ", games));
            Dialogs.Info($"{RepairTexts.GameOpen}\n\nJeu ouvert : {string.Join(", ", games)}.");
            return;
        }
        if (!Dialogs.Confirm(RepairTexts.Warning + "\n\nLancer la réparation ?")) return;
        _flow = new RepairFlow(new ConsoleProcessRunner(), S.Log, CultureInfo.CurrentCulture.TextInfo.OEMCodePage, Environment.GetEnvironmentVariable("SystemDrive"));
        Steps.Clear();
        foreach (var step in _flow.Steps) Steps.Add(new RepairStepViewModel(step));
        await RunAsync(() => _flow.RunAsync(this));
    }

    private async Task RunAsync(Func<Task> work)
    {
        HasRun = true;
        ConsoleHidden = false;
        StopRequested = false;
        ResultText = null;
        CanScheduleDiskRepair = CanRestoreThenSfc = false;
        IsRunning = true;
        Running = this;
        _clock.Restart();
        ElapsedText = Elapsed();
        _timer.Start();
        RunningChanged?.Invoke();
        try
        {
            await Task.Run(work);
        }
        catch (Exception e)
        {
            S.Log.Error("Réparer Windows : erreur inattendue", e);
            Dialogs.Error("La réparation s'est arrêtée sur une erreur inattendue. Copie le journal pour le support.");
        }
        finally
        {
            _timer.Stop();
            _clock.Stop();
            ElapsedText = Elapsed();
            IsRunning = false;
            Running = null;
            ConsoleHidden = false;
            StepText = "Terminé";
            CanScheduleDiskRepair = _flow?.CanScheduleDiskRepair ?? false;
            CanRestoreThenSfc = _flow?.CanRestoreThenSfc ?? false;
            ResultText = Summary();
            RunningChanged?.Invoke();
        }
    }

    private string Summary()
    {
        var steps = _flow?.Steps ?? [];
        if (steps.All(s => s.Outcome is RepairOutcome.NothingFound or RepairOutcome.Skipped))
            return "Tout va bien : Windows n'a trouvé aucun problème.";
        if (steps.All(s => s.Outcome is RepairOutcome.NothingFound or RepairOutcome.Skipped or RepairOutcome.Blocked))
            return "Windows n'a trouvé aucun problème. Le disque n'a pas été vérifié : Windows bloque chkdsk sur ce PC.";
        if (steps.Any(s => s.Outcome is RepairOutcome.Failed or RepairOutcome.NeedsRepair or RepairOutcome.Unknown or RepairOutcome.PendingRestart))
            return "Voir ce qu'il reste à faire sous chaque étape.";
        return steps.Any(s => s.Outcome == RepairOutcome.Stopped) ? "Arrêté avant la fin." : "Réparation terminée : redémarre le PC.";
    }

    [RelayCommand]
    private void Hide()
    {
        ConsoleHidden = true;
        RunningChanged?.Invoke();
    }

    [RelayCommand]
    private void Show()
    {
        ConsoleHidden = false;
        RunningChanged?.Invoke();
    }

    [RelayCommand]
    private void StopAfterStep()
    {
        if (_flow is null || !IsRunning || StopRequested) return;
        _flow.StopAfterStep();
        StopRequested = true;
        S.Log.Info("Réparer Windows : arrêt demandé après l'étape en cours");
    }

    [RelayCommand]
    private void CopyLog()
    {
        if (_flow is null) return;
        try
        {
            Clipboard.SetText(_flow.LogText());
            Toasts.Show("Journal copié");
        }
        catch (Exception e)
        {
            S.Log.Error("Réparer Windows : copie du journal impossible", e);
            Dialogs.Error("Impossible de copier le journal (presse-papiers occupé). Réessaie.");
        }
    }

    [RelayCommand]
    private async Task RestoreThenSfcAsync()
    {
        if (_flow is null || IsRunning || !_flow.CanRestoreThenSfc) return;
        if (!Dialogs.Confirm("Réparer l'image de Windows (DISM /RestoreHealth, 10 à 20 minutes, avec Internet), puis vérifier de nouveau les fichiers système (sfc) ?\n\n" +
                             "N'éteins pas le PC pendant la réparation.")) return;
        await RunAsync(() => _flow.RunRestoreThenSfcAsync(this));
    }

    [RelayCommand]
    private async Task ScheduleDiskRepairAsync()
    {
        if (_flow is null || IsRunning || !_flow.CanScheduleDiskRepair) return;
        if (!Dialogs.Confirm($"Réparer le disque {_flow.Drive} au prochain redémarrage (chkdsk {_flow.Drive} /f) ?\n\n" +
                             "Rien ne redémarre maintenant. Au prochain démarrage, Windows vérifie et répare le disque avant de s'ouvrir : quelques minutes, " +
                             "écran noir avec un pourcentage. N'éteins pas le PC pendant ce temps.")) return;
        var ok = false;
        await RunAsync(async () => ok = await _flow.ScheduleDiskRepairAsync(this));
        CanScheduleDiskRepair = !ok;
        if (ok) Dialogs.Info("C'est programmé : Windows réparera le disque au prochain redémarrage. Redémarre quand tu veux.");
        else Dialogs.Error("La réparation du disque n'a pas pu être programmée. Copie le journal pour le support.");
    }

    // ---------- IRepairListener (appelé hors du fil de l'interface) ----------

    private static void Ui(Action action) => Application.Current.Dispatcher.BeginInvoke(action);

    public void StepStarted(RepairStep step) => Ui(() =>
    {
        var vm = Find(step);
        vm.Update();
        var total = _flow?.Steps.Count ?? 4;
        StepText = step.Number <= total ? $"Étape {step.Number} sur {total} · {step.Title} ({step.Command?.Split(' ')[0]})" : step.Title;
        HasPercent = false;
        Percent = 0;
        AppendConsole($"> {step.Command}", newBlock: true);
        RunningChanged?.Invoke();
    });

    private List<string> _shown = [];
    private int _blockStart;

    public void Output(RepairStep step, IReadOnlyList<string> lines) => Ui(() =>
    {
        // Lignes de l'étape en cours : remplacées en entier (les pourcentages réécrivent la même ligne).
        _shown = [.. _shown.Take(_blockStart), .. lines];
        if (_shown.Count > MaxConsoleLines)
        {
            var cut = _shown.Count - MaxConsoleLines;
            _shown.RemoveRange(0, cut);
            _blockStart = Math.Max(0, _blockStart - cut);
        }
        ConsoleText = string.Join("\n", _shown);
        if (step.Percent is { } p)
        {
            Percent = p;
            HasPercent = true;
        }
        RunningChanged?.Invoke();
    });

    public void StepFinished(RepairStep step) => Ui(() =>
    {
        Find(step).Update();
        RunningChanged?.Invoke();
    });

    private void AppendConsole(string line, bool newBlock)
    {
        if (newBlock && _shown.Count > 0) _shown.Add("");
        _shown.Add(line);
        _blockStart = _shown.Count;
        ConsoleText = string.Join("\n", _shown);
    }

    private RepairStepViewModel Find(RepairStep step)
    {
        var vm = Steps.FirstOrDefault(s => s.Step == step);
        if (vm is null)
        {
            vm = new RepairStepViewModel(step); // réparation du disque au redémarrage : ligne ajoutée à la fin
            Steps.Add(vm);
        }
        return vm;
    }
}
