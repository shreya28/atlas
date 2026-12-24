#!/usr/bin/env bash
# Every browser test at one screen size, and with "desktop" Lighthouse too, against the whole production setup.
# Usage: run.sh desktop|laptop|tablet|mobile. Needs Linux, Docker, Node. In GitHub: Actions, "All pages in a browser".
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); root="$here/../.."; stack="$root/infrastructure/.stack-test"; out="$here/out"; size=$1
export ATLAS_SITE=https://localhost:8543 MAILPIT_URL=http://localhost:8126
rm -rf "$out"; mkdir -p "$out"
"$root/infrastructure/production/test-stack.sh" --keep > "$out/stack.log" 2>&1 || { tail -n 40 "$out/stack.log"; exit 1; }
cd "$stack"
export ATLAS_PROJECT=atlas-stack-test HTTP_PORT=8180 HTTPS_PORT=8543 PROMETHEUS_PORT=9191 FRONT_SUBNET=172.31.251.0/24 ATLAS_VERSION; ATLAS_VERSION=$(cat .version)
# All the tests' people come from one address, so the limits for a single visitor have to go.
cat > browser.override.yaml <<'Y'
services:
  api:
    environment:
      RateLimiting__AuthPermitPerMinute: 1000000
      RateLimiting__GlobalPermitPerMinute: 1000000
      RateLimiting__CommunityPermitPerMinute: 1000000
      RateLimiting__SearchPermitPerMinute: 1000000
      RateLimiting__PlannerAiPermitPerMinute: 1000000
Y
dc() { docker compose --env-file .env -f compose.yaml -f compose.override.yaml -f browser.override.yaml "$@"; }
dc up -d --wait web > "$out/up.log" 2>&1 || { tail -n 30 "$out/up.log"; exit 1; }

# The accounts that an operator would have made a moderator and an admin.
jar=$(mktemp); visit() { curl -sSk -m 20 -b "$jar" -c "$jar" "$@"; }
for _ in $(seq 30); do visit -f -o /dev/null $ATLAS_SITE/api/v1/meta 2> /dev/null && break; sleep 1; done
password=$(sed -nE "s/^export const PASSWORD = '(.*)'.*/\1/p" "$root/frontend/atlas-web/e2e/accounts.ts")
for role in Admin Moderator; do
  token=$(visit "$ATLAS_SITE/api/v1/auth/csrf" | sed -E 's/.*"token":"([^"]+)".*/\1/')
  visit -f -o /dev/null -X POST -H "X-XSRF-TOKEN: $token" -H 'Content-Type: application/json' \
    -d "{\"email\":\"the-${role,,}@example.com\",\"password\":\"$password\",\"displayName\":\"The $role\",\"acceptTerms\":true}" $ATLAS_SITE/api/v1/auth/register
  dc exec -T postgres psql -U atlas -d atlas -qc "UPDATE identity.users SET email_confirmed = true WHERE email = 'the-${role,,}@example.com';
    INSERT INTO identity.user_roles (user_id, role_id) SELECT u.id, r.id FROM identity.users u, identity.roles r WHERE u.email = 'the-${role,,}@example.com' AND r.name = '$role'"
done
export ADMIN_EMAIL=the-admin@example.com MODERATOR_EMAIL=the-moderator@example.com

cd "$root/frontend/atlas-web"
npm ci --no-audit --no-fund; npx playwright install --with-deps chromium
code=0
# Without the map's frame rate: these computers have no graphics card.
# The certificate is made on the spot for localhost.
NODE_TLS_REJECT_UNAUTHORIZED=0 npx playwright test --project="$size" --workers=2 --grep-invert 'frame rate' > "$out/tests.log" 2>&1 || code=$?
grep -vE '^\s+✓' "$out/tests.log" | tail -n 150

if [ "$size" = desktop ]; then
  CHROME_PATH=$(node -e "console.log(require('@playwright/test').chromium.executablePath())"); export CHROME_PATH
  for form in mobile desktop; do for page in / /destinations /destinations/jaipur /map /feed /sign-in; do
    name="$form$(tr / - <<< "$page")"
    flags=(); [ $form = desktop ] && flags=(--preset=desktop)
    # Chrome sometimes fails to record a page ("NO_NAVSTART"); that says nothing about the page, so it gets a second try.
    measure() { npx --yes lighthouse@13.9.1 "$ATLAS_SITE$page" "${flags[@]}" --quiet --output=json --output-path="$out/lh-$name.json" --chrome-flags="--headless=new --no-sandbox --ignore-certificate-errors" &&
      node -e 'process.exit(JSON.parse(require("fs").readFileSync(process.argv[1])).runtimeError ? 1 : 0)' "$out/lh-$name.json"; }
    measure || measure || code=1
  done; done
  node -e '
    const fs = require("fs"), dir = process.argv[1]
    console.log("| Page | Speed | Accessibility | Good practice | Search engines | Largest content | Shift | Blocked |\n|---|---|---|---|---|---|---|---|")
    let low = false
    for (const f of fs.readdirSync(dir).filter((f) => f.startsWith("lh-"))) {
      const r = JSON.parse(fs.readFileSync(dir + "/" + f)), c = r.categories, a = r.audits, s = (k) => c[k] ? Math.round(c[k].score * 100) : "-"
      console.log(`| ${f.slice(3, -5)} | ${s("performance")} | ${s("accessibility")} | ${s("best-practices")} | ${s("seo")} | ${a["largest-contentful-paint"].displayValue} | ${a["cumulative-layout-shift"].displayValue} | ${a["total-blocking-time"].displayValue} |`)
      if (!(c.accessibility.score >= 0.95)) low = true
      for (const k of ["accessibility", "best-practices", "seo"]) for (const ref of c[k]?.auditRefs ?? []) if (ref.weight > 0 && a[ref.id].score !== null && a[ref.id].score < 1) console.error(f, k, ref.id, a[ref.id].title)
    }
    if (low) process.exitCode = 1' "$out" > "$out/lighthouse.md" 2> "$out/lighthouse-notes.txt" || code=1
  cat "$out/lighthouse.md" "$out/lighthouse-notes.txt"
fi
exit $code
