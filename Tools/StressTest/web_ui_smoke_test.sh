#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_URL="${ATOMPRINT_UI_SMOKE_WEB_URL:-http://127.0.0.1:5115}"
SIM_PORT="${ATOMPRINT_UI_SMOKE_SIM_PORT:-19161}"
API_KEY="${ATOMPRINT_UI_SMOKE_API_KEY:-dev_local_api_key_change_it}"
WEB_LOG="/tmp/atomprint_ui_smoke_web.log"
SIM_LOG="/tmp/atomprint_ui_smoke_sim.log"
ARTIFACT_DIR="${ATOMPRINT_UI_SMOKE_ARTIFACT_DIR:-/tmp/atomprint_ui_smoke}"
DB_PATH="${ATOMPRINT_UI_SMOKE_DB_PATH:-/tmp/atomprint_ui_smoke.db}"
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
  local url="$1"
  for _ in $(seq 1 80); do
    local code
    code=$(curl -s -o /tmp/ui_smoke_ready.json -w "%{http_code}" "$url" || true)
    if [[ "$code" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  return 1
}

echo "[1/5] Start printer simulator..."
cd "$ROOT_DIR"
rm -rf "$ARTIFACT_DIR"
rm -f "$DB_PATH"
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "$SIM_PORT" >"$SIM_LOG" 2>&1 &
SIM_PID=$!

echo "[2/5] Start WebAgent..."
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="$WEB_URL" \
ConnectionStrings__DefaultConnection="Data Source=${DB_PATH}" \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"$WEB_LOG" 2>&1 &
WEB_PID=$!

if ! wait_http_ready "${WEB_URL}/api/auth/me"; then
  echo "FAIL: WebAgent startup timeout."
  tail -n 120 "$WEB_LOG" || true
  exit 1
fi
echo "[OK] WebAgent is ready."

echo "[3/5] Point default warehouse printer to simulator..."
cat > /tmp/ui_smoke_printer.json <<JSON
{
  "name": "仓库-1号网络打印机",
  "address": "127.0.0.1:${SIM_PORT}",
  "type": "tcp",
  "groupName": "Main_Warehouse",
  "priority": 10,
  "protocol": "ZPL"
}
JSON
save_resp=$(curl -sS -X POST "${WEB_URL}/api/config/printers" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  --data-binary @/tmp/ui_smoke_printer.json)
echo "$save_resp" | rg -q '"success":true' || { echo "FAIL: save printer failed"; echo "$save_resp"; exit 1; }

echo "[4/5] Run browser-level smoke..."
ATOMPRINT_UI_SMOKE_URL="$WEB_URL" \
ATOMPRINT_UI_SMOKE_API_KEY="$API_KEY" \
ATOMPRINT_UI_SMOKE_PRINTER_NAME="仓库-1号网络打印机" \
ATOMPRINT_UI_SMOKE_ARTIFACT_DIR="$ARTIFACT_DIR" \
/usr/local/opt/python@3.10/bin/python3.10 Tools/StressTest/web_ui_smoke.py

echo "[5/5] UI smoke passed."
echo "Artifacts: $ARTIFACT_DIR"
echo "WebAgent log: ${WEB_LOG}"
echo "Simulator log: ${SIM_LOG}"
