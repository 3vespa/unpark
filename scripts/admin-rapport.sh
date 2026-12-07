#!/usr/bin/env bash
# Modération des rapports en ligne d'Unpark, depuis le serveur maison.
#
#   admin-rapport.sh supprimer <lien ou identifiant>   supprime un rapport : lien privé, version publique et statistiques liées
#   admin-rapport.sh masquer   <lien ou identifiant>   le retire de la page publique /rapports (et de son lien /p/…), sans rien supprimer
#   admin-rapport.sh afficher  <lien ou identifiant>   annule « masquer »
#   admin-rapport.sh lister    [nombre]                derniers rapports publics avec leur date (30 par défaut, 200 au plus)
#
# Liens acceptés : https://unpark.fr/r/…, unpark.fr/p/… (avec ou sans https://, www.) ou l'identifiant seul (22 caractères).
# Jeton ADMIN_TOKEN : lu dans /etc/unpark-admin/token (propriétaire root, droits 600 ; lancer avec sudo), sinon demandé sans
# être affiché. Il n'est jamais affiché, ni écrit sur le disque, ni passé sur la ligne de commande de curl (visible par `ps`) :
# curl lit l'en-tête Authorization dans un descripteur de fichier.
#
# Codes de sortie : 0 fait, 1 introuvable, 2 mauvaise utilisation, 3 jeton refusé ou absent, 4 autre erreur (réseau, serveur).
set -euo pipefail
set +x # le jeton ne doit jamais apparaître dans une trace

BASE="${UNPARK_BASE_URL:-https://unpark.fr}"
# https obligatoire, sauf pour un test local (wrangler dev sur cette machine).
PROTO='=https'
[[ "$BASE" =~ ^http://(localhost|127\.0\.0\.1)(:[0-9]+)?$ ]] && PROTO='=http,https'
TOKEN_FILE="${UNPARK_ADMIN_TOKEN_FILE:-/etc/unpark-admin/token}"
ID_RE='^[A-Za-z0-9_-]{22}$'

usage() {
  sed -n '4,7p' "$0" | sed 's/^# \{0,1\}//' >&2
  exit 2
}

fail() { echo "✗ $1" >&2; exit "${2:-4}"; }

# Identifiant d'un lien de rapport Unpark, ou de l'identifiant seul. Refuse les autres sites.
report_id() {
  local input="$1" rest
  input="${input#"${input%%[![:space:]]*}"}"; input="${input%"${input##*[![:space:]]}"}"
  if [[ "$input" =~ $ID_RE ]]; then echo "$input"; return; fi
  rest="${input#https://}"; rest="${rest#http://}"; rest="${rest#www.}"
  rest="${rest%%[?#]*}"; rest="${rest%/}"
  if [[ "$rest" =~ ^(unpark\.fr|unpark\.vespa\.workers\.dev)/(r|p)/([A-Za-z0-9_-]{22})$ ]]; then
    echo "${BASH_REMATCH[3]}"; return
  fi
  fail "« $1 » n'est pas un lien de rapport Unpark (unpark.fr/r/…, unpark.fr/p/…) ni un identifiant." 2
}

# Jeton : fichier protégé s'il existe (vérifié avant lecture), sinon saisie masquée.
load_token() {
  if [ -e "$TOKEN_FILE" ]; then
    local owner mode
    owner="$(stat -c %U "$TOKEN_FILE")"; mode="$(stat -c %a "$TOKEN_FILE")"
    [ "$owner" = root ] && [ "$mode" = 600 ] || fail "$TOKEN_FILE doit appartenir à root avec les droits 600 (actuellement : $owner, $mode). Corrige avec : sudo chown root: $TOKEN_FILE && sudo chmod 600 $TOKEN_FILE" 3
    [ -r "$TOKEN_FILE" ] || fail "$TOKEN_FILE est réservé à root : relance avec sudo." 3
    TOKEN="$(head -n 1 "$TOKEN_FILE" | tr -d '[:space:]')"
  else
    [ -t 0 ] || fail "Pas de fichier $TOKEN_FILE et pas de terminal pour taper le jeton." 3
    read -rs -p "Jeton administrateur (ADMIN_TOKEN, ne s'affiche pas) : " TOKEN; echo >&2
    TOKEN="$(printf %s "$TOKEN" | tr -d '[:space:]')"
  fi
  [ -n "$TOKEN" ] || fail "Jeton vide." 3
  [[ "$TOKEN" != *[$'\r\n']* ]] || fail "Jeton invalide." 3
}

# Requête au Worker. Réponse dans $BODY, code HTTP dans $STATUS. printf est une commande interne : le jeton n'apparaît dans aucun processus.
request() {
  local method="$1" path="$2" out
  out="$(mktemp)"
  STATUS="$(curl --silent --show-error --proto "$PROTO" --max-time 30 -X "$method" -o "$out" -w '%{http_code}' \
           -H @<(printf 'Authorization: Bearer %s\n' "$TOKEN") "$BASE$path")" || { rm -f "$out"; fail "Le site $BASE ne répond pas."; }
  BODY="$(cat "$out")"; rm -f "$out"
  if [ "$STATUS" = 401 ]; then fail "Jeton refusé par le site : vérifie ADMIN_TOKEN (fichier $TOKEN_FILE ou saisie)." 3; fi
}

server_error() {
  local message
  message="$(printf %s "$BODY" | grep -o '"error":"[^"]*"' | cut -d'"' -f4 || true)"
  fail "Erreur du site (HTTP $STATUS)${message:+ : $message}."
}

cmd="${1:-}"
case "$cmd" in
  supprimer)
    [ $# -eq 2 ] || usage
    id="$(report_id "$2")"; load_token
    request DELETE "/api/admin/reports/$id"
    case "$STATUS" in
      204) echo "✓ Supprimé : rapport $id (lien privé, version publique et statistiques liées)." ;;
      404) echo "✗ Introuvable : aucun rapport $id (déjà supprimé, ou mauvais lien)." >&2; exit 1 ;;
      *) server_error ;;
    esac ;;
  masquer|afficher)
    [ $# -eq 2 ] || usage
    id="$(report_id "$2")"; load_token
    action=hide; [ "$cmd" = afficher ] && action=unhide
    request POST "/api/admin/reports/$id/$action"
    case "$STATUS" in
      200) url="$(printf %s "$BODY" | grep -o '"publicUrl":"[^"]*"' | cut -d'"' -f4)"
           if [ "$cmd" = masquer ]; then echo "✓ Masqué : $url n'apparaît plus dans /rapports et ne s'ouvre plus. Rien n'a été supprimé (lien privé et statistiques gardés)."
           else echo "✓ Réaffiché : $url est de nouveau dans /rapports."; fi ;;
      404) echo "✗ Introuvable : aucun rapport $id (supprimé, ou mauvais lien)." >&2; exit 1 ;;
      409) echo "✗ Ce rapport n'a pas de version publique : rien à masquer." >&2; exit 1 ;;
      *) server_error ;;
    esac ;;
  lister)
    [ $# -le 2 ] || usage
    count="${2:-30}"
    [[ "$count" =~ ^[0-9]+$ ]] && [ "$count" -ge 1 ] || fail "Nombre invalide : $count" 2
    command -v python3 >/dev/null || fail "python3 est nécessaire pour « lister »."
    load_token
    request GET "/api/admin/reports?limit=$count"
    [ "$STATUS" = 200 ] || server_error
    printf %s "$BODY" | python3 -I -c '
import json, sys
from datetime import datetime
from zoneinfo import ZoneInfo
reports = json.load(sys.stdin)["reports"]
if not reports:
    print("Aucun rapport public.")
    sys.exit()
paris = ZoneInfo("Europe/Paris")
for r in reports:
    date = datetime.fromisoformat(r["created"].replace("Z", "+00:00")).astimezone(paris).strftime("%d/%m/%Y %H:%M")
    title = r.get("board") or r.get("cpu") or "?"
    gpu = r.get("gpu") or "?"
    n = r.get("toCheck", 0)
    result = "aucun problème" if n == 0 else str(n) + " à vérifier"
    kind = "avancé" if r.get("advanced") else "rapide"
    flag = "  [MASQUÉ]" if r.get("hidden") else ""
    print(date + "  " + r["publicUrl"] + flag)
    print("    " + " · ".join([title, gpu, kind + ", " + result, "Unpark " + str(r.get("app"))]))
print()
print(str(len(reports)) + " rapport(s) public(s), du plus récent au plus ancien.")
' ;;
  -h|--help|aide|"") usage ;;
  *) echo "✗ Commande inconnue : $cmd" >&2; usage ;;
esac
