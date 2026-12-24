#!/usr/bin/env bash
# Starts the whole production setup on this computer with throw-away data, and tests it from outside, as a visitor.
# Used by hand and in CI. It works in a copy of this folder, so a real .env, secrets/ and backups/ are never touched.
#   ./test-stack.sh          build, test, remove
#   ./test-stack.sh --keep   the same, but leave it running at https://localhost:8543
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
folder="$root/infrastructure/.stack-test"
export ATLAS_PROJECT=atlas-stack-test HTTP_PORT=8180 HTTPS_PORT=8543 PROMETHEUS_PORT=9191 FRONT_SUBNET=172.31.251.0/24
site=https://localhost:8543
keep="${1:-}"
mail=http://localhost:8126

step() { echo; echo "== $*"; }
fail() { echo "FAILED: $*" >&2; exit 1; }
remove() { [ -e "$folder/.env" ] && (cd "$folder" && docker compose --env-file .env -f compose.yaml -f compose.override.yaml down -v --remove-orphans > /dev/null 2>&1); rm -rf "$folder"; }
finish() {
  local code=$?
  if [ $code -ne 0 ] && [ -e "$folder/.env" ]; then (cd "$folder" && docker compose --env-file .env -f compose.yaml -f compose.override.yaml ps -a; docker compose --env-file .env -f compose.yaml -f compose.override.yaml logs --tail 40 api migrations backup web) || true; fi
  [ "$keep" = --keep ] || remove
  exit $code
}

remove
trap finish EXIT
mkdir "$folder"
(cd "$here" && cp -r atlas compose.yaml monitoring .env.example "$folder/")
cd "$folder"
# The mail catcher has no encryption; it is on the API's own networks and part of this test only.
cat > compose.override.yaml <<'Y'
services:
  mail:
    image: axllent/mailpit:v1.35.1
    ports: ["127.0.0.1:8126:8025"]
    networks: [front, monitoring]
Y

step "Set up and start"
./atlas setup localhost
sed -i -e 's|^EMAIL_HOST=.*|EMAIL_HOST=mail|' -e 's|^EMAIL_PORT=.*|EMAIL_PORT=1025|' -e 's|^EMAIL_FROM=.*|EMAIL_FROM=atlas@example.com|' -e 's|^ALERT_EMAIL=.*|ALERT_EMAIL=operator@example.com|' .env
printf 'EMAIL_TLS=false\nPUBLIC_PORT_SUFFIX=:8543\n' >> .env
dc() { docker compose --env-file .env -f compose.yaml -f compose.override.yaml "$@"; }
dc up -d mail
./atlas deploy

jar="$folder/cookies"
# -k: the certificate is made on the spot for localhost.
visit() { curl -sSk -m 20 -b "$jar" -c "$jar" "$@"; }
status() { visit -o /dev/null -w '%{http_code}' "$@"; }
header() { visit -o /dev/null -D - "$1" | tr -d '\r' | grep -i "^$2:" | head -n 1; }
token() { visit "$site/api/v1/auth/csrf" | sed -E 's/.*"token":"([^"]+)".*/\1/'; }
post() { visit -X POST -H "X-XSRF-TOKEN: $(token)" "$@"; }

step "The website"
# The certificate is made just after the start.
for _ in $(seq 30); do visit -o /dev/null $site/ 2> /dev/null && break; sleep 1; done
[ "$(status $site/)" = 200 ] || fail "the front page"
[ "$(status $site/trips/some/page)" = 200 ] || fail "a page inside the app"
[ "$(status $site/assets/missing.js)" = 404 ] || fail "a missing asset should be 404"
[ "$(status "http://localhost:8180/")" = 308 ] || fail "http should lead to https"
header $site/ content-security-policy | grep -q "script-src 'self';" || fail "no security policy"
header $site/ strict-transport-security | grep -q max-age || fail "no HSTS"
header $site/ cache-control | grep -q no-cache || fail "the page must not be cached"
script=$(visit $site/ | grep -oE '/assets/[^"]+\.js' | head -n 1)
header "$site$script" cache-control | grep -q immutable || fail "assets should be cached"
[ "$(status "$site$script.map")" = 404 ] || fail "source maps are public"
echo ok

step "What must not be reachable"
visit $site/openapi/v1.json | grep -q '"openapi"' && fail "the API description is public"
visit $site/health/ready | grep -qE '^(Healthy|Degraded|Unhealthy)' && fail "health is public"
curl -sk -m 20 -H 'Host: evil.example' $site/api/v1/auth/csrf | grep -q token && fail "another host name is accepted"
for port in 5432 8080 9093 9100; do dc ps --format '{{.Ports}}' | grep -q "0.0.0.0:[0-9]*->$port/" && fail "port $port is open"; done
[ "$(dc exec -T api id -u)" != 0 ] || fail "the API runs as root"
dc exec -T api sh -c 'touch /app/x 2> /dev/null' && fail "the API can change its own program"
echo ok

email="visitor-$RANDOM@example.com"; password="a long test pass phrase $RANDOM"
json() { post -H 'Content-Type: application/json' -o /dev/null -w '%{http_code}' -d "$2" "$site/api/v1/$1"; }
# The text of the newest email to $1 whose subject has $2 in it.
letter() {
  local id
  for _ in $(seq 60); do
    id=$(curl -s -m 5 "$mail/api/v1/search?query=to:$1" | tr '{' '\n' | grep -i "\"Subject\":\"[^\"]*$2" -B 6 | grep -oE '"ID":"[^"]+"' | head -n 1 | cut -d'"' -f4) || true
    [ -n "$id" ] && { curl -s "$mail/view/$id.txt"; return; }
    sleep 1
  done
  return 1
}
query() { dc exec -T postgres psql -U atlas -d atlas -qAt -c "$1" | tr -d '\r'; }
signed_in() { visit $site/api/v1/auth/session | grep -q "$email"; }

step "Sign up, confirm by email and sign in"
code=$(json auth/register "{\"email\":\"$email\",\"password\":\"$password\",\"displayName\":\"Visitor\",\"acceptTerms\":true}")
[[ "$code" = 20? ]] || fail "sign-up answered $code"
link=$(letter "$email" "Confirm" | grep -oE 'https://localhost:8543/verify-email\?[^[:space:]]+' | head -n 1) || fail "no confirmation email"
user=$(sed -E 's/.*user=([^&]+).*/\1/' <<< "$link"); code=$(sed -E 's/.*token=([^&]+).*/\1/' <<< "$link")
code=$(json auth/verify-email "{\"userId\":\"$user\",\"token\":\"$code\"}"); [[ "$code" = 20? ]] || fail "confirming answered $code"
code=$(json auth/sign-in "{\"email\":\"$email\",\"password\":\"$password\",\"rememberMe\":true}"); [[ "$code" = 20? ]] || fail "sign-in answered $code"
signed_in || fail "not signed in"
grep -i "atlas" "$jar" | grep -q TRUE || fail "the session cookie is not for https only"
echo ok

step "Visitors are told apart, not taken for the web server"
hash_of() { printf "$(printf '\\x%02x' ${1//./ })" | openssl dgst -sha256 -hmac "$(sed -n 's/^IP_HASH_KEY=//p' .env)" | sed 's/.* //'; }
[ "$(query "SELECT count(*) FROM platform.audit_logs WHERE ip_hash IS NOT NULL")" -gt 0 ] || fail "nothing in the audit log"
web=$(dc exec -T web hostname -i | tr -d '\r' | tr ' ' '\n' | head -n 1)
[ "$(query "SELECT count(*) FROM platform.audit_logs WHERE ip_hash = '$(hash_of "$web")'")" = 0 ] || fail "visitors have the web server's address"
echo ok

step "A picture and the session survive a restart; a waiting email as well"
base64 -d > picture.png <<< iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==
code=$(post -X PUT -F "file=@picture.png;type=image/png" -o /dev/null -w '%{http_code}' $site/api/v1/me/avatar); [[ "$code" = 20? ]] || fail "uploading answered $code"
[ "$(status $site/api/v1/me/avatar)" = 200 ] || fail "the picture can't be read"
dc stop mail 2> /dev/null
json auth/forgot-password "{\"email\":\"$email\"}" > /dev/null
for _ in $(seq 20); do [ "$(query 'SELECT count(*) FROM platform.queued_emails')" = 1 ] && break; sleep 1; done
[ "$(query 'SELECT count(*) FROM platform.queued_emails')" = 1 ] || fail "the email is not stored"
[ "$(query "SELECT count(*) FROM platform.queued_emails WHERE content LIKE '%$email%'")" = 0 ] || fail "the waiting email is readable"
dc restart api 2> /dev/null
dc start mail 2> /dev/null
dc up -d --wait api 2> /dev/null
# After a few failures the next try is minutes away; the test does not wait for it.
query "UPDATE platform.queued_emails SET next_attempt_at = now()" > /dev/null
signed_in || fail "the restart signed people out"
[ "$(status $site/api/v1/me/avatar)" = 200 ] || fail "the picture is gone"
letter "$email" "Reset" > /dev/null || fail "the waiting email was lost"
[ "$(query "SELECT count(*) FROM platform.data_protection_keys WHERE xml NOT LIKE '%EncryptedData%'")" = 0 ] || fail "the session keys are not encrypted"
[ "$(query "SELECT rolsuper FROM pg_roles WHERE rolname = 'atlas_app'")" = f ] || fail "the API's database account is a superuser"
[ "$(query "SELECT string_agg(DISTINCT usename, ',') FROM pg_stat_activity WHERE datname = 'atlas' AND application_name NOT IN ('psql')")" = atlas_app ] || fail "the API uses the owner's database account"
echo ok

step "Backup, check and restore"
./atlas backup
file=$(ls backups | grep '^atlas-.*\.tar\.age$' | tail -n 1)
head -c 21 "backups/$file" | grep -q age-encryption.org || fail "the backup is not encrypted"
./atlas check-backup "$file" | tee check.txt
grep -q ': 1 accounts, 1 files' check.txt || fail "the backup lacks something"
echo AGE-SECRET-KEY-WRONG > wrong.txt
ATLAS_BACKUP_KEY=wrong.txt ./atlas check-backup "$file" > /dev/null 2>&1 && fail "a wrong key was accepted"
ls -A backups | grep -q unfinished && fail "unpacked data was left behind"
post -X DELETE -o /dev/null $site/api/v1/me/avatar
[ "$(status $site/api/v1/me/avatar)" = 404 ] || fail "the picture should be deleted"
query "UPDATE identity.user_profiles SET display_name = 'Changed'" > /dev/null
./atlas restore "$file" --yes
signed_in || fail "the session is gone after restoring"
visit $site/api/v1/auth/session | grep -q '"Visitor"' || fail "the database is not the one from the backup"
[ "$(status $site/api/v1/me/avatar)" = 200 ] || fail "the picture did not come back"
echo ok

step "Monitoring"
ask() { curl -s -m 10 --data-urlencode "query=$1" http://localhost:9191/api/v1/query; }
for _ in $(seq 40); do ask 'atlas_health_status{job="atlas-api"} == 1' | grep -q '"check":"files"' && break; sleep 3; done
ask 'atlas_health_status{job="atlas-api"} == 1' | grep -q '"check":"files"' || fail "no health numbers"
ask 'http_server_request_duration_seconds_count{job="atlas-api"}' | grep -q http_route || fail "no request numbers"
# Prometheus reads the server's numbers every 30 seconds.
for _ in $(seq 25); do ask 'atlas_backup_last_success_timestamp_seconds' | grep -q '"value"' && break; sleep 3; done
ask 'atlas_backup_last_success_timestamp_seconds' | grep -q '"value"' || fail "the backup is not reported"
ask 'node_filesystem_avail_bytes{fstype=~"ext[234]|xfs|btrfs|zfs"}' | grep -q '"value"' || fail "no disk numbers"
ask 'up == 0' | grep -q '"result":\[\]' || fail "something can't be read"
curl -s http://localhost:9191/api/v1/rules | grep -q '"health":"err"' && fail "an alert rule is broken"
[ "$(curl -s http://localhost:9191/api/v1/rules | grep -o '"type":"alerting"' | wc -l)" = 7 ] || fail "not all alert rules are loaded"
dc exec -T alertmanager amtool --alertmanager.url=http://localhost:9093 alert add TestAlert --annotation=summary=Test
letter operator@example.com "TestAlert" > /dev/null || fail "the alert was not sent"
echo ok

step "Everything works"
./atlas status
