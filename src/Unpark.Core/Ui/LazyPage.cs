namespace Unpark.Core.Ui;

/// <summary>
/// Entrée du menu : titre et icône tout de suite, page construite seulement à la première ouverture, puis gardée.
/// Au lancement, seule la page affichée est construite : les autres (et leurs lectures du système) attendent d'être ouvertes.
/// </summary>
public sealed class LazyPage<T>(string title, string icon, Type key, Func<T> factory) where T : class
{
    private T? _value;

    public string Title { get; } = title;
    /// <summary>Glyphe de la police d'icônes (Segoe Fluent Icons, ou Segoe MDL2 Assets sur Windows 10).</summary>
    public string Icon { get; } = icon;
    /// <summary>Type de la page : sert à y aller depuis une autre page (ex. « Corriger dans Unpark » du Diagnostic).</summary>
    public Type Key { get; } = key;
    public bool IsCreated => _value is not null;
    /// <summary>v1.8.0 : entrée secondaire du menu (Avancé, Paramètres), plus discrète, en bas.</summary>
    public bool IsSecondary { get; init; }

    /// <summary>La page, construite au premier appel (toujours sur le fil de l'interface, comme avant).</summary>
    public T Value => _value ??= factory() ?? throw new InvalidOperationException($"Page « {Title} » non construite.");

    public override string ToString() => Title;
}
