#!/usr/bin/env python3
"""Vérifie que chaque bibliothèque citée par un fichier XAML compilé (BAML) est bien dans l'exe.

Une bibliothèque citée mais absente fait planter l'appli au chargement de la fenêtre (cas de la v0.11.0 avec
System.Windows.Controls.Ribbon). Utilisé par build.sh après la publication.

    python3 -I scripts/check-baml-assemblies.py <dossier obj de la publication> <Unpark.exe>
"""
import pathlib
import re
import sys

# Nom complet d'assembly tel que le BAML l'écrit : chaîne précédée de sa longueur (1 octet pour moins de 128 caractères).
FULL_NAME = re.compile(rb"[A-Za-z][\w.]*, Version=\d+\.\d+\.\d+\.\d+, Culture=[\w-]+, PublicKeyToken=(?:null|[0-9a-f]{16})")


def baml_assemblies(data: bytes) -> set[str]:
    names = set()
    for m in FULL_NAME.finditer(data):
        start, text = m.start(), m.group(0)
        # La regex peut avoir avalé l'octet de longueur s'il ressemble à une lettre : on retrouve le bon début.
        for offset in range(0, 3):
            s = start + offset
            if s >= 1 and data[s - 1] == m.end() - s:
                names.add(data[s:m.end()].split(b",")[0].decode("ascii"))
                break
    return names


def main() -> int:
    obj, exe = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
    bamls = sorted(obj.rglob("*.baml"))
    if not bamls:
        print(f"✗ Aucun fichier XAML compilé (.baml) dans {obj}")
        return 1
    bundle = exe.read_bytes()
    cited: dict[str, list[str]] = {}
    for b in bamls:
        for name in baml_assemblies(b.read_bytes()):
            cited.setdefault(name, []).append(b.name)
    if "PresentationFramework" not in cited:
        print("✗ Lecture des fichiers XAML compilés impossible (PresentationFramework introuvable).")
        return 1
    missing = [n for n in sorted(cited) if n != "Unpark" and f"{n}.dll".encode() not in bundle]
    for n in missing:
        print(f"✗ {n}.dll est citée par {', '.join(sorted(cited[n])[:3])}… mais absente de l'exe : l'appli planterait au lancement.")
    if missing:
        return 1
    print(f"✓ {len(bamls)} fichiers XAML compilés : leurs {len(cited)} bibliothèques sont toutes dans l'exe")
    return 0


if __name__ == "__main__":
    sys.exit(main())
