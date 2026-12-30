# Changelog d'Unpark

Les versions précédentes sont décrites dans les notes des releases GitHub (3vespa/unpark).

## 1.8.0 (version de test, non publiée)

Unpark devient le plus simple possible : **trois écrans** (Mon PC, Avant de jouer, J'ai un problème), puis Avancé et Paramètres. Cette version contient aussi la 1.7.1, qui n'a pas été publiée seule.

### Nouveau menu

- **Mon PC** remplace le Bilan et la page Réglages recommandés : c'est l'écran d'accueil.
- **Avant de jouer** devient une page à part entière (avant, une fenêtre ouverte depuis le Bilan).
- **J'ai un problème** regroupe le Diagnostic (stabilité et Test de latence), Réparer Windows, « Copier » / « Partager le rapport », « Mes rapports en ligne » et le lien vers le ticket Discord.
- **Avancé** (ancienne page Réglages manuels) : Jeux, Alimentation (Mode frais, vrai arrêt du PC), Garder actif, Confidentialité, Applis Microsoft.
- **Paramètres** : Tout annuler, point de restauration, mises à jour, icône près de l'horloge, journaux, « Ce qu'Unpark ne fait pas », à propos.
- **Retirés** : les pages **Nettoyage**, **Démarrage** et **Entretien des lecteurs** (Windows le fait déjà), et la page Rapports (dans J'ai un problème). Mon PC ouvre directement Paramètres → Stockage quand le disque se remplit, et Paramètres → Applications → Démarrage quand des applis lourdes se lancent avec Windows. Si un autre outil a coupé l'optimisation planifiée des lecteurs, Mon PC propose de la remettre. Le code du Nettoyage (qui mettait Windows Update en pause) est supprimé.

### Mon PC : tout ce qui compte, et « Tout corriger »

- Fréquence de l'écran, XMP / EXPO, pilote graphique, pilote chipset, carte mère, cartes réseau, BIOS, emplacement des jeux, espace disque, applis lourdes au démarrage, alimentation (Équilibré + « Meilleures performances »), Mode Jeu, planification GPU, VRR, services changés par un autre outil, anciens réglages d'Unpark et applis retirées par une ancienne version.
- Lignes triées : ❌ d'abord, puis ⚠️, ℹ️ ; les ✅ sont repliées dans « X points OK ».
- **« Tout corriger »** : une liste à cocher de tout ce qui est sûr, puis un seul lot, avec le point de restauration et le récapitulatif habituels. La **confidentialité** et les **applis Microsoft** n'en font plus partie : ce ne sont pas des problèmes du PC, elles restent dans Avancé. Les valeurs de Windows sont proposées décochées.
- Mon PC se relit quand on y revient après un changement ailleurs (Avancé, Tout annuler, Diagnostic).

### Pilotes et BIOS

- **Pilote chipset** (AMD ou Intel), **carte graphique** (NVIDIA, AMD, Intel), **carte mère** (marque et modèle), **cartes réseau** (Ethernet et Wi-Fi) et **BIOS** (version et date). Lecture seule, par WMI et le registre ; rien n'est envoyé.
- Chaque ligne : version et date du pilote, ou « Aucun pilote » / « Pilote Microsoft de base ». ✅ récent, ⚠️ plus de 12 mois (2 ans pour le BIOS ; avant, 6 mois pour le pilote graphique), ❌ absent ou pilote de base.
- **Pilote chipset (AMD et Intel) : pas d'alerte d'âge.** AMD garde d'anciennes dates de pilotes dans ses nouveaux paquets (AMD Chipset Software 8.11.26.148 contient des pilotes du 09/09/2025) : la date ne dit pas si le paquet est à jour. ✅ « AMD Chipset Software x.y » dès qu'il est installé, avec le lien officiel pour vérifier ; ❌ seulement si aucun pilote chipset du fabricant n'est installé.
- Bouton **« Page officielle »**, vers une liste fermée de sites officiels en https (NVIDIA, AMD, Intel, Realtek, ASUS, MSI, Gigabyte, ASRock, Dell, HP, Lenovo, Acer) : page du modèle quand l'adresse est prévisible (ASUS, MSI, ASRock, et Gigabyte avec la révision de la carte lue dans Windows), toujours avec un bouton de secours (recherche support ASUS, sinon page support de la marque) si la page du modèle n'existe pas ; recherche support avec le modèle pré-rempli (portables ASUS) ; sinon page support de la marque (Gigabyte sans révision lisible). Marque non reconnue : « Non reconnu ». Une adresse hors de la liste n'est jamais ouverte (un test le vérifie).
- Sur **portable** : conseil de prendre les pilotes du site du fabricant du PC.
- **BIOS** : « Mets à jour depuis le BIOS ou l'outil du fabricant, ne coupe jamais le courant pendant. Utile surtout pour la stabilité et la compatibilité (Ryzen notamment). », et sur PC fixe le bouton **« Redémarrer dans le BIOS »** (avant, une carte de Réglages manuels).
- **Pilote chipset AMD** : la version affichée est celle du paquet « AMD Chipset Software » (programmes installés), jamais celle d'un sous-pilote ; si elle est illisible, seulement la date.
- Les lignes ℹ️ qui ne demandent rien (planification GPU sur une carte qui n'est pas une RTX 40/50, carte mère, mémoire d'un portable, aucune bibliothèque de jeux) sont rangées avec les points OK.
- **Unpark n'installe, ne télécharge et ne redistribue jamais aucun pilote ni BIOS.**

### Icône près de l'horloge et alertes (facultatives)

- **Désactivée par défaut.** Au premier lancement, une question claire, avec « Non merci » par défaut. Elle se change dans Paramètres.
- Un clic sur l'icône lance **Avant de jouer** ; clic droit : Avant de jouer, Ouvrir Mon PC, Quitter Unpark. Fermer la fenêtre la garde près de l'horloge.
- Unpark démarre avec ta session par une tâche planifiée `\Unpark\Icone` (droits les plus élevés, donc sans fenêtre de contrôle de compte), créée seulement si tu l'acceptes, supprimée quand tu décoches et à la désinstallation. Environ 50 Mo de RAM en fond.
- **Alerte** seulement quand un **vrai problème nouveau** apparaît dans Mon PC (écran repassé à une fréquence plus basse, XMP / EXPO désactivé, pilote graphique de base ou de plus de 2 ans, alimentation changée, disque presque plein, valeur de Windows changée par un autre outil), **une fois par jour au plus**, désactivable. La vérification attend si un jeu est ouvert (noms des programmes seulement, aucun processus ouvert). Un problème corrigé puis revenu est annoncé à nouveau.
- **Une seule instance** d'Unpark : l'ouvrir une deuxième fois affiche la fenêtre déjà ouverte.
- **Mémoire en fond : environ 50 Mo de RAM.** Une fois la fenêtre affichée, WPF garde sa mémoire jusqu'à la fin du processus (106 Mo mesurés fenêtre fermée). Quand tu fermes la fenêtre en mode icône, Unpark se relance donc en icône seule (« --icone », comme la tâche planifiée au démarrage de la session) : 53 Mo de mémoire privée mesurés. La fenêtre revient au clic sur l'icône. L'exe n'est plus compressé (son code n'était plus décompressé en mémoire à chaque lancement : 168 → 107 Mo fenêtre ouverte) et le ramasse-miettes de .NET est réglé pour une petite appli. Pas de « vidage » forcé de la mémoire. La mémoire est notée dans le journal. L'exe portable est plus gros, l'installateur reste compressé.

### Site et aide

- Accueil, aide (« Où sont passés Nettoyage et Démarrage ? », « Unpark met-il à jour mes pilotes et mon BIOS ? », « À quoi sert l'icône près de l'horloge ? »), guides, confidentialité (lecture des pilotes et icône, rien n'est envoyé) et README suivent les nouveaux écrans.


### Services Windows changés par un autre outil : des lignes de Mon PC

- Mon PC ne montre que les **éléments qui ne sont pas à la valeur de Windows** (services, Prefetch, maintenance automatique, délais d'arrêt…), une ligne chacun.
- Chaque ligne a un **titre court** (ex. « Spouleur d'impression ») et **une seule phrase** : ce qui ne marche plus quand c'est changé. L'explication commune est affichée une seule fois.
- Un bouton **« Remettre par défaut »** par ligne ; « Tout corriger » les propose aussi, **décochés** (un service coupé l'était peut-être exprès). Plus de bouton « Annuler ».
- Un élément remis par Unpark affiche simplement « Remis par Unpark ». Pour revenir en arrière : « Tu avais coupé un service exprès ? Tu peux le recouper toi-même dans Services (services.msc). »
- Textes corrigés : « Tout annuler » garde ces valeurs de Windows (c'est le cas depuis la 1.6.0) ; le Diagnostic ne dit plus le contraire.

### Nouvel outil « Réparer Windows » (J'ai un problème)

- Vérifie et répare Windows avec ses **outils officiels**, en administrateur :
  1. **Vérification rapide** de l'image de Windows (`DISM /CheckHealth`, quelques secondes) ;
  2. **Réparation de l'image** (`DISM /RestoreHealth`, 10 à 20 minutes, avec Internet), **seulement si** la vérification rapide trouve un problème ;
  3. **Fichiers système** (`sfc /scannow`) ;
  4. **Disque** (`chkdsk C: /scan`) : lecture seule, sans redémarrage ni réparation forcée.
- **Console intégrée** au style d'Unpark, sans fenêtre noire : le texte défile en direct, avec l'étape en cours, le pourcentage de DISM et de sfc et le temps écoulé. Les accents s'affichent bien (sfc écrit en UTF-16, chkdsk dans la page de codes de la console). Bouton « Copier le journal ».
- **Résumé en langage simple** pour chaque étape : « Rien trouvé », « Problèmes réparés » ou « Impossible de réparer », avec quoi faire ensuite (redémarrer et relancer, ou réinstaller Windows en gardant ses fichiers).
- Si sfc n'arrive pas à tout réparer alors que l'image n'a pas été réparée : bouton « Réparer l'image, puis revérifier ».
- Si chkdsk trouve des erreurs : bouton « Réparer le disque au prochain redémarrage… » (`chkdsk C: /f`), **avec confirmation, jamais automatique**. Unpark répond seulement « oui » à la question de chkdsk ; rien ne redémarre. `Repair-Volume` n'a pas été retenu : la documentation de Microsoft ne dit pas qu'il programme la réparation du disque de Windows au redémarrage.
- Règles :
  - avertissement avant de lancer (durée, ne pas éteindre le PC, on peut continuer à l'utiliser, mais pas jouer) ;
  - **refusé si un jeu est ouvert** (même règle que le Test de latence) ;
  - **pas d'annulation** pendant une commande : « Masquer » (la réparation continue, un bandeau permet de revenir) et « Arrêter après cette étape » ;
  - Unpark refuse de se fermer ou de se mettre à jour pendant une réparation ;
  - **rien n'est envoyé** et aucune autre commande ne peut être lancée (liste fermée, un test le vérifie).
- Le **Diagnostic** propose « Réparer Windows » sur les écrans bleus et quand beaucoup d'applis plantent.
- **chkdsk bloqué par Windows** (« Accès refusé », vu sur un PC où chkdsk.exe est refusé même lancé à la main, alors que dism, sfc, fsutil et defrag marchent ; droits, signature, IFEO, AppLocker, ASR et protection contre les exploits normaux : sans doute le pilote d'un autre logiciel) : Unpark réessaie une fois après 2 secondes, puis marque l'étape **« Ignorée : Windows bloque chkdsk sur ce PC »** (en gris, pas en erreur) et termine le résumé, avec le conseil de réinstaller Windows en gardant ses fichiers si besoin. Le journal note ce qui peut bloquer chkdsk (en lecture seule).

## 1.7.0 (publiée le 28/12/2026)

### Nouvelle ligne : « Ton PC bien réglé, rien d'autre »

Unpark ne garde que le **mode Recommandé** et les réglages Windows à l'effet réel et prouvé. Tout ce qu'il applique reste annulable.

### Retiré

- **Le mode Maximal** : plus aucun service coupé, plus aucune appli désinstallée. La page de retrait des applis est supprimée.
- **Réglages retirés** (effet faible, non prouvé ou risqué) : Intégrité de la mémoire désactivée, dossiers de jeux exclus de l'indexation, tâches de télémétrie désactivées, effets visuels allégés.
- Ils ne sont plus proposés ni appliqués, mais restent **annulables**.

### Gardé

- « **Fin de tâche** » au clic droit de la barre des tâches, en option dans Réglages manuels → Jeux : du confort, aucun effet sur les FPS.

### Nouvelle section « Garder actif » (Réglages manuels)

- « **Carte réseau toujours active** » : Windows ne peut plus mettre ta carte réseau en veille, et ses économies d'énergie (EEE, Green Ethernet) sont coupées. Aucun gain de FPS ni de ping prouvé, mais ça évite les rares coupures liées à la veille.
- « **Périphériques USB toujours actifs** » : la veille sélective USB est coupée sur le plan actif, sur secteur seulement (sur batterie, Windows garde sa valeur). Évite qu'une souris, un clavier ou un micro se déconnecte. Aucun gain de FPS.
- Cochés par défaut sur un PC fixe, décochés sur un portable (batterie). Jamais dans le mode Recommandé. Annulables avec « Tout annuler ».
- Si une ancienne version avait coupé les économies d'énergie de la carte réseau, la ligne s'affiche maintenant dans « Garder actif ».

### Alimentation : le réglage officiel de Windows

- Les plans **Unpark Performance** et **Unpark Portable** sont retirés.
- Le mode Recommandé active le plan **Équilibré** de Windows et le mode d'alimentation **« Meilleures performances »** sur secteur (Paramètres → Système → Alimentation). C'est le même réglage sur tous les PC : PC fixe, portable, veille moderne, Ryzen X3D.
- Sur un portable, la batterie garde le mode choisi par Windows.
- **Si tu avais un plan Unpark** : au premier lancement, Unpark passe tout seul sur Équilibré + Meilleures performances et supprime ses plans. C'est noté dans le journal. « Tout annuler » remet le plan que tu avais avant Unpark.
- Pourquoi : désactiver le parcage des cœurs n'a pas de gain prouvé en jeu, et le PC consomme plus au repos.
- **Diagnostic** : Équilibré + Meilleures performances est en vert ; un plan personnalisé (Performances élevées, Bitsum, Ultimate, ancien plan Unpark) est une simple information.

### Pour ceux qui ont utilisé une ancienne version

- Nouvelle carte **« Anciens réglages d'Unpark »** dans Réglages recommandés : chaque ancien réglage encore en place, avec « Remettre comme avant ». Le Diagnostic les liste aussi, et **Tout annuler** les remet.
- Nouvelle carte **« Applis retirées par une ancienne version »** : « Ouvrir dans le Store » ouvre la page de l'appli dans le Microsoft Store. Unpark ne réinstalle rien à ta place.

### Nouveau : « Ce qu'Unpark ne fait pas »

Dans Paramètres et sur unpark.fr/ne-fait-pas : 24 tweaks connus et pourquoi Unpark ne les fait pas (services coupés, désinstallations, SysMain, timer resolution, ISLC, HPET et bcdedit, C-states coupés dans le BIOS, « BIOS optimisés », Nagle, DNS personnalisés, SystemResponsiveness, priorité temps réel, FilterKeys, MSI mode, nettoyeurs de registre, plans d'alimentation personnalisés et « miracles », « Performances maximales » NVIDIA en global, OS custom, gain de ping ou de FPS promis pour la carte réseau ou l'USB…).

### Nouveaux noms

- Les menus s'appellent maintenant **Réglages recommandés** (avant : Optimiser) et **Réglages manuels** (avant : Réglages).
- Unpark ne parle plus d'« optimisation » : il règle Windows. Les noms officiels de Windows restent (« Optimiser les lecteurs », « Optimisation de la distribution », « Optimisations pour les jeux en fenêtre »).
- L'outil des lecteurs devient « **Entretien des lecteurs** », avec le bouton « Entretenir » (TRIM ou défragmentation, comme avant).

### Textes plus justes

- **Test de latence** : il repère un pilote qui cause des saccades. Il ne mesure pas ta latence en jeu, et l'appli, le site et les guides le disent.
- **Avant de jouer** : la RAM libre est affichée pour information, sans « avant → maintenant » après une fermeture. Une phrase explique que Windows utilise la RAM libre comme cache, et que c'est normal.

### Autres changements

- **Widgets** : non proposés sur Windows 11 26H2, qui refuse leur stratégie ; l'appli explique comment les cacher dans Paramètres.
- **Diagnostic** : l'Intégrité de la mémoire activée est en vert ; l'indexation est une simple information.
- Le guide NVIDIA dit maintenant « Normal » en global, et « performances maximales » seulement par jeu.

### Correction (de la 1.6.6, jamais publiée)

Le pilote de la carte graphique n'est plus masqué dans la config du rapport : « Carte graphique : AMD Radeon RX 470 Series (pilote 19.30.25.10) » au lieu de « (pilote [masqué]) ».

## 1.6.5 (publiée le 27/12/2026)

### Rapport du Diagnostic complet et anonymisé

« Copier le rapport » et « Partager le rapport » partent maintenant du **même rapport**, anonymisé une seule fois.

- **Texte copié pour Discord** : la config du PC (processeur, carte graphique et pilote, RAM, carte mère, disques, écrans, réseau, Windows), la version d'Unpark, toutes les lignes du Diagnostic, et l'explication des points orange et rouges.
- **Test de latence complet** : le pilote le plus lent, le système, et pour chaque serveur (Paris, Francfort, Londres) son ping, sa gigue et ses pertes. Un serveur qui ne répond pas est cité.
- **Conditions de mesure** : si le test a été lancé avec des programmes en arrière-plan, une ligne à part le dit (« résultat moins fiable »), avec les programmes. Elle apparaît aussi dans la liste publique.
- **Ping sous charge** : en plus du ping au repos et sous charge, la **gigue et les pertes**, calculées à partir des pings déjà faits pendant le test (aucune requête en plus).
- **Stabilité détaillée** : toutes les applis qui ont planté, jusqu'à 10 (l'écran en montre 3).
- Le ping sous charge et le test de la souris n'apparaissent que s'ils ont été lancés. Les liens « Voir le Bilan » et « Voir avec UserDiag » ne sont plus dans le rapport.

### Infos sensibles : « [masqué] »

Remplacés par « [masqué] » partout dans le rapport (texte copié, envoi, aperçu) : nom d'utilisateur et du PC, chemins de fichiers, adresses IP et MAC (y compris celle de la borne Wi-Fi), adresses e-mail, identifiants Windows (SID), clés de produit, **numéros de série** (BIOS, carte mère, disques, RAM, UUID du PC) et **nom du réseau Wi-Fi**. Ces derniers sont lus sur le PC seulement pour être masqués : jamais affichés, jamais envoyés, jamais écrits dans le journal. Les adresses des serveurs publics mesurés (Cloudflare, Google, Quad9) restent visibles. Le nom de la connexion réseau et la liste des dossiers de jeux ne sont jamais recopiés.

Le filtre de secours du site applique les mêmes règles.

**Correction** : un numéro de version de pilote n'est plus pris pour une adresse IP (« pilote [IP] du 06/10/2019 »). Un nombre à 4 parties reste visible s'il suit « pilote », « version » ou « v », ou si une de ses parties dépasse 255 (ex. AMD 27.20.1034.6, NVIDIA 31.0.15.4601, Intel Wi-Fi 22.200.0.6, chipset AMD 8.11.26.148). Les vraies adresses IP restent masquées. Même règle dans le filtre du site.

## 1.6.4 (publiée le 26/12/2026)

### Nouveau : « Avant de jouer »

Bouton **« Avant de jouer »** en haut du Bilan : en environ 4 secondes, ce qui tourne en ce moment et peut gêner ta partie. Lecture seule : rien n'est fermé sans ton clic, ligne par ligne.

- **Connexion** : ce qui télécharge, avec le programme et son débit (Windows Update, Optimisation de distribution, Store, Steam, Epic, Battle.net, EA, OneDrive, Google Drive, Dropbox, torrents…).
- **Mémoire** : la RAM libre (« avant → maintenant » après une fermeture), les programmes de plus de 1,5 Go (les 3 plus gros dès 800 Mo si la RAM libre passe sous 25 %), une machine virtuelle ou WSL allumée, un navigateur lourd.
- **Processeur** : ce qui travaille en continu (plus de 10 % d'un cœur), un installateur ou une mise à jour en cours, Windows Update qui installe, une analyse Defender (affichée seulement, jamais arrêtée).
- **Disque** : ce qui lit ou écrit plus de 20 Mo/s (mise à jour, indexation, synchronisation). Un programme qui télécharge n'apparaît qu'une fois, dans « Connexion ».
- **Une seule carte par programme** : s'il apparaît dans plusieurs parties, tout est réuni (« Brave : télécharge à 3,8 Mo/s · 2,4 Go ») avec un seul « Fermer ». La carte est rangée dans la partie de sa gêne principale (connexion, puis mémoire, processeur, disque).
- Débits toujours en Mo/s, et noms des programmes avec leur majuscule (« Brave », pas « brave »).
- Résumé « Prêt à jouer » ou « 3 choses peuvent te gêner », et « Revérifier ».
- « Fermer » demande seulement la fermeture, comme ✕ ; un programme sans fenêtre se ferme depuis son icône près de l'horloge. « Mettre en pause » ouvre la page officielle (Téléchargements de Steam, Paramètres → Windows Update) : Unpark ne suspend rien lui-même.
- Jamais proposés à la fermeture : Windows et ses services, l'antivirus (Defender, Avast, AVG, Kaspersky, Norton, Bitdefender, ESET, Malwarebytes…), l'anti-triche, les logiciels des pilotes (NVIDIA, AMD, Realtek, Intel), les logiciels RGB et de périphériques, Discord, le jeu ouvert et les lanceurs pendant qu'un jeu est ouvert. Un jeu ouvert n'empêche pas la vérification : il est seulement affiché.
- Ces protections s'appliquent aussi à la vérification du repos du Diagnostic.

### Diagnostic refait : 1 minute, complémentaire de UserDiag

Un seul bouton « Lancer le diagnostic (≈ 1 min) ». Tout reste en lecture seule : rien n'est modifié, rien n'est envoyé, aucun pilote noyau, aucun jeu ni anti-triche ouvert.

- **Stabilité en tête** (30 derniers jours) : écrans bleus, plantages d'applis (regroupés par appli ; un jeu qui plante est signalé avec le conseil de vérifier ses fichiers), plantages du pilote graphique, erreurs matérielles WHEA, redémarrages inattendus (Kernel-Power 41 et arrêt inattendu comptés une seule fois). Une phrase claire pour chaque problème.
- **Vérification du repos avant le test** : jeu ouvert, machine virtuelle ou WSL, navigateur lourd, programme qui prend du processeur en continu, Windows Update, analyse Defender, téléchargement (Steam, Epic…). Discord, les logiciels RGB et de périphériques et les applis légères sont tolérés.
  - Un **jeu ouvert bloque le test** : « Ferme le jeu, puis relance » (Unpark ne touche jamais au processus d'un jeu).
  - « Fermer » demande seulement la fermeture de la fenêtre, au clic, comme ✕. Il n'apparaît **jamais** pour un processus de Windows ou système (svchost, dwm, explorer…), un service, un processus sans fenêtre, un programme du dossier Windows, la liste protégée ou un anti-triche : pour eux, seulement l'information.
  - « Continuer quand même » : le résultat porte la mention « Mesuré avec des programmes en arrière-plan, résultat moins fiable ».
  - Les commandes lancées par Unpark ne comptent jamais : la vérification attend qu'elles soient terminées, puis 3 secondes de calme, avant de mesurer.
  - Un programme qui prend du processeur indique qui l'a lancé (« lancé par … »), sauf si c'est Windows.
  - « System » et les autres processus du noyau ne sont signalés que s'ils prennent **plus d'un cœur entier** pendant toute la mesure. Ils sont mesurés d'abord sans les traces réseau d'Unpark, puis avec : seule la plus petite valeur compte, et les deux sont écrites dans le journal. « lancé par [System Process] » n'est plus jamais affiché.
  - Un téléchargement indique quel programme reçoit les données (Steam, Windows Update…), grâce aux traces réseau de Windows (sans pilote) ; sinon « source inconnue ».
- **Test de latence (30 secondes)**, avec « Ne touche pas au PC pendant 30 secondes » et un compte à rebours. Il s'arrête si un jeu est lancé pendant la mesure.
  - **Pilotes (DPC/ISR)** par les traces ETW de Windows, comme LatencyMon, avec le pilote le plus lent nommé et un conseil.
  - **Système** : retard de réveil des programmes (99 % des fois et au pire) et résolution du minuteur de Windows.
  - **Connexion** : ping, gigue et pertes vers Paris, Francfort et Londres.
  - Une note par partie (Excellente / Correcte / À regarder), avec les seuils expliqués. « Non mesurée » plutôt qu'un faux résultat.
- **Retiré** : le diagnostic avancé de 5 minutes et son historique, les doublons du Bilan (fréquence de l'écran, XMP, pilote graphique, emplacement des jeux, espace libre, Mode Jeu, HAGS, VRR, démarrage), les états des réglages d'Unpark et la liste des modifications de Windows : liens « Voir le Bilan » et « Ouvrir UserDiag » à la place.

## 1.6.3 (publiée le 25/12/2026)

### Nouveau : Bilan du PC (écran d'accueil)

Unpark s'ouvre maintenant sur un **Bilan du PC** : 9 vérifications en lecture seule, en moins de 10 secondes.
Rien n'est modifié sans un clic sur « Corriger ». Une vérification impossible sur un PC affiche « Non vérifiable », jamais un faux résultat.

- **Taux de rafraîchissement** de chaque écran comparé à son maximum. « Corriger » passe au maximum, avec confirmation (retour automatique après 15 secondes sans réponse).
- **Vitesse de la RAM** comparée à la vitesse prévue des barrettes (XMP / EXPO sans doute désactivé). « Comment faire » explique le réglage du BIOS et propose « Redémarrer dans le BIOS ». Sur portable : simple information.
- **Pilote graphique** (NVIDIA, AMD, Intel) : à regarder s'il a plus de 6 mois, avec le lien officiel du fabricant. Sur portable : information, avec le conseil de prendre le pilote du site du fabricant du PC.
- **Emplacement des jeux** : bibliothèques Steam, Riot, Epic, Battle.net, EA (et Ubisoft, Xbox) installées sur un HDD.
- **Espace libre** du disque système : à regarder sous 15 %.
- **Applis au démarrage** : signale les applis lourdes connues (Teams, Adobe, Spotify…). Les lanceurs de jeux (Steam, Battle.net, EA app, Epic, Riot Client), Discord et les logiciels RGB et de périphériques ne sont jamais signalés.
- **Mode Jeu**, **planification GPU** (à regarder seulement sur RTX 40/50, pour DLSS Frame Generation) et **fréquence variable (VRR)**. « Corriger » pour le Mode Jeu et la planification GPU (annulables par « Tout annuler ») ; pour la VRR, « Comment faire » seulement.
- Résumé « X points à regarder » (« Ton PC est bien réglé » s'il n'y en a aucun) et bouton « Relancer le bilan ».
- Les points ✅ sont repliés dans une ligne « X points OK » qu'on peut déplier ; les ⚠️, ℹ️ et « Non vérifiable » restent toujours visibles.
- Nouveau sous-titre sous le logo : « Ton PC bien réglé ».

Aucun pilote noyau, aucune donnée envoyée, aucun jeu ni anti-triche ouvert, pas de nvidia-smi ni de réseau.

### Nouveau : Redémarrer dans le BIOS

- Bouton « Redémarrer dans le BIOS » dans le Diagnostic (à côté du conseil XMP / EXPO) et dans Réglages, avec confirmation. Message clair si le PC n'est pas en UEFI.
