# Unpark — Optimisation PC gaming

Petite appli Windows pour optimiser ton PC pour le jeu, **sans rien casser** : avant chaque modification, Unpark sauvegarde le réglage d'origine, et tout s'annule en un clic.

Fonctionne sur **Windows 10 (22H2)** et **Windows 11**, avec un installateur ou en version portable (un seul `.exe`).

- **Site** : https://unpark.fr · **Aide et questions fréquentes** (Windows bloque Unpark ?) : https://unpark.fr/aide · **Discord** : https://discord.unpark.fr
- **Gratuit et libre** : licence [GPL-3.0](LICENSE), sans pub, sans compte. **Aucune donnée envoyée sans ton accord** ([confidentialité](https://unpark.fr/confidentialite)).
- Unpark est conçu et testé par [3vespa](https://github.com/3vespa) ; le code est écrit avec l'aide de l'IA ([Claude Code](https://claude.com/claude-code)).

---

## 1. Télécharger et installer

Deux façons, au choix (sur le site : https://unpark.fr) :

**Installateur (conseillé)** : `Unpark-Setup-vX.Y.Z.exe`
1. Double-clique dessus. **Windows SmartScreen bloque ?** C'est normal : l'appli n'a pas encore de signature Windows (voir [Politique de signature du code](#politique-de-signature-du-code-code-signing-policy) et l'[aide](https://unpark.fr/aide#windows), qui explique aussi le Contrôle intelligent des applications de Windows 11). Clique sur **« Informations complémentaires »**, puis sur **« Exécuter quand même »**, puis **Oui** à la demande d'autorisation.
2. Assistant : **Bienvenue** → **dossier** (par défaut `C:\Program Files\Unpark`) → cases **« Créer un raccourci sur le bureau »** et **« Lancer Unpark à la fin »** → installation → terminé.
3. Unpark est dans le **menu Démarrer** (clic droit → **Épingler à la barre des tâches** pour l'avoir sous la main) et dans **Paramètres → Applications installées**, avec son icône et sa version.
4. Réinstaller par-dessus (nouvelle version téléchargée à la main) met à jour proprement, sans doublon, en gardant tes réglages.

**Version portable** : `Unpark-vX.Y.Z.exe`, un seul fichier, rien à installer. Range-le où tu veux et double-clique dessus (même alerte SmartScreen).

Dans les deux cas, Unpark demande les droits administrateur à chaque lancement : il en a besoin pour changer les réglages de Windows. Les deux versions partagent les mêmes réglages (`%AppData%\Unpark`) : passer de l'une à l'autre ne fait rien perdre.

> Le premier lancement peut prendre 2-3 secondes (l'exe se décompresse).

> **Ton antivirus râle ?** Une appli qui modifie le registre et le plan d'alimentation peut être signalée par erreur. En cas de doute, compare l'empreinte SHA-256 avec celle du site ou des notes de version (PowerShell : `Get-FileHash .\Unpark-Setup-vX.Y.Z.exe` ou `Get-FileHash .\Unpark-vX.Y.Z.exe`).

### Désinstaller

**Paramètres → Applications installées → Unpark → Désinstaller** (version installée) :
1. **« Remettre les réglages Windows comme avant Unpark ? »** : **Oui** lance « Tout annuler » (récapitulatif affiché), **Non** laisse tes réglages tels quels.
2. Question séparée : **supprimer ou garder tes données** (`%AppData%\Unpark` : sauvegarde « Tout annuler », journaux, préférences). Par défaut : garder. Si tu n'as pas remis les réglages, garde-les : sans la sauvegarde, ils ne pourront plus être annulés automatiquement.
3. Unpark, ses raccourcis et son entrée dans les Applications installées sont supprimés. Seuls ses propres fichiers sont effacés, jamais le reste du dossier.

Version portable : fais d'abord **Accueil → Tout annuler** si tu veux remettre tes réglages, puis supprime l'exe.

## 2. Le plus simple : « Gaming en 1 clic »

1. Dans le menu à gauche, ouvre **Gaming en 1 clic**.
2. Regarde la liste « Ce qui va être fait » (tu peux décocher ce que tu ne veux pas).
3. Clique sur **Tout appliquer** : un récapitulatif s'affiche, valide-le.
4. **Point de restauration** : à la première modification, Unpark propose d'en créer un. **Dis oui** (30 s à 1 min). Si Windows indique qu'il en existe déjà un récent, tu peux le garder.
5. À la fin, Unpark propose un nettoyage : tu vois l'espace récupérable avant de confirmer.
6. Si un bandeau orange **« Redémarrage nécessaire »** apparaît en haut, redémarre le PC quand tu peux.

## 3. Ce que fait Unpark

Unpark ne garde que des réglages à l'effet reconnu, et dit honnêtement ce que chacun apporte. Tout est optionnel.

| Réglage | Ce qu'il apporte vraiment | Annulable ? |
| --- | --- | --- |
| **Plan d'alimentation Unpark Performance** (PC fixe) | Gain réel mais modeste : surtout de meilleurs 1 % low dans les jeux limités par le processeur ; souvent nul si la carte graphique limite. Réglages de performance alignés sur le plan « Bitsum Highest Performance » de ParkControl (détail ci-dessous). | ✅ « Revenir à mon ancien plan » ou « Supprimer le plan Unpark » |
| **Unpark Portable** (portable) | Meilleur compromis performances / chaleur : toute la puissance quand un jeu la demande, processeur au repos sinon. Sur batterie, valeurs du plan Équilibré. PC en veille moderne (portable ou fixe) : mode « Meilleures performances » de Windows à la place (voir ci-dessous). | ✅ |
| **Mode frais** (portable, désactivé par défaut) | Moins de chaleur et de bruit, mais moins de performances en jeu. Utile pour la bureautique ou si ton portable surchauffe. | ✅ |
| **Mode Jeu** | Priorité au jeu, pas de mises à jour installées pendant la partie. Effet faible mais réel. | ✅ |
| **Enregistrement en arrière-plan (Game Bar)** | Quelques % de FPS récupérés s'il était actif, rien sinon. | ✅ |
| **Optimisations pour les jeux en fenêtre** (Windows 11) | Latence plus basse en fenêtre sans bordure, Auto HDR et VRR en fenêtré. | ✅ |
| **HAGS** | Nécessaire pour DLSS Frame Generation (RTX 40/50, recommandé seulement là). Ailleurs, effet quasi nul et peut réserver de la mémoire vidéo sur les cartes de 6-8 Go. Redémarrage requis. | ✅ |
| **Accélération de la souris désactivée** | Aucun gain de FPS : rend la visée constante. | ✅ |
| **Économies d'énergie de la carte réseau désactivées** | Coupe Energy Efficient Ethernet, Green Ethernet, Power Saving Mode… (propriétés officielles du pilote, onglet « Avancé »). Effet souvent faible ; un peu plus de consommation sur un portable. La connexion coupe quelques secondes à l'application. | ✅ valeur d'origine de chaque propriété remise |
| **Wi-Fi : roaming réduit et 5 GHz préféré** (décoché par défaut) | La carte cherche moins souvent une autre borne et préfère le 5 GHz. Utile seulement si le PC ne bouge pas et capte bien le 5 GHz ; jamais appliqué à la bande si la carte est en 6 GHz. | ✅ |
| **Vrai arrêt du PC** (décoché par défaut) | **Aucun gain de FPS.** « Arrêter » éteint vraiment Windows au lieu de reprendre un état sauvegardé (démarrage rapide) : démarrage propre, utile après une mise à jour de pilote. PC fixe : veille prolongée coupée (`powercfg /hibernate off`), ce qui coupe aussi le démarrage rapide et supprime `hiberfil.sys` (plusieurs Go libérés). Portable : seulement le démarrage rapide coupé, la veille prolongée est gardée. Démarrage un peu plus long. Diagnostic : ligne « Arrêt du PC ». | ✅ veille prolongée réactivée (même type de fichier), démarrage rapide remis |
| **Dossiers de jeux exclus de l'indexation** (décoché par défaut) | La Recherche Windows n'analyse plus les dossiers de jeux. Effet faible (l'indexeur se met déjà en retrait quand le PC est utilisé) ; proposé seulement si un dossier de jeux est réellement indexé. API officielle de la Recherche Windows, comme « Options d'indexation ». | ✅ règle retirée, dossier de nouveau indexé |
| **Envoi des mises à jour à d'autres PC désactivé** (décoché par défaut) | Optimisation de la distribution : Windows n'envoie plus de morceaux de mises à jour à d'autres PC, la connexion montante reste libre. Les mises à jour arrivent toujours. Stratégie officielle `DODownloadMode = 0` : Paramètres affiche « Certains paramètres sont gérés par votre organisation » sur cette page tant que c'est actif (c'est normal, la mention disparaît avec « Annuler »). | ✅ stratégie retirée |
| **Intégrité de la mémoire désactivée** | 0 à ~10 % selon le processeur et le jeu, **mais moins de sécurité**. Jamais dans le profil 1 clic, avertissement avant. Redémarrage requis. **Bloqué si Riot Vanguard est installé** (voir [Compatibilité anti-triche](#4-compatibilité-anti-triche)). | ✅ (« Annuler » reste toujours possible) |
| **Démarrage** | Windows démarre plus vite ; en jeu, utile seulement si ces programmes consomment en fond. Les programmes des anti-triche et de Sécurité Windows ne peuvent pas être désactivés. | ✅ réactiver remet l'état d'origine |
| **Nettoyage** | Espace disque uniquement, aucun effet sur les FPS (corbeille décochée par défaut). | ❌ fichiers supprimés pour de bon |
| **Optimisation des lecteurs** (page Nettoyage) | Entretien du disque : temps de chargement et longévité, aucun effet direct sur les FPS. TRIM pour un SSD, défragmentation pour un disque dur, jamais de défragmentation sur un SSD. | — entretien normal de Windows ; l'activation de l'optimisation planifiée, elle, est annulable ✅ |
| **Confidentialité** (page Debloat) | **Vie privée, aucun effet sur les FPS.** Réglages de Paramètres → Confidentialité et sécurité : identifiant de publicité, contenu suggéré dans Paramètres, suivi des lancements d'applis, liste des langues pour les sites, dictionnaire personnel de saisie, données de diagnostic facultatives, expériences personnalisées, demandes de commentaires, historique des activités, autorisations des applis (informations de compte, contacts, calendrier, historique des appels, tâches, diagnostics d'application) et envoi P2P des mises à jour. Contacts, calendrier et tâches décochés par défaut, avec un avertissement (Courrier, Calendrier, Outlook, Teams). | ✅ chacun, et « Tout annuler » |
| **Debloat** | Rangement : quasi aucun effet sur les FPS. Seules les applis connues de la liste d'Unpark sont proposées : jamais le Store, la Calculatrice, Photos, le Terminal, les applis Xbox, Sécurité Windows, un jeu (Store / Game Pass) ni une appli inconnue. | ⚠️ réinstallation depuis le Microsoft Store (bouton dans la page) |
| **Diagnostic** | Deux niveaux : **rapide** (30-45 s) et **avancé** (5 min, voir [Diagnostic avancé](#diagnostic-avancé)), avec partage facultatif du rapport (voir [Rapports en ligne](#rapports-en-ligne)). Lecture seule : RAM (XMP/EXPO, double canal), fréquence de l'écran, pilote graphique, erreurs, disques, réseau (voir [Réseau](#réseau-diagnostic-et-gaming))… avec des corrections directement sur la ligne (voir ci-dessous). **« Copier le rapport »** pour Discord. | ✅ la fréquence de l'écran (« Tout annuler ») |
| **Infos système** | Processeur, carte graphique, mémoire, disques… Bouton **« Copier le résumé »**. | — |

### Plan d'alimentation : ce qui est réglé

Créé à partir de **Performances élevées** (comme le plan Bitsum Highest Performance de ParkControl), puis réglé avec les mêmes valeurs que ce plan pour tout ce qui touche aux performances, **sur secteur** :

| Groupe | Valeurs |
| --- | --- |
| Processeur | État minimal et maximal 100 % (cœurs efficaces compris), mode boost Agressif, inactivité du processeur activée (le processeur se repose toujours entre deux tâches) |
| Stationnement des cœurs | Cœurs actifs minimum et maximum 100 % (aucun cœur stationné), seuil de simultanéité 97 %, délais 1 et 20 intervalles, réveil de tous les cœurs possibles, intervalle de contrôle 15 ms |
| Périphériques | PCI Express (ASPM) désactivé, suspension sélective USB activée (valeur de Windows), Wi-Fi en performances maximales, disque dur jamais arrêté |
| Veille | Jamais sur secteur |

Avec 100 % de cœurs actifs minimum, aucun cœur n'est jamais stationné : les réglages fins du stationnement n'ont alors presque plus d'effet, ils sont là pour un plan identique.

Non modifiés (valeurs de Windows) : affichage, luminosité, multimédia, fond d'écran, batterie. Sur batterie, un portable garde les valeurs du plan Équilibré. Le plan s'appelle toujours « Unpark Performance », avec son propre identifiant.

Plan déjà installé par une version précédente : la page **Plan d'alimentation** indique les réglages à mettre à jour ; **Installer et activer** les applique.

### Portables : Unpark Portable, veille moderne et Mode frais

Sur un **portable**, la page Plan d'alimentation propose **Unpark Portable** au lieu d'Unpark Performance (même page, pas de nouveau menu). Sur un PC fixe, rien ne change.

**Détection** : type de boîtier déclaré par le PC (WMI). Boîtier de PC fixe = PC fixe, même avec une batterie (onduleur USB). Boîtier inconnu : présence d'une batterie.

**Unpark Portable** est une copie du plan **Équilibré** (le plan réglé par le constructeur, et le seul toujours présent), réglée ainsi **sur secteur** :

| Paramètre | Valeur | Pourquoi |
| --- | --- | --- |
| État minimal du processeur | 5 % | Au repos, le processeur baisse fréquence et tension : la plus grosse source de chaleur évitée (Unpark Performance : 100 %) |
| État maximal du processeur | 100 % (99 % en Mode frais) | Toute la puissance quand un jeu la demande |
| Mode boost | Agressif | Le turbo démarre tout de suite, sans rester permanent (le processeur redescend au repos) |
| Préférence performances / énergie (EPP) | 20 | Sur les processeurs récents, c'est ce réglage qui pilote la fréquence : réactif, mais le processeur ralentit quand rien ne tourne (Équilibré : ~33 à 50 ; Performances élevées : 0). Absent sur les processeurs plus anciens |
| Cœurs actifs minimum | 50 % | Stationnement modéré : la moitié des cœurs reste prête, les autres dorment au repos et se réveillent quand la charge monte |
| Cœurs actifs maximum | 100 % | Tous les cœurs disponibles en jeu |
| Délai avant de réveiller des cœurs | 1 intervalle | Pas de saccade quand la charge monte |
| États de repos du processeur | Activés | Indispensables pour refroidir |
| Mise en veille, arrêt du disque | Jamais | Pas de veille ni de micro-gel pendant une session de jeu |
| Wi-Fi | Performances maximales | Latence plus stable (déjà la valeur d'Équilibré sur secteur) |

Tout le reste garde la valeur d'Équilibré, notamment **ASPM** (le désactiver fait chauffer pour un gain quasi nul) et la suspension USB. **Sur batterie** : valeurs du plan Équilibré.

Unpark Performance déjà installé sur un portable ? La page affiche **« Un plan plus adapté aux portables existe »** avec un bouton **Passer à Unpark Portable**. Rien ne change sans ce clic.

**Veille moderne** (S0 faible consommation : `powercfg /a` affiche « Veille (Mode faible consommation S0) ») : beaucoup de portables récents, mais aussi des PC fixes (mini-PC, tout-en-un, certaines cartes mères), n'acceptent que le plan Équilibré. Unpark la détecte sur **tous les PC**, portables comme fixes : il ne crée alors aucun plan et règle le **mode d'alimentation de Windows** sur **« Meilleures performances » quand le PC est branché** (Paramètres → Système → Alimentation). Il passe par la même fonction de Windows que Paramètres (`PowerSetActiveOverlayScheme`, mode d'origine lu avec `PowerGetActualOverlayScheme` et remis par « Tout annuler ») : aucune écriture dans le registre. Windows garde un mode séparé pour la batterie : le réglage et son annulation se font donc PC branché (sinon Unpark demande de le brancher). Sur batterie, rien ne change. Le Diagnostic affiche aussi une ligne « Veille moderne », et le plan Équilibré n'y est plus signalé en orange sur ces PC.

Si un plan Unpark doit quand même être créé sur un tel PC, Équilibré est copié en premier, et le plan est retrouvé même quand Windows le cache de la liste des plans. En cas de refus, le message reprend la réponse exacte de `powercfg`.

**Mode frais** (portables seulement, désactivé par défaut) : plafonne l'état maximal du processeur à **99 %**, sur secteur et sur batterie, ce qui coupe le turbo sur la plupart des processeurs. Moins de chaleur et de bruit, mais moins de performances en jeu. Utile pour la bureautique ou si ton portable surchauffe. Il s'applique au plan actif.

**Logiciels du constructeur** (Armoury Crate, Lenovo Vantage, MSI Center, Omen Gaming Hub, Alienware Command Center, PredatorSense / NitroSense, Gigabyte Control Center) : ils gèrent souvent les ventilateurs et les profils de puissance. S'ils sont détectés, la page conseille de régler aussi le profil dans ce logiciel. Unpark ne lutte jamais contre eux : il ne réapplique rien dans ton dos, et si le logiciel change le plan ou le mode, son choix l'emporte.

**Tout annuler** remet l'état d'origine : ancien plan, suppression d'Unpark Portable, mode d'alimentation d'origine, état maximal d'origine si le Mode frais l'avait changé.

Ce qu'Unpark ne fait **jamais**, parce que c'est inutile ou risqué : désactiver Windows Defender, le pare-feu ou Windows Update, « nettoyer la RAM », réglages réseau du registre « anti-ping », désactivation de services au hasard, commandes bcdedit (HPET, dynamic tick…), résolution de la minuterie, effets visuels « performances » (aucun effet en jeu).

### Optimisation des lecteurs (page Nettoyage)

C'est l'outil Windows « Optimiser les lecteurs », dans Unpark :

1. La liste montre chaque lecteur : type (SSD ou disque dur), date de dernière optimisation et état (« OK », « 12 % fragmenté »…).
2. **Analyser** (disques durs seulement, comme dans Windows) mesure la fragmentation sans rien modifier.
3. **Optimiser** ou **Tout optimiser** fait automatiquement le bon traitement : **TRIM** pour un SSD, **défragmentation** pour un disque dur. Un SSD n'est **jamais** défragmenté. Un lecteur de type inconnu (clé USB, disque virtuel) n'est pas touché.
4. Une barre de progression s'affiche dans la ligne du lecteur ; tu peux continuer à utiliser le PC, ou cliquer sur **Arrêter** (sans risque pour tes fichiers).
5. En bas : l'**optimisation planifiée** de Windows (activée et sa fréquence). Si elle est coupée, **Activer** la relance ; c'est annulable.

Entretien du disque : temps de chargement et longévité, aucun effet direct sur les FPS.

### Diagnostic avancé

Disponible dans la pré-version **v1.4.0** (page Diagnostic, bouton « Diagnostic avancé (5 min) »). Lecture seule : rien n'est modifié sur le PC.

- Fait tout le diagnostic rapide, puis teste sous charge, avec des **calculs vérifiés** (toute erreur = composant instable) :
  - **processeur** (1 cœur puis tous les cœurs) : score, fréquence atteinte, bridage signalé par Windows, **température** (lue dans HWiNFO s'il est lancé, sinon zone thermique de Windows ; aucun pilote installé), arrêt automatique si elle dépasse la limite du processeur ;
  - **RAM** : débit comparé à un repère selon la plateforme, latence, test de la mémoire libre ;
  - **carte graphique** (DirectX 11, environ 1 min) : score, et sur les cartes NVIDIA fréquence comparée au boost prévu, température, arrêt si elle devient trop chaude ;
  - **SSD de Windows** : fichier temporaire de 1 Go écrit, relu, vérifié puis supprimé ; débit comparé à la fiche du SSD et au lien PCIe réel ;
  - **erreurs matérielles (WHEA)** signalées par Windows pendant le test.
- Refusé si un jeu est ouvert (Unpark lit seulement les noms des processus), portable obligatoirement sur secteur, bouton **Arrêter** à tout moment.
- Vert / orange / rouge par composant, **historique local** des 20 derniers tests et comparaison avec le précédent ; un score faussé par un programme en arrière-plan ou un SSD chaud est signalé et n'est pas comparé.

### Rapports en ligne

Disponible dans la pré-version **v1.4.0**. **Rien n'est envoyé sans ton clic.**

- **« Partager le rapport »** (page Diagnostic) montre l'aperçu exact de ce qui partira et propose trois cases séparées : créer un lien privé `unpark.fr/r/…` (pour demander de l'aide), ajouter ta config et tes scores aux statistiques Unpark (décochée par défaut), afficher une version réduite dans les [derniers rapports publics](https://unpark.fr/rapports) (décochée par défaut).
- Retirés avant l'envoi : nom du PC, nom d'utilisateur, adresses IP et MAC, chemins de fichiers, nom de la connexion réseau, dossiers de jeux.
- **« Mes rapports en ligne »** : tes envois, avec **Supprimer** (sans compte : un code de suppression est gardé chiffré sur ton PC). Code perdu : contact@unpark.fr.
- Un rapport reste en ligne jusqu'à ce que tu le supprimes, et il est effacé tout seul après 1 an sans être ouvert. Détails : https://unpark.fr/confidentialite.

### Corrections en un clic dans le Diagnostic

Sur la ligne du problème, sans changer de page :

- **Fréquence de l'écran** : si un écran tourne en dessous de sa fréquence maximale (à sa résolution actuelle), un bouton **« Passer à X Hz »**. Comme dans Windows, une fenêtre **« Garder cette fréquence ? »** s'affiche avec un compte à rebours de **15 secondes** : sans réponse (par exemple si l'écran devient noir), l'ancienne fréquence revient toute seule. Entrée ou Échap reviennent aussi en arrière : il faut cliquer sur **Garder**. Chaque écran a son bouton. **Tout annuler** remet la fréquence d'avant Unpark.
- **XMP / EXPO désactivé** : impossible à changer depuis Windows. Le bouton **« Comment l'activer ? »** déplie un mini-guide selon ta carte mère (ASUS, MSI, Gigabyte, ASRock…) : touche pour entrer dans le BIOS, où trouver le réglage et son nom (XMP, EXPO, D.O.C.P., A-XMP). En cas d'instabilité, désactive-le. Sur un PC de marque (Dell, HP, Lenovo…) ou un portable, le guide indique que le réglage n'est souvent pas disponible.
- **Pilote graphique ancien** : **« Mettre à jour »** ouvre la page officielle de NVIDIA, AMD ou Intel selon ta carte. Unpark ne télécharge et n'installe jamais de pilote.
- **Intégrité de la mémoire désactivée alors que Riot Vanguard est installé** : ligne en **orange** avec un bouton **« Réactiver »**. Si c'est Unpark qui l'avait désactivée, le bouton annule ce réglage (valeur d'origine remise, redémarrage nécessaire). Sinon, Unpark n'y touche pas lui-même : il ouvre **Sécurité Windows → Isolation du noyau**, où tu la réactives. Le rapport copié le signale aussi. Si elle est activée, la ligne est verte et Unpark ne propose pas de la désactiver.

### Fluidité en jeu (Diagnostic et Gaming)

Lignes ajoutées au Diagnostic (lecture seule, sans nouveau menu) :

- **Écran** : fréquence d'actualisation variable de Windows (Paramètres → Graphiques ; le réglage n'apparaît qu'avec un écran compatible) et **conseil sur le limiteur de FPS** qui n'impose rien : illimité pour la latence la plus basse (conseillé en compétitif quand le PC dépasse largement la fréquence de l'écran, avec Reflex s'il existe), ou limité 2 à 3 FPS sous la fréquence de l'écran seulement avec G-Sync / FreeSync ou en cas de saccades (limiteur du jeu en priorité).
- **Carte graphique** : place occupée par le **cache de shaders** du pilote, avec un conseil (NVIDIA : « Taille du cache du shader » à 10 Go si le disque a la place ; AMD : vérifier que le cache est activé). Unpark ne lit ni ne change ce réglage du pilote. Sur les portables à deux cartes, la carte choisie pour chaque **jeu détecté** (Paramètres → Graphiques) : orange si un jeu est forcé sur « Économie d'énergie ».
- **Stockage** : jeux sur disque dur, pour Steam, Epic, **Riot (Valorant, LoL), Battle.net, EA app, Ubisoft Connect et Xbox**.
- **Windows** : optimisations pour les jeux en fenêtré, captures de la Xbox Game Bar (orange si l'enregistrement en arrière-plan est actif), accélération de la souris, rappel « Ne pas déranger pendant les jeux » (Windows ne documente pas ce choix : bouton vers Paramètres → Notifications, Unpark ne le change pas), **overlays et programmes lourds** en cours (Discord, overlay NVIDIA, AMD Software, RivaTuner, Afterburner, OBS, Overwolf, Medal, Wallpaper Engine, logiciels RGB…) avec où les régler dans leurs propres paramètres, et dossiers de jeux indexés par la Recherche Windows.

Les corrections passent par les réglages déjà présents dans **Gaming** (jeux en fenêtré, captures de la Game Bar, souris décochée par défaut) et par le nouveau réglage « Dossiers de jeux exclus de l'indexation ». Pas de minuteur système (timer resolution), pas de priorité forcée sur le jeu, aucun réglage des overlays ou des jeux modifié par Unpark.

### Confidentialité (page Debloat)

Section « Confidentialité » en bas de la page Debloat, sans nouveau menu, présentée comme de la **vie privée** : aucun de ces réglages ne change les FPS.

- Mêmes valeurs que Paramètres → Confidentialité et sécurité (profil du compte connecté pour les réglages de l'utilisateur, `ConsentStore` pour les autorisations des applis). Données de diagnostic facultatives : `AllowTelemetry = 1` (« obligatoires seulement »). Historique des activités : stratégie officielle `PublishUserActivities` / `UploadUserActivities` (Paramètres peut alors afficher « géré par votre organisation »).
- **Compte connecté** (v1.4.1) : les réglages « utilisateur » (Confidentialité, Mode Jeu, Game Bar, jeux en fenêtre, souris, programmes au démarrage, applis du Debloat) vont dans le profil du compte connecté à la session Windows, celui que lit Paramètres (`HKEY_USERS\<SID>`), même quand Unpark est élevé sous un autre compte (compte standard qui tape le mot de passe d'un administrateur, ou « Protection administrateur » de Windows 11). Le journal l'indique au démarrage (« Compte d'Unpark (élevé) : … ; compte connecté : … »).
- **Vérification** (v1.4.1) : après chaque réglage appliqué, Unpark relit l'état à la source que lit Windows (registre du compte connecté, plan d'alimentation, propriétés de la carte réseau, tâches planifiées…). Si rien n'a changé, c'est une erreur claire (« Windows n'a pas pris en compte la modification… »), jamais un succès, et ce qui a été écrit est annulé. Même chose pour les applis du Debloat : une appli encore installée après le retrait est signalée en échec.
