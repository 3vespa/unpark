#!/usr/bin/env bash
# Téléchargements des releases GitHub de 3vespa/unpark, fichier par fichier, avec les totaux.
# Utilisation : scripts/stats.sh   (nécessite gh connecté : gh auth login)
# Rien ne vient de l'appli : ce sont les compteurs publics de GitHub (chaque requête de téléchargement compte,
# y compris les mises à jour automatiques et les téléchargements interrompus puis repris).
set -euo pipefail

REPO="${UNPARK_REPO:-3vespa/unpark}"

command -v gh >/dev/null || { echo "✗ gh introuvable (https://cli.github.com)."; exit 1; }

# Une ligne par fichier : tag <TAB> nom <TAB> téléchargements (les plus récentes d'abord, brouillons exclus).
ROWS="$(gh api "repos/$REPO/releases" --paginate \
  --jq '.[] | select(.draft | not) | .tag_name as $t | .assets[] | [$t, .name, .download_count] | @tsv')"

[ -n "$ROWS" ] || { echo "Aucun fichier publié dans les releases de $REPO."; exit 0; }

awk -F'\t' -v repo="$REPO" '
  BEGIN { printf "Téléchargements des releases de %s\n", repo }
  $1 != tag { tag = $1; printf "\n%s\n", tag }
  {
    printf "  %-34s %6d\n", $2, $3
    if      ($2 ~ /^Unpark-Setup-v.*\.exe$/) setup += $3
    else if ($2 ~ /^Unpark-v.*\.exe$/)       exe   += $3
    else if ($2 ~ /^Unpark-v.*\.exe\.sig$/)  sig   += $3
    else if ($2 ~ /^Unpark-Setup-v.*\.exe\.sig$/) ssig += $3
    else                                     other += $3
  }
  END {
    printf "\nTotaux, toutes versions\n"
    printf "  %-34s %6d\n", "Installateur (Unpark-Setup-v*.exe)", setup
    printf "  %-34s %6d\n", "Exe (Unpark-v*.exe)", exe
    printf "\nSignatures (non comptées ci-dessus)\n"
    printf "  %-34s %6d\n", "Unpark-v*.exe.sig", sig
    printf "  %-34s %6d\n", "Unpark-Setup-v*.exe.sig", ssig
    if (other) printf "  %-34s %6d\n", "Autres fichiers", other
    printf "\nLes mises à jour automatiques téléchargent Unpark-vX.Y.Z.exe.sig puis Unpark-vX.Y.Z.exe :\n"
    printf "le total exe mélange donc téléchargements manuels (version portable) et mises à jour.\n"
  }' <<<"$ROWS"
