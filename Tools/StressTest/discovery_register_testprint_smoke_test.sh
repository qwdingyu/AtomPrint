#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_URL="${ATOMPRINT_DISCOVERY_SMOKE_WEB_URL:-http://127.0.0.1:5112}"
SIM_PORT="${ATOMPRINT_DISCOVERY_SMOKE_SIM_PORT:-19141}"
API_KEY="${ATOMPRINT_DISCOVERY_SMOKE_API_KEY:-dev_local_api_key_change_it}"
DB_PATH="${ATOMPRINT_DISCOVERY_SMOKE_DB_PATH:-/tmp/atomprint_discovery_smoke.db}"
WEB_LOG="/tmp/atomprint_discovery_smoke_web.log"
SIM_LOG="/tmp/atomprint_discovery_smoke_sim.log"
WEB_PID=""
SIM_PID=""

cleanup() {
  if [[ -n "$WEB_PID" ]]; then
    kill "$WEB_PID" >/dev/null 2>&1 || true
    wait "$WEB_PID" >/dev/null 2>&1 || true
  fi
  if [[ -n "$SIM_PID" ]]; then
    kill "$SIM_PID" >/dev/null 2>&1 || true
    wait "$SIM_PID" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

wait_http_ready() {
  local retries="${1:-80}"
  for _ in $(seq 1 "$retries"); do
    local code
    code=$(curl -s -o /tmp/discovery_smoke_ready.json -w "%{http_code}" "${WEB_URL}/api/auth/me" || true)
    if [[ "$code" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  return 1
}

echo "[1/6] Start printer simulator..."
cd "${ROOT_DIR}"
rm -f "$DB_PATH"
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "${SIM_PORT}" >"${SIM_LOG}" 2>&1 &
SIM_PID=$!

echo "[2/6] Start WebAgent with controlled discovery target..."
ATOMPRINT_DISCOVERY_TARGETS="SmokePrinter|127.0.0.1:${SIM_PORT}|tcp|ZPL" \
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="${WEB_URL}" \
ConnectionStrings__DefaultConnection="Data Source=${DB_PATH}" \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"${WEB_LOG}" 2>&1 &
WEB_PID=$!

if ! wait_http_ready 80; then
  echo "FAIL: WebAgent startup timeout."
  tail -n 120 "${WEB_LOG}" || true
  exit 1
fi
echo "[OK] WebAgent is ready."

echo "[3/6] Discover devices..."
discover_resp=$(curl -sS "${WEB_URL}/api/maintenance/discover" -H "X-Atom-ApiKey: ${API_KEY}")
echo "$discover_resp" | rg -q '"success":true' || { echo "FAIL: discovery endpoint failed"; echo "$discover_resp"; exit 1; }
echo "$discover_resp" | rg -q "SmokePrinter" || { echo "FAIL: simulated discovery target not found"; echo "$discover_resp"; exit 1; }
echo "$discover_resp" | rg -q "\"protocol\":\"ZPL\"" || { echo "FAIL: discovery result missing protocol"; echo "$discover_resp"; exit 1; }

echo "[4/6] Register discovered printer..."
cat > /tmp/discovery_smoke_printer.json <<JSON
{
  "name": "SmokePrinter",
  "address": "127.0.0.1:${SIM_PORT}",
  "type": "tcp",
  "groupName": "SmokeGroup",
  "priority": 10,
  "protocol": "ZPL"
}
JSON
save_resp=$(curl -sS -X POST "${WEB_URL}/api/config/printers" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  --data-binary @/tmp/discovery_smoke_printer.json)
echo "$save_resp" | rg -q '"success":true' || { echo "FAIL: save printer failed"; echo "$save_resp"; exit 1; }

list_resp=$(curl -sS "${WEB_URL}/api/config/printers" -H "X-Atom-ApiKey: ${API_KEY}")
echo "$list_resp" | rg -q "SmokePrinter" || { echo "FAIL: saved printer not listed"; echo "$list_resp"; exit 1; }

echo "[5/6] Trigger protocol-aware test print..."
cat > /tmp/discovery_smoke_testprint.json <<JSON
{
  "targetName": "SmokePrinter",
  "address": "127.0.0.1:${SIM_PORT}",
  "type": "tcp",
  "protocol": "ZPL"
}
JSON
test_resp=$(curl -sS -X POST "${WEB_URL}/api/maintenance/test-print" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  --data-binary @/tmp/discovery_smoke_testprint.json)
echo "$test_resp" | rg -q '"success":true' || { echo "FAIL: test print failed"; echo "$test_resp"; exit 1; }

echo "[6/6] Verify monitoring view can see the printer..."
status_resp=$(curl -sS "${WEB_URL}/api/monitoring/printers-status" -H "X-Atom-ApiKey: ${API_KEY}")
echo "$status_resp" | rg -q "SmokePrinter" || { echo "FAIL: monitoring printers status missing registered printer"; echo "$status_resp"; exit 1; }

echo "[PASS] Discovery -> register -> test-print smoke test passed."
echo "WebAgent log: ${WEB_LOG}"
echo "Simulator log: ${SIM_LOG}"
