# Changelog d'Unpark

Les versions précédentes sont décrites dans les notes des releases GitHub (3vespa/unpark).

## 1.6.4 (version de test, non publiée)

### Diagnostic refait : 1 minute, complémentaire de UserDiag

Un seul bouton « Lancer le diagnostic (≈ 1 min) ». Tout reste en lecture seule : rien n'est modifié, rien n'est envoyé, aucun pilote noyau, aucun jeu ni anti-triche ouvert.

- **Stabilité en tête** (30 derniers jours) : écrans bleus, plantages d'applis (regroupés par appli ; un jeu qui plante est signalé avec le conseil de vérifier ses fichiers), plantages du pilote graphique, erreurs matérielles WHEA, redémarrages inattendus (Kernel-Power 41 et arrêt inattendu comptés une seule fois). Une phrase claire pour chaque problème.
- **Vérification du repos avant le test** : jeu ouvert, machine virtuelle ou WSL, navigateur lourd, programme qui prend du processeur en continu, Windows Update, analyse Defender, téléchargement (Steam, Epic…). Discord, les logiciels RGB et de périphériques et les applis légères sont tolérés.
  - Un **jeu ouvert bloque le test** : « Ferme le jeu, puis relance » (Unpark ne touche jamais au processus d'un jeu).
  - « Fermer » demande seulement la fermeture de la fenêtre, au clic, comme ✕. Il n'apparaît **jamais** pour un processus de Windows ou système (svchost, dwm, explorer…), un service, un processus sans fenêtre, un programme du dossier Windows, la liste protégée ou un anti-triche : pour eux, seulement l'information.
  - « Continuer quand même » : le résultat porte la mention « Mesuré avec des programmes en arrière-plan, résultat moins fiable ».
  - Les commandes lancées par Unpark ne comptent jamais : la vérification attend qu'elles soient terminées, puis 3 secondes de calme, avant de mesurer.
  - Un programme qui prend du processeur indique qui l'a lancé (« lancé par … »), sauf si c'est Windows.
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
