using Unpark.Core.Ui;

namespace Unpark.Tests;

public class UiPolicyTests
{
    [Fact]
    public void Animations_courtes_et_discretes_entre_150_et_200_ms()
    {
        foreach (var d in new[] { MotionPolicy.Page, MotionPolicy.Appear, MotionPolicy.Hover })
            Assert.InRange(d.TotalMilliseconds, 150, 200);
        Assert.InRange(MotionPolicy.PageOffset, 4, 12); // léger glissement, pas un balayage
    }

    [Fact]
    public void Animations_coupees_si_Windows_les_desactive_ou_en_bureau_a_distance()
    {
        Assert.True(MotionPolicy.ShouldAnimate(windowsAnimationsEnabled: true, remoteSession: false));
        Assert.False(MotionPolicy.ShouldAnimate(windowsAnimationsEnabled: false, remoteSession: false));
        Assert.False(MotionPolicy.ShouldAnimate(windowsAnimationsEnabled: true, remoteSession: true));
        Assert.Equal(TimeSpan.Zero, MotionPolicy.Effective(MotionPolicy.Page, animate: false));
        Assert.Equal(MotionPolicy.Page, MotionPolicy.Effective(MotionPolicy.Page, animate: true));
    }

    [Theory]
    [InlineData(19045, false, true, Backdrop.Solid)]   // Windows 10 22H2 : fond uni
    [InlineData(22000, false, true, Backdrop.Solid)]   // Windows 11 21H2 : pas d'attribut documenté, fond uni
    [InlineData(22621, false, true, Backdrop.Mica)]    // Windows 11 22H2
    [InlineData(26100, false, true, Backdrop.Mica)]    // Windows 11 24H2
    [InlineData(26100, true, true, Backdrop.Solid)]    // contraste élevé
    [InlineData(26100, false, false, Backdrop.Solid)]  // « Effets de transparence » désactivés
    public void Mica_seulement_sur_Windows_11_22H2_et_plus(int build, bool highContrast, bool transparency, Backdrop expected) =>
        Assert.Equal(expected, BackdropPolicy.For(build, highContrast, transparency));

    [Fact]
    public void Notification_au_plus_3_a_la_fois_la_plus_ancienne_part()
    {
        var q = new ToastQueue();
        var a = q.Push("Résumé copié.").Added;
        q.Push("Rapport copié.");
        q.Push("2 réglage(s) appliqué(s).");
        var (d, evicted) = q.Push("Espace gagné : 1,2 Go.");
        Assert.Equal(3, q.Items.Count);
        Assert.Equal([a], evicted);
        Assert.Equal(d, q.Items[^1]);
    }

    [Fact]
    public void Meme_texte_a_la_suite_remplace_au_lieu_d_empiler()
    {
        var q = new ToastQueue();
        var first = q.Push("Rapport copié.").Added;
        var (second, evicted) = q.Push("Rapport copié.");
        Assert.Single(q.Items);
        Assert.Equal([first], evicted);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void Duree_selon_la_longueur_du_texte_entre_3_et_7_secondes()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), ToastQueue.DurationFor(""));
        Assert.InRange(ToastQueue.DurationFor("Résumé copié : tu peux le coller sur Discord (Ctrl+V).").TotalSeconds, 5, 7);
        Assert.Equal(TimeSpan.FromSeconds(7), ToastQueue.DurationFor(new string('x', 500)));
    }

    [Fact]
    public void Notification_vide_refusee()
    {
        Assert.Throws<ArgumentException>(() => new ToastQueue().Push(" "));
    }

    [Fact]
    public void Retrait_d_une_notification_expiree()
    {
        var q = new ToastQueue();
        var t = q.Push("Résumé copié.").Added;
        Assert.True(q.Remove(t));
        Assert.Empty(q.Items);
        Assert.False(q.Remove(t));
    }

    [Fact]
    public void Page_construite_seulement_a_la_premiere_ouverture_puis_gardee()
    {
        var built = 0;
        var page = new LazyPage<object>("Diagnostic", "\uE9D9", typeof(string), () => { built++; return new object(); });
        Assert.False(page.IsCreated);
        Assert.Equal(0, built);                 // rien au lancement
        Assert.Equal("Diagnostic", page.Title); // le menu n'a besoin que du titre et de l'icône
        var first = page.Value;
        var again = page.Value;
        Assert.Same(first, again);
        Assert.Equal(1, built);
        Assert.True(page.IsCreated);
        Assert.Equal("Diagnostic", page.ToString());
    }
}
