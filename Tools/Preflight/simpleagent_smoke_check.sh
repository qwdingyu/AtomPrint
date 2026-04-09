#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT_DIR"

DOTNET_BIN="${DOTNET_BIN:-dotnet}"

resolve_dotnet() {
  if command -v "$DOTNET_BIN" >/dev/null 2>&1; then
    DOTNET_BIN="$(command -v "$DOTNET_BIN")"
    return
  fi

  for candidate in "/usr/local/share/dotnet/dotnet" "/opt/homebrew/bin/dotnet" "/usr/bin/dotnet"; do
    if [[ -x "$candidate" ]]; then
      DOTNET_BIN="$candidate"
      return
    fi
  done

  echo "FAIL: dotnet not found. Set DOTNET_BIN or add dotnet to PATH."
  exit 1
}

resolve_dotnet

DOTNET_USE_ZSH="${ATOMPRINT_SIMPLE_SMOKE_USE_ZSH_DOTNET:-true}"

run_dotnet() {
  if [[ "${DOTNET_USE_ZSH}" == "true" ]]; then
    if [[ ! -x "/bin/zsh" ]]; then
      echo "FAIL: /bin/zsh not found but ATOMPRINT_SIMPLE_SMOKE_USE_ZSH_DOTNET=true."
      exit 1
    fi

    local escaped=""
    local part
    escaped="$(printf '%q ' "${DOTNET_BIN}" "$@")"
    /bin/zsh -lc "${escaped}"
    return $?
  fi

  "${DOTNET_BIN}" "$@"
}

PORT="${ATOMPRINT_SIMPLE_SMOKE_PORT:-18095}"
API_KEY="${ATOMPRINT_SIMPLE_SMOKE_API_KEY:-simple_smoke_key_2026}"
DB_PATH="${ATOMPRINT_SIMPLE_SMOKE_DB_PATH:-/tmp/simpleagent_smoke_${PORT}.db}"
LOG_PATH="${ATOMPRINT_SIMPLE_SMOKE_LOG_PATH:-/tmp/simpleagent_smoke_${PORT}.log}"
PDF_FILE="${ATOMPRINT_SIMPLE_SMOKE_PDF_FILE:-Tools/Preflight/samples/dummy.pdf}"
PDF_URL="${ATOMPRINT_SIMPLE_SMOKE_PDF_URL:-}"
PDF_DOWNLOAD_MAX_TIME="${ATOMPRINT_SIMPLE_SMOKE_PDF_MAX_TIME:-45}"
PDF_DOWNLOAD_CONNECT_TIMEOUT="${ATOMPRINT_SIMPLE_SMOKE_PDF_CONNECT_TIMEOUT:-10}"
IMAGE_FILE="${ATOMPRINT_SIMPLE_SMOKE_IMAGE_FILE:-Tools/PrinterSimulator/SimulatedOutput/Print_20260116_143257_543.png}"
ALLOWED_ORIGIN="${ATOMPRINT_SIMPLE_SMOKE_ALLOWED_ORIGIN:-http://127.0.0.1:5173}"
AUTH_HEADER_PRIMARY="X-Atom-ApiKey: ${API_KEY}"
AUTH_HEADER_LEGACY="X-API-KEY: ${API_KEY}"

APP_PID=""

cleanup() {
  if [[ -n "$APP_PID" ]]; then
    kill "$APP_PID" >/dev/null 2>&1 || true
    wait "$APP_PID" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

is_port_in_use() {
  local port="$1"

  if command -v lsof >/dev/null 2>&1; then
    lsof -n -iTCP:"${port}" -sTCP:LISTEN >/dev/null 2>&1
    return $?
  fi

  if command -v ss >/dev/null 2>&1; then
    ss -ltn | rg -q "[\\.:]${port}[[:space:]]"
    return $?
  fi

  if command -v netstat >/dev/null 2>&1; then
    netstat -an 2>/dev/null | rg -q "[\\.:]${port}[[:space:]].*(LISTEN|LISTENING)"
    return $?
  fi

  return 1
}

# 每次烟测使用干净库，避免 taskId 复用导致的假失败。
rm -f "${DB_PATH}" "${DB_PATH}-wal" "${DB_PATH}-shm"

wait_ready() {
  local url="$1"
  local retries="${2:-80}"
  for _ in $(seq 1 "$retries"); do
    if curl -sf "$url" >/dev/null 2>&1; then
      return 0
    fi
    sleep 0.25
  done
  return 1
}

run_logged_step() {
  local step_name="$1"
  shift 1

  set +e
  "$@"
  local step_status=$?
  set -e
  if [[ "${step_status}" -ne 0 ]]; then
    echo "FAIL: ${step_name} failed."
    return 1
  fi

  return 0
}

echo "===> 1) Build SimpleAgent"
PROJECT_PATH="SimpleAgent/ZL.Print.WebAgent.Simple.csproj"
SKIP_RESTORE="${ATOMPRINT_SIMPLE_SMOKE_SKIP_RESTORE:-true}"

if [[ "${SKIP_RESTORE}" == "true" ]]; then
  echo "INFO: skip restore (ATOMPRINT_SIMPLE_SMOKE_SKIP_RESTORE=true)."
  if ! run_logged_step "build --no-restore" run_dotnet build "${PROJECT_PATH}" --no-restore -v minimal; then
    exit 1
  fi
else
  if ! run_logged_step "build (with restore)" run_dotnet build "${PROJECT_PATH}" -p:RestoreIgnoreFailedSources=true -v minimal; then
    exit 1
  fi
fi

echo "PASS: build completed."

echo "===> 2) Start SimpleAgent in production + strict auth"
# 端口被占用时直接失败，避免“误连到其他本地实例”造成鉴权/能力误判。
if is_port_in_use "${PORT}"; then
  echo "FAIL: smoke port ${PORT} is already in use. Set ATOMPRINT_SIMPLE_SMOKE_PORT to a free port."
  exit 1
fi
ASPNETCORE_ENVIRONMENT=Production \
ASPNETCORE_URLS="http://127.0.0.1:${PORT}" \
ConnectionStrings__DefaultConnection="Data Source=${DB_PATH}" \
ATOMPRINT_API_KEYS="SMOKE:${API_KEY}:Operator" \
Security__StrictMode=true \
Cors__AllowAnyOrigin=false \
Cors__AllowedOrigins__0="${ALLOWED_ORIGIN}" \
run_dotnet run --project SimpleAgent/ZL.Print.WebAgent.Simple.csproj --no-build --no-launch-profile \
  >"${LOG_PATH}" 2>&1 &
APP_PID=$!

if ! wait_ready "http://127.0.0.1:${PORT}/api/capabilities"; then
  echo "FAIL: SimpleAgent did not become ready."
  tail -n 120 "${LOG_PATH}" || true
  if rg -q "Operation not permitted|Permission denied|address already in use|bind" "${LOG_PATH}" 2>/dev/null; then
    echo "HINT: runtime cannot bind local TCP port in current environment. Run smoke check on host machine with local socket permissions."
  fi
  exit 1
fi
echo "PASS: service is ready."

BASE_URL="http://127.0.0.1:${PORT}"

echo "===> 3) Prepare payloads (image/pdf)"
if [[ ! -f "$IMAGE_FILE" ]]; then
  echo "FAIL: image sample not found at $IMAGE_FILE"
  exit 1
fi
IMAGE_B64="$(base64 < "$IMAGE_FILE" | tr -d '\n')"

if [[ -f "$PDF_FILE" ]]; then
  cp "$PDF_FILE" /tmp/simpleagent_smoke_dummy.pdf
elif [[ -n "$PDF_URL" ]]; then
  curl -L --fail --silent --show-error \
    --connect-timeout "${PDF_DOWNLOAD_CONNECT_TIMEOUT}" \
    --max-time "${PDF_DOWNLOAD_MAX_TIME}" \
    -o /tmp/simpleagent_smoke_dummy.pdf "$PDF_URL"
else
  echo "FAIL: no PDF sample available. Set ATOMPRINT_SIMPLE_SMOKE_PDF_FILE or ATOMPRINT_SIMPLE_SMOKE_PDF_URL."
  exit 1
fi
PDF_B64="$(base64 < /tmp/simpleagent_smoke_dummy.pdf | tr -d '\n')"
echo "PASS: payloads prepared."

echo "===> 4) Capability contract check"
CAP_CODE=$(curl -s -o /tmp/simpleagent_caps.json -w "%{http_code}" "${BASE_URL}/api/capabilities")
if [[ "$CAP_CODE" != "200" ]]; then
  echo "FAIL: capabilities expected 200, got ${CAP_CODE}."
  cat /tmp/simpleagent_caps.json || true
  exit 1
fi
if ! rg -q '"edition":"Standard"' /tmp/simpleagent_caps.json; then
  echo "FAIL: capabilities missing edition=Standard."
  cat /tmp/simpleagent_caps.json
  exit 1
fi
if ! rg -q '"agent":"SimpleAgent"' /tmp/simpleagent_caps.json; then
  echo "FAIL: capabilities missing agent=SimpleAgent."
  cat /tmp/simpleagent_caps.json
  exit 1
fi
if ! rg -q '"diagnostics":false' /tmp/simpleagent_caps.json; then
  echo "FAIL: capabilities missing diagnostics=false."
  cat /tmp/simpleagent_caps.json
  exit 1
fi
if ! rg -q '"quickStartPage":"/"' /tmp/simpleagent_caps.json; then
  echo "FAIL: capabilities missing quickStartPage=/."
  cat /tmp/simpleagent_caps.json
  exit 1
fi
if ! rg -q '"timestampUtc":"[^"]+"' /tmp/simpleagent_caps.json; then
  echo "FAIL: capabilities missing timestampUtc."
  cat /tmp/simpleagent_caps.json
  exit 1
fi
echo "PASS: capabilities contract is correct."

echo "===> 4.1) Runtime helper contract check"
RUNTIME_INFO_CODE=$(curl -s -D /tmp/simpleagent_runtime_info.headers -o /tmp/simpleagent_runtime_info.json -w "%{http_code}" "${BASE_URL}/api/runtime/info")
RUNTIME_KEY_CODE=$(curl -s -o /tmp/simpleagent_runtime_key.json -w "%{http_code}" "${BASE_URL}/api/runtime/key-status")
RUNTIME_CHECK_CODE=$(curl -s -o /tmp/simpleagent_runtime_self_check.json -w "%{http_code}" "${BASE_URL}/api/runtime/self-check")
if [[ "$RUNTIME_INFO_CODE" != "200" || "$RUNTIME_KEY_CODE" != "200" || "$RUNTIME_CHECK_CODE" != "200" ]]; then
  echo "FAIL: runtime helper endpoints expected 200."
  echo "codes info=${RUNTIME_INFO_CODE} key=${RUNTIME_KEY_CODE} self_check=${RUNTIME_CHECK_CODE}"
  cat /tmp/simpleagent_runtime_info.json || true
  cat /tmp/simpleagent_runtime_key.json || true
  cat /tmp/simpleagent_runtime_self_check.json || true
  exit 1
fi
if ! rg -q '"edition":"Standard"' /tmp/simpleagent_runtime_info.json; then
  echo "FAIL: runtime info missing edition=Standard."
  cat /tmp/simpleagent_runtime_info.json || true
  exit 1
fi
if ! rg -q '"agent":"SimpleAgent"' /tmp/simpleagent_runtime_info.json; then
  echo "FAIL: runtime info missing agent=SimpleAgent."
  cat /tmp/simpleagent_runtime_info.json || true
  exit 1
fi
if ! rg -q '"hasValidApiKey":true' /tmp/simpleagent_runtime_key.json; then
  echo "FAIL: runtime key status missing hasValidApiKey=true."
  cat /tmp/simpleagent_runtime_key.json || true
  exit 1
fi
if ! rg -q '"quickSmoke":\{' /tmp/simpleagent_runtime_self_check.json; then
  echo "FAIL: runtime self-check missing quickSmoke."
  cat /tmp/simpleagent_runtime_self_check.json || true
  exit 1
fi
if ! rg -q '"recommended":\{' /tmp/simpleagent_runtime_self_check.json; then
  echo "FAIL: runtime self-check missing recommended."
  cat /tmp/simpleagent_runtime_self_check.json || true
  exit 1
fi
if ! rg -q '"timestampUtc":"[^"]+"' /tmp/simpleagent_runtime_info.json; then
  echo "FAIL: runtime info missing timestampUtc."
  cat /tmp/simpleagent_runtime_info.json || true
  exit 1
fi
if ! rg -q '^X-Server-Time-Utc: ' /tmp/simpleagent_runtime_info.headers; then
  echo "FAIL: runtime info response missing X-Server-Time-Utc header."
  cat /tmp/simpleagent_runtime_info.headers || true
  exit 1
fi
echo "PASS: runtime helper contracts are correct."

echo "===> 5) Auth check"
NO_KEY_CODE=$(curl -s -o /tmp/simpleagent_no_key.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/print/text" \
  -H "Content-Type: application/json" \
  -d '{"taskId":"smoke-no-key","address":"/tmp/simple_text.zpl","type":"file","protocol":"ZPL","content":"NO_KEY"}')
if [[ "$NO_KEY_CODE" != "401" ]]; then
  echo "FAIL: no-key request expected 401, got ${NO_KEY_CODE}."
  cat /tmp/simpleagent_no_key.json || true
  exit 1
fi
if ! rg -q '"timestampUtc":"[^"]+"' /tmp/simpleagent_no_key.json; then
  echo "FAIL: no-key response missing timestampUtc."
  cat /tmp/simpleagent_no_key.json || true
  exit 1
fi
echo "PASS: strict auth works."

echo "===> 5.0) Valid API key probe"
AUTH_PROBE_CODE=$(curl -s -o /tmp/simpleagent_auth_probe.json -w "%{http_code}" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  "${BASE_URL}/api/print/status/smoke-auth-probe")
if [[ "$AUTH_PROBE_CODE" == "401" ]]; then
  echo "FAIL: valid API key probe returned 401."
  cat /tmp/simpleagent_auth_probe.json || true
  exit 1
fi
echo "PASS: valid API key is accepted by protected endpoint."

echo "===> 5.1) Error code contract check"
BAD_IMAGE_CODE=$(curl -s -o /tmp/simpleagent_bad_image.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/print/image" \
  -H "Content-Type: application/json" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  -d '{"taskId":"smoke-bad-image-001","address":"/tmp/simple_bad_img.zpl","type":"file","protocol":"ZPL","base64Image":"not_base64"}')
if [[ "$BAD_IMAGE_CODE" != "400" ]]; then
  echo "FAIL: invalid image expected 400, got ${BAD_IMAGE_CODE}."
  cat /tmp/simpleagent_bad_image.json || true
  exit 1
fi
if ! rg -q '"errorCode":"INVALID_BASE64_IMAGE"' /tmp/simpleagent_bad_image.json; then
  echo "FAIL: invalid image response missing INVALID_BASE64_IMAGE."
  cat /tmp/simpleagent_bad_image.json || true
  exit 1
fi
echo "PASS: error code contract is correct."

echo "===> 6) Core print APIs"
TEXT_CODE=$(curl -s -o /tmp/simpleagent_text.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/print/text" \
  -H "Content-Type: application/json" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  -d '{"taskId":"smoke-text-001","address":"/tmp/simple_text.zpl","type":"file","protocol":"ZPL","content":"HELLO_SIMPLE"}')

TPL_CODE=$(curl -s -o /tmp/simpleagent_tpl.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/print/template" \
  -H "Content-Type: application/json" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  -d '{"taskId":"smoke-template-001","address":"/tmp/simple_tpl.zpl","type":"file","protocol":"ZPL","templateContent":"^XA^FO40,40^A0N,30,30^FDLOT: {{Lot}}^FS^XZ","variables":{"Lot":"SMOKE-LOT"}}')

IMG_CODE=$(curl -s -o /tmp/simpleagent_img.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/print/image" \
  -H "Content-Type: application/json" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  -d "{\"taskId\":\"smoke-image-001\",\"address\":\"/tmp/simple_img.zpl\",\"type\":\"file\",\"protocol\":\"ZPL\",\"base64Image\":\"${IMAGE_B64}\"}")

PDF_CODE=$(curl -s -o /tmp/simpleagent_pdf.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/print/pdf" \
  -H "Content-Type: application/json" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  -d "{\"taskId\":\"smoke-pdf-001\",\"address\":\"/tmp/simple_pdf.zpl\",\"type\":\"file\",\"protocol\":\"ZPL\",\"dpi\":203,\"base64Pdf\":\"${PDF_B64}\"}")

STATUS_CODE=$(curl -s -o /tmp/simpleagent_status.json -w "%{http_code}" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  "${BASE_URL}/api/print/status/smoke-text-001")
STATUS_TPL_CODE=$(curl -s -o /tmp/simpleagent_status_tpl.json -w "%{http_code}" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  "${BASE_URL}/api/print/status/smoke-template-001")
STATUS_IMG_CODE=$(curl -s -o /tmp/simpleagent_status_img.json -w "%{http_code}" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  "${BASE_URL}/api/print/status/smoke-image-001")
STATUS_PDF_CODE=$(curl -s -o /tmp/simpleagent_status_pdf.json -w "%{http_code}" \
  -H "${AUTH_HEADER_PRIMARY}" \
  -H "${AUTH_HEADER_LEGACY}" \
  "${BASE_URL}/api/print/status/smoke-pdf-001")

if [[ "$TEXT_CODE" != "200" || "$TPL_CODE" != "200" || "$IMG_CODE" != "200" || "$PDF_CODE" != "200" || "$STATUS_CODE" != "200" || "$STATUS_TPL_CODE" != "200" || "$STATUS_IMG_CODE" != "200" || "$STATUS_PDF_CODE" != "200" ]]; then
  echo "FAIL: print API smoke failed."
  echo "codes text=${TEXT_CODE} template=${TPL_CODE} image=${IMG_CODE} pdf=${PDF_CODE} status_text=${STATUS_CODE} status_template=${STATUS_TPL_CODE} status_image=${STATUS_IMG_CODE} status_pdf=${STATUS_PDF_CODE}"
  cat /tmp/simpleagent_text.json || true
  cat /tmp/simpleagent_tpl.json || true
  cat /tmp/simpleagent_img.json || true
  cat /tmp/simpleagent_pdf.json || true
  cat /tmp/simpleagent_status.json || true
  cat /tmp/simpleagent_status_tpl.json || true
  cat /tmp/simpleagent_status_img.json || true
  cat /tmp/simpleagent_status_pdf.json || true
  exit 1
fi
if ! rg -q '"timestampUtc":"[^"]+"' /tmp/simpleagent_text.json; then
  echo "FAIL: text print response missing timestampUtc."
  cat /tmp/simpleagent_text.json || true
  exit 1
fi
echo "PASS: core print APIs are healthy."

echo "===> 7) SDK route + enterprise isolation"
SDK_CODE=$(curl -s -o /tmp/simpleagent_sdk.js -w "%{http_code}" "${BASE_URL}/atomprint-sdk.js")
HOME_CODE=$(curl -s -o /tmp/simpleagent_home.html -w "%{http_code}" "${BASE_URL}/")
QUICK_CODE=$(curl -s -o /tmp/simpleagent_quick.html -w "%{http_code}" "${BASE_URL}/quick")
DEMO_JS_CODE=$(curl -s -o /tmp/simpleagent_demo.js -w "%{http_code}" "${BASE_URL}/simple-demo.js")
DEMO_CSS_CODE=$(curl -s -o /tmp/simpleagent_demo.css -w "%{http_code}" "${BASE_URL}/simple-demo.css")
QUICK_JS_CODE=$(curl -s -o /tmp/simpleagent_quick.js -w "%{http_code}" "${BASE_URL}/quick-demo.js")
QUICK_CSS_CODE=$(curl -s -o /tmp/simpleagent_quick.css -w "%{http_code}" "${BASE_URL}/quick-demo.css")
MODBUS_CODE=$(curl -s -o /tmp/simpleagent_modbus.json -w "%{http_code}" "${BASE_URL}/api/modbusconfig/mappings")
IO_CODE=$(curl -s -o /tmp/simpleagent_io.json -w "%{http_code}" "${BASE_URL}/api/iotrigger/configs")
DIAG_CODE=$(curl -s -o /tmp/simpleagent_diag.json -w "%{http_code}" "${BASE_URL}/api/maintenance/diagnostic-capabilities")

if [[ "$SDK_CODE" != "200" || "$HOME_CODE" != "200" || "$QUICK_CODE" != "200" || "$DEMO_JS_CODE" != "200" || "$DEMO_CSS_CODE" != "200" || "$QUICK_JS_CODE" != "200" || "$QUICK_CSS_CODE" != "200" || "$MODBUS_CODE" != "404" || "$IO_CODE" != "404" || "$DIAG_CODE" != "404" ]]; then
  echo "FAIL: endpoint isolation check failed."
  echo "codes home=${HOME_CODE} quick=${QUICK_CODE} sdk=${SDK_CODE} demo_js=${DEMO_JS_CODE} demo_css=${DEMO_CSS_CODE} quick_js=${QUICK_JS_CODE} quick_css=${QUICK_CSS_CODE} modbus=${MODBUS_CODE} io=${IO_CODE} diag=${DIAG_CODE}"
  exit 1
fi
if ! rg -q "SimpleAgent 快速打印体验" /tmp/simpleagent_home.html; then
  echo "FAIL: quick start page content check failed."
  exit 1
fi
if ! rg -q "AtomPrint 极简文本打印" /tmp/simpleagent_quick.html; then
  echo "FAIL: quick page content check failed."
  exit 1
fi
echo "PASS: SDK route available and enterprise APIs are not exposed."

echo "===> 8) DB schema isolation check"
ENTERPRISE_TABLE_COUNT=$(sqlite3 "$DB_PATH" \
  "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('IoTriggerConfigs','ModbusPointMappings','PrintWebhooks','PrintDispatchJobs','PrinterEventLogs','LabelCounters');")
if [[ "$ENTERPRISE_TABLE_COUNT" != "0" ]]; then
  echo "FAIL: enterprise tables should not exist in SimpleAgent DB. count=${ENTERPRISE_TABLE_COUNT}"
  sqlite3 "$DB_PATH" ".tables" || true
  exit 1
fi

LOG_COUNT=$(sqlite3 "$DB_PATH" "SELECT COUNT(*) FROM PrintJobLogs;")
if [[ "$LOG_COUNT" -lt "4" ]]; then
  echo "FAIL: expected at least 4 print logs, got ${LOG_COUNT}."
  exit 1
fi
echo "PASS: DB schema is minimal."

echo "===> SimpleAgent smoke check completed successfully."
