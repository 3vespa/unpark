using Unpark.Core.Logging;

namespace Unpark.Tests;

public class ActionLogTests
{
    [Fact]
    public void Ecrit_un_fichier_par_jour_et_supprime_les_vieux()
    {
        using var dir = new TempDir();
        var old = Path.Combine(dir.Path, "unpark-2026-01-01.log");
        File.WriteAllText(old, "vieux");
        var log = new ActionLog(dir.Path, () => new DateTime(2026, 11, 24, 16, 40, 12));
        log.Info("Appliquer : test");
        log.Error("Échec", new InvalidOperationException("boum"));

        Assert.False(File.Exists(old));
        var lines = File.ReadAllLines(Path.Combine(dir.Path, "unpark-2026-11-24.log"));
        Assert.Equal("2026-11-24 16:40:12 [INFO] Appliquer : test", lines[0]);
        Assert.Contains("[ERREUR] Échec — InvalidOperationException : boum", lines[1]);
    }
}

public class ActionLogDescribeTests
{
    [Fact]
    public void L_erreur_interne_est_ecrite_elle_donne_la_vraie_cause()
    {
        var inner = new FileNotFoundException("Could not load file or assembly 'System.Windows.Controls.Ribbon, Version=8.0.0.0'.");
        var outer = new InvalidOperationException("Exception levée lors de la définition de la propriété « Command ».", inner);
        var text = Unpark.Core.Logging.ActionLog.Describe(outer);
        Assert.Equal("InvalidOperationException : Exception levée lors de la définition de la propriété « Command ». → " +
                     "FileNotFoundException : Could not load file or assembly 'System.Windows.Controls.Ribbon, Version=8.0.0.0'.", text);
    }

    [Fact]
    public void Plusieurs_erreurs_groupees_et_chaine_limitee()
    {
        var agg = new AggregateException(new IOException("disque"), new UnauthorizedAccessException("droits"));
        Assert.Contains("IOException : disque | UnauthorizedAccessException : droits", Unpark.Core.Logging.ActionLog.Describe(agg));

        Exception deep = new Exception("0");
        for (var i = 1; i < 20; i++) deep = new Exception(i.ToString(), deep);
        Assert.Equal(6, Unpark.Core.Logging.ActionLog.Describe(deep).Split(" → ").Length);
    }
}
