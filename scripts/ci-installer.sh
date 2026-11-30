#!/usr/bin/env bash
# GitHub Actions (.github/workflows/build.yml), après la 1re signature SignPath : refait l'installateur avec les fichiers signés.
# Utilisation : scripts/ci-installer.sh DOSSIER_SIGNE
#   DOSSIER_SIGNE contient Unpark.exe et uninstall.exe, renvoyés signés par SignPath.
# Avant de s'en servir, vérifie que chacun est exactement le fichier compilé par ./build.sh --ci, plus une signature
# (scripts/authenticode-same.py) : rien d'autre ne peut entrer dans l'installateur.
# Résultat : releases/Unpark-vX.Y.Z.exe (signé) et releases/Unpark-Setup-vX.Y.Z.exe (à signer à son tour).
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$(pwd)"

SIGNED="${1:?Dossier des fichiers signés manquant}"
SIGNED="$(cd "$SIGNED" && pwd)"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Directory.Build.props | head -1)"
EXE="releases/Unpark-v$VERSION.exe"
SETUP="releases/Unpark-Setup-v$VERSION.exe"
[ -f "$EXE" ] && [ -f releases/uninstall.exe ] || { echo "✗ Lance d'abord ./build.sh --ci"; exit 1; }

python3 -I scripts/authenticode-same.py "$EXE" "$SIGNED/Unpark.exe"
python3 -I scripts/authenticode-same.py releases/uninstall.exe "$SIGNED/uninstall.exe"

# Même commande que build.sh ; le désinstalleur produit est remplacé par sa version signée (installer/unpark.nsi).
makensis -V2 -WX -DVERSION="$VERSION" -DEXE="$SIGNED/Unpark.exe" -DOUTFILE="$ROOT/$SETUP" \
  -DSIGNED_UNINSTALLER="$SIGNED/uninstall.exe" installer/unpark.nsi
# L'exe signé ne remplace le non signé qu'une fois l'installateur réussi : en cas d'échec, rien n'est remplacé.
cp "$SIGNED/Unpark.exe" "$EXE"
echo "✓ $SETUP refait avec l'exe et le désinstalleur signés"
