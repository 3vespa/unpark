using System.Windows;
using System.Windows.Controls;
using Unpark.Services;

namespace Unpark.Views;

/// <summary>
/// Affiche la page courante et GARDE les pages déjà ouvertes (affichage compris) : y revenir est immédiat, et chaque page
/// garde sa position de défilement. Une page n'est construite qu'à sa première ouverture.
/// </summary>
public sealed class PageHost : Grid
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(
        nameof(Page), typeof(object), typeof(PageHost), new PropertyMetadata(null, (d, e) => ((PageHost)d).Show(e.NewValue)));

    public object? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    private readonly Dictionary<object, FrameworkElement> _views = new(ReferenceEqualityComparer.Instance);

    private void Show(object? page)
    {
        if (page is null) return;
        if (!_views.TryGetValue(page, out var view))
        {
            // Même rendu qu'avant : la page (trouvée par son DataTemplate) dans une zone qui défile, avec les mêmes marges.
            view = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = new ContentControl { Content = page, Margin = new Thickness(36, 32, 36, 32), Focusable = false },
            };
            _views[page] = view;
            Children.Add(view);
        }
        foreach (UIElement child in Children)
            if (!ReferenceEquals(child, view)) child.Visibility = Visibility.Collapsed;
        view.Visibility = Visibility.Visible;
        Motion.PageIn(view);
    }
}
