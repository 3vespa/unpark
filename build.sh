#!/usr/bin/env bash
# Compile Unpark, lance les tests, publie un .exe Windows autonome et le copie dans releases/.
# Utilisation : ./build.sh            (refuse d'écraser une version déjà publiée)
#               ./build.sh --force    (remplace releases/Unpark-vX.Y.Z.exe)
#               ./build.sh --ci       (GitHub Actions, .github/workflows/build.yml : copie aussi le désinstalleur produit
#                                      dans releases/uninstall.exe, pour le faire signer ; voir scripts/ci-installer.sh)
set -euo pipefail

FORCE=0 CI_BUILD=0
for arg in "$@"; do
  case "$arg" in
    --force) FORCE=1 ;;
    --ci) CI_BUILD=1 FORCE=1 ;;
    *) echo "✗ Option inconnue : $arg (options : --force, --ci)"; exit 1 ;;
  esac
done

cd "$(dirname "$0")"
ROOT="$(pwd)"

# SDK officiel Microsoft dans ~/.dotnet : celui d'Ubuntu (apt) ne sait pas compiler WPF.
if [ -x "$HOME/.dotnet/dotnet" ]; then
  export DOTNET_ROOT="$HOME/.dotnet"
  export PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# SDK fixé par global.json (branche 10.0, LTS).
if ! dotnet --list-sdks | grep -q '^10\.'; then
  echo "✗ SDK .NET 10 introuvable. Installe-le dans ~/.dotnet (sans sudo) : voir README, « Pour le développeur »."; exit 1
fi
# Installateur (Unpark-Setup-vX.Y.Z.exe) : NSIS, vérifié avant la compilation (qui prend une minute).
command -v makensis >/dev/null || { echo "✗ NSIS introuvable (compilateur de l'installateur) : sudo apt install nsis"; exit 1; }
# Dossier du SDK choisi (~/.dotnet sur le serveur, celui de setup-dotnet sur GitHub Actions).
SDK_VERSION="$(dotnet --version)"
SDK_DIR="$(dotnet --list-sdks | sed -n "s|^$SDK_VERSION \[\(.*\)\]\$|\1|p" | head -1)"
if [ ! -d "$SDK_DIR/$SDK_VERSION/Sdks/Microsoft.NET.Sdk.WindowsDesktop" ]; then
  echo "✗ Ce SDK .NET ne contient pas WPF (SDK d'Ubuntu ?). Installe le SDK officiel dans ~/.dotnet."; exit 1
fi

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Directory.Build.props | head -1)"
[ -n "$VERSION" ] || { echo "✗ Version introuvable dans src/Directory.Build.props."; exit 1; }
OUT="releases/Unpark-v$VERSION.exe"

if [ -e "$OUT" ] && [ "$FORCE" != 1 ]; then
  echo "✗ $OUT existe déjà. Augmente <Version> dans src/Directory.Build.props, ou relance avec --force."
  exit 1
fi

echo "→ Tests…"
dotnet test src/Unpark.Tests/Unpark.Tests.csproj -c Release --nologo -v quiet

echo "→ Publication de Unpark v$VERSION (win-x64, autonome, un seul fichier)…"
PUBLISH="$ROOT/src/Unpark/bin/publish"
rm -rf "$PUBLISH"
dotnet publish src/Unpark/Unpark.csproj -c Release -o "$PUBLISH" --nologo -v quiet

# Chaque bibliothèque citée par un fichier XAML compilé doit être dans l'exe (sinon : plantage au lancement, cf. v0.11.0).
OBJ="$(dirname "$(find "$ROOT/src/Unpark/obj/Release" -name MainWindow.baml -printf '%T@ %p\n' | sort -n | tail -1 | cut -d' ' -f2-)")"
python3 -I scripts/check-baml-assemblies.py "$OBJ" "$PUBLISH/Unpark.exe"

# Parties du runtime retirées volontairement (voir Unpark.csproj) : elles ne doivent pas revenir dans l'exe.
# La table des fichiers d'un exe unique n'est pas compressée : leurs noms y sont lisibles. PresentationFramework sert de témoin.
grep -a -q -F "PresentationFramework.dll" "$PUBLISH/Unpark.exe" || { echo "✗ Vérification du contenu de l'exe impossible (témoin introuvable)."; exit 1; }
for f in System.Windows.Forms.dll System.Windows.Forms.Primitives.dll WindowsFormsIntegration.dll; do
  if grep -a -q -F "$f" "$PUBLISH/Unpark.exe"; then echo "✗ $f est revenu dans l'exe (voir UnparkUnusedRuntimeFiles dans Unpark.csproj)."; exit 1; fi
done

mkdir -p releases
cp "$PUBLISH/Unpark.exe" "$OUT"

SIZE="$(du -h "$OUT" | cut -f1)"
SHA="$(sha256sum "$OUT" | cut -d' ' -f1)"
echo "✓ $OUT ($SIZE)"
echo "  SHA-256 : $SHA"

# Installateur : le MÊME exe, sous le nom fixe Unpark.exe dans Program Files (installer/unpark.nsi).
# -WX : un avertissement de NSIS arrête la compilation (rien de douteux dans l'installateur).
SETUP="releases/Unpark-Setup-v$VERSION.exe"
echo "→ Installateur…"
NSIS_EXTRA=()
[ "$CI_BUILD" = 1 ] && NSIS_EXTRA=(-DUNINSTALLER_OUT="$ROOT/releases/uninstall.exe")
makensis -V2 -WX -DVERSION="$VERSION" -DEXE="$ROOT/$OUT" -DOUTFILE="$ROOT/$SETUP" "${NSIS_EXTRA[@]}" installer/unpark.nsi
echo "✓ $SETUP ($(du -h "$SETUP" | cut -f1))"
echo "  SHA-256 : $(sha256sum "$SETUP" | cut -d' ' -f1)"
