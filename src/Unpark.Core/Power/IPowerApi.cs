namespace Unpark.Core.Power;

/// <summary>
/// Lecture de l'état de l'alimentation (indépendante de la langue de Windows).
/// Les modifications passent par powercfg (visibles dans le journal). Remplacé par une fausse version dans les tests.
/// </summary>
public interface IPowerApi
{
    Guid GetActiveScheme();
    IReadOnlyList<Guid> ListSchemes();
    string? GetSchemeName(Guid scheme);
    /// <summary>Valeur sur secteur, ou null si le paramètre n'existe pas sur ce PC.</summary>
    uint? ReadAc(Guid scheme, Guid subGroup, Guid setting);
    /// <summary>Valeur sur batterie, ou null si le paramètre n'existe pas sur ce PC.</summary>
    uint? ReadDc(Guid scheme, Guid subGroup, Guid setting);
    /// <summary>true si le paramètre est caché dans les options d'alimentation.</summary>
    bool IsHidden(Guid subGroup, Guid setting);
    /// <summary>true si le PC a une batterie (portable).</summary>
    bool HasBattery();
    /// <summary>Types de boîtier SMBIOS (Win32_SystemEnclosure.ChassisTypes) ; vide si illisible.</summary>
    IReadOnlyList<int> GetChassisTypes();
    /// <summary>true si le PC utilise la veille moderne (S0 low power idle, « AoAc »).</summary>
    bool IsModernStandby();
    /// <summary>true si le PC est branché sur secteur.</summary>
    bool IsOnAcPower();
    /// <summary>
    /// Mode d'alimentation de Windows en vigueur pour la source actuelle (secteur ou batterie) : GUID du mode
    /// (Guid.Empty = « Équilibré / recommandé »). PowerGetActualOverlayScheme, comme Paramètres → Alimentation.
    /// </summary>
    Guid GetActualOverlay();
    /// <summary>
    /// Règle le mode d'alimentation de Windows pour la source actuelle (secteur si le PC est branché).
    /// PowerSetActiveOverlayScheme, comme Paramètres → Alimentation : aucune écriture directe dans le registre.
    /// </summary>
    void SetOverlay(Guid overlay);
}
