using System.Runtime.CompilerServices;
using System.Text;
using Unpark.Core.Diagnostics;
using Unpark.Core.Repair;
using Xunit;

namespace Unpark.Tests;

/// <summary>v1.7.1 : outil « Réparer Windows » (DISM, sfc, chkdsk) : décodage de la console, lecture des résultats, déroulé, garde-fous.</summary>
public sealed class V171RepairTests
{
    static V171RepairTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    private static readonly Encoding Oem850 = OemEncoding();

    private static Encoding OemEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(850);
    }
    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    private const string SfcFrOk = "Début de l’analyse du système. Ce processus va prendre du temps.\r\n\r\nVérification 100 % terminée.\r\n\r\n" +
                                   "La protection des ressources Windows n’a trouvé aucune violation d’intégrité.\r\n";

    // ---------- Encodage ----------

    [Fact]
    public void Sfc_en_UTF16_sans_BOM_garde_ses_accents()
    {
        var bytes = Encoding.Unicode.GetBytes(SfcFrOk);
        Assert.True(ConsoleText.LooksUtf16(bytes));
        var text = ConsoleText.Decode(bytes, 850);
        Assert.Contains("Vérification 100 % terminée.", text);
        Assert.Contains("n’a trouvé aucune violation d’intégrité", text);
        Assert.Equal(SfcFrOk, ConsoleText.Decode([0xFF, 0xFE, .. bytes], 850)); // avec BOM aussi
        Assert.Contains("Vérification", ConsoleText.Decode(bytes.AsSpan(0, bytes.Length - 1), 850)); // morceau coupé au milieu d'un caractère
    }

    [Fact]
    public void Chkdsk_et_DISM_en_page_OEM_et_UTF8()
    {
        const string chkdsk = "Étape 1 : examen de la structure du système de fichiers de base…\r\n  Progression : 52 % effectué.";
        var oem = Oem850.GetBytes(chkdsk.Replace('…', '.'));
        Assert.False(ConsoleText.LooksUtf16(oem));
        Assert.StartsWith("Étape 1 : examen de la structure du système", ConsoleText.Decode(oem, 850));
        Assert.Equal("Réparé", ConsoleText.Decode(Encoding.UTF8.GetBytes("Réparé"), 850));
        Assert.Equal("Deployment Image Servicing", ConsoleText.Decode(Encoding.ASCII.GetBytes("Deployment Image Servicing"), 437));
    }

    [Fact]
    public void Lignes_reecrites_par_retour_chariot_et_pourcentage()
    {
        var lines = ConsoleText.Lines("Début de l'analyse.\r\n\r\nVérification 10 % terminée.\rVérification 52 % terminée.\r");
        Assert.Equal(["Début de l'analyse.", "", "Vérification 52 % terminée."], lines);
        Assert.Equal(52, ConsoleText.LastPercent("Vérification 10 % terminée.\rVérification 52 % terminée.\r"));
        Assert.Equal(45, ConsoleText.LastPercent("[=====================      45.0%                          ]"));
        Assert.Equal(7, ConsoleText.LastPercent("Verification 7% complete."));
        Assert.Null(ConsoleText.LastPercent("Deployment Image Servicing and Management tool"));
    }

    // ---------- Lecture des résultats ----------

    [Theory]
    [InlineData("No component store corruption detected.\r\nThe operation completed successfully.", 0, RepairOutcome.NothingFound)]
    [InlineData("The component store is repairable.\r\nThe operation completed successfully.", 0, RepairOutcome.NeedsRepair)]
    [InlineData("The component store cannot be repaired.", 0, RepairOutcome.Failed)]
    [InlineData("Error: 740\r\n\r\nElevated permissions are required to run DISM.", 740, RepairOutcome.Failed)]
    public void DISM_CheckHealth(string text, int code, RepairOutcome expected) => Assert.Equal(expected, RepairOutput.CheckHealth(text, code));

    [Fact]
    public void DISM_RestoreHealth()
    {
        Assert.Equal(RepairOutcome.Repaired, RepairOutput.RestoreHealth("[==========================100.0%==========================]\r\nThe restore operation completed successfully.\r\nThe operation completed successfully.", 0));
        const string fail = "Error: 0x800f081f\r\n\r\nThe source files could not be found.";
        Assert.Equal(RepairOutcome.Failed, RepairOutput.RestoreHealth(fail, unchecked((int)0x800f081f)));
        Assert.Equal("0x800f081f", RepairOutput.DismError(fail));
    }

    [Theory]
    [InlineData("La protection des ressources Windows n’a trouvé aucune violation d’intégrité.", RepairOutcome.NothingFound)]
    [InlineData("Windows Resource Protection did not find any integrity violations.", RepairOutcome.NothingFound)]
    [InlineData("La protection des ressources Windows a trouvé des fichiers corrompus et les a correctement réparés.", RepairOutcome.Repaired)]
    [InlineData("Windows Resource Protection found corrupt files and successfully repaired them.", RepairOutcome.Repaired)]
    [InlineData("La protection des ressources Windows a trouvé des fichiers corrompus mais n’a pas pu en réparer certains.", RepairOutcome.Failed)]
    [InlineData("Windows Resource Protection found corrupt files but was unable to fix some of them.", RepairOutcome.Failed)]
    [InlineData("La protection des ressources Windows n’a pas pu effectuer l’opération demandée.", RepairOutcome.Failed)]
    [InlineData("Windows Resource Protection could not perform the requested operation.", RepairOutcome.Failed)]
    [InlineData("There is a system repair pending which requires reboot to complete.", RepairOutcome.PendingRestart)]
    [InlineData("Une réparation du système en attente nécessite un redémarrage pour se terminer.", RepairOutcome.PendingRestart)]
    [InlineData("Vérification 100 % terminée.", RepairOutcome.Unknown)]
    public void Sfc_en_francais_et_en_anglais(string text, RepairOutcome expected) => Assert.Equal(expected, RepairOutput.Sfc(text, 0));

    [Theory]
    [InlineData("Windows a analysé le système de fichiers sans trouver de problèmes.", 0, RepairOutcome.NothingFound)]
    [InlineData("Windows has scanned the file system and found no problems.", 0, RepairOutcome.NothingFound)]
    [InlineData("Windows a trouvé des problèmes dans le système de fichiers.\r\nExécutez CHKDSK /spotfix pour les corriger.", 3, RepairOutcome.NeedsRepair)]
    [InlineData("Windows has scanned the file system and found problems.\r\nRun CHKDSK /scan to find out more.", 3, RepairOutcome.NeedsRepair)]
    [InlineData("Le type du système de fichiers est FAT32.\r\nL'option /scan n'est utilisable que sur NTFS.", 3, RepairOutcome.Failed)]
    [InlineData("", 1, RepairOutcome.Repaired)]
    [InlineData("", 2, RepairOutcome.NothingFound)]
    public void Chkdsk_par_code_de_sortie(string text, int code, RepairOutcome expected) => Assert.Equal(expected, RepairOutput.ChkdskScan(text, code));

    [Fact]
    public void Question_de_chkdsk_f_lue_dans_la_langue_de_Windows()
    {
        Assert.Equal("O", RepairOutput.ScheduleAnswer("Impossible de verrouiller le lecteur actif.\r\n\r\nVoulez-vous que ce volume soit vérifié au prochain redémarrage du système ? (O/N) "));
        Assert.Equal("Y", RepairOutput.ScheduleAnswer("Would you like to schedule this volume to be checked the next time the system restarts? (Y/N) "));
        Assert.Equal("J", RepairOutput.ScheduleAnswer("Soll dieses Volume beim nächsten Neustart überprüft werden? (J/N) "));
        Assert.Null(RepairOutput.ScheduleAnswer("Le type du système de fichiers est NTFS."));
        Assert.False(RepairOutput.Scheduled("Voulez-vous que ce volume soit vérifié au prochain redémarrage du système ? (O/N)"));
        Assert.True(RepairOutput.Scheduled("Ce volume sera vérifié au prochain redémarrage du système."));
        Assert.True(RepairOutput.Scheduled("This volume will be checked the next time the system restarts."));
    }

    // ---------- Déroulé ----------

    /// <summary>Faux lanceur : une sortie et un code par commande, en morceaux (comme une vraie console), réponses notées.</summary>
    private sealed class FakeRunner : IConsoleRunner
    {
        public Dictionary<string, (string Text, int Code, Encoding Encoding)> Script { get; } = [];
        public List<string> Calls { get; } = [];
        public List<string> Replies { get; } = [];
        public Action<string>? During { get; set; }
        public string? FollowUp { get; set; }
        public HashSet<string> Throw { get; } = [];
        public HashSet<string> Denied { get; } = [];

        public Task<int> RunAsync(string program, string arguments, Func<byte[], string?> onOutput, bool answersQuestion)
        {
            Assert.Contains(program, RepairCommands.Programs);
            var call = $"{program} {arguments}";
            Calls.Add(call);
            if (Throw.Contains(call)) throw new System.ComponentModel.Win32Exception(2, "introuvable (simulé)");
            if (Denied.Contains(call))
                throw new InvalidOperationException("Windows refuse de lancer chkdsk.exe", new System.ComponentModel.Win32Exception(5, "Accès refusé."));
            var (text, code, encoding) = Script[call];
            var bytes = encoding.GetBytes(text);
            for (var i = 0; i < bytes.Length; i += 7)
            {
                if (onOutput(bytes[i..Math.Min(bytes.Length, i + 7)]) is { } reply)
                {
                    Assert.True(answersQuestion);
                    Replies.Add(reply);
                    if (FollowUp is not null) onOutput(encoding.GetBytes(FollowUp));
                }
            }
            During?.Invoke(call);
            return Task.FromResult(code);
        }
    }

    private sealed class Listener : IRepairListener
    {
        public List<string> Events { get; } = [];
        public void StepStarted(RepairStep step) => Events.Add("start " + step.Kind);
        public void Output(RepairStep step, IReadOnlyList<string> lines) { }
        public void StepFinished(RepairStep step) => Events.Add($"end {step.Kind} {step.Outcome}");
    }

    private const string Check = "dism.exe /Online /Cleanup-Image /CheckHealth /English";
    private const string Restore = "dism.exe /Online /Cleanup-Image /RestoreHealth /English";
    private const string Sfc = "sfc.exe /scannow";
    private const string Scan = "chkdsk.exe C: /scan";
    private const string Fix = "chkdsk.exe C: /f";

    private static FakeRunner Healthy()
    {
        var r = new FakeRunner();
        r.Script[Check] = ("No component store corruption detected.\r\nThe operation completed successfully.\r\n", 0, Encoding.ASCII);
        r.Script[Restore] = ("[==========================100.0%==========================]\r\nThe restore operation completed successfully.\r\n", 0, Encoding.ASCII);
        r.Script[Sfc] = (SfcFrOk, 0, Encoding.Unicode);
        r.Script[Scan] = ("Windows a analysé le système de fichiers sans trouver de problèmes.\r\n", 0, Oem850);
        return r;
    }

    private static RepairFlow Flow(FakeRunner r, MemoryLog? log = null) => new(r, log ?? new MemoryLog(), 850, "c:");

    [Fact]
    public async Task PC_sain_trois_commandes_reparation_de_l_image_pas_necessaire()
    {
        var r = Healthy();
        var log = new MemoryLog();
        var flow = Flow(r, log);
        await flow.RunAsync(new Listener());
        Assert.Equal([Check, Sfc, Scan], r.Calls);
        Assert.Equal([RepairOutcome.NothingFound, RepairOutcome.Skipped, RepairOutcome.NothingFound, RepairOutcome.NothingFound], flow.Steps.Select(s => s.Outcome));
        Assert.Equal(["Rien trouvé", "Pas nécessaire", "Rien trouvé", "Rien trouvé"], flow.Steps.Select(s => s.Summary));
        Assert.False(flow.CanScheduleDiskRepair);
        Assert.False(flow.CanRestoreThenSfc);
        Assert.Contains("aucune violation d’intégrité", flow.LogText()); // journal copié lisible (UTF-16 décodé)
        Assert.Contains(log.Lines, l => l.Contains("sfc /scannow → code 0"));
    }

    [Fact]
    public async Task Image_reparable_RestoreHealth_lance_avant_sfc()
    {
        var r = Healthy();
        r.Script[Check] = ("The component store is repairable.\r\n", 0, Encoding.ASCII);
        var flow = Flow(r);
        await flow.RunAsync(new Listener());
        Assert.Equal([Check, Restore, Sfc, Scan], r.Calls);
        Assert.Equal(RepairOutcome.Repaired, flow.Steps[1].Outcome);
        Assert.Equal("Redémarre le PC pour finir la réparation.", flow.Steps[1].Advice);
    }

    [Fact]
    public async Task Arreter_apres_cette_etape_ne_coupe_pas_la_commande_en_cours()
    {
        var r = Healthy();
        var flow = Flow(r);
        r.During = call => { if (call == Check) flow.StopAfterStep(); };
        await flow.RunAsync(new Listener());
        Assert.Equal([Check], r.Calls); // la vérification va jusqu'au bout
        Assert.Equal(RepairOutcome.NothingFound, flow.Steps[0].Outcome);
        Assert.Equal(RepairOutcome.Skipped, flow.Steps[1].Outcome);
        Assert.All(flow.Steps.Skip(2), s => Assert.Equal("Pas lancée (arrêt demandé)", s.Summary));
    }

    [Fact]
    public async Task Sfc_impossible_propose_RestoreHealth_puis_sfc()
    {
        var r = Healthy();
        r.Script[Sfc] = ("La protection des ressources Windows a trouvé des fichiers corrompus mais n’a pas pu en réparer certains.\r\n", 0, Encoding.Unicode);
        var flow = Flow(r);
        await flow.RunAsync(new Listener());
        Assert.Equal("Impossible de réparer", flow.Steps[2].Summary);
        Assert.Contains("Récupération", flow.Steps[2].Advice);
        Assert.True(flow.CanRestoreThenSfc);

        r.Calls.Clear();
        r.Script[Sfc] = ("La protection des ressources Windows a trouvé des fichiers corrompus et les a correctement réparés.\r\n", 0, Encoding.Unicode);
        await flow.RunRestoreThenSfcAsync(new Listener());
        Assert.Equal([Restore, Sfc], r.Calls);
        Assert.Equal("Problèmes réparés", flow.Steps[2].Summary);
        Assert.False(flow.CanRestoreThenSfc);
    }

    [Fact]
    public async Task Erreurs_du_disque_reparation_au_redemarrage_seulement_sur_demande()
    {
        var r = Healthy();
        r.Script[Scan] = ("Windows a trouvé des problèmes dans le système de fichiers.\r\n", 3, Oem850);
        r.Script[Fix] = ("Le type du système de fichiers est NTFS.\r\nImpossible de verrouiller le lecteur actif.\r\n\r\n" +
                         "Voulez-vous que ce volume soit vérifié au prochain redémarrage du système ? (O/N) ", 0, Oem850);
        r.FollowUp = "O\r\nCe volume sera vérifié au prochain redémarrage du système.\r\n";
        var flow = Flow(r);
        await flow.RunAsync(new Listener());
        Assert.DoesNotContain(Fix, r.Calls); // jamais automatique
        Assert.Equal("Erreurs trouvées", flow.Steps[3].Summary);
        Assert.True(flow.CanScheduleDiskRepair);

        Assert.True(await flow.ScheduleDiskRepairAsync(new Listener()));
        Assert.Equal(["O\r\n"], r.Replies); // une seule réponse, la lettre « oui » de la question
        Assert.Contains("Réparation programmée au prochain redémarrage", flow.LogText());
    }

    [Fact]
    public async Task Commande_introuvable_etape_en_echec_et_la_suite_continue()
    {
        var r = Healthy();
        r.Throw.Add(Check);
        var flow = Flow(r);
        await flow.RunAsync(new Listener());
        Assert.Equal("Vérification impossible", flow.Steps[0].Summary);
        Assert.Equal([Check, Sfc, Scan], r.Calls);
    }

    [Fact]
    public async Task Chkdsk_bloque_par_Windows_etape_ignoree_pas_en_erreur_et_resume_termine()
    {
        var r = Healthy();
        r.Denied.Add(Scan);
        var log = new MemoryLog();
        var flow = Flow(r, log);
        var listener = new Listener();
        await flow.RunAsync(listener);
        var disk = flow.Steps.Last();
        Assert.Equal(RepairOutcome.Blocked, disk.Outcome);
        Assert.Equal("Ignorée : Windows bloque chkdsk sur ce PC", disk.Summary);
        Assert.Contains(RepairTexts.Reinstall, RepairTexts.Advice(disk));
        Assert.Equal([Check, Sfc, Scan], r.Calls);
        Assert.Contains("end ChkdskScan Blocked", listener.Events);
        Assert.Contains(": Ignorée : Windows bloque chkdsk sur ce PC", flow.LogText());
        Assert.Contains(log.Lines, l => l.StartsWith("INFO [Réparer Windows] fin : ") && l.Contains("= Ignorée : Windows bloque chkdsk sur ce PC"));
        Assert.DoesNotContain(log.Lines, l => l.StartsWith("ERROR"));
        // Les autres étapes gardent leur résultat.
        Assert.All(flow.Steps.Take(flow.Steps.Count - 1), s => Assert.NotEqual(RepairOutcome.Failed, s.Outcome));
    }

    [Fact]
    public async Task Chkdsk_introuvable_reste_une_erreur_avec_conseil()
    {
        var r = Healthy();
        r.Throw.Add(Scan);
        var flow = Flow(r);
        await flow.RunAsync(new Listener());
        var disk = flow.Steps.Last();
        Assert.Equal((RepairOutcome.Failed, (int?)null), (disk.Outcome, disk.ExitCode));
        Assert.Contains("chkdsk C: /scan", RepairTexts.Advice(disk));
    }

    [Fact]
    public void Lancement_refuse_reessaye_une_fois_puis_releve_en_lecture_seule()
    {
        var runner = File.ReadAllText(Path.Combine(Src(), "Unpark", "Services", "ConsoleProcessRunner.cs"));
        Assert.Contains("when (attempt == 1)", runner);
        Assert.Contains("Image File Execution Options", runner);
        Assert.Contains("OpenSubKey(", runner);           // lecture seule
        Assert.DoesNotContain("SetValue(", runner);
        Assert.DoesNotContain("DeleteValue(", runner);
        Assert.DoesNotContain("SetAccessControl(", runner);
    }

    [Fact]
    public void Disque_de_Windows_seulement_sous_forme_de_lettre()
    {
        Assert.Equal("D:", RepairCommands.SafeDrive("d:"));
        Assert.Equal("C:", RepairCommands.SafeDrive(null));
        Assert.Equal("C:", RepairCommands.SafeDrive("C: & del"));
        Assert.Equal("C:", RepairCommands.SafeDrive(@"\\?\Volume"));
    }

    // ---------- Garde-fous ----------

    [Fact]
    public void Seulement_les_commandes_de_Windows_sans_fenetre_ni_annulation()
    {
        Assert.Equal(["dism.exe", "sfc.exe", "chkdsk.exe"], RepairCommands.Programs);
        var runner = Read("Unpark", "Services", "ConsoleProcessRunner.cs");
        Assert.Contains("RepairCommands.Programs.Contains(program", runner);
        Assert.Contains("Path.Combine(Environment.SystemDirectory, program)", runner); // jamais par le PATH
        Assert.Contains("CreateNoWindow = true", runner);
        Assert.DoesNotContain("Kill(", runner); // une réparation n'est jamais coupée
        Assert.DoesNotContain("Process", Read("Unpark.Core", "Repair", "RepairFlow.cs").Replace("ProcessStartInfo", "").Replace("Stopwatch", "").Replace("processus", ""));

        var view = Read("Unpark", "Views", "RepairView.xaml");
        Assert.Contains("Content=\"Masquer\"", view);
        Assert.Contains("Content=\"Arrêter après cette étape\"", view);
        Assert.Contains("Content=\"Copier le journal\"", view);
        Assert.DoesNotContain("Content=\"Annuler\"", view);
        Assert.Contains("FontFamily=\"Cascadia Mono, Consolas", view);

        var vm = Read("Unpark", "ViewModels", "RepairViewModel.cs");
        Assert.Contains("RunningGames.Match(", vm); // refus si un jeu est ouvert, même règle que le Test de latence
        Assert.Contains("RepairTexts.GameOpen", vm);
        Assert.Contains("Dialogs.Confirm(RepairTexts.Warning", vm); // prévenir avant de lancer
        Assert.Contains("RepairViewModel.Running is not null", Read("Unpark", "MainWindow.xaml.cs")); // fermeture refusée
        Assert.Contains("RepairViewModel.Running is not null", Read("Unpark", "Services", "UpdateFlow.cs"));
        Assert.Contains("RepairKey", Read("Unpark", "ViewModels", "ProblemViewModel.cs")); // v1.8.0 : dans « J'ai un problème »
    }

    [Fact]
    public void Avertissement_et_conseils_en_langage_simple()
    {
        Assert.Contains("N'éteins pas le PC", RepairTexts.Warning);
        Assert.Contains("Tu peux continuer à l'utiliser", RepairTexts.Warning);
        Assert.Contains("20 minutes", RepairTexts.Warning);
        Assert.Contains("en gardant tes fichiers", RepairTexts.Reinstall);
    }

    [Fact]
    public void Diagnostic_renvoie_vers_Reparer_Windows_sur_les_ecrans_bleus()
    {
        var checks = StabilityRules.Checks(new StabilityData(0, null, 0, null, 2, null));
        Assert.IsType<OpenRepairAction>(checks.Single(c => c.Title == "Écrans bleus").Action);
        Assert.Null(StabilityRules.Checks(new StabilityData(0, null, 0, null, 0, null)).Single(c => c.Title == "Écrans bleus").Action);
        var many = Enumerable.Range(0, 5).Select(i => new AppCrash($"app{i}.exe", 1, null)).ToList();
        Assert.IsType<OpenRepairAction>(StabilityRules.AppCrashes(many).Action);
        Assert.Contains("OpenRepairAction => \"Réparer Windows\"", Read("Unpark", "ViewModels", "DiagnosticViewModel.cs"));
    }
}
