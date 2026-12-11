# Unpark — Optimisation PC gaming

Petite appli Windows pour optimiser ton PC pour le jeu, **sans rien casser** : avant chaque modification, Unpark sauvegarde le réglage d'origine, et tout s'annule en un clic.

Fonctionne sur **Windows 10 (22H2)** et **Windows 11**, avec un installateur ou en version portable (un seul `.exe`).

- **Site** : https://unpark.fr · **Aide et questions fréquentes** (Windows bloque Unpark ?) : https://unpark.fr/aide · **Discord** : https://discord.unpark.fr
- **Gratuit et libre** : licence [GPL-3.0](LICENSE), sans pub, sans compte. **Aucune donnée envoyée sans ton accord** ([confidentialité](https://unpark.fr/confidentialite)).
- Application gérée par Vespa.

---

## 1. Télécharger et installer

Deux façons, au choix (sur le site : https://unpark.fr) :

**Installateur (conseillé)** : `Unpark-Setup-vX.Y.Z.exe`
1. Double-clique dessus. **Windows SmartScreen bloque ?** C'est normal : l'appli n'a pas encore de signature Windows (voir [Politique de signature du code](#politique-de-signature-du-code-code-signing-policy) et l'[aide](https://unpark.fr/aide#windows), qui explique aussi le Contrôle intelligent des applications de Windows 11). Clique sur **« Informations complémentaires »**, puis sur **« Exécuter quand même »**, puis **Oui** à la demande d'autorisation.
2. Assistant : **Bienvenue** → **dossier** (par défaut `C:\Program Files\Unpark`) → cases **« Créer un raccourci sur le bureau »** et **« Lancer Unpark à la fin »** → installation → terminé.
3. Unpark est dans le **menu Démarrer** (clic droit → **Épingler à la barre des tâches** pour l'avoir sous la main) et dans **Paramètres → Applications installées**, avec son icône et sa version.
4. Réinstaller par-dessus (nouvelle version téléchargée à la main) met à jour proprement, sans doublon, en gardant tes réglages.

**Version portable** : `Unpark-vX.Y.Z.exe`, un seul fichier, rien à installer. Range-le où tu veux et double-clique dessus (même alerte SmartScreen).

Dans les deux cas, Unpark demande les droits administrateur à chaque lancement : il en a besoin pour changer les réglages de Windows. Les deux versions partagent les mêmes données : sauvegarde « Tout annuler » dans `C:\ProgramData\Unpark\sauvegardes\<ton compte>` (dossier protégé, modifiable seulement par les administrateurs), journaux et préférences dans `%AppData%\Unpark`. Passer de l'une à l'autre ne fait rien perdre.

**Compte standard ?** Si tu tapes le mot de passe d'un autre compte (administrateur) au lancement, ou si la « Protection administrateur » de Windows 11 est activée, Unpark applique quand même les réglages à **ton** compte (celui de la session ouverte) : c'est ce que lit Paramètres. Chaque réglage est relu après l'application : si Windows ne l'a pas pris en compte, Unpark affiche une erreur au lieu d'un succès.

> Le premier lancement peut prendre 2-3 secondes (l'exe se décompresse).

> **Ton antivirus râle ?** Une appli qui modifie le registre et le plan d'alimentation peut être signalée par erreur. En cas de doute, compare l'empreinte SHA-256 avec celle du site ou des notes de version (PowerShell : `Get-FileHash .\Unpark-Setup-vX.Y.Z.exe` ou `Get-FileHash .\Unpark-vX.Y.Z.exe`).

### Désinstaller

**Paramètres → Applications installées → Unpark → Désinstaller** (version installée) :
1. **« Remettre les réglages Windows comme avant Unpark ? »** : **Oui** lance « Tout annuler » (récapitulatif affiché), **Non** laisse tes réglages tels quels.
2. Question séparée : **supprimer ou garder tes données** (sauvegarde « Tout annuler » dans `C:\ProgramData\Unpark`, journaux et préférences dans `%AppData%\Unpark`). Par défaut : garder. Si tu n'as pas remis les réglages, garde-les : sans la sauvegarde, ils ne pourront plus être annulés automatiquement.
3. Unpark, ses raccourcis et son entrée dans les Applications installées sont supprimés. Seuls ses propres fichiers sont effacés, jamais le reste du dossier.

Version portable : fais d'abord **Optimiser → Tout annuler** si tu veux remettre tes réglages, puis supprime l'exe.

## 2. Le plus simple : le mode Recommandé (page Optimiser)

Depuis la v1.5.0, le menu de gauche a cinq entrées : **Optimiser**, **Réglages**, **Diagnostic**, **Rapports** et **Paramètres**.

1. Ouvre **Optimiser** (la page d'accueil d'Unpark).
2. Clique sur **Appliquer le mode Recommandé** : la liste de ce qui va être fait s'affiche, valide-la. « Voir ce que fait le mode Recommandé » montre chaque réglage et son état (en place, sera appliqué, échoué).
3. **Point de restauration** : à la première modification, Unpark propose d'en créer un. **Dis oui** (30 s à 1 min). Ce n'est proposé que si la protection du système est active : Unpark ne l'active jamais de force, et un échec de création ne bloque pas la modification (chaque réglage reste annulable).
4. Le récapitulatif compte les réglages **appliqués et vérifiés**, ceux **en échec** (non appliqués, rien n'a été modifié) et ceux **ignorés** (indisponibles sur ce PC). Un réglage en échec reste affiché « Échoué : non appliqué », jamais « Appliqué ».
5. Si un bandeau orange **« Redémarrage nécessaire »** apparaît en haut, redémarre le PC.

Le **mode Recommandé** applique tout ce qu'Unpark recommande (alimentation adaptée au PC, jeu, réseau, accessibilité, confidentialité, télémétrie, « Désactiver sans désinstaller » coché par défaut). Il ne désinstalle rien, ne coupe aucun service, ne nettoie rien : il est **100 % annulable** par « Tout annuler ». Ces réglages ont été vérifiés avec UserDiag : aucune modification signalée.

Le **mode Maximal** (v1.6.0) applique le mode Recommandé, puis les éléments que tu coches dans sa liste. Chaque élément a une pastille de risque (vert : sans risque, orange : peut casser une fonction, rouge : gênant au quotidien), son explication, et l'étiquette « Signalé par UserDiag » quand cet outil juge la modification déconseillée. Les éléments orange et rouges ne sont jamais cochés d'office. Avant d'appliquer : un avertissement à accepter et un point de restauration (si la protection du système est coupée ou si la création échoue, Unpark prévient et demande confirmation, sans jamais l'activer de force). Tout est annulable, élément par élément ou avec « Tout annuler » ; les désinstallations arriveront en v1.7.0.
- **Options d'Unpark** hors du mode Recommandé : accélération de la souris, HAGS, Wi-Fi, vrai arrêt du PC (hibernation coupée sur PC fixe), optimisation de la distribution, stratégies d'Edge, applis du Store en arrière-plan…
- **Confort et confidentialité** (idées reprises de WinUtil, licence MIT, réécrites et vérifiées dans la documentation Microsoft) : « Fin de tâche » au clic droit de la barre des tâches (Windows 11 23H2+), écran bleu détaillé, télémétrie de PowerShell 7 coupée (s'il est installé), Accueil et Galerie retirés de l'Explorateur, Edge allégé (assistant d'achat, Rewards, premier lancement, campagne « navigateur par défaut », pages d'erreur en ligne), Brave allégé par ses stratégies officielles (Rewards, Wallet, VPN, Leo, News, Talk, statistiques ; Tor gardé), applis compagnons bloquées au branchement d'un périphérique (décoché). En orange : effets visuels allégés (« Paramètres personnalisés » : animations, fondus, ombres et Peek coupés ; garde les miniatures, le lissage des polices, le déplacement fluide des fenêtres et les animations de la barre des tâches), transparence coupée, localisation coupée (stratégie Microsoft et service lfsvc), stockage réservé désactivé (commande DISM officielle ; environ 7 Go libérés, mais une grosse mise à jour peut échouer sur un disque presque plein).
- **Services Windows**, par le gestionnaire de services et seulement s'ils démarrent automatiquement : DiagTrack (télémétrie) désactivé ; TrkWks, MapsBroker, StorSvc et PcaSvc en manuel ; programmes de mise à jour de Google, d'Adobe et d'Edge en manuel (jamais désactivés : leurs tâches planifiées continuent les mises à jour) ; Spouleur d'impression désactivé seulement sans imprimante physique ; en orange, SysMain et le partage de connexion (casse le point d'accès mobile) ; en rouge, l'indexation de Windows Search (la recherche de fichiers devient lente). Les services des anti-triche, de Windows Update, de Defender, du rapport d'erreurs, de la saisie, du Store et des jeux ne sont jamais touchés (liste protégée, vérifiée par des tests).
- **Logiciels RGB et de périphériques** (iCUE, Razer Synapse, Logitech G Hub, Armoury Crate et AURA, MSI Center et Mystic Light, NZXT CAM, SignalRGB, OpenRGB, SteelSeries GG, HyperX NGENUITY, Wooting, utilitaires de souris et de clavier) : leurs services, leurs entrées de démarrage et leurs programmes de mise à jour ne sont jamais touchés, reconnus par l'éditeur ou par le nom. Le RGB et les profils marchent comme avant.
- **Applis au démarrage** : une liste à cocher avec le nom et l'éditeur, rien de coché d'office (même mécanisme annulable que le Gestionnaire des tâches). Pas d'« impact » : Windows ne le donne par aucune API officielle.
- **Alimentation, PC fixe** (plan Unpark Performance actif), options orange : tolérance de latence NVMe à 0 ; veille sélective USB désactivée (utile seulement si un casque, un DAC ou un périphérique USB se coupe ; Microsoft déconseille de la désactiver). Pas de réglage AHCI ni USB 3 LPM : aucune documentation Microsoft trouvée.

Le Diagnostic affiche « appliqué par le mode Maximal » pour un service désactivé par ce mode (SysMain, Spouleur, Windows Search), au lieu d'une ligne orange.

Pas repris de WinUtil, faute d'effet réel ou de source Microsoft : rapport d'erreurs et fichiers hors connexion désactivés (aucun gain), Multiplane Overlay (aucune page Microsoft), WPBT, découpage de svchost, AllowTelemetry = 0 et DisableWindowsConsumerFeatures (sans effet sur Famille et Pro), blocages par icacls, IPv6 et Teredo, BitLocker, plan Ultimate Performance, envoi d'échantillons à Defender.

La page **Réglages** présente chaque réglage un par un, en cartes par thème (Jeux et performances, Alimentation, Confidentialité, Applis Microsoft, Services Windows, Démarrage, Nettoyage), avec une recherche et un filtre Recommandés / Optionnels. Le retrait des applis préinstallées (non annulable par « Tout annuler ») est en bas de la page Optimiser, en attendant le mode Maximal. Les Infos système sont en bas du Diagnostic.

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
| **Accélération de la souris désactivée** | Aucun gain de FPS : rend la visée constante. Optionnel (décoché). Les jeux en entrée brute (Valorant, CS2…) l'ignorent déjà. | ✅ |
| **Raccourcis des touches rémanentes, filtres et bascules désactivés** (v1.4.5) | Plus de fenêtre en pleine partie après Maj ×5, Maj droite 8 s ou Verr Num 5 s. Seul le raccourci est coupé (indicateur `0x4` des valeurs `Flags` de `Control Panel\Accessibility\StickyKeys`, `Keyboard Response` et `ToggleKeys`, appliqué aussi dans la session par `SystemParametersInfo`) : les fonctions restent dans Paramètres → Accessibilité → Clavier. Coché par défaut ; « Tout annuler » remet les valeurs d'origine (Windows : 510, 126, 62). | ✅ |
| **Économies d'énergie de la carte réseau désactivées** | Coupe Energy Efficient Ethernet, Green Ethernet, Power Saving Mode… (propriétés officielles du pilote, onglet « Avancé »). Effet souvent faible ; un peu plus de consommation sur un portable. La connexion coupe quelques secondes à l'application. | ✅ valeur d'origine de chaque propriété remise |
| **Wi-Fi : roaming réduit et 5 GHz préféré** (décoché par défaut) | La carte cherche moins souvent une autre borne et préfère le 5 GHz. Utile seulement si le PC ne bouge pas et capte bien le 5 GHz ; jamais appliqué à la bande si la carte est en 6 GHz. | ✅ |
| **Vrai arrêt du PC** (décoché par défaut) | **Aucun gain de FPS.** « Arrêter » éteint vraiment Windows au lieu de reprendre un état sauvegardé (démarrage rapide) : démarrage propre, utile après une mise à jour de pilote. PC fixe : veille prolongée coupée (`powercfg /hibernate off`), ce qui coupe aussi le démarrage rapide et supprime `hiberfil.sys` (plusieurs Go libérés). Portable : seulement le démarrage rapide coupé, la veille prolongée est gardée. Démarrage un peu plus long. Diagnostic : ligne « Arrêt du PC ». | ✅ veille prolongée réactivée (même type de fichier), démarrage rapide remis |
| **Dossiers de jeux exclus de l'indexation** (décoché par défaut) | La Recherche Windows n'analyse plus les dossiers de jeux. Effet faible (l'indexeur se met déjà en retrait quand le PC est utilisé) ; proposé seulement si un dossier de jeux est réellement indexé. API officielle de la Recherche Windows, comme « Options d'indexation ». | ✅ règle retirée, dossier de nouveau indexé |
| **Envoi des mises à jour à d'autres PC désactivé** (décoché par défaut) | Optimisation de la distribution : Windows n'envoie plus de morceaux de mises à jour à d'autres PC, la connexion montante reste libre. Les mises à jour arrivent toujours. Stratégie officielle `DODownloadMode = 0` : Paramètres affiche « Certains paramètres sont gérés par votre organisation » sur cette page tant que c'est actif (c'est normal, la mention disparaît avec « Annuler »). | ✅ stratégie retirée |
| **Intégrité de la mémoire désactivée** | 0 à ~10 % selon le processeur et le jeu, **mais moins de sécurité**. Jamais dans le profil 1 clic, avertissement avant. Redémarrage requis. **Bloqué si Riot Vanguard est installé** (voir [Compatibilité anti-triche](#4-compatibilité-anti-triche)). | ✅ (« Annuler » reste toujours possible) |
| **Démarrage** | Windows démarre plus vite ; en jeu, utile seulement si ces programmes consomment en fond. Les programmes des anti-triche et de Sécurité Windows ne peuvent pas être désactivés. | ✅ réactiver remet l'état d'origine |
| **Nettoyage** | Espace disque uniquement, aucun effet sur les FPS (corbeille décochée par défaut). | ❌ fichiers supprimés pour de bon |
| **Optimisation des lecteurs** (Réglages → Nettoyage) | Entretien du disque : temps de chargement et longévité, aucun effet direct sur les FPS. TRIM pour un SSD, défragmentation pour un disque dur, jamais de défragmentation sur un SSD. | — entretien normal de Windows ; l'activation de l'optimisation planifiée, elle, est annulable ✅ |
| **Confidentialité** (Réglages → Confidentialité) | **Vie privée, aucun effet sur les FPS.** Réglages de Paramètres → Confidentialité et sécurité : identifiant de publicité, contenu suggéré dans Paramètres, suivi des lancements d'applis, liste des langues pour les sites, dictionnaire personnel de saisie, données de diagnostic facultatives, expériences personnalisées, demandes de commentaires, historique des activités, programme d'amélioration de l'expérience utilisateur, recherche web Bing et points forts de la recherche, recommandations et astuces du menu Démarrer, de l'écran de verrouillage et des notifications, Recall (si présent), autorisations des applis (informations de compte, contacts, calendrier, historique des appels, tâches, diagnostics d'application) et envoi P2P des mises à jour. Décochés par défaut, avec un avertissement : contacts, calendrier et tâches (Courrier, Calendrier, Outlook, Teams), fichiers récents du menu Démarrer, reconnaissance vocale en ligne ; décochées aussi : données de diagnostic d'Edge. | ✅ chacun, et « Tout annuler » |
| **Désactiver sans désinstaller** (Réglages → Applis Microsoft) | Stratégies officielles, rien n'est désinstallé, tout décoché par défaut : Widgets (Windows 11) ou Actualités et centres d'intérêt (Windows 10), Edge en arrière-plan, démarrage rapide d'Edge, barre latérale d'Edge (Copilot). | ✅ chacun, et « Tout annuler » |
| **Debloat** | Rangement : quasi aucun effet sur les FPS. Seules les applis connues de la liste d'Unpark sont proposées : jamais le Store, la Calculatrice, Photos, le Terminal, les applis Xbox, Sécurité Windows, « Obtenir de l'aide » (dépannage de Windows 11), un jeu (Store / Game Pass) ni une appli inconnue. | ⚠️ réinstallation depuis le Microsoft Store (bouton dans la page) |
| **Diagnostic** | Deux niveaux : **rapide** (30-45 s) et **avancé** (5 min, voir [Diagnostic avancé](#diagnostic-avancé)), avec partage facultatif du rapport (voir [Rapports en ligne](#rapports-en-ligne)). Lecture seule : RAM (XMP/EXPO, double canal), fréquence de l'écran, pilote graphique, erreurs, disques, réseau (voir [Réseau](#réseau-diagnostic-et-gaming))… avec des corrections directement sur la ligne (voir ci-dessous). **« Copier le rapport »** pour Discord. | ✅ la fréquence de l'écran (« Tout annuler ») |
| **Infos système** | Processeur, carte graphique, mémoire, disques… Bouton **« Copier le résumé »**. | — |

### Plan d'alimentation : ce qui est réglé

Créé à partir de **Performances élevées** (comme le plan Bitsum Highest Performance de ParkControl), puis réglé avec les mêmes valeurs que ce plan pour tout ce qui touche aux performances, **sur secteur** :

| Groupe | Valeurs |
| --- | --- |
| Processeur | État minimal et maximal 100 % (cœurs efficaces compris), mode boost Agressif, inactivité du processeur activée (le processeur se repose toujours entre deux tâches) |
| Stationnement des cœurs | Cœurs actifs minimum et maximum 100 % (aucun cœur stationné), intervalle de contrôle 15 ms. Depuis la v1.5.0, les réglages fins du stationnement repris de Bitsum (seuil de simultanéité, délais, règles de réveil) ne sont plus écrits : avec 100 % de cœurs actifs, ils n'ont aucun effet |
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

**Plan du constructeur à la place d'Équilibré** (v1.4.4, par exemple un portable avec un seul plan « EXM ») : si aucun plan de Windows ne peut être copié, Unpark copie le plan actif, puis un autre plan du PC, et y écrit ses réglages. Sur batterie, il reprend les valeurs de ce plan du constructeur au lieu de celles d'Équilibré, introuvable. « Revenir à mon ancien plan » et « Tout annuler » réactivent le plan d'avant ; s'il a été supprimé et qu'Équilibré n'existe pas, un autre plan du PC.

**Mode frais** (portables seulement, désactivé par défaut) : plafonne l'état maximal du processeur à **99 %**, sur secteur et sur batterie, ce qui coupe le turbo sur la plupart des processeurs. Moins de chaleur et de bruit, mais moins de performances en jeu. Utile pour la bureautique ou si ton portable surchauffe. Il s'applique au plan actif.

**Logiciels du constructeur** (Armoury Crate, Lenovo Vantage, MSI Center, Omen Gaming Hub, Alienware Command Center, PredatorSense / NitroSense, Gigabyte Control Center) : ils gèrent souvent les ventilateurs et les profils de puissance. S'ils sont détectés, la page conseille de régler aussi le profil dans ce logiciel. Unpark ne lutte jamais contre eux : il ne réapplique rien dans ton dos, et si le logiciel change le plan ou le mode, son choix l'emporte.

**Tout annuler** remet l'état d'origine : ancien plan, suppression d'Unpark Portable, mode d'alimentation d'origine, état maximal d'origine si le Mode frais l'avait changé.

Ce qu'Unpark ne fait **jamais**, parce que c'est inutile ou risqué : désactiver Windows Defender, le pare-feu ou Windows Update, « nettoyer la RAM », réglages réseau du registre « anti-ping », désactivation de services au hasard, commandes bcdedit (HPET, dynamic tick…), résolution de la minuterie, effets visuels « performances » (aucun effet en jeu).

### Optimisation des lecteurs (Réglages → Nettoyage)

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
  - **latence des pilotes (DPC/ISR)** (v1.4.6), 30 s au repos : session ETW du noyau de Windows (« NT Kernel Logger », la méthode de LatencyMon et de WPR, aucun pilote installé), pire durée d'une routine de pilote et nom du pilote responsable, avec un conseil (carte graphique, réseau, stockage, USB, audio, ACPI…). Vert sous 1 ms, orange jusqu'à 4 ms, rouge au-delà. Si un autre outil (LatencyMon, WPR) utilise déjà la session, rien n'est mesuré et sa session n'est jamais arrêtée. Pas encore envoyée dans les rapports partagés (le site ne connaît pas ce composant) ;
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
- **RAM limitée par la plateforme** (v1.4.4) : avec un processeur Intel de bureau de 6e à 10e génération sur une carte mère qui n'est pas en chipset Z (H110, B150, B250, H310, B360, B365, H370, H410, B460…), la RAM ne peut pas dépasser la vitesse officielle du processeur, même avec XMP : 2133 MT/s (6e génération), 2400 (7e, et Core i3 de 8e et 9e génération), 2666 (Core i5 / i7 / i9 de 8e et 9e, Core i3 / i5 de 10e) ou 2933 (Core i7 / i9 de 10e), Pentium et Celeron compris. À ce maximum, la ligne « Vitesse (XMP / EXPO) » est **verte** : « limité par le processeur et la carte mère, c'est le maximum possible », sans guide XMP. Le chipset est lu dans le nom de la carte mère : s'il est illisible (PC de marque), rien n'est supposé. Le diagnostic avancé ne conseille pas non plus d'activer XMP dans ce cas.
- **Pilote graphique ancien** : **« Mettre à jour »** ouvre la page officielle de NVIDIA, AMD ou Intel selon ta carte. Unpark ne télécharge et n'installe jamais de pilote.
- **Intégrité de la mémoire désactivée alors que Riot Vanguard est installé** : ligne en **orange** avec un bouton **« Réactiver »**. Si c'est Unpark qui l'avait désactivée, le bouton annule ce réglage (valeur d'origine remise, redémarrage nécessaire). Sinon, Unpark n'y touche pas lui-même : il ouvre **Sécurité Windows → Isolation du noyau**, où tu la réactives. Le rapport copié le signale aussi. Si elle est activée, la ligne est verte et Unpark ne propose pas de la désactiver.
- **Modifications d'autres optimiseurs** (v1.4.2, section Windows) : Unpark détecte les modifications déconseillées faites par un autre optimiseur ou une version modifiée de Windows. Ce sont des services désactivés (stratégie de diagnostic `DPS`, spouleur d'impression `Spooler`, `SysMain`, gestion radio `RmSvc`), la maintenance automatique coupée (`MaintenanceDisabled`), les priorités « Games » du planificateur multimédia (MMCSS) modifiées, ou des délais d'arrêt raccourcis (`WaitToKillServiceTimeout`, `WaitToKillAppTimeout`, `HungAppTimeout`, `AutoEndTasks`). Chacune s'affiche sur une ligne **orange**, avec son explication et un bouton **« Remettre par défaut »**. Ce bouton remet la valeur de Windows (les valeurs que Windows ne définit pas, comme `AutoEndTasks`, `HungAppTimeout` et `WaitToKillAppTimeout`, sont supprimées) : sauvegarde avant, relecture après, redémarrage demandé si besoin. Le bouton **« Annuler »** de la ligne remet la valeur d'avant ; depuis la v1.6.0, **Tout annuler** garde la valeur de Windows (il ne remet jamais ce qu'avait fait l'autre outil) et le dit dans sa confirmation. Aucun réglage d'Unpark n'écrit ces valeurs, et un service n'est jamais désactivé : la seule valeur écrite pour un service est son type de démarrage dans Windows (automatique ou manuel), par le gestionnaire de services de Windows (`ChangeServiceConfig`, comme `sc config`, relu avec `QueryServiceConfig` ; v1.4.3), jamais directement dans le registre, où certaines clés de service sont protégées. Aucune modification : une ligne verte.
  - **v1.4.5**, boutons sur des lignes existantes : « Captures de la Xbox Game Bar » en orange si l'enregistrement en arrière-plan est actif, bouton **« Couper l'enregistrement »** (`HistoricalCaptureEnabled = 0`, valeur de Windows) ; « Envoi des mises à jour à d'autres PC » en orange si Paramètres est réglé sur « PC sur Internet » (`DownloadMode = 3` dans le profil du service réseau `S-1-5-20`), bouton **« Repasser sur réseau local »** (`1`, valeur de Windows ; rien si une stratégie existe). Déjà par défaut : aucune modification. « Tout annuler » remet l'ancienne valeur.
  - **v1.4.5**, en orange aussi : Windows Search (`WSearch`) désactivé **ou en manuel** (remis en automatique), Prefetch coupé (`EnablePrefetcher` différent de 3, remis à 3).
  - **v1.4.5**, en **simple information grise**, jamais comptés comme un problème (« réglage sans effet mesurable, modifié par un autre outil »), avec le même bouton « Remettre par défaut » : Nagle (`TcpAckFrequency`, `TCPNoDelay` sur une carte réseau : supprimées, Windows ne les définit pas), Network Throttling (`NetworkThrottlingIndex`, remis à 10), regroupement des services (`SvcHostSplitThresholdInKB`, remis à 0x380000). S'il n'y a que ces lignes grises, la ligne verte reste affichée.

### Fluidité en jeu (Diagnostic et Gaming)

Lignes ajoutées au Diagnostic (lecture seule, sans nouveau menu) :

- **Écran** : fréquence d'actualisation variable de Windows (Paramètres → Graphiques ; le réglage n'apparaît qu'avec un écran compatible) et **conseil sur le limiteur de FPS** qui n'impose rien : illimité pour la latence la plus basse (conseillé en compétitif quand le PC dépasse largement la fréquence de l'écran, avec Reflex s'il existe), ou limité 2 à 3 FPS sous la fréquence de l'écran seulement avec G-Sync / FreeSync ou en cas de saccades (limiteur du jeu en priorité).
- **Carte graphique** : place occupée par le **cache de shaders** du pilote, avec un conseil (NVIDIA : « Taille du cache du shader » à 10 Go si le disque a la place ; AMD : vérifier que le cache est activé). Unpark ne lit ni ne change ce réglage du pilote. Sur les portables à deux cartes, la carte choisie pour chaque **jeu détecté** (Paramètres → Graphiques) : orange si un jeu est forcé sur « Économie d'énergie ».
- **Stockage** : jeux sur disque dur, pour Steam, Epic, **Riot (Valorant, LoL), Battle.net, EA app, Ubisoft Connect et Xbox**.
- **Windows** : optimisations pour les jeux en fenêtré, captures de la Xbox Game Bar (orange si l'enregistrement en arrière-plan est actif), accélération de la souris, rappel « Ne pas déranger pendant les jeux » (Windows ne documente pas ce choix : bouton vers Paramètres → Notifications, Unpark ne le change pas), **overlays et programmes lourds** en cours (Discord, overlay NVIDIA, AMD Software, RivaTuner, Afterburner, OBS, Overwolf, Medal, Wallpaper Engine, logiciels RGB…) avec où les régler dans leurs propres paramètres, et dossiers de jeux indexés par la Recherche Windows.

Les corrections passent par les réglages déjà présents dans **Gaming** (jeux en fenêtré, captures de la Game Bar, souris décochée par défaut) et par le nouveau réglage « Dossiers de jeux exclus de l'indexation ». Pas de minuteur système (timer resolution), pas de priorité forcée sur le jeu, aucun réglage des overlays ou des jeux modifié par Unpark.

### Confidentialité (Réglages → Confidentialité)

Section « Confidentialité » (depuis la v1.5.0 : carte de la page Réglages), présentée comme de la **vie privée** : aucun de ces réglages ne change les FPS.

- Mêmes valeurs que Paramètres → Confidentialité et sécurité (profil du compte connecté pour les réglages de l'utilisateur, `ConsentStore` pour les autorisations des applis). Données de diagnostic facultatives : `AllowTelemetry = 1` (« obligatoires seulement »). Historique des activités : stratégie officielle `PublishUserActivities` / `UploadUserActivities` (Paramètres peut alors afficher « géré par votre organisation »).
- **Compte connecté** (v1.4.1) : les réglages « utilisateur » (Confidentialité, Mode Jeu, Game Bar, jeux en fenêtre, souris, programmes au démarrage, applis du Debloat) vont dans le profil du compte connecté à la session Windows, celui que lit Paramètres (`HKEY_USERS\<SID>`), même quand Unpark est élevé sous un autre compte (compte standard qui tape le mot de passe d'un administrateur, ou « Protection administrateur » de Windows 11). Le journal l'indique au démarrage (« Compte d'Unpark (élevé) : … ; compte connecté : … »).
- **Vérification** (v1.4.1) : après chaque réglage appliqué, Unpark relit l'état à la source que lit Windows (registre du compte connecté, plan d'alimentation, propriétés de la carte réseau, tâches planifiées…). Si rien n'a changé, c'est une erreur claire (« Windows n'a pas pris en compte la modification… »), jamais un succès, et ce qui a été écrit est annulé. Même chose pour les applis du Debloat : une appli encore installée après le retrait est signalée en échec.
- **Windows Famille** (et Professionnel) : les données de diagnostic obligatoires sont toujours envoyées, c'est le minimum de ces éditions ; Unpark n'écrit jamais `AllowTelemetry = 0`, réservé à Entreprise et Éducation. Le Diagnostic le rappelle sur Windows Famille.
- Un réglage imposé par une stratégie d'organisation (PC d'entreprise ou d'école) n'est pas proposé. Une stratégie déjà en place avec une autre valeur (organisation ou autre outil) n'est jamais écrasée (v1.4.4).
- **Ajouts v1.4.4**, uniquement des valeurs de Paramètres ou des stratégies officielles, chacune proposée seulement si la fonction existe sur le PC :
  - Recherche web Bing du menu Démarrer : stratégie `DisableSearchBoxSuggestions = 1` (cache aussi les recherches récentes de l'Explorateur). Points forts de la recherche : `IsDynamicSearchBoxEnabled = 0`.
  - Recommandations du menu Démarrer (Windows 11) : `Start_IrisRecommendations` et `Start_AccountNotifications = 0`. Fichiers récents : `Start_TrackDocs = 0`, **décoché** avec avertissement (coupe aussi les fichiers récents de l'Explorateur et les listes de raccourcis).
  - Écran de verrouillage : astuces et publicités coupées (`RotatingLockScreenOverlayEnabled`, `SubscribedContent-338387Enabled`), le fond « Windows à la une » n'est jamais changé. Astuces de Windows : `SubscribedContent-338389Enabled`, `SubscribedContent-310093Enabled`, `ScoobeSystemSettingEnabled`.
  - Programme d'amélioration de l'expérience utilisateur : stratégie `CEIPEnable = 0` (effet faible sur Windows 10 et 11).
  - Recall, seulement si présent (paquet `MicrosoftWindows.Client.AIX`) : stratégie `DisableAIDataAnalysis = 1` (plus de captures). Jamais `AllowRecallEnablement`, qui retire la fonction.
  - Reconnaissance vocale en ligne : `HasAccepted = 0`, **décochée** avec avertissement (la saisie vocale Windows + H ne marche plus pour la plupart des langues).
  - Edge, seulement s'il est installé, **décoché** : stratégies `DiagnosticData`, `PersonalizationReportingEnabled`, `UserFeedbackAllowed`, `ShowRecommendationsEnabled = 0`. Edge affiche alors « Votre navigateur est géré par votre organisation » : c'est normal, et expliqué sous le réglage.
  - Section **« Désactiver sans désinstaller »** (carte « Applis Microsoft » de la page Réglages), tout décoché : Widgets (`AllowNewsAndInterests = 0`, Windows 11) ou Actualités et centres d'intérêt (`EnableFeeds = 0`, Windows 10), Edge en arrière-plan (`BackgroundModeEnabled = 0`), démarrage rapide d'Edge (`StartupBoostEnabled = 0`), barre latérale d'Edge et Copilot (`HubsSidebarEnabled = 0`). Boutons « Désactiver la sélection » et « Réactiver ».
  - Jamais : type de démarrage d'un service, fichier hosts, désinstallation d'un composant système, stratégie Copilot obsolète (`TurnOffWindowsCopilot`).
- **Ajouts v1.4.5**, chacun avec sa valeur dans un Windows neuf (les tests vérifient que « Tout annuler » y revient) :
  - Recommandés (cochés) : installation automatique d'applis sponsorisées (`SilentInstalledAppsEnabled`, `OemPreInstalledAppsEnabled`, `PreInstalledAppsEnabled = 0`), suggestions d'applis dans le menu Démarrer (`SystemPaneSuggestionsEnabled = 0`), envoi de ce que tu écris et tapes (`Input\TIPC Enabled = 0`), recherche dans le cloud (`IsMSACloudSearchEnabled`, `IsAADCloudSearchEnabled = 0` : plus de résultats OneDrive ou Outlook dans la recherche du menu Démarrer).
  - **Tâches planifiées de télémétrie** (cochées) : `Consolidator`, `UsbCeip`, `ProgramDataUpdater`, `Microsoft-Windows-DiskDiagnosticDataCollector`, `DmClient`, `DmClientOnScenarioDownload`, `Autochk\Proxy`. Désactivées par le Planificateur de tâches, **jamais supprimées** ; seules celles présentes sur le PC sont touchées, l'état de chacune est sauvegardé, et « Tout annuler » ne réactive que celles qui étaient activées.
  - Optionnels (décochés) : tâche « Microsoft Compatibility Appraiser » (pics de processeur de CompatTelRunner.exe ; Windows refait la vérification avant une grosse mise à jour), applications du Store en arrière-plan (`LetAppsRunInBackground = 2`, avec avertissement : plus de notifications ni d'alarmes des applis du Store fermées), Click to Do (stratégie `DisableClickToDo = 1`, seulement sur les PC Copilot+).
  - Déjà présents avant la v1.4.5 : contenu suggéré dans Paramètres, écran de bienvenue et « Terminer la configuration », expériences personnalisées, demandes de commentaires, liste des langues, suivi des lancements d'applis, dictionnaire personnel de saisie.
  - Non repris, faute de source Microsoft fiable : suggestions d'applis du menu Partager (`EnablePromotionalAppsForShare` : sens de la valeur contradictoire selon les sources ; la stratégie officielle est réservée à Entreprise et Éducation) et `ShowCopilotNudges` (introuvable dans la documentation).
  - Jamais repris (sans effet ou contraires à un Windows sain) : SysMain, Prefetch, Windows Search en manuel, maintenance automatique, rapport d'erreurs, Smart App Control, VBS / HVCI, BitLocker, mises à jour « sécurité uniquement », Nagle, Network Throttling, priorités MMCSS, `SvcHostSplitThresholdInKB`.
- Contacts, calendrier et tâches : décochés par défaut, avec une confirmation (Courrier, Calendrier, Outlook, Teams ou To Do peuvent en avoir besoin). Historique des appels : à laisser si tu passes tes appels avec « Lien avec le téléphone ».
- Chaque réglage est sauvegardé avant d'être changé ; « Annuler la confidentialité » (section) ou « Tout annuler » (Optimiser ou Paramètres) remet l'état d'origine exact.
- Diagnostic, section Windows : ligne « Confidentialité » (nombre de réglages en place parmi ceux proposés sur ce PC, simple information) avec un bouton vers la section.

### Réseau (Diagnostic et Gaming)

Section **Réseau** du Diagnostic (lecture seule, sans nouveau menu) :

- **Type de connexion** : Ethernet ou Wi-Fi, et vitesse de liaison. Ethernet **négocié sous 1 Gb/s** : orange (câble abîmé, trop ancien ou mal enfoncé, port limité).
- **Wi-Fi** : signal (en % et en dBm), bande **2,4 / 5 / 6 GHz** (API Wi-Fi documentée de Windows, le nom du réseau n'est pas lu), ping jusqu'à la box, et réglages de la carte améliorables (roaming, bande préférée).
- **Économies d'énergie de la carte réseau** actives (Energy Efficient Ethernet, Green Ethernet…).
- **Envoi des mises à jour à d'autres PC** (Optimisation de la distribution), avec le volume envoyé ce mois-ci.
- **Programmes qui utilisent le réseau** pendant la mesure (événements réseau de Windows, en lecture seule : aucun processus n'est ouvert, les anti-triche ne sont jamais listés).
- **VPN actif** et **cartes réseau virtuelles** connectées (Hyper-V, WSL, VirtualBox, ZeroTier, Tailscale…).
- **Âge du pilote réseau** (orange au-delà de 2 ans ; bouton vers la page officielle Intel pour les cartes Intel).
- **Ping vers les serveurs de jeu européens** : temps d'ouverture d'une connexion vers des centres de données Amazon Web Services (Paris, Francfort, Londres, Madrid, Stockholm), utilisés par de nombreux jeux, en plus du ping de 1.1.1.1.
- **Taux d'interrogation de la souris** (v1.4.6, section Windows), seulement quand tu cliques sur **« Tester (3 s) »** : tu bouges la souris en cercles, Unpark compte ses rapports Raw Input sur sa propre fenêtre (ni crochet ni pilote), puis se désinscrit. Vert à partir de 500 Hz, simple information en dessous.
- **Pilote chipset AMD** (v1.4.6, section Processeur, Ryzen de bureau) : orange si le paquet « AMD Chipset Software » n'est pas installé ; **rouge** sur un X3D à deux CCD (7900X3D, 7950X3D, 9900X3D, 9950X3D) si le pilote « AMD 3D V-Cache Performance Optimizer » manque, avec le lien vers la page d'AMD.
- **Optimisations pour les jeux en fenêtré coupées** (`SwapEffectUpgradeEnable=0`, v1.4.6) : orange avec **« Remettre par défaut »**, qui retire seulement ce choix (les autres, comme le VRR, sont gardés) ; le bouton « Annuler » de la ligne le remet (« Tout annuler » garde la valeur de Windows depuis la v1.6.0).
- **Ping sous charge (bufferbloat)**, seulement quand tu cliques sur **« Tester »** : ping au repos, puis pendant un téléchargement et un envoi qui remplissent la connexion (serveur de test de débit de Cloudflare, environ 25 s, jusqu'à 1 à 2 Go sur une fibre rapide). Un avertissement sur le volume de données s'affiche avant, et le test est **bloqué si Windows marque la connexion comme limitée** (forfait mobile). Vert jusqu'à +30 ms, orange jusqu'à +100 ms, rouge au-delà, avec un conseil pour activer la **QoS** sur les box françaises (Freebox, Livebox, box SFR, Bbox) quand le résultat est mauvais.

Dans **Réglages → Jeux et performances** et le **mode Recommandé** : « Économies d'énergie de la carte réseau désactivées » (coché) ; « Envoi des mises à jour à d'autres PC désactivé » (décoché, avec l'explication de la mention « géré par votre organisation ») et « Wi-Fi : roaming réduit et 5 GHz préféré » (décoché, optionnel). Tout s'annule, un par un ou avec « Tout annuler ».

Ce qu'Unpark **ne fait pas** : aucun réglage TCP caché (Nagle, `TcpAckFrequency`, `NetworkThrottlingIndex`…), dont l'effet en jeu n'est pas démontré ; aucun pilote. Les propriétés des cartes sont changées par les commandes officielles de Windows (`Set-NetAdapterAdvancedProperty`, puis un seul `Restart-NetAdapter` par carte).

### Liaison PCIe de la carte graphique (Diagnostic, cartes NVIDIA)

La liaison est comparée au **maximum que la carte supporte vraiment**, pas à x16 :

- **Largeur** : les RTX 5050, 5060, 5060 Ti, 4060, 4060 Ti et 3050 de bureau sont câblées en **x8** d'origine. En x8, elles sont en vert (« c'est le maximum de cette carte »). Avertissement seulement si une carte fonctionne en dessous de son maximum (une RTX 3070 en x8, une RTX 4060 dans un port x4), avec le conseil de vérifier le port PCIe principal.
- **Génération** : la vitesse baisse au repos (Gen 1), c'est normal : simple information. Unpark compare la génération que le PC permet (carte mère, processeur, port) à celle de la carte (Gen 3, 4 ou 5). Si le PC la limite : avertissement pour une carte x8 (chaque génération perdue divise la bande passante par deux), simple information pour une carte x16 (impact faible).
- Le maximum de la carte vient de sa fiche technique (table des GeForce de bureau, séries 10 à 50) et du pilote (génération maximale de la carte). nvidia-smi annonce parfois x16 pour une carte x8 : ce chiffre n'est plus utilisé comme référence. Carte inconnue (portable, dont les lignes dépendent du fabricant du PC, ou modèle plus récent) : simple information, jamais d'avertissement.
- Cartes AMD et Intel : la liaison PCIe n'est pas lue (outil nvidia-smi seulement).

> Le mode dynamique a été retiré en v0.9.1. Si tu l'avais activé avec une ancienne version, **Tout annuler** supprime encore sa tâche de démarrage.

## 4. Compatibilité anti-triche

**Unpark ne modifie aucune fonction de sécurité exigée par Valorant (Vanguard) ou les autres anti-triche, n'installe aucun pilote et ne touche jamais aux fichiers des jeux.**

Anti-triche pris en compte : **Riot Vanguard** (Valorant, League of Legends), **FACEIT**, **Easy Anti-Cheat**, **BattlEye**.

- **Jamais touchés** : TPM, Secure Boot, VBS, IOMMU / protection DMA, virtualisation (hyperviseur), Windows Defender, pare-feu, signature des pilotes, services de sécurité de Windows. Aucune commande `bcdedit`, aucun service désactivé.
- **Aucun pilote** : Unpark n'installe et ne charge aucun pilote noyau. La température du processeur (diagnostic avancé) est lue dans HWiNFO si tu l'as lancé, ou dans les capteurs que Windows expose déjà.
- **Jeux** : Unpark ne lit, ne modifie, ne supprime ni ne déplace aucun fichier de jeu, et n'ouvre jamais les processus des jeux ni des anti-triche (pas même pour lire leur consommation dans le Diagnostic). Les bibliothèques Steam et Epic sont seulement lues pour savoir sur quel disque sont les jeux.
- **Intégrité de la mémoire** : si Riot Vanguard est installé (services Windows `vgc` ou `vgk`), le réglage qui la désactive est **bloqué** (grisé), avec l'explication : « Riot Vanguard peut exiger l'Intégrité de la mémoire. La désactiver peut bloquer le lancement de Valorant (erreur VAN: RESTRICTION). » **Annuler** reste possible pour la réactiver. Dans le **Diagnostic**, si Vanguard est installé et qu'elle est désactivée : ligne **orange** avec un bouton **« Réactiver »**.
- **Démarrage** : les programmes de Riot Vanguard, FACEIT, Easy Anti-Cheat, BattlEye et de Sécurité Windows sont marqués « Protégé » et ne peuvent pas être désactivés.
- **Debloat** : une appli que la liste d'Unpark ne connaît pas n'est jamais proposée (ce peut être un jeu du Store ou du Game Pass). Les applis d'éditeurs de jeux et d'anti-triche, Gaming Services, les composants Xbox et Sécurité Windows sont toujours protégés, même si on essaie de les retirer de force.

Ces garanties sont vérifiées par des tests automatiques à chaque compilation (`AntiCheatTests`).

### Audit des réglages

| Réglage | Risque pour les anti-triche | Ce qui est fait |
| --- | --- | --- |
| Plan d'alimentation Unpark Performance (cœurs, états du processeur, boost, ASPM, USB, disque, Wi-Fi) | Aucun | Réglages d'alimentation uniquement |
| Mode Jeu, enregistrement Game Bar, jeux en fenêtre | Aucun | — |
| HAGS (planification GPU) | Aucun | Fonction d'affichage, pas de sécurité |
| Accélération de la souris | Aucun | — |
| Économies d'énergie de la carte réseau, roaming et bande Wi-Fi | Aucun | Propriétés officielles du pilote de la carte (`Set-NetAdapterAdvancedProperty`), aucun pilote, aucun réglage TCP |
| Envoi des mises à jour à d'autres PC | Aucun | Stratégie officielle de Windows (`DODownloadMode`) |
| Confidentialité (Paramètres → Confidentialité et sécurité) | Aucun | Réglages de l'utilisateur et autorisations des applis ; aucune fonction de sécurité touchée |
| Vrai arrêt du PC (veille prolongée / démarrage rapide) | Aucun | `powercfg /hibernate` et la case officielle du démarrage rapide |
| Dossiers de jeux exclus de l'indexation | Aucun | API de la Recherche Windows (règles d'exclusion), aucun fichier de jeu touché |
| **Intégrité de la mémoire désactivée** | **Incompatible avec Riot Vanguard** ; à surveiller pour les autres | **Bloqué si Vanguard est installé**, jamais dans le mode Recommandé, avertissement sinon |
| Mode Recommandé | Aucun | N'inclut jamais l'Intégrité de la mémoire ni aucun service |
| Démarrage | À surveiller (désactiver l'icône d'un anti-triche ou de Sécurité Windows) | **Corrigé** : ces programmes sont protégés |
| Debloat | À surveiller (une appli inconnue pouvait être un jeu du Store) | **Corrigé** : applis inconnues jamais proposées, éditeurs de jeux et d'anti-triche protégés |
| Nettoyage (temporaires, cache Windows Update, corbeille) | Aucun | Fichiers en cours d'utilisation et de moins de 2 h épargnés, dossier `.net` des applis en un seul fichier jamais vidé (v1.6.1) ; Windows Update seulement mis en pause, puis relancé |
| Optimisation des lecteurs (TRIM / défragmentation) | Aucun | Outil de Windows (`defrag.exe`) |
| Fréquence de l'écran (Diagnostic) | Aucun | — |
| Diagnostic | Aucun (lecture seule) | **Durci** : les processus des anti-triche ne sont jamais ouverts. Réseau : événements de Windows lus sans ouvrir de processus, anti-triche jamais listés |
| Diagnostic avancé (charge processeur, RAM, carte graphique, SSD) | Aucun | Refusé si un jeu est ouvert, arrêt si un jeu est lancé pendant le test ; aucun pilote, processus des jeux et anti-triche jamais ouverts. Vérifié avec Valorant (Vanguard) |
| Mises à jour d'Unpark, point de restauration | Aucun | — |

## 5. Mises à jour

À partir de la **v0.10.0**, Unpark se met à jour tout seul, comme Steam ou Discord :

1. Au démarrage, en arrière-plan (sans ralentir l'ouverture), Unpark regarde s'il existe une nouvelle version sur GitHub (`3vespa/unpark`). Sans Internet, rien ne s'affiche.
2. Si oui, il la télécharge pendant que tu continues : un bandeau vert en haut affiche « Mise à jour vX.Y.Z en cours de téléchargement… » avec la progression.
3. Une fois prête : **« Redémarrer maintenant »** ferme Unpark et le relance sur la nouvelle version en quelques secondes. Si tu ne cliques pas, elle s'installe toute seule à la **prochaine ouverture**, avant l'affichage de la fenêtre. Unpark ne redémarre jamais pendant une opération en cours (optimisation de disque, application de réglages…).
4. Le fichier `.exe` garde **son nom et son emplacement** (s'il s'appelle `Unpark-v0.10.0.exe`, il garde ce nom même une fois à jour : la vraie version s'affiche en bas du menu). Tes réglages et la sauvegarde « Tout annuler » sont conservés.

**Sécurité** : chaque mise à jour est signée (Ed25519) et Unpark vérifie la signature et l'empreinte SHA-256 avant de l'installer, uniquement en HTTPS et uniquement depuis les releases de `3vespa/unpark`. Une mise à jour qui ne correspond pas est refusée avec un message clair, et ta version actuelle reste intacte. Si le remplacement échoue à n'importe quelle étape, l'ancienne version est remise en place.

**Désactiver** : **Paramètres → Mises à jour → décocher « Mettre à jour Unpark automatiquement »**. Unpark ne se connecte alors plus du tout à GitHub ; tu télécharges les nouvelles versions toi-même.

> Depuis la v0.9.1 ou avant, télécharge la v0.10.0 une dernière fois à la main : les anciennes versions ne savent pas se mettre à jour.

## 6. Tout annuler

Trois niveaux, du plus simple au plus radical :

1. **Un seul réglage** : bouton **Annuler** à côté du réglage (ou « Supprimer le plan Unpark »).
2. **Tout d'un coup** : **Optimiser → Tout annuler** (ou **Paramètres → Tout annuler**). Unpark remet chaque réglage **exactement** comme il était avant, pas une valeur « par défaut ».
3. **Si Unpark ne s'ouvre plus** : utilise le point de restauration de Windows.
   Démarrer → tape **« Créer un point de restauration »** → bouton **Restauration du système** → choisis **« Avant modifications Unpark »**.

> Le nettoyage et les applis retirées (Debloat) ne reviennent pas avec « Tout annuler ». Les applis se réinstallent depuis le Microsoft Store (page Debloat → « Réinstaller (Store) »).

## 7. En cas de souci

- **Aide en ligne** : https://unpark.fr/aide (messages d'erreur de Windows, antivirus, vérification du fichier, questions fréquentes).
- **Journal** : chaque action est notée dans `%AppData%\Unpark\logs\` (Paramètres → « Ouvrir les journaux »). Envoie le fichier du jour sur le [Discord](https://discord.unpark.fr), ou partage ton rapport depuis le Diagnostic (« Partager le rapport » ou « Copier le rapport »).
- **Mise à jour** : elle marche de la même façon pour la version installée (dans `C:\Program Files\Unpark`) et pour la version portable ; la version affichée dans les Applications installées suit. L'ancienne version est gardée à côté de l'exe (`….exe.old`) jusqu'au lancement suivant. Si une mise à jour a mal tourné et qu'Unpark ne s'ouvre plus, supprime le nouvel exe et retire `.old` du nom de l'ancien (ex. `Unpark.exe.old` → `Unpark.exe`).
- **Sauvegarde** : les réglages d'origine sont dans `%AppData%\Unpark\backup.json`. **Ne supprime pas ce fichier** tant que des réglages Unpark sont actifs, sinon « Tout annuler » ne pourra plus les remettre.
- **Infos système → Copier le résumé** pour décrire ton PC en une seconde.

## Licence

Unpark est un logiciel libre, distribué sous licence **GNU GPL version 3** (texte complet : [`LICENSE`](LICENSE)). Tu peux l'utiliser, l'étudier, le modifier et le redistribuer ; toute version modifiée que tu diffuses doit rester sous GPL-3.0, avec son code source.

**Le nom « Unpark » et le logo d'Unpark ne sont pas couverts par la licence.** Cela vaut pour le logo dans tous ses fichiers (`site/logo.svg`, `site/favicon.svg`, `site/favicon.ico`, `site/apple-touch-icon.png`, `src/Unpark/Assets/Unpark.ico`, `installer/welcome.bmp`, `installer/header.bmp`). Une version modifiée diffusée par quelqu'un d'autre doit porter un autre nom et un autre logo.

Composants tiers inclus dans l'appli, chacun sous sa propre licence libre : environnement .NET (MIT), CommunityToolkit.Mvvm (MIT), BouncyCastle (MIT). Police du site : Space Grotesk (OFL, `site/fonts/`).

## Politique de signature du code (Code signing policy)

Statut : les versions ne sont **pas encore signées avec un certificat Windows** (Authenticode) ; Windows SmartScreen peut donc afficher un avertissement pour cette appli peu téléchargée. Une signature Windows sera de nouveau demandée plus tard.

- Vérification : l'empreinte SHA-256 de chaque fichier est publiée sur le site et dans les notes de version ; chaque fichier publié a une signature Ed25519 (`.sig`), vérifiée par la mise à jour intégrée avec la taille et l'empreinte avant toute installation.
- Auteur, relecteur et publication des versions : [3vespa](https://github.com/3vespa).
- Confidentialité : Unpark se connecte tout seul seulement à GitHub, pour la mise à jour automatique (désactivable dans Paramètres). Le Diagnostic, quand tu le lances, mesure ta connexion (ping de 1.1.1.1 et de la box, centres de données de jeux, test de débit à la demande). Il n'y a ni statistiques en arrière-plan ni compte, et les journaux restent sur le PC. Aucune donnée envoyée sans ton accord : à partir de la v1.4.0, « Partager le rapport » envoie un rapport anonymisé à unpark.fr seulement après aperçu et clic sur « Envoyer ».
  Politique de confidentialité : https://unpark.fr/confidentialite.

La politique complète est sur https://unpark.fr/signature.

---

## Pour le développeur (compilation sur le serveur Linux)

```bash
./build.sh            # tests + publication → releases/Unpark-vX.Y.Z.exe (SHA-256 affiché)
./build.sh --force    # remplace l'exe de la même version
```

- La version se change dans `src/Directory.Build.props` (`<Version>`) ; elle s'affiche dans l'appli.
- Il faut le **SDK .NET 10 officiel de Microsoft** (LTS, maintenu jusqu'en novembre 2028) dans `~/.dotnet` : celui d'Ubuntu ne contient pas WPF. Le SDK est fixé par `global.json` (branche 10.0). Installation, **sans sudo** (script officiel, dans ton dossier personnel) :
  ```bash
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --install-dir ~/.dotnet --no-path
  ```
- `src/Unpark.Tests/Fixtures/v0.13.0/` : fichiers de `%AppData%\Unpark` écrits par la vraie v0.13.0 (.NET 8). Les tests vérifient que la version actuelle les relit sans perte (sauvegarde « Tout annuler » comprise). `Fixtures/signatures/` : vraies signatures de mise à jour, vérifiées par les tests.
- Exe autonome (self-contained, single-file, win-x64, ~70 Mo), manifeste `requireAdministrator`.

```
src/Unpark/         interface WPF (MVVM CommunityToolkit.Mvvm, thème sombre)
src/Unpark.Core/    logique : réglages réversibles (IsApplied/Apply/Revert), sauvegarde, journal,
                    point de restauration, plan d'alimentation, Gaming, Démarrage, Nettoyage, disques, Debloat, infos
src/Unpark.Tests/   tests automatiques (tournent sous Linux, Windows simulé)
releases/           exe publiés (pas dans git)
```

### Mesurer les performances (sur le PC Windows)

`scripts/measure.ps1` mesure, sans rien modifier : temps jusqu'à la fenêtre utilisable (1er lancement à part, puis médiane), mémoire au repos, temps de changement de page (1re et 2e ouverture) et taille de l'exe. Dans un **PowerShell en administrateur** (sinon la fenêtre UAC fausse les temps), dans le dossier des exe :

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\measure.ps1 -Exe .\Unpark-v0.10.1.exe, .\Unpark-v0.11.0.exe
```

Résultats : tableau à l'écran et fichier CSV sur le Bureau. Un exe qui plante est noté en erreur sans arrêter les autres.

### Comparer des variantes du plan d'alimentation (sur le PC Windows)

`scripts/power-variants.ps1` crée des plans de test sans passer par l'appli, pour les comparer en jeu avec le même protocole. PowerShell en administrateur : `-Installer`, puis `-Utiliser Equilibre|Unpark|V1|V2|V3` avant chaque série, `-Exporter` (valeurs réelles de chaque plan, fichier sur le Bureau), et `-Retirer` à la fin (plan et mode d'origine remis, plans de test supprimés).

- **Equilibre** : plan Équilibré de Windows, mode par défaut. **Unpark** : Unpark Performance actuel.
- **V1** : Équilibré + mode « Meilleures performances ». **V2** : copie d'Équilibré avec les cœurs jamais stationnés + « Meilleures performances ». **V3** : V2 + préférence performances/énergie à 10 et boost « Agressif ».
- Protocole : même jeu, même scène, mêmes réglages graphiques ; 1 minute d'attente après chaque changement de plan ; au moins 5 passages par variante, en alternant l'ordre (A B C D E, puis E D C B A) pour ne pas avantager une variante par la chaleur ; noter FPS moyen et 1 % low de chaque passage, plus la température et la fréquence du processeur (HWiNFO).

### Logo, site et publication

```bash
python3 scripts/make-icons.py      # régénère les icônes (exe, favicon) à partir du logo
./scripts/prepare-release.sh       # met le site à jour (version, taille, date, SHA-256) et écrit releases/notes-vX.Y.Z.md
```

- `site/` : site vitrine statique (HTML + CSS, aucune dépendance, aucun script dans le navigateur ; police Space Grotesk hébergée sur place, licence OFL dans `site/fonts/`). Publié comme **Worker Cloudflare à fichiers statiques** : `wrangler.jsonc` à la racine (`npx wrangler deploy`), en-têtes dans `site/_headers`, page `site/404.html` pour les adresses inconnues. La page d'accueil passe par le code du Worker (`worker/index.js`) : il y écrit sous le bouton le total des téléchargements de tous les `Unpark-Setup-v*.exe` des versions publiées (pré-versions de test et brouillons exclus), lu sur l'API publique GitHub par le Worker (jamais par les visiteurs) et gardé une heure en cache ; si GitHub ne répond pas, le dernier chiffre lu (24 h au plus) est gardé, sinon la ligne reste cachée. Facultatif : un jeton GitHub en lecture seule (`npx wrangler secret put GITHUB_TOKEN`) évite de dépendre de la limite de GitHub pour les appels sans jeton.
- **https://unpark.fr/api/stats** (lecture seule, JSON) : `{"setupDownloads": 1234, "latestVersion": "1.0.1", "updatedAt": "…"}`. Même chiffre (pré-versions et brouillons exclus) et même cache que la page d'accueil (GitHub lu au plus une fois par heure ; dernier chiffre gardé 24 h si GitHub ne répond pas). Sans chiffre récent : statut 503, valeurs `null`, rien d'inventé. Utilisé par la commande `+stats` et le salon compteur du bot Discord. Tests du Worker : `node --test worker/*.test.mjs`.
- **Rapports en ligne** (`worker/reports.js`, à partir de la v1.4.0) : bouton « Partager le rapport » du Diagnostic (aperçu, trois cases, rien n'est envoyé avant « Envoyer »). Le rapport est fabriqué et anonymisé dans l'appli (`src/Unpark.Core/Sharing/` : nom du PC, utilisateur, IP, MAC, chemins, e-mails retirés ; ni nom de connexion réseau ni dossiers de jeux), puis revérifié champ par champ par le Worker (champ inconnu = refus, 256 Ko au plus, 3 envois par minute et par IP, IP jamais enregistrée).
  - Adresses : `POST /api/reports`, `GET|DELETE /api/reports/{id}` (en-tête `X-Delete-Code`), `/r/{id}` (lien privé), `/p/{idPublic}` (version publique réduite, autre identifiant), `/rapports` (derniers rapports publics), `DELETE /api/admin/reports/{id ou idPublic}` (en-tête `Authorization: Bearer <ADMIN_TOKEN>`). Pages sans aucun script (CSP), `noindex`, textes échappés.
  - Stockage : rapports complets dans le bucket R2 `unpark-rapports` (juridiction UE), index et statistiques dans la base D1 `unpark-rapports` (tables créées par le Worker au premier appel). Identifiants et codes de suppression de 128 bits ; seule l'empreinte SHA-256 du code est gardée. Tâche quotidienne : rapports non ouverts depuis 1 an et statistiques de plus de 2 ans effacés.
  - Dans l'appli : « Mes rapports en ligne » liste les envois de ce PC (`%AppData%\Unpark\rapports-en-ligne.json`, codes chiffrés par DPAPI) avec un bouton Supprimer.
  - Secrets à créer dans Cloudflare (jamais dans le dépôt) : `ADMIN_TOKEN` (modération : suppression, masquage, liste) et `BACKUP_TOKEN` (sauvegarde, lecture seule).
  - Sauvegarde : `GET /api/admin/export` (une ligne JSON par enregistrement), et `GET /api/admin/export/reports?after=…` (rapports complets R2, par pages de 100), tirés chaque nuit par le serveur maison avec `scripts/backup/` (script, service et minuterie systemd ; utilisateur temporaire sans droits, jeton passé par `LoadCredential`, sauvegardes gzip dans `/var/lib/unpark-backup` : `rapports-AAAA-MM-JJ.ndjson.gz` pour la base, `rapports-r2-AAAA-MM-JJ.ndjson.gz` pour les rapports, 60 jours gardés). Installation sur le serveur (une fois ; la 4e commande demande le jeton sans l'afficher, `read -s` exige bash) :
    ```bash
    sudo install -m 755 scripts/backup/unpark-backup.sh /usr/local/bin/
    sudo install -m 644 scripts/backup/unpark-backup.service scripts/backup/unpark-backup.timer /etc/systemd/system/
    sudo install -d -m 700 /etc/unpark-backup
    sudo bash -c 'umask 077; read -rs -p "Jeton de sauvegarde : " t; echo; printf "Authorization: Bearer %s\n" "$t" > /etc/unpark-backup/header'
    sudo systemctl daemon-reload && sudo systemctl enable --now unpark-backup.timer
    sudo systemctl start unpark-backup.service && journalctl -u unpark-backup -n 3
    ```
    Après une mise à jour du script : refaire seulement la 1re commande.
  - Modération : `scripts/admin-rapport.sh`, à lancer sur le serveur maison (bash, curl ; python3 pour « lister »). Adresses utilisées, toutes avec `Authorization: Bearer <ADMIN_TOKEN>` : `DELETE /api/admin/reports/{id ou idPublic}`, `POST /api/admin/reports/{id ou idPublic}/hide` (ou `/unhide`), `GET /api/admin/reports?limit=N`.
    ```bash
    sudo admin-rapport.sh lister [nombre]              # derniers rapports publics (30 par défaut), avec date et « [MASQUÉ] »
    sudo admin-rapport.sh masquer <lien ou identifiant>  # retiré de /rapports et de son lien /p/… ; rien n'est supprimé
    sudo admin-rapport.sh afficher <lien ou identifiant> # annule « masquer »
    sudo admin-rapport.sh supprimer <lien ou identifiant> # supprime tout : lien privé, version publique, statistiques
    ```
    Liens acceptés : `unpark.fr/r/…`, `unpark.fr/p/…` (avec ou sans `https://`) ou l'identifiant seul. Le jeton est lu dans `/etc/unpark-admin/token` (propriétaire root, droits 600, sinon refus), ou demandé sans être affiché si ce fichier n'existe pas. Il n'est jamais affiché, ni passé sur la ligne de commande de curl (curl lit l'en-tête dans un descripteur de fichier). Résultat clair (supprimé, masqué, introuvable, jeton refusé) et codes de sortie : 0 fait, 1 introuvable, 2 mauvaise utilisation, 3 jeton refusé ou absent, 4 autre erreur. Installation (une fois) :
    ```bash
    sudo install -m 755 scripts/admin-rapport.sh /usr/local/bin/admin-rapport.sh
    sudo install -d -m 700 /etc/unpark-admin
    sudo bash -c 'umask 077; read -rs -p "Jeton administrateur : " t; echo; printf "%s\n" "$t" > /etc/unpark-admin/token'
    ```
- L'exe (~70 Mo) va sur **GitHub Releases** : Cloudflare refuse les fichiers statiques de plus de 25 Mo.
- `scripts/release.conf` : le dépôt GitHub des releases (`pseudo/depot`).
- `prepare-release.sh` ne publie rien : il signe l'exe et l'installateur, met à jour le site, puis affiche la commande `gh release create` (installateur, exe portable et leurs `.sig`).
- Le site se déploie tout seul quand `main` est poussé (Worker Cloudflare relié au dépôt GitHub) : ne pousser une modification du site qu'au moment de publier.
- Adresse du site : **https://unpark.fr** (et www.unpark.fr), domaine acheté chez LWS, serveurs DNS confiés à Cloudflare, relié au Worker comme domaine personnalisé (tableau de bord Cloudflare). L'ancienne adresse https://unpark.vespa.workers.dev reste en ligne (`workers_dev: true` dans `wrangler.jsonc`) ; la page indique unpark.fr comme adresse principale (`canonical`). **https://discord.unpark.fr** redirige vers l'invitation Discord (règle de redirection Cloudflare) : pour changer d'invitation, modifier seulement cette règle.

### Compilation GitHub Actions

`.github/workflows/build.yml` compile Unpark sur les machines de GitHub à chaque push sur `main`, à chaque pull request et à chaque tag : tests, exe et installateur. **Il ne publie rien et ne crée jamais de release** ; la publication reste faite à la main depuis le serveur (`prepare-release.sh`, signature Ed25519, `gh release`).

- Les fichiers **non signés** sont gardés 14 jours dans l'onglet Actions (artefact `Unpark-vX.Y.Z-non-signe`), pour vérifier que la compilation de GitHub marche.
- Signature Windows (Authenticode) : étapes prêtes mais **inactives** tant que leur configuration n'existe pas dans les réglages du dépôt (détails en tête de `.github/workflows/build.yml`). Une fois actives, sur un tag `vX.Y.Z` : `Unpark.exe` et le désinstalleur `uninstall.exe` sont signés, puis l'installateur, refait avec ces deux fichiers signés par `scripts/ci-installer.sh`. Résultat : artefact `Unpark-vX.Y.Z` (exe et installateur signés, `SHA256SUMS.txt`), à publier à la main.
- Le désinstalleur est fabriqué par `makensis` lui-même : `build.sh --ci` le copie dans `releases/uninstall.exe` (`-DUNINSTALLER_OUT`), puis le 2e passage le remplace par sa version signée (`-DSIGNED_UNINSTALLER`, `!uninstfinalize` dans `installer/unpark.nsi`). `scripts/authenticode-same.py` vérifie à chaque étape que le fichier signé est exactement le fichier compilé, plus une signature, et rien d'autre ; sinon tout s'arrête.
- Seuls les fichiers dont le produit est « Unpark », l'éditeur « Unpark » et la version celle du tag sont signés.

### Installateur (NSIS)

- **NSIS 3** sur le serveur, une seule fois : `sudo apt install nsis` (compilateur `makensis`, paquet officiel d'Ubuntu). Aucun module tiers.
- `installer/unpark.nsi` : assistant en français (Bienvenue, dossier, options, installation, terminé), raccourcis menu Démarrer et bureau, entrée « Applications installées » (`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Unpark`, vue 64 bits, éditeur « Unpark »), désinstalleur (`Unpark.exe --tout-annuler`, question séparée sur `%AppData%\Unpark`, suppression de ses seuls fichiers).
- `installer/welcome.bmp`, `installer/header.bmp` : images de l'assistant, générées par `scripts/make-icons.py`.
- `build.sh` compile l'installateur après l'exe (`makensis -WX` : un avertissement arrête la compilation) → `releases/Unpark-Setup-vX.Y.Z.exe`. Il contient le même exe, installé sous le nom fixe `Unpark.exe`.
- L'installateur est signé comme l'exe (`.sig`, même format). L'appli refuse de l'utiliser comme mise à jour : le nom signé n'est pas `Unpark-vX.Y.Z.exe`. La mise à jour automatique remplace toujours l'exe sur place, installé ou portable ; `InstalledCopy` corrige ensuite la version affichée.
- Épinglage : la version installée a un chemin fixe et un raccourci dans le menu Démarrer (comme ParkControl), sans identifiant d'application forcé. Le journal note au lancement d'où tourne l'exe (« version installée » ou « version portable »).

### Clé de signature des mises à jour

La mise à jour intégrée n'installe qu'un exe signé avec la clé Ed25519 d'Unpark.

- **Clé privée** : `~/.config/unpark/update-signing-key.pem` sur le serveur de compilation (dossier en `700`, fichier en `600`). Elle est **hors du dépôt** et ne doit jamais être commitée, envoyée sur Discord ou copiée sur un cloud non chiffré. Elle a été créée par `scripts/make-signing-key.sh`, qui refuse d'en écraser une existante.
- **Clé publique** : dans `src/Unpark.Core/Updates/UpdateKeys.cs` (elle peut être publique).
- **Signature** : `scripts/prepare-release.sh` appelle `scripts/sign-update.sh`, qui écrit `releases/Unpark-vX.Y.Z.exe.sig` (version, nom, taille, SHA-256 de l'exe, et la signature de ces lignes). Le script vérifie que la clé privée correspond bien à la clé publique de l'appli.
- **La sauvegarder** (à faire tout de suite) : c'est un petit fichier texte de 3 lignes. Copie son contenu (`cat ~/.config/unpark/update-signing-key.pem`) dans une **note sécurisée d'un gestionnaire de mots de passe** (Bitwarden, KeePassXC…), et/ou une copie chiffrée sur une clé USB : `gpg -c ~/.config/unpark/update-signing-key.pem` (donne un `.pem.gpg`, protégé par une phrase de passe). Pour la remettre : recopier le fichier au même endroit puis `chmod 600`.
- **Si elle est perdue** : impossible de signer de nouvelles versions. Les applis déjà installées ne se mettront plus à jour toutes seules : il faudra créer une nouvelle clé, publier une version avec la nouvelle clé publique, et que chacun la télécharge une fois à la main.
- **Si elle a fuité** : même chose (nouvelle clé, nouvelle version à télécharger à la main). Pour piéger une mise à jour, il faudrait à la fois la clé ET un accès en écriture aux releases de `3vespa/unpark` : protège aussi ton compte GitHub (double authentification).

**Tester une mise à jour avant de publier** : compile une version plus récente, signe-la (`scripts/sign-update.sh releases/Unpark-vX.Y.Z.exe X.Y.Z`), copie l'exe et son `.sig` dans un dossier du PC Windows, puis lance l'ancienne version avec `--maj-depuis "C:\chemin\du\dossier"`. Mêmes vérifications qu'un téléchargement (signature, version plus récente, SHA-256), puis le bandeau « Redémarrer maintenant » s'affiche. Rien n'est téléchargé dans ce mode.
