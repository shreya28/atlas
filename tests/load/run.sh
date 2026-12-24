#!/usr/bin/env bash
# Measures the speed of the whole production setup, filled with invented data. Needs Linux and Docker, and a computer
# with nothing else to do: k6 runs on it as well. In GitHub: Actions, "Load test". The results land in tests/load/out.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); root="$here/../.."; stack="$root/infrastructure/.stack-test"; out="$here/out"
site=https://localhost:8543; mail=http://localhost:8126
rm -rf "$out"; mkdir -p "$out"; chmod 777 "$out"
"$root/infrastructure/production/test-stack.sh" --keep > "$out/stack.log" 2>&1 || { tail -n 40 "$out/stack.log"; exit 1; }

cd "$stack"
export ATLAS_PROJECT=atlas-stack-test HTTP_PORT=8180 HTTPS_PORT=8543 PROMETHEUS_PORT=9191 FRONT_SUBNET=172.31.251.0/24 ATLAS_VERSION; ATLAS_VERSION=$(cat .version)
# One address asks for everything here, so the limits for a single visitor have to go. And the database keeps count.
cat > load.override.yaml <<'Y'
services:
  api:
    environment:
      RateLimiting__AuthPermitPerMinute: 1000000
      RateLimiting__GlobalPermitPerMinute: 1000000
      RateLimiting__CommunityPermitPerMinute: 1000000
      RateLimiting__SearchPermitPerMinute: 1000000
  postgres:
    command: ["postgres", "-c", "shared_buffers=256MB", "-c", "shared_preload_libraries=pg_stat_statements", "-c", "track_io_timing=on", "-c", "jit=${JIT:-on}"]
Y
dc() { docker compose --env-file .env -f compose.yaml -f compose.override.yaml -f load.override.yaml "$@"; }
dc up -d --wait web > "$out/up.log" 2>&1 || { tail -n 30 "$out/up.log"; exit 1; }
sql() { dc exec -T postgres psql -U atlas -d atlas "$@"; }

# One account made the usual way: the invented people get its password.
jar=$(mktemp); password="a long test pass phrase $RANDOM"
visit() { curl -sSk -m 20 -b "$jar" -c "$jar" "$@"; }
for _ in $(seq 30); do visit -o /dev/null "$site/api/v1/meta" 2> /dev/null && break; sleep 1; done
token=$(visit "$site/api/v1/auth/csrf" | sed -E 's/.*"token":"([^"]+)".*/\1/')
visit -f -o /dev/null -X POST -H "X-XSRF-TOKEN: $token" -H 'Content-Type: application/json' -d "{\"email\":\"source@example.com\",\"password\":\"$password\",\"displayName\":\"Source\",\"acceptTerms\":true}" "$site/api/v1/auth/register"
sql -v source=source@example.com < "$here/seed.sql" > "$out/seed.log" 2>&1 || { tail -n 20 "$out/seed.log"; exit 1; }
sql -qc "CREATE EXTENSION IF NOT EXISTS pg_stat_statements; SELECT pg_stat_statements_reset()" > /dev/null

# What the database was busy with: counted when the usual load is over, and every second while the load rises.
top="SELECT calls, round(mean_exec_time::numeric, 2) AS mean_ms, round(stddev_exec_time::numeric, 2) AS spread, round(max_exec_time::numeric, 1) AS max_ms, round((100 * total_exec_time / sum(total_exec_time) OVER ())::numeric, 1) AS share, rows / greatest(calls, 1) AS rows, left(regexp_replace(query, '\s+', ' ', 'g'), 260) AS query FROM pg_stat_statements WHERE query !~* 'pg_stat|create ext' ORDER BY total_exec_time DESC"
(sleep 112; sql -P pager=off -c "$top LIMIT 10" > "$out/usual-queries.txt"
 for _ in $(seq 65); do sql -Atc "SELECT date_trunc('second', now())::time, coalesce(wait_event_type || ':' || wait_event, 'processor'), count(*), count(DISTINCT backend_start), left(regexp_replace(min(query), '\s+', ' ', 'g'), 90) FROM pg_stat_activity WHERE state = 'active' AND pid <> pg_backend_pid() AND backend_type = 'client backend' GROUP BY 2 ORDER BY 3 DESC"; sql -Atc "SELECT date_trunc('second', now())::time, 'connections', count(*), count(*) FILTER (WHERE backend_start > now() - interval '3 seconds') FROM pg_stat_activity WHERE backend_type = 'client backend'"; sleep 1; done > "$out/waits.txt" 2>&1) &
(sleep 60; docker stats --no-stream --format '| {{.Name}} | {{.CPUPerc}} | {{.MemUsage}} |' > "$out/usual.txt"; sleep 150; docker stats --no-stream --format '| {{.Name}} | {{.CPUPerc}} | {{.MemUsage}} |' > "$out/rising.txt") &
code=0
docker run --rm --network host -e SITE="$site" -e PASSWORD="$password" -v "$here:/load:ro" -v "$out:/out" grafana/k6:2.4.0 run --quiet /load/load.js || code=$?
wait

{
  echo "### Data"; echo; sed -n '/table/,$p' "$out/seed.log"; echo
  echo "### Computer"; echo; echo "$(nproc) processor cores ($(grep -m1 'model name' /proc/cpuinfo | cut -d: -f2 | xargs)), $(free -g | awk '/Mem/{print $2}') GB of memory, shared by k6 and Atlas"; echo
  for part in usual rising; do echo "Containers during the $part load:"; echo; echo "| Container | Processor | Memory |"; echo "|---|---|---|"; grep atlas-stack-test "$out/$part.txt"; echo; done
  echo "### Queries that took the most time"; echo; echo '```'
  sql -P pager=off -c "$top LIMIT 20"
  echo '```'; echo; echo "### Large tables read from end to end"; echo; echo '```'
  sql -P pager=off -c "SELECT relname, seq_scan, seq_tup_read / greatest(seq_scan, 1) AS rows_each, idx_scan, n_live_tup FROM pg_stat_user_tables WHERE n_live_tup >= 10000 ORDER BY seq_tup_read DESC LIMIT 12"
  echo '```'
} > "$out/details.md"
cat "$out/details.md"
exit $code
