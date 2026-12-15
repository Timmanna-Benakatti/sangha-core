#!/usr/bin/env sh
# Checks a running stack: app healthy, demo login works, no database errors in the logs.
# Usage: sh scripts/smoke-test.sh        (after: docker compose up -d --build)
set -eu
URL="${APP_URL:-http://localhost:8080}"

printf 'Waiting for the app'
for i in $(seq 1 60); do
  if curl -fs "$URL/health" >/dev/null 2>&1; then echo ' - up'; break; fi
  printf '.'; sleep 3
  if [ "$i" = 60 ]; then echo; echo 'FAIL: app did not become healthy'; exit 1; fi
done

code=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$URL/api/auth/login" \
  -H 'Content-Type: application/json' \
  -d "{\"sangha\":\"sadguru-sai\",\"username\":\"admin\",\"password\":\"${DEMO_PASSWORD:-Sangha@2026}\"}")
[ "$code" = 200 ] || { echo "FAIL: demo login returned $code"; exit 1; }
echo 'Login OK'

curl -fs "$URL/" | grep -q '<div id="root">' || { echo 'FAIL: web app not served'; exit 1; }
echo 'Web app OK'

if docker compose logs --no-color db | grep -E 'FATAL|ERROR' | grep -vE 'database system is (starting up|shutting down)'; then
  echo 'FAIL: database logged errors (above)'; exit 1
fi
echo 'Database logs clean'
echo 'PASS'
