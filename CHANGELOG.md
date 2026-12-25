# Changelog d'Unpark

Les versions précédentes sont décrites dans les notes des releases GitHub (3vespa/unpark).

## 1.6.3 (version de test, non publiée)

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
