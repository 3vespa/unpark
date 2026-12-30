#!/usr/bin/env python3
"""Fabrique les pages Guides du site (site/guides.html et site/guides/*.html).

Captures : déposer les PNG/JPG dans site/guides/img/ avec les noms prévus (ex. nvidia-01-frequence.png), puis lancer :
    ~/.venvs/unpark-guides/bin/python scripts/guides.py
Chaque capture est convertie en WebP (1200 px de large au plus) ; l'original n'est pas commité (.gitignore).
Tant qu'une capture manque, la page affiche un emplacement vide propre « Capture bientôt ».
"""
from __future__ import annotations

import html
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "site"
IMG = SITE / "guides" / "img"
MAX_WIDTH = 1200

HONEST = ("Ces réglages enlèvent ce qui freine. Le gain dépend de ton PC : vérifie en jeu (FPS et 1 % low) avant et après. "
          "Le Test de latence d'Unpark repère un pilote qui cause des saccades : il ne mesure pas ta latence en jeu.")

# Chaque réglage : (fichier de capture sans extension, titre, où, valeur conseillée, pourquoi, texte alternatif[, capture partagée])
# La capture partagée (facultative) : nom d'une capture d'un autre réglage qui montre aussi celui-ci.
GUIDES = {
    "nvidia": {
        "title": "Panneau de configuration NVIDIA",
        "short": "NVIDIA",
        "desc": "Les réglages du Panneau de configuration NVIDIA qui comptent vraiment pour jouer : fréquence, couleurs, latence, profil compétitif.",
        "before": 'Avant de commencer : installe le dernier pilote depuis <a href="https://www.nvidia.com/fr-fr/drivers/" rel="noopener">le site de NVIDIA</a>. '
                  "Ouvre le Panneau de configuration NVIDIA : clic droit sur le bureau, « Afficher plus d'options », puis « Panneau de configuration NVIDIA ». "
                  "Les noms peuvent varier un peu selon la version du pilote.",
        "items": [
            ("nvidia-01-frequence", "Résolution et fréquence", "Affichage → Changer la résolution",
             "Résolution et fréquence maximales.",
             "Mets la résolution et la fréquence maximales de ton écran. Mon PC, dans Unpark, vérifie la fréquence pour toi.",
             "", ""),
            ("nvidia-02-plage-couleur", "Plage de couleurs", "Affichage → Changer la résolution → Utiliser les paramètres de couleur NVIDIA → Plage dynamique de sortie",
             "Complète.",
             "En HDMI, la plage « Limitée » donne des noirs gris et une image délavée.",
             "Page Changer la résolution du Panneau NVIDIA : Utiliser les paramètres de couleur NVIDIA coché, Plage dynamique de sortie sur Complète."),
            ("nvidia-03-gsync", "G-SYNC", "Affichage → Configurer G-SYNC → case « Activer G-SYNC, G-SYNC compatible »",
             "Désactivé (profil compétitif).",
             "Sans G-SYNC, l'image s'affiche dès qu'elle est prête, sans attendre l'écran. Avec Reflex et des FPS au-dessus de la fréquence, c'est le moins de retard. De petites déchirures d'image sont possibles : voir la note en bas de page. Si ce menu n'apparaît pas dans ton panneau, ton écran n'est pas compatible : rien à faire.",
             "", ""),
            ("nvidia-04-vsync", "Synchronisation verticale", "Paramètres 3D → Gérer les paramètres 3D → Synchronisation verticale",
             "Désactivé.",
             "La synchronisation verticale attend l'écran avant d'afficher chaque image : elle ajoute du retard.",
             "Gérer les paramètres 3D, onglet Paramètres globaux : Synchronisation verticale sur Désactivé.", "nvidia-08-cache-shader"),
            ("nvidia-05-limite-fps", "Limite de FPS", "Paramètres 3D → Gérer les paramètres 3D → Nombre d'images par seconde maximal",
             "Désactivé : aucune limite dans le pilote.",
             "La limite de FPS se règle dans le jeu (Valorant : Limiter les FPS toujours), jeu par jeu.",
             "Gérer les paramètres 3D, onglet Paramètres globaux : Nombre d'images par seconde maximal sur Désactivé.", "nvidia-06-faible-latence"),
            ("nvidia-06-faible-latence", "Mode de faible latence", "Paramètres 3D → Gérer les paramètres 3D → Mode de faible latence",
             "Activé.",
             "Réduit la file d'images en attente. Les jeux qui ont NVIDIA Reflex (Valorant…) l'ignorent : c'est Reflex qui compte dans ces jeux.",
             "Gérer les paramètres 3D, onglet Paramètres globaux : Mode de faible latence réglé sur Activé."),
            ("nvidia-07-alimentation", "Gestion de l'alimentation", "Paramètres 3D → Gérer les paramètres 3D → Mode de gestion de l'alimentation",
             "Normal en global. « Privilégier les performances maximales » seulement pour un jeu qui saccade, dans Paramètres de programme.",
             "En global, la carte resterait à haute fréquence même au bureau : plus de chaleur et de consommation, sans gain en jeu (elle monte déjà toute seule). "
             "Si un jeu léger saccade parce que la carte baisse sa fréquence, choisis « Privilégier les performances maximales » pour ce jeu seulement.",
             "Gérer les paramètres 3D : l'option Mode de gestion de l'alimentation se trouve dans la même liste que le Mode de faible latence.", "nvidia-06-faible-latence"),
            ("nvidia-08-cache-shader", "Cache des shaders", "Paramètres 3D → Gérer les paramètres 3D → Taille du cache des ombrages",
             "10 Go ou Illimité.",
             "Moins de recompilations des shaders, donc moins de saccades après une mise à jour du jeu ou du pilote.",
             "Gérer les paramètres 3D, onglet Paramètres globaux : Taille du cache des ombrages réglée sur Illimité."),
        ],
    },
    "amd": {
        "title": "AMD Software : Adrenalin Edition",
        "short": "AMD",
        "desc": "Les réglages d'AMD Software Adrenalin qui comptent vraiment pour jouer : fréquence, couleurs, Anti-Lag, profil compétitif.",
        "before": 'Avant de commencer : installe le dernier pilote depuis <a href="https://www.amd.com/fr/support/download/drivers.html" rel="noopener">le site d\'AMD</a>. '
                  "Ouvre AMD Software : clic droit sur le bureau, puis « AMD Software : Adrenalin Edition ». "
                  "Les noms peuvent varier un peu selon la version du pilote.",
        "items": [
            ("amd-01-frequence", "Résolution et fréquence", "Windows → Paramètres → Système → Écran (résolution), puis Paramètres d'affichage avancés (fréquence)",
             "Résolution et fréquence maximales.",
             "Mets la résolution et la fréquence maximales de ton écran. Mon PC, dans Unpark, vérifie la fréquence pour toi.",
             "", ""),
            ("amd-02-freesync", "FreeSync", "AMD Software → Paramètres → Affichage → AMD FreeSync",
             "Désactivé (profil compétitif).",
             "Sans FreeSync, l'image s'affiche dès qu'elle est prête, sans attendre l'écran. Avec Anti-Lag et des FPS au-dessus de la fréquence, c'est le moins de retard. De petites déchirures d'image sont possibles : voir la note en bas de page.",
             "Onglet Affichage d'AMD Software avec AMD FreeSync désactivé."),
            ("amd-03-format-pixel", "Format de pixel", "AMD Software → Paramètres → Affichage → Format de pixel",
             "RGB 4:4:4 Format de pixel PC standard (RGB complet).",
             "Évite l'image délavée (noirs gris), surtout en HDMI.",
             "Onglet Affichage d'AMD Software avec le format de pixel RGB 4:4:4 PC standard."),
            ("amd-04-anti-lag", "Anti-Lag", "AMD Software → Jeux → Graphiques → AMD Radeon Anti-Lag",
             "Activé. Si le jeu propose AMD Anti-Lag 2 dans ses options, utilise plutôt celui du jeu.",
             "Réduit le retard entre ton clic et l'image.",
             "Onglet Graphiques d'AMD Software avec Radeon Anti-Lag activé."),
            ("amd-05-boost", "Radeon Boost", "AMD Software → Jeux → Graphiques → Radeon Boost",
             "Désactivé.",
             "Il baisse la résolution quand tu bouges : l'image devient floue au pire moment.",
             "Onglet Graphiques d'AMD Software avec Radeon Boost désactivé."),
            ("amd-06-chill", "Radeon Chill", "AMD Software → Jeux → Graphiques → Radeon Chill",
             "Désactivé.",
             "Il fait varier les FPS selon tes mouvements, et la visée devient irrégulière. La limite de FPS se règle dans le jeu.",
             "Onglet Graphiques d'AMD Software avec Radeon Chill désactivé."),
            ("amd-07-rsr", "Radeon Super Resolution", "AMD Software → Jeux → Graphiques → Radeon Super Resolution",
             "Désactivé.",
             "Le FSR intégré au jeu donne une meilleure image, quand le jeu le propose.",
             "Onglet Graphiques d'AMD Software avec Radeon Super Resolution désactivé."),
        ],
    },
    "valorant": {
        "title": "Valorant",
        "short": "Valorant",
        "desc": "Les réglages de Valorant qui comptent vraiment : plein écran, limite de FPS, NVIDIA Reflex, qualité, réseau.",
        "before": "Dans Valorant : Paramètres (roue dentée). Les noms anglais sont entre parenthèses, pour le jeu en anglais. Presque tout est dans Vidéo (VIDEO), onglets Général (GENERAL) et Qualité graphique (GRAPHICS QUALITY) ; la mise en mémoire tampon réseau est dans l'onglet Général (GENERAL) du haut.",
        "items": [
            ("valorant-01-plein-ecran", "Mode d'affichage", "Vidéo (VIDEO) → Général (GENERAL) → Mode d'affichage (Display Mode)",
             "Plein écran fenêtré (Windowed Fullscreen) ou Plein écran (Fullscreen).",
             "Sous Windows 11, avec Optimisations pour les jeux fenêtrés activé (Paramètres → Système → Affichage → Graphiques), le plein écran fenêtré a quasiment le même retard, et c'est plus pratique pour changer de fenêtre.",
             "Valorant, Vidéo → Général (client en anglais) : Display Mode sur Windowed Fullscreen.", "valorant-03-limite-fps"),
            ("valorant-02-resolution", "Résolution", "Vidéo (VIDEO) → Général (GENERAL) → Résolution (Resolution)",
             "Résolution et fréquence maximales.",
             "Mets la résolution et la fréquence maximales de ton écran. Mon PC, dans Unpark, vérifie la fréquence pour toi.",
             "", ""),
            ("valorant-03-limite-fps", "Limite de FPS", "Vidéo (VIDEO) → Général (GENERAL) → Limiter les FPS toujours (Limit Framerate Always), puis FPS max toujours (Max FPS Always)",
             "Activé, à une valeur stable que ton PC tient, au-dessus de la fréquence de l'écran (ex. 240 pour un écran 144 Hz).",
             "Des FPS réguliers donnent une visée plus régulière que des FPS qui varient beaucoup. Au-dessus de la fréquence de l'écran, chaque image affichée est plus récente.",
             "Valorant, Vidéo → Général (client en anglais) : Limit Framerate Always sur On, Max FPS Always à 240, NVIDIA Reflex Low Latency sur On."),
            ("valorant-04-reflex", "NVIDIA Reflex", "Vidéo (VIDEO) → Général (GENERAL) → NVIDIA Reflex Low Latency",
             "Activé (On). « Activé + Boost » (On + Boost) seulement si ton processeur limite tes FPS.",
             "C'est le réglage de latence qui compte le plus dans Valorant. Il n'apparaît pas sur une carte AMD.",
             "Valorant, Vidéo → Général (client en anglais) : NVIDIA Reflex Low Latency sur On, sous la limite de FPS.", "valorant-03-limite-fps"),
            ("valorant-05-multithread", "Rendu multithread", "Vidéo (VIDEO) → Qualité graphique (GRAPHICS QUALITY) → Rendu multithread (Multithreaded Rendering)",
             "Activé.",
             "Il répartit le travail sur plusieurs cœurs du processeur : des FPS souvent plus stables.",
             "Valorant, Vidéo → Qualité graphique (client en anglais) : Multithreaded Rendering sur On, en haut de la liste.", "valorant-06-qualite"),
            ("valorant-06-qualite", "Qualité", "Vidéo (VIDEO) → Qualité graphique (GRAPHICS QUALITY) → Qualité des matériaux, des textures, des détails et de l'interface (Material, Texture, Detail et UI Quality)",
             "Bas ou Moyen (Low ou Med).",
             "Valorant est un jeu léger : la qualité haute coûte des FPS sans t'aider à mieux voir.",
             "Valorant, Vidéo → Qualité graphique (client en anglais) : Multithreaded Rendering sur On, Material, Texture, Detail et UI Quality sur Low, VSync, Improve Clarity, Bloom, Distortion et Cast Shadows sur Off."),
            ("valorant-07-vsync", "Synchronisation verticale", "Vidéo (VIDEO) → Qualité graphique (GRAPHICS QUALITY) → Synchro. verticale (VSync)",
             "Désactivée.",
             "La synchronisation verticale attend l'écran avant d'afficher chaque image : elle ajoute du retard. Avec Reflex et des FPS hauts, c'est le réglage compétitif.",
             "Valorant, Vidéo → Qualité graphique (client en anglais) : VSync sur Off.", "valorant-06-qualite"),
            ("valorant-08-effets", "Effets visuels", "Vidéo (VIDEO) → Qualité graphique (GRAPHICS QUALITY) → Améliorer la clarté (Improve Clarity), Bloom (Bloom Quality), Distorsion (Distortion), Ombres projetées (Cast Shadows)",
             "Désactivés.",
             "Ces effets gênent la lecture de l'action ou coûtent des FPS, sans t'aider à viser.",
             "Valorant, Vidéo → Qualité graphique (client en anglais) : Improve Clarity, Bloom Quality, Distortion et Cast Shadows sur Off.", "valorant-06-qualite"),
            ("valorant-09-reseau", "Mise en mémoire tampon réseau", "Général (GENERAL, onglet du haut) → Réseau (NETWORK) → Mise en mémoire tampon réseau (Network Buffering)",
             "Minimum. Modéré (Moderate) seulement si ta connexion perd des paquets.",
             "Au minimum, le jeu attend le moins possible avant d'afficher les mouvements des autres joueurs. Modéré lisse les à-coups dus aux pertes de paquets, au prix d'un petit retard.",
             "Valorant, onglet Général (client en anglais), section Network : Network Buffering sur Minimum, entouré en rouge."),
        ],
    },
}

NAV = """  <header class="nav">
    <div class="wrap nav-inner">
      <a class="brand" href="/" aria-label="Unpark, accueil">
        <img src="/logo.svg" alt="" width="32" height="32">
        <span>Unpark</span>
      </a>
      <nav aria-label="Navigation">
        <a href="/">Accueil</a>
        <a class="nav-guides" href="/guides" aria-current="page">Guides</a>
        <a class="nav-reports" href="/rapports">Rapports</a>
        <a class="nav-help" href="/aide">Aide</a>
        <a class="nav-cta" href="/#telechargement"><svg class="nav-cta-icon" aria-hidden="true" width="16" height="16" viewBox="0 0 16 16"><path d="M8 2v8M4 6.5 8 10.5l4-4M3 14h10" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>Télécharger</a>
      </nav>
    </div>
  </header>
"""

FOOTER = """  <footer class="footer">
    <div class="wrap footer-inner">
      <span>Unpark · logiciel libre (GPL-3.0), gratuit, sans pub, aucune donnée envoyée sans ton accord.</span>
      <span class="muted"><a href="/guides">Guides</a> · <a href="/confidentialite">Confidentialité</a> · <a href="/signature">Politique de signature du code</a> · <a href="https://discord.unpark.fr" target="_blank" rel="noopener">Discord</a> · Non affilié à Microsoft, NVIDIA, AMD, Intel, Riot Games ou Discord.</span>
    </div>
  </footer>
"""


def head(title: str, desc: str, path: str) -> str:
    return f"""<!doctype html>
<html lang="fr">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{html.escape(title)} — Unpark</title>
  <meta name="description" content="{html.escape(desc)}">
  <meta name="theme-color" content="#0F1115">
  <link rel="canonical" href="https://unpark.fr{path}">
  <link rel="icon" href="/favicon.svg" type="image/svg+xml">
  <link rel="icon" href="/favicon.ico" sizes="16x16 32x32 48x48">
  <link rel="stylesheet" href="/styles.css">
</head>
<body>
"""


def convert() -> list[str]:
    """PNG/JPG → WebP (1200 px de large au plus). Renvoie les fichiers convertis."""
    from PIL import Image  # Pillow, environnement à part (voir l'en-tête)

    expected = {item[0] for g in GUIDES.values() for item in g["items"]}
    done = []
    for src in sorted(IMG.glob("*")):
        if src.suffix.lower() not in (".png", ".jpg", ".jpeg") or src.stem not in expected:
            continue
        dst = src.with_suffix(".webp")
        if dst.exists() and dst.stat().st_mtime >= src.stat().st_mtime:
            continue
        with Image.open(src) as im:
            im = im.convert("RGB")
            if im.width > MAX_WIDTH:
                im = im.resize((MAX_WIDTH, round(im.height * MAX_WIDTH / im.width)), Image.LANCZOS)
            im.save(dst, "WEBP", quality=82, method=6)
        done.append(dst.name)
    return done


def size(webp: Path) -> tuple[int, int]:
    from PIL import Image

    with Image.open(webp) as im:
        return im.width, im.height


def figure(name: str, alt: str) -> str:
    webp = IMG / f"{name}.webp"
    if webp.exists():
        w, h = size(webp)
        return (f'<figure class="shot"><img src="/guides/img/{name}.webp" alt="{html.escape(alt)}" width="{w}" height="{h}" loading="lazy" decoding="async"></figure>')
    return '<figure class="shot shot-empty" aria-hidden="true"><span>Capture bientôt</span></figure>'


def shot(item: tuple) -> str | None:
    """Capture du réglage ; None = pas de capture prévue (texte seul)."""
    if len(item) > 6:
        return item[6] or None
    return item[0]


def missing(key: str) -> int:
    return sum(1 for item in GUIDES[key]["items"] if shot(item) and not (IMG / f"{shot(item)}.webp").exists())


def planned(key: str) -> int:
    return sum(1 for item in GUIDES[key]["items"] if shot(item))


def guide_page(key: str) -> str:
    g = GUIDES[key]
    others = " · ".join(f'<a href="/guides/{k}">{GUIDES[k]["short"]}</a>' for k in GUIDES if k != key)
    steps = []
    for i, item in enumerate(g["items"], 1):
        name, title, where, value, why, alt = item[:6]
        steps.append(f"""      <li class="card guide-step" id="{name}">
        <h2><span class="guide-num">{i}</span> {html.escape(title)}</h2>
        <dl class="guide-facts">
          <dt>Où</dt><dd>{html.escape(where)}</dd>
          <dt>Conseillé</dt><dd class="guide-value">{html.escape(value)}</dd>
          <dt>Pourquoi</dt><dd>{html.escape(why)}</dd>
        </dl>
        {figure(shot(item), alt) if shot(item) else ""}
      </li>""")
    soon = '\n      <p class="soon">Captures bientôt</p>' if missing(key) == planned(key) else ""
    sources = ""
    if key in ("nvidia", "amd"):
        sources = ('\n      <p class="card guide-note">Si les déchirures d\'image te gênent : G-SYNC/FreeSync + V-Sync du pilote + limite 3 FPS sous la fréquence '
                   '(<a href="https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/" rel="noopener">méthode Blur Busters</a>).</p>')
    return (head(f"Guide {g['short']} : les réglages qui comptent", g["desc"], f"/guides/{key}") + NAV +
            f"""
  <main class="section policy guide">
    <div class="wrap">
      <p class="guide-crumb"><a href="/guides">Guides</a></p>
      <h1>{html.escape(g['title'])}</h1>
      <p class="lead">Seulement les réglages qui comptent vraiment, avec la valeur conseillée et pourquoi.</p>{soon}
      <p class="card guide-honest">{HONEST}</p>
      <p class="guide-before">{g['before']}</p>
      <ol class="guide-steps">
{chr(10).join(steps)}
      </ol>{sources}
      <p class="back-link">Autres guides : {others} · <a href="/guides">Tous les guides</a></p>
    </div>
  </main>

""" + FOOTER + "</body>\n</html>\n")


def index_page() -> str:
    cards = []
    for key, g in GUIDES.items():
        soon = ' <span class="soon guide-soon">captures bientôt</span>' if missing(key) == planned(key) else ""
        cards.append(f"""        <a class="card feature guide-card" href="/guides/{key}">
          <h3>{html.escape(g['short'])}{soon}</h3>
          <p>{html.escape(g['desc'])}</p>
          <p class="gain">{len(g['items'])} réglages →</p>
        </a>""")
    return (head("Guides : les réglages qui comptent", "Guides NVIDIA, AMD et Valorant : seulement les réglages qui comptent vraiment, avec la valeur conseillée et pourquoi.", "/guides") + NAV +
            f"""
  <main class="section policy guide">
    <div class="wrap">
      <h1>Guides</h1>
      <p class="lead">Les réglages qui comptent vraiment, avec des captures, la valeur conseillée et pourquoi. Aucune promesse de FPS.</p>
      <p class="card guide-honest">{HONEST}</p>
      <div class="grid grid-3">
{chr(10).join(cards)}
      </div>
      <p class="back-link"><a href="/">Retour à l'accueil</a></p>
    </div>
  </main>

""" + FOOTER + "</body>\n</html>\n")


def main() -> int:
    IMG.mkdir(parents=True, exist_ok=True)
    converted = convert()
    for name in converted:
        print(f"WebP : {name}")
    (SITE / "guides.html").write_text(index_page(), encoding="utf-8")
    for key in GUIDES:
        (SITE / "guides" / f"{key}.html").write_text(guide_page(key), encoding="utf-8")
        print(f"/guides/{key} : {planned(key) - missing(key)}/{planned(key)} captures")
    expected = {f"{item[0]}" for g in GUIDES.values() for item in g["items"]}
    unknown = sorted(p.name for p in IMG.glob("*") if p.stem not in expected and p.name != ".gitkeep")
    if unknown:
        print("Fichiers au nom inattendu (non utilisés) : " + ", ".join(unknown), file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
