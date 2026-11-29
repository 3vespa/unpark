using Unpark.Core.Diagnostics;

namespace Unpark.Tests;

public class DiagnosticStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly MemoryLog _log = new();
    private static readonly DateTime Now = new(2026, 11, 29, 14, 2, 0, DateTimeKind.Utc);
    private const long Gb = 1024L * 1024 * 1024;

    public void Dispose() => _dir.Dispose();
    private string File => Path.Combine(_dir.Path, "diagnostic.json");
    private DiagnosticStore Store() => new(File, _log, () => Now);

    /// <summary>Diagnostic complet : tous les types de données, listes, valeurs absentes (null), dates.</summary>
    private static DiagnosticData Sample() => new(
        new DateTime(2026, 11, 29, 15, 2, 0),
        "Windows 11 Pro 24H2 (build 26100.2454)",
        new RamData([new RamModule(16 * Gb, 3600, 2133, 26, "DIMM_A2", "BANK 0", "F4-3600C16-16GVKC"),
                     new RamModule(16 * Gb, 3600, 2133, 26, "DIMM_B2", "BANK 1", "F4-3600C16-16GVKC")], 32 * Gb, 20 * Gb),
        [new DisplayData("LG ULTRAGEAR", 2560, 1440, 60, 165, @"\\.\DISPLAY1")],
        [new GpuData("NVIDIA GeForce RTX 4070", "32.0.15.6614", new DateTime(2026, 10, 2), new NvidiaData(48, 4, 4, 16, 16, 256), false)],
        new StabilityData(1, new DateTime(2026, 11, 20), 0, null, 0, null),
        [new DiskData("Samsung SSD 980 PRO 1TB", "SSD NVMe", "Healthy", ["C:"])],
        [new VolumeData("C:", 1_000_000_000_000, 120_000_000_000)],
        [new GameFolder("Steam", @"D:\SteamLibrary")],
        new WindowsData("Unpark Performance", true, true, false, 12, 3.5, [new ProcessUsage("Discord", 1.2)], false, 2),
        new NetworkData("1.1.1.1", 40, 40, 14.2, 1.1, 2.0, false),
        new BoardData("ASUSTeK COMPUTER INC.", "ROG STRIX B550-F", "ASUS", "System Product Name", "AuthenticAMD"));

    [Fact]
    public void Enregistre_puis_relit_le_dernier_diagnostic_a_l_identique()
    {
        var data = Sample();
        Store().Save(data);
        var saved = Store().Load();

        Assert.NotNull(saved);
        Assert.Equal(Now, saved!.SavedUtc);
        // Même analyse et même rapport qu'avec les données d'origine : rien n'a été perdu en route.
        var before = DiagnosticAnalyzer.Report(data, DiagnosticAnalyzer.Analyze(data));
        var after = DiagnosticAnalyzer.Report(saved.Data, DiagnosticAnalyzer.Analyze(saved.Data));
        Assert.Equal(before, after);
        Assert.Equal(data.Displays[0].DeviceName, saved.Data.Displays[0].DeviceName);   // nécessaire au bouton « Passer à 165 Hz »
        Assert.Equal(data.Gpus[0].Nvidia, saved.Data.Gpus[0].Nvidia);
    }

    [Fact]
    public void Aucun_diagnostic_enregistre()
    {
        Assert.Null(Store().Load());
        Assert.Empty(_log.Lines);
    }

    [Theory]
    [InlineData("{ pas du json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"Format":99,"SavedUtc":"2026-11-29T14:02:00Z","Data":null}""")]
    [InlineData("""{"Format":1,"SavedUtc":"2026-11-29T14:02:00Z"}""")]
    public void Fichier_abime_ou_d_un_autre_format_ignore_sans_planter(string content)
    {
        System.IO.File.WriteAllText(File, content);
        Assert.Null(Store().Load());
    }

    [Fact]
    public void Ecriture_d_un_coup_sans_fichier_temporaire_restant()
    {
        Store().Save(Sample());
        Store().Save(Sample());
        Assert.True(System.IO.File.Exists(File));
        Assert.False(System.IO.File.Exists(File + ".tmp"));
    }

    [Fact]
    public void Dossier_impossible_a_creer_l_enregistrement_echoue_sans_planter()
    {
        var blocker = Path.Combine(_dir.Path, "fichier");
        System.IO.File.WriteAllText(blocker, "");
        new DiagnosticStore(Path.Combine(blocker, "diagnostic.json"), _log).Save(Sample());
        Assert.Contains(_log.Lines, l => l.StartsWith("WARN"));
    }

    [Fact]
    public void Texte_de_la_date_en_heure_locale()
    {
        var text = DiagnosticStore.SavedText(Now);
        Assert.StartsWith("Résultat du ", text);
        Assert.Contains(Now.ToLocalTime().ToString("dd/MM/yyyy"), text);
        Assert.EndsWith("relance le diagnostic pour l'actualiser.", text);
    }
}
