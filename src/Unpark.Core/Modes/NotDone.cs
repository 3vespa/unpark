namespace Unpark.Core.Modes;

/// <summary>Une « astuce » qu'Unpark refuse : son nom, ce qu'on en promet, et pourquoi Unpark ne la fait pas.</summary>
public sealed record NotDoneItem(string Title, string Promise, string Why);

/// <summary>
/// Page « Ce qu'Unpark ne fait pas » (v1.7.0), dans l'appli (Paramètres) et sur le site (/ne-fait-pas, même liste, vérifiée par un test) :
/// les tweaks placebo ou risqués connus, ancien mode Maximal compris, et pourquoi Unpark ne les fait pas. Ligne d'Unpark :
/// « Ton PC bien réglé, rien d'autre ».
/// </summary>
public static class NotDone
{
    public const string Title = "Ce qu'Unpark ne fait pas";

    public const string Intro =
        "Unpark ne garde que des réglages de Windows à l'effet réel et prouvé, sûrs et annulables. Voici les « astuces » qui circulent " +
        "et pourquoi Unpark ne les fait pas : sans gain mesurable, ou avec un risque plus grand que le gain.";

    public static IReadOnlyList<NotDoneItem> Items { get; } =
    [
        new("Couper des services Windows en masse",
            "« Moins de services, plus de FPS. »",
            "Sur un SSD, aucun gain mesurable en jeu. On perd des fonctions (recherche, impression, point d'accès mobile, localisation), " +
            "et UserDiag signale ces changements. C'est pour ça qu'Unpark a retiré son mode Maximal en v1.7.0."),
        new("Désactiver SysMain ou Prefetch",
            "« Moins d'activité disque. »",
            "Ils préchargent les programmes que tu utilises souvent. Les couper ralentit les démarrages, sans gain de FPS sur un SSD."),
        new("Désinstaller les applis de Windows",
            "« Un Windows plus léger. »",
            "Ces applis ne tournent pas pendant tes parties : aucun FPS de gagné. Certaines cassent des choses une fois retirées " +
            "(la Game Bar : captures, Win + G, fenêtre « ms-gamebar » au lancement de certains jeux). Unpark ne désinstalle plus rien."),
        new("Résolution du minuteur (timer resolution)",
            "« Moins de latence en forçant 0,5 ms. »",
            "Depuis Windows 10 2004, la résolution demandée par un programme ne vaut que pour lui. Les jeux règlent déjà la leur. " +
            "Le Diagnostic d'Unpark la mesure, sans la changer."),
        new("ISLC et nettoyeurs de RAM",
            "« Vider la mémoire en attente évite les saccades. »",
            "La mémoire « en attente » est un cache utile : Windows la libère tout seul dès qu'un programme en a besoin. " +
            "Le bug de Windows 10 que ces outils contournaient a été corrigé depuis longtemps."),
        new("HPET et commandes bcdedit (useplatformclock, disabledynamictick, tscsyncpolicy)",
            "« Une horloge plus précise. »",
            "Windows choisit déjà la meilleure horloge. Forcer HPET rend la lecture de l'heure plus coûteuse et peut faire baisser les FPS ; " +
            "une erreur dans bcdedit peut empêcher Windows de démarrer."),
        new("Couper les C-states dans le BIOS",
            "« Le processeur toujours réveillé, moins de latence. »",
            "Aucun gain mesuré en jeu, parfois moins de 1 % low (le processeur boost moins), et plus de chauffe au repos. Windows réveille déjà les cœurs à temps."),
        new("Les « BIOS optimisés » (dizaines d'options coupées)",
            "« Un BIOS réglé pour le jeu, prêt à flasher. »",
            "Pas de gain mesuré, parfois des pertes, et des fonctions de sécurité désactivées (TPM, Démarrage sécurisé, virtualisation…) dont les anti-triche ont besoin. Un vrai gain dans le BIOS, c'est XMP / EXPO : le Diagnostic le vérifie."),
        new("Nagle, TcpAckFrequency, TCPNoDelay",
            "« Moins de ping. »",
            "Ces clés ne touchent que le TCP. Les jeux en ligne utilisent l'UDP, et ceux qui utilisent le TCP coupent déjà Nagle eux-mêmes."),
        new("DNS personnalisés (1.1.1.1, 8.8.8.8…) pour le ping",
            "« Un meilleur ping en jeu. »",
            "Ils accélèrent la résolution des noms de sites, pas ton ping vers un serveur de jeu. Le jeu cherche l'adresse du serveur une seule fois, " +
            "puis le ping dépend seulement du chemin jusqu'au serveur. Changer de DNS peut rester utile pour d'autres raisons (filtrage, panne du DNS de ta box)."),
        new("Network Throttling, SystemResponsiveness et priorités MMCSS « Games »",
            "« Le réseau et le processeur réservés au jeu. »",
            "Ces valeurs ne concernent que les programmes inscrits au planificateur multimédia de Windows (surtout l'audio et la vidéo). " +
            "Aucun gain mesuré en jeu."),
        new("Priorité « temps réel » ou « haute » forcée pour le jeu",
            "« Le jeu passe avant tout. »",
            "En temps réel, le jeu peut passer avant la souris, le clavier et le son de Windows : gels et grésillements. En haute, aucun gain mesurable. " +
            "Et Unpark ne touche jamais au processus d'un jeu (anti-triche)."),
        new("Touches filtres (FilterKeys) détournées",
            "« Un clavier plus réactif. »",
            "C'est une fonction d'accessibilité, utilisée pour changer la répétition des touches. Les jeux lisent l'appui et le relâchement, pas la répétition : " +
            "aucun effet sur la latence. Unpark coupe seulement son raccourci (Maj droite 8 s), pour qu'il ne s'ouvre pas en pleine partie."),
        new("MSI mode forcé",
            "« Moins de latence des pilotes. »",
            "Les pilotes récents (cartes graphiques, SSD NVMe) l'utilisent déjà quand ils le gèrent. Le forcer sur un pilote qui ne le gère pas " +
            "peut empêcher Windows de démarrer. Le Diagnostic d'Unpark mesure la latence des pilotes, sans rien changer."),
        new("SvcHostSplitThresholdInKB",
            "« Moins de processus svchost. »",
            "Les services sont regroupés dans moins de processus : moins de lignes dans le Gestionnaire des tâches, pas moins de travail. " +
            "Et si un service plante, il emporte tout son groupe."),
        new("Nettoyeurs de registre",
            "« Un registre propre, un PC plus rapide. »",
            "Un registre plus petit ne va pas plus vite, et Microsoft ne prend pas en charge ces outils : une clé supprimée par erreur peut casser un programme ou Windows."),
        new("Effets visuels « performances »",
            "« Windows plus fluide. »",
            "Aucun effet dans un jeu en plein écran : les effets ne concernent que le bureau."),
        new("Plans d'alimentation personnalisés et « miracles » (Bitsum Highest Performance, Performances élevées, Performances optimales/Ultimate)",
            "« Tous les cœurs réveillés, 0 latence, plus de FPS. »",
            "Désactiver le parcage des cœurs n'a pas de gain prouvé en jeu, et le PC consomme plus au repos. " +
            "Windows recommande Équilibré + Meilleures performances. " +
            "Les plans « miracles » coupent parfois aussi les états de repos du processeur : plus de chaleur, et parfois moins de boost sur les processeurs récents. " +
            "Unpark a lui-même retiré ses plans en v1.7.0."),
        new("« Performances maximales » NVIDIA en global",
            "« La carte toujours à fond. »",
            "La carte reste à haute fréquence même au bureau : plus de chaleur et de consommation. En jeu, elle monte déjà toute seule. " +
            "Si un jeu léger saccade parce que la carte baisse sa fréquence, règle-le seulement pour ce jeu."),
        new("Présenter ces réglages comme un gain de ping ou de FPS (carte réseau toujours active, USB toujours actifs)",
            "« Un ping plus stable, une souris plus réactive. »",
            "La carte réseau se réveille en quelques microsecondes, et le ping se compte en millisecondes : aucun gain mesurable. Couper la veille USB " +
            "ne rend pas la souris plus rapide. Unpark propose ces deux réglages dans Réglages manuels → Garder actif, seulement pour éviter de rares " +
            "coupures liées à la veille."),
        new("SSD NVMe « toujours prêt »",
            "« Un SSD plus réactif. »",
            "Aucun gain mesuré sur les chargements ni les FPS : le SSD sort de veille en quelques millisecondes, et Windows ne le met pas en veille " +
            "pendant qu'il travaille."),
        new("Désactiver l'Intégrité de la mémoire, le TPM ou le Démarrage sécurisé",
            "« Quelques % de FPS en plus. »",
            "Le gain va de rien à quelques %, selon le jeu et le PC. Ce sont des protections de sécurité, et Vanguard (Valorant) ou FACEIT peuvent les exiger."),
        new("Désactiver Defender, le pare-feu ou Windows Update",
            "« Moins de choses en fond. »",
            "Aucun gain mesurable en jeu (le Mode Jeu évite déjà les mises à jour pendant la partie), et le PC n'est plus protégé."),
        new("OS custom et playbooks",
            "« Un Windows allégé pour le jeu. »",
            "Ils retirent ou coupent des parties de Windows (services, Defender, mises à jour…). Ça ne s'annule pas d'un clic, et le gain mesuré en jeu est faible. " +
            "Unpark reste sur un Windows normal : ce choix-là se fait à part, en connaissance de cause."),
    ];
}
