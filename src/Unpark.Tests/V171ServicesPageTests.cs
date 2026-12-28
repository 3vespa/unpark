using System.Runtime.CompilerServices;
using Unpark.Core.Backup;
using Unpark.Core.Diagnostics;
using Unpark.Core.Modes;
using Unpark.Core.Settings;
using Xunit;

namespace Unpark.Tests;

/// <summary>
/// v1.7.1 : page Réglages manuels → Services Windows. Seuls les éléments qui ne sont pas à la valeur de Windows sont listés, avec un
/// titre court, une phrase, « Remettre par défaut » (et « Tout remettre par défaut » en haut), jamais « Annuler » ; la phrase commune
/// une seule fois en haut ; « Remis par Unpark » pour ce qu'Unpark a remis.
/// </summary>
public sealed class V171ServicesPageTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRegistry _reg = new();
    private readonly MemoryLog _log = new();
    private readonly BackupStore _backup;

    public V171ServicesPageTests() => _backup = new BackupStore(Path.Combine(_dir.Path, "backup.json"), _log);
    public void Dispose() => _dir.Dispose();
    private SettingContext Ctx => new(_reg, _backup, _log);
    private static string Src([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Src(), .. parts]));

    [Fact]
    public void Chaque_valeur_de_Windows_a_un_titre_court_et_une_seule_phrase()
    {
        var settings = WindowsDefaults.Create(Ctx, new FakeServiceConfig());
        Assert.All(settings, s =>
        {
            Assert.Equal(SettingTheme.WindowsServices, SettingCatalog.Describe(s, null, hagsRecommended: true)!.Theme);
            var label = WindowsDefaults.Label(s.Id);
            Assert.NotNull(label);
            Assert.InRange(label!.Title.Length, 4, 32);
            Assert.DoesNotContain("Valeur de Windows", label.Title);
            Assert.EndsWith(".", label.Effect);
            Assert.Single(label.Effect.TrimEnd('.').Split(". ")); // une seule phrase
            Assert.DoesNotContain("réglage d'Unpark", label.Effect);
            Assert.DoesNotContain("Remettre par défaut", label.Effect);
        });
        Assert.Equal("Spouleur d'impression", WindowsDefaults.Label(WindowsDefaults.IdPrefix + "service-spooler")!.Title);
    }

    [Fact]
    public void Phrase_commune_une_fois_en_haut_et_honnete_sur_Tout_annuler()
    {
        Assert.StartsWith("Ce ne sont pas des réglages d'Unpark", WindowsDefaults.PageIntro);
        Assert.Contains("« Tout annuler » garde ensuite la valeur de Windows", WindowsDefaults.PageIntro);
        Assert.EndsWith("Tu avais coupé un service exprès ? Tu peux le recouper toi-même dans Services (services.msc).", WindowsDefaults.PageIntro);
        // « Tout annuler » garde ces valeurs (choix du 10/12/2026) : aucun texte ne promet le contraire.
        foreach (var d in WindowsDefaults.Definitions) Assert.DoesNotContain("sait revenir en arrière", d.Explanation);
        Assert.DoesNotContain("Pour revenir à l'ancienne valeur : Réglages recommandés → Tout annuler", Read("Unpark", "ViewModels", "DiagnosticViewModel.cs"));
    }

    [Fact]
    public void Remis_par_Unpark_puis_Tout_annuler_garde_la_valeur_de_Windows()
    {
        var path = new Unpark.Core.Registry.RegPath(Unpark.Core.Registry.RegHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher");
        _reg.Set(path, Unpark.Core.Registry.RegValue.DWord(0)); // coupé par un autre outil
        var prefetch = WindowsDefaults.Create(Ctx, new FakeServiceConfig()).Single(x => x.Id == WindowsDefaults.IdPrefix + "prefetch");
        Assert.False(prefetch.IsApplied()); // listé, avec « Remettre par défaut »

        var engine = new SettingsEngine(Ctx, [prefetch], () => DateTime.UtcNow.AddHours(-1));
        Assert.True(engine.Apply(prefetch).Success);
        Assert.True(prefetch.IsApplied());
        Assert.NotNull(_backup.Get(prefetch.Id)); // « Remis par Unpark »

        engine.RevertAll();
        Assert.Equal(3, _reg.Get(path)!.Number); // gardé à la valeur de Windows
        Assert.Null(_backup.Get(prefetch.Id));
    }

    [Fact]
    public void Page_affiche_seulement_ce_qui_n_est_pas_a_la_valeur_de_Windows_sans_Annuler()
    {
        var vm = Read("Unpark", "ViewModels", "TweaksViewModel.cs");
        Assert.Contains("public const string AllDefaultText = \"✅ Tout est à la valeur de Windows\";", vm);
        Assert.Contains(".Where(i => !i.IsWindowsDefault || (!i.IsLoading && (!i.IsApplied || i.HasBackup)))", vm);
        Assert.Contains("WindowsDefaults.PageIntro", vm);
        Assert.Contains("RestoreAllAsync", vm);

        var item = Read("Unpark", "ViewModels", "SettingItemViewModel.cs");
        Assert.Contains("\"Remis par Unpark\"", item);
        Assert.Contains("public bool ShowApplyRevert => !IsWindowsDefault;", item);

        var card = Read("Unpark", "Views", "SettingCard.xaml");
        Assert.Contains("Content=\"Remettre par défaut\"", card);
        Assert.Contains("Visibility=\"{Binding ShowApplyRevert", card); // Appliquer / Annuler cachés sur cette page
        Assert.Contains("Content=\"Tout remettre par défaut\"", Read("Unpark", "Views", "TweaksView.xaml"));
    }
}
