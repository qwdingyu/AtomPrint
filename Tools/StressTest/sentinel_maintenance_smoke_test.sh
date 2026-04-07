#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_LOG="/tmp/atomprint_sentinel_smoke_web.log"
SIM_LOG="/tmp/atomprint_sentinel_smoke_sim.log"
WEB_URL="http://127.0.0.1:5077"
SIM_PORT="19100"
API_KEY="dev_local_api_key_change_it"
ORIGINAL_TIMEOUT_MS=""

WEB_PID=""
SIM_PID=""

cleanup() {
  if [[ -n "${ORIGINAL_TIMEOUT_MS}" ]]; then
    curl -sS -m 3 -X POST "${WEB_URL}/api/config/system-params" \
      -H "Content-Type: application/json" \
      -H "X-Atom-ApiKey: ${API_KEY}" \
      -d "{\"key\":\"Diagnostic.TimeoutMs\",\"value\":\"${ORIGINAL_TIMEOUT_MS}\",\"description\":\"restore-after-smoke\",\"category\":\"Config\"}" \
      >/dev/null 2>&1 || true
  fi

  if [[ -n "${WEB_PID}" ]]; then
    kill "${WEB_PID}" >/dev/null 2>&1 || true
    wait "${WEB_PID}" >/dev/null 2>&1 || true
  fi
  if [[ -n "${SIM_PID}" ]]; then
    kill "${SIM_PID}" >/dev/null 2>&1 || true
    wait "${SIM_PID}" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

assert_contains() {
  local text="$1"
  local pattern="$2"
  local message="$3"
  if ! grep -q "${pattern}" <<<"${text}"; then
    echo "[FAIL] ${message}"
    echo "Response: ${text}"
    exit 1
  fi
}

wait_http_ready() {
  local retries=60
  while [[ "${retries}" -gt 0 ]]; do
    if curl -s -o /tmp/atomprint_sentinel_ready.json -w "%{http_code}" \
      "${WEB_URL}/api/maintenance/diagnostic/capabilities" \
      -H "X-Atom-ApiKey: ${API_KEY}" | grep -q "200"; then
      return 0
    fi
    sleep 1
    retries=$((retries - 1))
  done
  echo "[FAIL] WebAgent startup timeout."
  exit 1
}

echo "[1/6] Start simulator on ${SIM_PORT}..."
cd "${ROOT_DIR}"
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "${SIM_PORT}" >"${SIM_LOG}" 2>&1 &
SIM_PID=$!

echo "[2/6] Start WebAgent on ${WEB_URL}..."
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="${WEB_URL}" \
  dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"${WEB_LOG}" 2>&1 &
WEB_PID=$!

wait_http_ready
echo "[OK] Services are ready."

params_resp=$(curl -sS "${WEB_URL}/api/config/system-params" -H "X-Atom-ApiKey: ${API_KEY}")
ORIGINAL_TIMEOUT_MS=$(grep -o '"key":"Diagnostic.TimeoutMs","value":"[^"]*"' <<<"${params_resp}" | sed -E 's/.*"value":"([^"]*)"/\1/' || true)
if [[ -z "${ORIGINAL_TIMEOUT_MS}" ]]; then
  ORIGINAL_TIMEOUT_MS="2000"
fi

echo "[3/6] Verify diagnostic settings hot-sync..."
sync_before=$(grep -c "同步诊断配置" "${WEB_LOG}" || true)

save_resp=$(curl -sS -X POST "${WEB_URL}/api/config/system-params" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d '{"key":"Diagnostic.TimeoutMs","value":"1350","description":"smoke-test","category":"Config"}')
assert_contains "${save_resp}" "\"success\":true" "Save system parameter should succeed."

sleep 2
sync_after=$(grep -c "同步诊断配置" "${WEB_LOG}" || true)
if [[ "${sync_after}" -le "${sync_before}" ]]; then
  echo "[FAIL] Diagnostic settings hot-sync log not observed."
  exit 1
fi
echo "[OK] Hot-sync observed (${sync_before} -> ${sync_after})."

echo "[4/6] Verify maintenance safety gates..."
factory_no_confirm=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/factory-reset" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"address\":\"127.0.0.1:${SIM_PORT}\",\"type\":\"tcp\",\"protocol\":\"ZPL\"}")
assert_contains "${factory_no_confirm}" "SENTINEL_SAFETY_CONFIRMATION_REQUIRED" \
  "Factory reset must require confirmation."

clear_no_confirm=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/clear-buffer" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"address\":\"127.0.0.1:${SIM_PORT}\",\"type\":\"tcp\",\"protocol\":\"ZPL\"}")
assert_contains "${clear_no_confirm}" "SENTINEL_SAFETY_CONFIRMATION_REQUIRED" \
  "Clear buffer must require confirmation."

echo "[5/6] Verify supported/unsupported behavior..."
self_test_resp=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/self-test" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"address\":\"127.0.0.1:${SIM_PORT}\",\"type\":\"tcp\",\"protocol\":\"ZPL\",\"printerId\":\"SIM-${SIM_PORT}\",\"printerName\":\"SIM-ZPL\"}")
assert_contains "${self_test_resp}" "\"success\":true" "Self-test should succeed."

calibrate_escpos=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/calibrate" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"address\":\"127.0.0.1:${SIM_PORT}\",\"type\":\"tcp\",\"protocol\":\"ESC/POS\"}")
assert_contains "${calibrate_escpos}" "SENTINEL_CAPABILITY_UNSUPPORTED" \
  "ESC/POS calibrate should report capability unsupported."

factory_confirm=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/factory-reset" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"address\":\"127.0.0.1:${SIM_PORT}\",\"type\":\"tcp\",\"protocol\":\"ZPL\",\"force\":true,\"confirmation\":\"FACTORY_RESET\"}")
assert_contains "${factory_confirm}" "\"success\":true" "Factory reset with confirmation should succeed."

clear_confirm=$(curl -sS -X POST "${WEB_URL}/api/maintenance/diagnostic/clear-buffer" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"address\":\"127.0.0.1:${SIM_PORT}\",\"type\":\"tcp\",\"protocol\":\"ZPL\",\"force\":true,\"confirmation\":\"CLEAR_BUFFER\"}")
assert_contains "${clear_confirm}" "\"success\":true" "Clear buffer with confirmation should succeed."

echo "[6/6] Smoke test passed."
echo "WebAgent log: ${WEB_LOG}"
echo "Simulator log: ${SIM_LOG}"
