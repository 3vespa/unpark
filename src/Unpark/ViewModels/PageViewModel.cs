using CommunityToolkit.Mvvm.ComponentModel;

namespace Unpark.ViewModels;

/// <summary>Une page du menu de gauche : titre + icône (police Segoe MDL2 Assets, présente sur Windows 10 et 11).</summary>
public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(string title, string icon)
    {
        Title = title;
        Icon = icon;
    }

    public string Title { get; }
    public string Icon { get; }

    /// <summary>
    /// La page devient la page affichée, ou on clique de nouveau sur son entrée du menu alors qu'elle est déjà affichée.
    /// Par défaut rien ; Réglages revient à la vue de toutes les catégories.
    /// </summary>
    public virtual void OnNavigatedTo() { }
}
