#!/usr/bin/env bash
# Sauvegarde quotidienne des rapports en ligne (base D1 et rapports complets R2), tirée depuis le serveur maison.
# Lancé par unpark-backup.service (utilisateur temporaire, sans droits) : rien d'autre n'est stocké sur le serveur.
# Le jeton est lu dans l'en-tête fourni par systemd ($CREDENTIALS_DIRECTORY/header), jamais sur la ligne de commande.
set -euo pipefail

base="${UNPARK_BASE_URL:-https://unpark.fr}"
dir="${STATE_DIRECTORY:?lancer par systemd (StateDirectory)}"
header="${CREDENTIALS_DIRECTORY:?lancer par systemd (LoadCredential)}/header"
keep_days="${UNPARK_BACKUP_DAYS:-60}"

day="$(date -u +%F)"
tmp="$(mktemp "$dir/.export.XXXXXX")"
page="$(mktemp "$dir/.page.XXXXXX")"
trap 'rm -f "$tmp" "$tmp.gz" "$page"' EXIT

fetch() {
  curl --silent --show-error --fail --proto '=https' --max-time 300 --retry 3 --retry-delay 30 \
       -H @"$header" -o "$2" "$1"
}

# Contrôle : première ligne au format attendu.
check() {
  if ! head -n 1 "$1" | grep -q '"format":1'; then
    echo "Sauvegarde refusée : réponse inattendue" >&2
    exit 1
  fi
}

save() { # fichier temporaire → nom final compressé
  gzip -9 -c "$tmp" > "$tmp.gz"
  mv "$tmp.gz" "$dir/$1"
  chmod 600 "$dir/$1"
}

# 1. Base D1 (index, statistiques, empreintes des codes de suppression).
fetch "$base/api/admin/export" "$tmp"
check "$tmp"
db_lines=$(($(wc -l < "$tmp") - 1))
save "rapports-$day.ndjson.gz"

# 2. Rapports complets (R2), par pages de 100.
: > "$tmp"
after=""
reports=0
for _ in $(seq 1 10000); do
  fetch "$base/api/admin/export/reports${after:+?after=$after}" "$page"
  check "$page"
  tail -n +2 "$page" >> "$tmp"
  reports=$((reports + $(tail -n +2 "$page" | grep -c . || true)))
  after="$(head -n 1 "$page" | grep -o '"next":"[A-Za-z0-9_-]*"' | cut -d'"' -f4 || true)"
  [ -n "$after" ] || break
done
save "rapports-r2-$day.ndjson.gz"

find "$dir" -name 'rapports-*.ndjson.gz' -mtime +"$keep_days" -delete
echo "Sauvegarde $day : $db_lines enregistrements de la base, $reports rapports complets"
