#!/usr/bin/env bash
# Sauvegarde quotidienne de la base des rapports en ligne (D1), tirée depuis le serveur maison.
# Lancé par unpark-backup.service (utilisateur temporaire, sans droits) : rien d'autre n'est stocké sur le serveur.
# Le jeton est lu dans l'en-tête fourni par systemd ($CREDENTIALS_DIRECTORY/header), jamais sur la ligne de commande.
set -euo pipefail

url="${UNPARK_EXPORT_URL:-https://unpark.fr/api/admin/export}"
dir="${STATE_DIRECTORY:?lancer par systemd (StateDirectory)}"
header="${CREDENTIALS_DIRECTORY:?lancer par systemd (LoadCredential)}/header"
keep_days="${UNPARK_BACKUP_DAYS:-60}"

day="$(date -u +%F)"
tmp="$(mktemp "$dir/.export.XXXXXX")"
trap 'rm -f "$tmp" "$tmp.gz"' EXIT

curl --silent --show-error --fail --proto '=https' --max-time 120 --retry 3 --retry-delay 30 \
     -H @"$header" -o "$tmp" "$url"

# Contrôle : première ligne au format attendu.
if ! head -n 1 "$tmp" | grep -q '"format":1'; then
  echo "Sauvegarde refusée : réponse inattendue" >&2
  exit 1
fi
lines=$(($(wc -l < "$tmp") - 1))

gzip -9 -c "$tmp" > "$tmp.gz"
mv "$tmp.gz" "$dir/rapports-$day.ndjson.gz"
chmod 600 "$dir/rapports-$day.ndjson.gz"
find "$dir" -name 'rapports-*.ndjson.gz' -mtime +"$keep_days" -delete
echo "Sauvegarde $day : $lines enregistrements"
