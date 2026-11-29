using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Unpark.Core.Ui;

namespace Unpark.Services;

/// <summary>
/// Animations courtes et discrètes (150 à 200 ms) : entrée des pages, apparition des résultats et des notifications.
/// Coupées si le réglage Windows « Effets d'animation » est désactivé (lu à chaque animation) ou en bureau à distance.
/// </summary>
public static class Motion
{
    public static bool Enabled => MotionPolicy.ShouldAnimate(SystemParameters.ClientAreaAnimation, SystemParameters.IsRemoteSession);

    /// <summary>Durée du survol des boutons et du menu (lue au lancement, utilisée par les styles du thème).</summary>
    public static Duration HoverDuration { get; } = new(MotionPolicy.Effective(MotionPolicy.Hover, Enabled));

    private static readonly IEasingFunction Ease = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>Entrée d'une page : fondu et glissement de quelques pixels vers le haut.</summary>
    public static void PageIn(UIElement element)
    {
        if (!Enabled)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
            return;
        }
        var shift = element.RenderTransform as TranslateTransform;
        if (shift is null || shift.IsFrozen) element.RenderTransform = shift = new TranslateTransform();
        element.BeginAnimation(UIElement.OpacityProperty, Animation(0, 1, MotionPolicy.Page));
        shift.BeginAnimation(TranslateTransform.YProperty, Animation(MotionPolicy.PageOffset, 0, MotionPolicy.Page));
    }

    /// <summary>Apparition en fondu (résultat, notification).</summary>
    public static void FadeIn(UIElement element)
    {
        if (!Enabled) { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; return; }
        element.BeginAnimation(UIElement.OpacityProperty, Animation(0, 1, MotionPolicy.Appear));
    }

    /// <summary>Disparition en fondu, puis <paramref name="done"/> (immédiat si les animations sont coupées).</summary>
    public static void FadeOut(UIElement element, Action done)
    {
        if (!Enabled) { done(); return; }
        var animation = Animation(element.Opacity, 0, MotionPolicy.Appear, freeze: false);
        animation.Completed += (_, _) => done();
        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    // ---- Propriété attachée : fondu quand l'élément devient visible (ex. carte de résultat) ----

    public static readonly DependencyProperty AppearProperty = DependencyProperty.RegisterAttached(
        "Appear", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAppearChanged));

    public static bool GetAppear(DependencyObject d) => (bool)d.GetValue(AppearProperty);
    public static void SetAppear(DependencyObject d, bool value) => d.SetValue(AppearProperty, value);

    private static void OnAppearChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        element.IsVisibleChanged -= OnVisibleChanged;
        if (e.NewValue is true) element.IsVisibleChanged += OnVisibleChanged;
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is UIElement element) FadeIn(element);
    }

    private static DoubleAnimation Animation(double from, double to, TimeSpan duration, bool freeze = true)
    {
        var a = new DoubleAnimation(from, to, duration) { EasingFunction = Ease };
        if (freeze) a.Freeze();
        return a;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
