#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_URL="${ATOMPRINT_TELEMETRY_SMOKE_WEB_URL:-http://127.0.0.1:5113}"
RECV_PORT="${ATOMPRINT_TELEMETRY_SMOKE_RECV_PORT:-18081}"
API_KEY="${ATOMPRINT_TELEMETRY_SMOKE_API_KEY:-dev_local_api_key_change_it}"
DB_PATH="${ATOMPRINT_TELEMETRY_SMOKE_DB_PATH:-/tmp/atomprint_telemetry_smoke.db}"
WEB_LOG="/tmp/atomprint_telemetry_smoke_web.log"
RECV_LOG="/tmp/atomprint_telemetry_smoke_recv.log"
WEB_PID=""
RECV_PID=""

cleanup() {
  if [[ -n "$WEB_PID" ]]; then
    kill "$WEB_PID" >/dev/null 2>&1 || true
    wait "$WEB_PID" >/dev/null 2>&1 || true
  fi
  if [[ -n "$RECV_PID" ]]; then
    kill "$RECV_PID" >/dev/null 2>&1 || true
    wait "$RECV_PID" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

wait_http_ready() {
  local url="$1"
  for _ in $(seq 1 80); do
    local code
    code=$(curl -s -o /tmp/telemetry_ready.json -w "%{http_code}" "$url" || true)
    if [[ "$code" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  return 1
}

echo "[1/5] Start fake telemetry receiver..."
node >"$RECV_LOG" 2>&1 <<'NODE' &
const http = require('http');
const fs = require('fs');
const port = Number(process.env.RECV_PORT || 18081);
const out = '/tmp/atomprint_telemetry_received.json';
const server = http.createServer((req, res) => {
  if (req.method === 'POST') {
    let body = '';
    req.on('data', chunk => body += chunk);
    req.on('end', () => {
      fs.writeFileSync(out, body);
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ ok: true }));
    });
    return;
  }
  res.writeHead(404);
  res.end();
});
server.listen(port, '127.0.0.1');
process.on('SIGTERM', () => server.close(() => process.exit(0)));
NODE
RECV_PID=$!

echo "[2/5] Start WebAgent with telemetry enabled..."
cd "$ROOT_DIR"
rm -f "$DB_PATH" /tmp/atomprint_telemetry_received.json
RECV_PORT="$RECV_PORT" \
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="$WEB_URL" \
ConnectionStrings__DefaultConnection="Data Source=${DB_PATH}" \
Telemetry__Enabled=true \
Telemetry__Endpoint="http://127.0.0.1:${RECV_PORT}/telemetry" \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"$WEB_LOG" 2>&1 &
WEB_PID=$!

if ! wait_http_ready "${WEB_URL}/api/auth/me"; then
  echo "FAIL: WebAgent startup timeout."
  tail -n 120 "$WEB_LOG" || true
  exit 1
fi
echo "[OK] WebAgent is ready."

echo "[3/5] Enqueue telemetry..."
cat > /tmp/telemetry_smoke_req.json <<'JSON'
{
  "source": "SMOKE",
  "report": {
    "type": "compatibility",
    "protocol": "ZPL",
    "model": "SMOKE_MODEL"
  }
}
JSON
upload_resp=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/telemetry" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  --data-binary @/tmp/telemetry_smoke_req.json)
echo "$upload_resp" | rg -q '"Queued":true|"queued":true|"status":"' || { echo "FAIL: telemetry enqueue failed"; echo "$upload_resp"; exit 1; }

echo "[4/5] Wait for outbox flush..."
success=0
for _ in $(seq 1 30); do
  if [[ -f /tmp/atomprint_telemetry_received.json ]] && rg -q 'SMOKE_MODEL' /tmp/atomprint_telemetry_received.json; then
    status_resp=$(curl -sS "${WEB_URL}/api/maintenance/telemetry/status" -H "X-Atom-ApiKey: ${API_KEY}")
    if echo "$status_resp" | rg -q '"Status":"Success"|"status":"Success"'; then
      success=1
      break
    fi
  fi
  sleep 1
done

if [[ "$success" -ne 1 ]]; then
  echo "FAIL: telemetry outbox did not flush successfully."
  [[ -f /tmp/atomprint_telemetry_received.json ]] && cat /tmp/atomprint_telemetry_received.json || true
  curl -sS "${WEB_URL}/api/maintenance/telemetry/status" -H "X-Atom-ApiKey: ${API_KEY}" || true
  exit 1
fi

echo "[5/5] Telemetry smoke passed."
echo "WebAgent log: ${WEB_LOG}"
echo "Receiver log: ${RECV_LOG}"
