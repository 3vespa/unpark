namespace Unpark.Core.Power;

/// <summary>
/// Bouton « Redémarrer dans le BIOS » : commande Windows documentée <c>shutdown /r /fw /t 0</c>
/// (redémarre directement dans l'interface du micrologiciel UEFI ; demande les droits administrateur, qu'Unpark a déjà).
/// Ne change aucun réglage : ni le BIOS, ni le démarrage, ni la sécurité (Secure Boot, TPM restent tels quels).
/// </summary>
public static class BiosRestart
{
    public const string Exe = "shutdown.exe";
    public const string Args = "/r /fw /t 0";
    public const string ButtonText = "Redémarrer dans le BIOS";
    public const string ConfirmText = "Ton PC va redémarrer directement dans le BIOS. Enregistre ton travail et ferme tes jeux. Continuer ?";
    public const string UnsupportedText = "Ton PC ne permet pas de redémarrer directement dans le BIOS. Appuie sur Suppr ou F2 au démarrage.";

    /// <summary>Type de micrologiciel renvoyé par GetFirmwareType (kernel32) : 1 = BIOS ancien (Legacy), 2 = UEFI.</summary>
    public const int FirmwareTypeUefi = 2;

    /// <summary>
    /// Faut-il essayer la commande ? Non si Windows dit clairement que le PC n'est pas en UEFI ;
    /// oui si c'est de l'UEFI ou si le type est illisible (la commande dira alors elle-même si elle échoue).
    /// </summary>
    public static bool ShouldTry(int? firmwareType) => firmwareType is null or 0 or FirmwareTypeUefi;

    /// <summary>La commande a-t-elle été acceptée ? Code 0 = redémarrage lancé ; tout autre code, ou pas de fin, = échec.</summary>
    public static bool Succeeded(int? exitCode) => exitCode == 0;
}
