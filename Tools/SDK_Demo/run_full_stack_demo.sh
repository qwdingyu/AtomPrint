#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_PORT="${ATOMPRINT_DEMO_WEB_PORT:-5099}"
SIM1_PORT="${ATOMPRINT_DEMO_SIM1_PORT:-9100}"
SIM2_PORT="${ATOMPRINT_DEMO_SIM2_PORT:-9101}"
UI_PORT="${ATOMPRINT_DEMO_UI_PORT:-8088}"
API_KEYS="${ATOMPRINT_DEMO_API_KEYS:-MES:mes_key_2026:Operator;ADMIN:admin_key_2026:Admin}"
SIGNING_KEY="${ATOMPRINT_DEMO_SIGNING_KEY:-atomprint_signing_key_2026_for_demo}"

WEB_PID=""
SIM1_PID=""
SIM2_PID=""
UI_PID=""

cleanup() {
  for pid in "$WEB_PID" "$SIM1_PID" "$SIM2_PID" "$UI_PID"; do
    if [[ -n "$pid" ]]; then
      kill "$pid" >/dev/null 2>&1 || true
      wait "$pid" >/dev/null 2>&1 || true
    fi
  done
}
trap cleanup EXIT

wait_ready() {
  local url="$1"
  local retries="${2:-60}"
  for _ in $(seq 1 "$retries"); do
    if curl -sf "$url" >/dev/null 2>&1; then
      return 0
    fi
    sleep 1
  done
  return 1
}

cd "$ROOT_DIR"

echo "Starting PrinterSimulator #1 on ${SIM1_PORT}..."
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "$SIM1_PORT" >/tmp/sdk_demo_sim1.log 2>&1 &
SIM1_PID=$!

echo "Starting PrinterSimulator #2 on ${SIM2_PORT}..."
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "$SIM2_PORT" >/tmp/sdk_demo_sim2.log 2>&1 &
SIM2_PID=$!

echo "Starting WebAgent on ${WEB_PORT} (StrictMode=true)..."
ASPNETCORE_ENVIRONMENT=Production \
ASPNETCORE_URLS="http://127.0.0.1:${WEB_PORT}" \
Security__StrictMode=true \
ATOMPRINT_API_KEYS="$API_KEYS" \
Security__TokenSigningKey="$SIGNING_KEY" \
Cors__AllowedOrigins__0="http://127.0.0.1:${UI_PORT}" \
Cors__AllowedOrigins__1="http://localhost:${UI_PORT}" \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >/tmp/sdk_demo_web.log 2>&1 &
WEB_PID=$!

if ! wait_ready "http://127.0.0.1:${WEB_PORT}/api/auth/me" 80; then
  echo "WebAgent failed to become ready. See /tmp/sdk_demo_web.log" >&2
  exit 1
fi

if command -v python3 >/dev/null 2>&1; then
  echo "Starting SDK demo static site on ${UI_PORT}..."
  cd "$ROOT_DIR/Tools/SDK_Demo"
  python3 -m http.server "$UI_PORT" >/tmp/sdk_demo_ui.log 2>&1 &
  UI_PID=$!
else
  echo "python3 not found, cannot start static demo server." >&2
  exit 1
fi

echo

echo "=========================================================="
echo "✅ Full demo stack is running"
echo "  SDK Demo URL:   http://127.0.0.1:${UI_PORT}"
echo "  WebAgent URL:   http://127.0.0.1:${WEB_PORT}"
echo "  Simulators:     ${SIM1_PORT}, ${SIM2_PORT}"
echo "  API Key sample: mes_key_2026"
echo "=========================================================="

echo "Press Ctrl+C to stop all services."
wait
