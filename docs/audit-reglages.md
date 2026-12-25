# Audit des réglages et actions d'Unpark (v1.6.2, code de `main` + travail en cours v1.6.3)

Date : 25/12/2026. Audit en lecture seule : aucun réglage ni texte n'a été modifié.

**Méthode** : chaque réglage a été relu dans le code (`src/Unpark.Core`), avec ce qu'il écrit réellement, son texte
dans l'appli et la façon dont il s'annule. « Gain réel » distingue :
- **mesurable** : effet documenté par Microsoft ou mesuré par des tests publics ;
- **faible / non mesuré** : effet plausible, mais sans mesure publique sérieuse ;
- **aucun** : confort, vie privée ou espace disque, sans effet sur les performances.

**Verdicts** : **GARDER** (honnête et utile), **REFORMULER** (garder, mais changer le texte, la condition ou le mode),
**RETIRER** (à enlever : sans gain, ou contraire aux règles d'Unpark).

Règles de référence : `CLAUDE.md` (honnête, pas de placebo, « Windows sain », réversible, compatible anti-triche,
réglages officiels seulement).

---

## Résumé

| Verdict | Nombre | Éléments |
|---|---|---|
| RETIRER | 3 | Xbox Game Bar dans les applis à retirer ; « Mise en veille : Jamais » dans le plan Unpark Performance ; SysMain désactivé (Maximal) |
| REFORMULER | 8 | Plan Unpark Performance (X3D à deux CCD, texte « à pleine vitesse ») ; économies d'énergie de la carte réseau (sortir du Recommandé) ; Widgets (stratégie refusée sur 26H2) ; stockage réservé ; WSearch ; SSD NVMe toujours prêt ; Enregistrement en arrière-plan (chiffre sans source) ; Écran bleu détaillé (24H2 non vérifié) |
| GARDER | tout le reste | voir les tableaux |

Aucun texte de l'interface ne promet un « boost » ou des « +FPS » chiffrés sans réserve. Le site dit même
« Pas de promesse de +50 FPS ». Les quelques formulations à revoir sont dans la partie 9.

---

## 1. Jeux et performances (page Réglages, mode Recommandé)

| Réglage | Ce qu'il fait | Gain réel | Risque | Verdict |
|---|---|---|---|---|
| Mode Jeu (`gaming.gamemode`) | `AutoGameModeEnabled=1` (valeur par défaut de Windows) | Faible mais réel : priorité au jeu, pas d'installation de mises à jour pendant la partie (Microsoft). Indispensable au pilote 3D V-Cache d'AMD | Aucun : c'est la valeur de Windows | GARDER |
| Enregistrement en arrière-plan désactivé (`gaming.gamedvr`) | `GameDVR_Enabled=0`, `AppCaptureEnabled=0` | Mesurable seulement s'il était actif (encodage vidéo continu) | Perte de « Enregistrer ce qui vient de se passer » | REFORMULER : « quelques % de FPS » n'a pas de source chiffrée ; dire « coûte des performances s'il était actif (encodage vidéo en continu) » |
| Optimisations pour les jeux en fenêtre (`gaming.windowedgames`) | `SwapEffectUpgradeEnable=1` (Windows 11 22H2+) | Mesurable : flip model, latence plus basse, Auto HDR et VRR en fenêtré (blog DirectX de Microsoft) | Rare : un vieux jeu DX10/11 peut mal réagir ; s'annule | GARDER |
| HAGS (`gaming.hags`) | `HwSchMode=2`, redémarrage | Mesurable seulement pour DLSS Frame Generation (RTX 40/50) ; sinon quasi nul (texte déjà honnête) | Faible ; recommandé seulement sur RTX 40/50 | GARDER |
| Accélération de la souris désactivée (`gaming.mouseaccel`) | Coupe « Améliorer la précision du pointeur » | Aucun gain de FPS (dit dans le texte) ; visée constante hors entrée brute | Aucun | GARDER |
| Raccourcis d'accessibilité coupés (`gaming.accessibilityshortcuts`) | Coupe Maj ×5, Maj droite 8 s, Verr Num 5 s | Confort : plus de fenêtre en pleine partie | Aucun : les fonctions restent dans Paramètres | GARDER |
| Intégrité de la mémoire désactivée (`gaming.memoryintegrity`) | Coupe HVCI, avec avertissement ; jamais dans le Recommandé ; bloqué si Vanguard est installé | Variable : de 0 à quelques % selon les tests publics ; Microsoft reconnaît un impact sur certaines configurations | Élevé : sécurité, anti-triche (VAN: RESTRICTION) | GARDER (option, avertissement et blocage Vanguard déjà en place) |
| Économies d'énergie de la carte réseau (`network.nicpowersaving`) | Coupe EEE / Green Ethernet sur les cartes connectées | Non mesurable : le réveil d'EEE se compte en microsecondes, le ping en millisecondes | Coupure de quelques secondes pendant l'application ; un peu plus de consommation sur portable | REFORMULER : le sortir du mode Recommandé (option décochée), comme Park OS (« aucun gain mesurable ») |
| Wi-Fi : roaming réduit, 5 GHz préféré (`network.wifiroaming`) | Propriétés officielles du pilote Wi-Fi | Réel mais ponctuel : moins de pics de ping dus aux recherches de borne | Moins bon passage d'une borne à l'autre si le PC bouge | GARDER (déjà optionnel) |
| Envoi des mises à jour à d'autres PC désactivé (`network.deliveryoptimization`) | Stratégie `DODownloadMode=0` | Faible : connexion montante libérée pendant un téléchargement de mise à jour | Paramètres affiche « géré par l'organisation » (texte déjà clair) | GARDER (optionnel) |
| Dossiers de jeux exclus de l'indexation (`gaming.searchindex`) | Retire les dossiers de jeux des emplacements indexés | Faible (dit dans le texte) | Recherche de fichiers dans ces dossiers plus lente | GARDER (optionnel) |

## 2. Alimentation

| Réglage | Ce qu'il fait | Gain réel | Risque | Verdict |
|---|---|---|---|---|
| Plan Unpark Performance (PC fixe) | Copie d'un plan Windows : cœurs actifs 100 % (parcage coupé), état minimal 100 %, boost Agressif, ASPM coupé, disque dur jamais arrêté, **mise en veille : jamais**, états de repos gardés | Faible à modeste : surtout les 1 % low dans les jeux limités par le processeur ; souvent nul si la carte graphique limite (texte déjà honnête) | **X3D à deux CCD (7900X3D, 7950X3D, 9900X3D, 9950X3D)** : AMD et de nombreux retours indiquent que le placement des jeux sur le bon CCD repose sur le parcage des cœurs du plan **Équilibré** ; un plan qui le coupe peut faire baisser les performances. Consommation au repos plus élevée | REFORMULER : sur un X3D à deux CCD, ne pas proposer ce plan (garder Équilibré) ou au moins avertir. Le site dit « prêts à pleine vitesse » : dire plutôt « ne se mettent plus en veille » |
| — sous-réglage « Mise en veille : jamais » | `STANDBYIDLE=0` sur secteur | **Aucun** pour le jeu | Le PC fixe ne se met plus jamais en veille : consommation, et l'utilisateur ne s'y attend pas (le site dit « Affichage et luminosité ne sont pas touchés ») | **RETIRER** du plan (garder la valeur du plan Windows copié) |
| Plan Unpark Portable | Parcage modéré (50 %), état minimal 5 %, boost Agressif, Équilibré sur batterie | Modeste : performances quand un jeu les demande | Faible | GARDER |
| « Meilleures performances » sur secteur (veille moderne) | Mode d'alimentation de Windows, comme Paramètres | Réel sur portable (limites de puissance plus hautes) | Chaleur et bruit ; rien sur batterie | GARDER |
| Mode frais | Mode d'alimentation « économie » / refroidissement | Aucun gain : c'est un choix de confort (texte honnête) | Moins de performances | GARDER |
| Vrai arrêt du PC (`power.trueshutdown`) | Coupe le démarrage rapide ; sur PC fixe, coupe aussi la veille prolongée (hiberfil.sys supprimé) | Aucun gain de FPS (dit) ; démarrage propre, plusieurs Go libérés sur PC fixe | Démarrage un peu plus long | GARDER |
| Redémarrer dans le BIOS (v1.6.3 en test) | `shutdown /r /fw /t 0` après confirmation | Aucun : outil | Aucun (confirmation, message si pas d'UEFI) | GARDER |

## 3. Confidentialité (page Réglages, mode Recommandé)

Aucun de ces réglages n'a d'effet sur les FPS, et la carte le dit (« C'est de la vie privée : aucun effet sur les FPS »).
Ils sont tous réversibles et passent par des valeurs ou des stratégies documentées.

| Réglage | Ce qu'il fait | Risque | Verdict |
|---|---|---|---|
| Identifiant de publicité | `AdvertisingInfo\Enabled=0` | Aucun | GARDER |
| Contenu suggéré dans Paramètres | 3 valeurs `SubscribedContent-*` | Aucun | GARDER |
| Applis sponsorisées installées automatiquement | `SilentInstalledAppsEnabled` et 2 autres à 0 | Aucun | GARDER |
| Suivi des lancements d'applis | `Start_TrackProgs=0` | Perte de « Les plus utilisées » (dit) | GARDER |
| Liste des langues cachée aux sites | `HttpAcceptLanguageOptOut=1` | Aucun | GARDER |
| Dictionnaire personnel de saisie | 4 valeurs `InputPersonalization` | Suggestions de saisie moins personnalisées (dit) | GARDER |
| Données de diagnostic facultatives | `AllowTelemetry=1` (niveau obligatoire), note Famille | Aucun : niveau prévu par Microsoft | GARDER |
| Expériences personnalisées | `TailoredExperiencesWithDiagnosticDataEnabled=0` | Aucun | GARDER |
| Demandes de commentaires : jamais | `NumberOfSIUFInPeriod=0` | Aucun | GARDER |
| Programme d'amélioration (CEIP) | Stratégie officielle | Aucun | GARDER |
| Envoi de ce que tu écris et tapes | Valeur de Paramètres | Aucun | GARDER |
| Historique des activités | Stratégie officielle | Paramètres peut afficher « géré » (dit) | GARDER |
| Recherche web Bing, points forts, recherche cloud | Valeurs de Paramètres et stratégies | Plus de résultats web dans Démarrer (dit) | GARDER |
| Menu Démarrer : recommandations, suggestions, fichiers récents | Valeurs de Paramètres | Aucun | GARDER |
| Astuces de l'écran de verrouillage, astuces de Windows | Valeurs de Paramètres | Aucun | GARDER |
| Recall : captures désactivées | Stratégie officielle, Recall non désinstallé | Aucun | GARDER |
| Reconnaissance vocale en ligne | Valeur de Paramètres | Dictée en ligne indisponible | GARDER |
| Edge : diagnostic et recommandations | Stratégies Edge | Edge affiche « géré par votre organisation » (à vérifier dans le texte de la ligne) | GARDER |
| Autorisations des applis (compte, contacts, calendrier, appels, tâches, diagnostics) | `ConsentStore\…\Value=Deny` dans HKCU (bouton « applis » de Paramètres) | Une appli du Store qui en a besoin le demande ; s'annule | GARDER |
| Tâches de télémétrie (7 tâches) | Désactivées, jamais supprimées ; tâches absentes ignorées (ProgramDataUpdater n'existe plus sur 26H2) | Aucun | GARDER |
| Tâche Compatibility Appraiser | Désactivée (décochée par défaut) | Windows refait la vérification avant une grosse mise à jour (dit) | GARDER |

## 4. Applis Microsoft : « Désactiver sans désinstaller »

| Réglage | Ce qu'il fait | Gain réel | Risque | Verdict |
|---|---|---|---|---|
| Widgets désactivés | Stratégie `Dsh\AllowNewsAndInterests=0` | Un ou deux processus de moins | **Sur Windows 11 26H2, cette stratégie est refusée** par la protection UCPD (constaté en VM pour Park OS, et signalé par ReviOS #243 et Winhance #780) : le réglage peut afficher « échoué » ou ne rien faire | REFORMULER : vérifier sur 26H2, et sinon dire clairement « non disponible sur cette version » au lieu d'échouer |
| Actualités et centres d'intérêt (Windows 10) | Stratégie `EnableFeeds=0` | Un processus de moins | Aucun | GARDER |
| Edge en arrière-plan / Démarrage rapide d'Edge / Barre latérale | Stratégies Edge | Moins de processus msedge au repos (mesuré pour Park OS : 7 msedge par le démarrage anticipé) | « Géré par votre organisation » (dit) | GARDER |
| Applis du Store en arrière-plan | Stratégie `LetAppsRunInBackground=2`, avec avertissement | Quelques processus de moins | Plus de notifications ni d'alarmes des applis du Store (dit) | GARDER |
| Click to Do (Copilot+) | Stratégie officielle | Aucun en jeu | Aucun | GARDER |

## 5. Services Windows : « Remettre par défaut » (Diagnostic)

Ces lignes **annulent** les réglages placebo d'autres optimiseurs : Prefetch, maintenance automatique, Game Bar,
Network Throttling, SvcHostSplitThresholdInKB, Nagle, MMCSS « Games », délais d'arrêt, services DPS, Spooler, SysMain,
RmSvc et WSearch, optimisation de la distribution, jeux en fenêtré, optimisation planifiée des lecteurs.
Gain : un Windows remis dans son état prévu. Risque : aucun. **Verdict : GARDER**, c'est le cœur de « Windows sain ».

## 6. Mode Maximal (choix explicite, point de restauration, liste protégée)

| Élément | Ce qu'il fait | Gain réel | Risque | Verdict |
|---|---|---|---|---|
| « Fin de tâche » au clic droit | Option de Paramètres → Pour les développeurs | Confort | Aucun | GARDER |
| Écran bleu détaillé | `CrashControl\DisplayParameters=1` | Diagnostic d'un écran bleu | Aucun ; effet sur 24H2+ non vérifié (dit) | REFORMULER : vérifier sur 26H2, sinon le marquer « sans effet sur cette version » |
| Télémétrie de PowerShell 7 | Variable `POWERSHELL_TELEMETRY_OPTOUT` (méthode Microsoft) | Vie privée | Aucun | GARDER |
| Brave allégé | 8 stratégies Brave | Vie privée, confort | « Géré par votre organisation » (dit) ; emplacement de la clé à vérifier dans `brave://policy` | GARDER (vérification déjà notée) |
| Accueil et Galerie retirés de l'Explorateur | 3 valeurs, ouvre sur « Ce PC » | Aucun (dit) | Perte des récents de l'Accueil (dit) | GARDER |
| Transparence coupée | Interrupteur de Paramètres | Très faible, surtout sur GPU intégré (dit) | Visuel seulement | GARDER |
| Localisation coupée | Stratégie `DisableLocation` + lfsvc désactivé | Vie privée | Météo locale, Localiser mon appareil, fuseau automatique (dit) ; « géré » | GARDER |
| Applis compagnons bloquées | Stratégie `PreventDeviceMetadataFromNetwork` | Aucun | Logiciel des périphériques à télécharger soi-même (dit) | GARDER |
| Edge allégé | 5 stratégies Edge | Confort | « Géré » (dit) | GARDER |
| Stockage réservé désactivé | `DISM /Set-ReservedStorageState /State:Disabled` | Aucun : environ 7 Go d'espace | Selon Microsoft, le stockage réservé sert à ce que les mises à jour s'installent sans manquer de place : sur un disque presque plein, une mise à jour peut échouer (0x80070070) | REFORMULER : dire ce risque dans le texte, et ne le proposer que si le disque système est presque plein |
| Effets visuels allégés | « Paramètres personnalisés », miniatures, déplacement des fenêtres et polices gardés | Aucun en jeu (le site le dit) ; un peu de fluidité sur un PC modeste | Visuel | GARDER (texte à garder honnête : « confort, pas de gain en jeu ») |
| DiagTrack désactivé | Service | Moins d'envois et d'activité en fond ; pas de gain de FPS | Aucun pour Update, Store, Defender (UserDiag : préférence) | GARDER |
| TrkWks, MapsBroker, StorSvc en manuel | Services | Un processus de moins au démarrage | Aucun : redémarrent à la demande | GARDER |
| PcaSvc en manuel | Service | Un processus de moins | Plus d'aide de compatibilité (dit) | GARDER |
| Spooler désactivé | Seulement sans imprimante physique | Un processus de moins | Plus d'impression ni de PDF (dit) | GARDER |
| SharedAccess désactivé | Service | Aucun mesurable | Plus de point d'accès mobile (dit) | GARDER |
| WSearch désactivé (rouge) | Service | Seulement sur un **disque dur** (moins d'activité disque) ; aucun sur SSD (dit) | Recherche très lente, Outlook ne trouve plus rien (dit) | REFORMULER : ne le proposer que si le disque système est un disque dur |
| **SysMain désactivé** (orange) | Service | Aucun gain de FPS mesurable sur SSD (dit dans le texte) | Démarrages plus lents (dit) | **RETIRER** : Unpark classe lui-même la désactivation de SysMain comme placebo (`CLAUDE.md`, Diagnostic). À défaut, ne le proposer qu'avec un disque dur **et** 8 Go de RAM ou moins |
| Programmes de mise à jour tiers en manuel | Google, Adobe, edgeupdate | Quelques services de moins au démarrage | Mises à jour encore faites, mais plus tard (UserDiag le signale pour edgeupdate) | GARDER |
| SSD NVMe toujours prêt | Tolérance de latence NVMe à 0 | Non mesuré : « gain possible sur les temps de chargement » sans mesure | SSD plus chaud, quelques watts au repos (dit) | REFORMULER : à mesurer (temps de chargement avant/après) ; sans mesure, dire « effet non mesuré » ou le retirer |
| Veille sélective USB désactivée | Plan Unpark Performance | Seulement pour un périphérique USB qui se coupe ou grésille (dit) | Microsoft déconseille de la couper (dit) | GARDER |
| Applis au démarrage (liste) | Désactive l'entrée choisie, rien coché | Démarrage plus rapide selon les programmes | Aucun : réversible | GARDER |
| Retrait des applis Microsoft (19 « Recommandées » et les optionnelles) | Désinstallation par l'API officielle, « Définitif », point de restauration | Aucun en jeu ; rangement (dit) | Non annulable par « Tout annuler » (dit) ; réinstallables depuis le Store | GARDER, **sauf la ligne suivante** |
| **Xbox Game Bar dans la liste des applis à retirer** | `Microsoft.XboxGamingOverlay`, proposée décochée | Aucun | **Contraire à la règle 4 de `CLAUDE.md`** (« Toujours garder … Game Bar ») ; casse Win + G, les captures, et certains jeux ouvrent une fenêtre « ms-gamebar » (constaté pour Park OS) | **RETIRER** de la liste (la passer en « Jamais proposée ») |

## 7. Outils

| Outil | Ce qu'il fait | Gain réel | Risque | Verdict |
|---|---|---|---|---|
| Nettoyage (TEMP utilisateur, Windows\Temp, cache de Windows Update, corbeille) | Fichiers de plus de 2 h ; `%TEMP%\.net` protégé ; Windows Update mis en pause puis relancé | Espace disque, aucun effet sur les FPS (dit) | Corbeille vidée définitivement (à garder bien visible) | GARDER |
| Optimisation des lecteurs (TRIM / défragmentation) | Outils de Windows | Entretien (dit) | Aucun | GARDER |
| Démarrage | Active ou désactive les programmes au démarrage | Démarrage plus rapide | Aucun : réversible | GARDER |
| Fréquence d'actualisation de l'écran (Diagnostic) | Passe l'écran à sa plus haute fréquence, avec « Garder cette fréquence ? » comme Windows | Mesurable : 60 → 144 Hz est un vrai gain de fluidité | Aucun | GARDER |
| Points de restauration | Avant le Maximal (obligatoire) | Sécurité | Aucun | GARDER |
| Diagnostic rapide et avancé (latence DPC par ETW, souris Raw Input, réseau) | Lecture seule ; avancé refusé si un jeu est ouvert | Information | Aucun pilote noyau ; session ETW arrêtée (testé avec Valorant) | GARDER |
| Rapports partagés | Facultatif, anonymisé | Aide au support | Aucun envoi sans accord | GARDER |

## 8. Réglages anciens gardés seulement pour « Tout annuler »

`gaming.visualfx` (effets visuels « performances ») et « Lancer le mode dynamique avec Windows » ne sont plus
proposés : ils servent seulement à défaire ce qu'une ancienne version avait appliqué. **GARDER** (nécessaires à la
réversibilité).

## 9. Textes qui promettent trop (ou pas assez précis)

Aucune mention « boost », « +X FPS » ou « booster ». Les textes sont globalement prudents. À revoir :

| Où | Texte actuel | Problème | Proposition |
|---|---|---|---|
| Site, carte « Plan d'alimentation » | « garde tous les cœurs … actifs et prêts à pleine vitesse » | Laisse croire à un gain de vitesse permanent ; ne parle pas de la veille coupée | « garde tous les cœurs actifs (pas de mise en veille des cœurs) » et retirer la veille du plan (partie 2) |
| Page Plan d'alimentation (portable) | « il garde le processeur à fond en permanence » | Exagéré : les états de repos restent actifs | « il garde le processeur à 100 % minimum en permanence » |
| Enregistrement en arrière-plan | « quelques % de FPS récupérés » | Chiffre sans source | « coûte des performances s'il était actif » |
| Mode Recommandé | « Sans risque » | Vrai pour la réversibilité, mais le plan Unpark Performance peut gêner un X3D à deux CCD | Ajouter la condition X3D (partie 2), puis garder « Sans risque » |
| SSD NVMe toujours prêt | « Gain possible sur les temps de chargement » | Aucune mesure | « Effet non mesuré » tant qu'aucune mesure n'est faite |

---

## Sources

- Microsoft, mode Jeu, HAGS, intégrité de la mémoire et VMP : conseils de Microsoft repris par
  [Tom's Hardware](https://www.tomshardware.com/news/microsoft-windows-11-gaming-boost-tips) et
  [TechSpot](https://www.techspot.com/news/96246-microsoft-releases-guide-to-optimize-windows-11-gaming-performance.html) ;
  mesures contradictoires : [Tom's Hardware (benchmarks VBS/HVCI)](https://www.tomshardware.com/uk/news/windows-11-gaming-benchmarks-performance-vbs-hvci-security),
  [PCWorld](https://www.pcworld.com/article/541137/tested-does-windows-11-nuke-gaming-performance.html).
- Stockage réservé : [Microsoft Learn, DISM Storage Reserve](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/dism-storage-reserve?view=windows-11) ;
  risque d'échec des mises à jour : [NinjaOne](https://www.ninjaone.com/blog/enable-or-disable-reserved-storage-windows-11/).
- Ryzen X3D à deux CCD et plan Équilibré (pas de page AMD trouvée, consigne largement rapportée) :
  [WindowsForum](https://windowsforum.com/news/amd-ryzen-dual-ccd-x3d-gaming-why-windows-balanced-power-plan-matters.449796/?amp=1),
  [HWBusters](https://hwbusters.com/cpu/amd-ryzen-9-7950x3d-core-parking-problem-solution/),
  [forum AMD](https://community.amd.com:443/t5/pc-processors/7950x3d-ryzen-master-and-core-parking-problem/m-p/591237),
  [wiki VRChat](https://wiki.vrchat.com/wiki/AMD_X3D_Series_Processors).
- Widgets sur 26H2 (stratégie refusée) : test en VM de Park OS (PLAN Park OS, v0.1.2), ReviOS #243, Winhance #780.
- Game Bar : règle 4 de `CLAUDE.md` ; fenêtre « ms-gamebar » sans Game Bar constatée pour Park OS (v0.1.20).
