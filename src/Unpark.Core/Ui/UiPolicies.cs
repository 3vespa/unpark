namespace Unpark.Core.Ui;

/// <summary>Animations de l'interface : courtes et discrètes, coupées si Windows le demande.</summary>
public static class MotionPolicy
{
    /// <summary>Changement de page : fondu + léger glissement.</summary>
    public static readonly TimeSpan Page = TimeSpan.FromMilliseconds(180);
    /// <summary>Apparition d'un résultat (Diagnostic, Nettoyage, lecteurs) et des notifications.</summary>
    public static readonly TimeSpan Appear = TimeSpan.FromMilliseconds(150);
    /// <summary>Survol des boutons et du menu.</summary>
    public static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(150);
    /// <summary>Glissement vertical de l'entrée d'une page, en pixels.</summary>
    public const double PageOffset = 8;

    /// <summary>
    /// Animer ? Non si le réglage Windows « Effets d'animation » est désactivé (Paramètres → Accessibilité → Effets visuels),
    /// ni en bureau à distance (chaque image passerait par le réseau).
    /// </summary>
    public static bool ShouldAnimate(bool windowsAnimationsEnabled, bool remoteSession) => windowsAnimationsEnabled && !remoteSession;

    /// <summary>Durée effective : zéro quand les animations sont coupées (le changement est alors immédiat).</summary>
    public static TimeSpan Effective(TimeSpan duration, bool animate) => animate ? duration : TimeSpan.Zero;
}

public enum Backdrop { Solid, Mica }

/// <summary>Fond de la fenêtre : Mica (Windows 11 22H2 et plus) derrière le menu et la barre de titre, sinon fond uni.</summary>
public static class BackdropPolicy
{
    /// <summary>Première build où Windows propose Mica par l'attribut documenté DWMWA_SYSTEMBACKDROP_TYPE (Windows 11 22H2).</summary>
    public const int MicaMinBuild = 22621;

    /// <param name="highContrast">Contraste élevé actif : jamais d'effet de transparence, couleurs du système.</param>
    public static Backdrop For(int windowsBuild, bool highContrast, bool transparencyEnabled) =>
        windowsBuild >= MicaMinBuild && !highContrast && transparencyEnabled ? Backdrop.Mica : Backdrop.Solid;
}

/// <summary>
/// Petites notifications (« toasts ») pour les succès simples : quelques secondes selon la longueur du texte,
/// au plus 3 à la fois (la plus ancienne part), et pas deux fois le même texte à la suite.
/// </summary>
public sealed class ToastQueue
{
    public const int MaxVisible = 3;
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(7);

    private readonly List<ToastItem> _items = [];
    private long _next;

    public IReadOnlyList<ToastItem> Items => _items;

    /// <summary>Temps d'affichage : 3 s, plus le temps de lecture (environ 15 caractères par seconde), 7 s au maximum.</summary>
    public static TimeSpan DurationFor(string message)
    {
        var reading = TimeSpan.FromSeconds((message?.Length ?? 0) / 15.0);
        var total = MinDuration + reading;
        return total > MaxDuration ? MaxDuration : total;
    }

    /// <summary>Ajoute une notification. Renvoie celles qui doivent disparaître tout de suite (trop nombreuses).</summary>
    public (ToastItem Added, IReadOnlyList<ToastItem> Evicted) Push(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        var evicted = new List<ToastItem>();
        // Même texte déjà affiché en dernier (double clic, action relancée) : on le remplace au lieu d'empiler.
        if (_items.Count > 0 && _items[^1].Message == message)
        {
            evicted.Add(_items[^1]);
            _items.RemoveAt(_items.Count - 1);
        }
        var item = new ToastItem(++_next, message, DurationFor(message));
        _items.Add(item);
        while (_items.Count > MaxVisible)
        {
            evicted.Add(_items[0]);
            _items.RemoveAt(0);
        }
        return (item, evicted);
    }

    public bool Remove(ToastItem item) => _items.Remove(item);
}

public sealed record ToastItem(long Id, string Message, TimeSpan Duration);
