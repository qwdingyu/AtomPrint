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

echo "===> 0) Frontend offline dependency check"
bash Tools/Preflight/check_no_external_frontend_refs.sh
echo "PASS: Frontend offline dependency check passed."

WEB_PORT="${ATOMPRINT_PREFLIGHT_WEB_PORT:-5096}"
SIM_PORT="${ATOMPRINT_PREFLIGHT_SIM_PORT:-9100}"
API_KEY="${ATOMPRINT_PREFLIGHT_API_KEY:-mes_prod_2026}"
TOKEN_KEY="${ATOMPRINT_PREFLIGHT_TOKEN_KEY:-prod_token_signing_key_2026}"
ALLOWED_ORIGIN="${ATOMPRINT_PREFLIGHT_ORIGIN:-http://127.0.0.1:5173}"
WITH_SIMULATOR="false"
RUN_SIMPLE_SMOKE="${ATOMPRINT_PREFLIGHT_RUN_SIMPLE_SMOKE:-true}"
# 使用独立端口，避免与本机常驻调试实例(如 5097)冲突导致误连。
SIMPLE_SMOKE_PORT="${ATOMPRINT_PREFLIGHT_SIMPLE_SMOKE_PORT:-18095}"
SIMPLE_SMOKE_ALLOWED_ORIGIN="${ATOMPRINT_PREFLIGHT_SIMPLE_SMOKE_ALLOWED_ORIGIN:-$ALLOWED_ORIGIN}"

for arg in "$@"; do
  case "$arg" in
    --with-simulator)
      WITH_SIMULATOR="true"
      ;;
    --skip-simple-smoke)
      RUN_SIMPLE_SMOKE="false"
      ;;
    *)
      echo "Unknown argument: $arg"
      echo "Usage: $0 [--with-simulator] [--skip-simple-smoke]"
      exit 1
      ;;
  esac
done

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

pick_available_port() {
  local start_port="$1"
  local limit="${2:-40}"
  local candidate="$start_port"
  local i=0
  while (( i < limit )); do
    if ! is_port_in_use "$candidate"; then
      echo "$candidate"
      return 0
    fi
    candidate=$((candidate + 1))
    i=$((i + 1))
  done

  return 1
}

build_project() {
  local project_path="$1"
  local log_path="$2"

  if ! "${DOTNET_BIN}" build "${project_path}" --no-restore -v minimal >"${log_path}" 2>&1; then
    "${DOTNET_BIN}" build "${project_path}" -p:RestoreIgnoreFailedSources=true -v minimal >"${log_path}" 2>&1
  fi
}

echo "===> 1) Rebuild core projects"
build_project "ZL.Print/ZL.Print.csproj" "/tmp/preflight_core_build.log"
build_project "ZL.Print.Sentinel/ZL.Print.Sentinel.csproj" "/tmp/preflight_sentinel_build.log"
build_project "WebAgent/ZL.Print.WebAgent.csproj" "/tmp/preflight_web_build.log"
if [[ "$WITH_SIMULATOR" == "true" ]]; then
  build_project "Tools/PrinterSimulator/PrinterSimulator.csproj" "/tmp/preflight_sim_build.log"
fi
echo "PASS: Rebuild completed."

echo "===> 2) Fail-fast check (default production config should reject placeholder keys)"
set +e
ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS="http://127.0.0.1:${WEB_PORT}" \
  "${DOTNET_BIN}" run --project WebAgent/ZL.Print.WebAgent.csproj --no-build --no-launch-profile \
  >/tmp/preflight_failfast.log 2>&1
FAILFAST_CODE=$?
set -e
if [[ "$FAILFAST_CODE" -eq 0 ]]; then
  echo "FAIL: Fail-fast check did not fail as expected."
  exit 1
fi
echo "PASS: Fail-fast triggered (exit=$FAILFAST_CODE)."

echo "===> 3) Start production-mode WebAgent with runtime secrets"
if [[ "$WITH_SIMULATOR" == "true" ]]; then
  echo "Starting PrinterSimulator on port ${SIM_PORT}..."
  "${DOTNET_BIN}" run --project Tools/PrinterSimulator/PrinterSimulator.csproj --no-build -- "$SIM_PORT" \
    >/tmp/preflight_simulator.log 2>&1 &
  SIM_PID=$!
fi

ASPNETCORE_ENVIRONMENT=Production \
ASPNETCORE_URLS="http://127.0.0.1:${WEB_PORT}" \
Security__StrictMode=true \
ATOMPRINT_API_KEYS="MES:${API_KEY}:Operator" \
Security__TokenSigningKey="${TOKEN_KEY}" \
Cors__AllowedOrigins__0="${ALLOWED_ORIGIN}" \
"${DOTNET_BIN}" run --project WebAgent/ZL.Print.WebAgent.csproj --no-build --no-launch-profile \
  >/tmp/preflight_web_runtime.log 2>&1 &
WEB_PID=$!

if ! wait_ready "http://127.0.0.1:${WEB_PORT}/api/auth/me" 60; then
  echo "FAIL: WebAgent did not become ready."
  tail -n 80 /tmp/preflight_web_runtime.log || true
  exit 1
fi
echo "PASS: WebAgent is ready."

echo "===> 4) Auth path verification"
NO_KEY_CODE=$(curl -s -o /tmp/preflight_no_key.json -w "%{http_code}" \
  -X POST "http://127.0.0.1:${WEB_PORT}/api/print/text" \
  -H "Content-Type: application/json" \
  -d "{\"TaskId\":\"preflight_no_key\",\"Type\":\"tcp\",\"Address\":\"127.0.0.1:${SIM_PORT}\",\"Protocol\":\"ZPL\",\"Content\":\"^XA^FO50,50^FDPREFLIGHT^FS^XZ\"}")
if [[ "$NO_KEY_CODE" != "401" ]]; then
  echo "FAIL: No-key request expected 401, got $NO_KEY_CODE."
  cat /tmp/preflight_no_key.json || true
  exit 1
fi
echo "PASS: No-key request returned 401."

ME_RESP=$(curl -s -H "X-Atom-ApiKey: ${API_KEY}" "http://127.0.0.1:${WEB_PORT}/api/auth/me")
if ! echo "$ME_RESP" | rg -q "\"success\":true"; then
  echo "FAIL: /api/auth/me with valid API key failed."
  echo "$ME_RESP"
  exit 1
fi
echo "PASS: /api/auth/me with API key succeeded."

if [[ "$WITH_SIMULATOR" == "true" ]]; then
  echo "===> 5) Print API verification with simulator"
  WITH_KEY_CODE=$(curl -s -o /tmp/preflight_with_key.json -w "%{http_code}" \
    -X POST "http://127.0.0.1:${WEB_PORT}/api/print/text" \
    -H "Content-Type: application/json" \
    -H "X-Atom-ApiKey: ${API_KEY}" \
    -d "{\"TaskId\":\"preflight_with_key\",\"Type\":\"tcp\",\"Address\":\"127.0.0.1:${SIM_PORT}\",\"Protocol\":\"ZPL\",\"Content\":\"^XA^FO50,50^FDPREFLIGHT_OK^FS^XZ\"}")
  if [[ "$WITH_KEY_CODE" != "200" ]]; then
    echo "FAIL: Keyed print expected 200, got $WITH_KEY_CODE."
    cat /tmp/preflight_with_key.json || true
    exit 1
  fi
  echo "PASS: Keyed print request returned 200."
fi

if [[ "$RUN_SIMPLE_SMOKE" == "true" ]]; then
  if is_port_in_use "${SIMPLE_SMOKE_PORT}"; then
    resolved_port="$(pick_available_port "${SIMPLE_SMOKE_PORT}" 80 || true)"
    if [[ -z "${resolved_port}" ]]; then
      echo "FAIL: cannot find available port for SimpleAgent smoke from ${SIMPLE_SMOKE_PORT}."
      exit 1
    fi
    echo "WARN: SimpleAgent smoke port ${SIMPLE_SMOKE_PORT} is in use, switched to ${resolved_port}."
    SIMPLE_SMOKE_PORT="${resolved_port}"
  fi

  echo "===> 6) SimpleAgent smoke verification"
  ATOMPRINT_SIMPLE_SMOKE_PORT="${SIMPLE_SMOKE_PORT}" \
  ATOMPRINT_SIMPLE_SMOKE_ALLOWED_ORIGIN="${SIMPLE_SMOKE_ALLOWED_ORIGIN}" \
    bash Tools/Preflight/simpleagent_smoke_check.sh
  echo "PASS: SimpleAgent smoke verification succeeded."
fi

echo "===> 7) Discovery -> register -> test-print smoke"
bash Tools/StressTest/discovery_register_testprint_smoke_test.sh
echo "PASS: Discovery smoke verification succeeded."

echo "===> 8) Modbus / IoTrigger smoke"
bash Tools/StressTest/modbus_iotrigger_smoke_test.sh
echo "PASS: Modbus / IoTrigger smoke verification succeeded."

echo "===> 9) Telemetry smoke"
bash Tools/StressTest/telemetry_smoke_test.sh
echo "PASS: Telemetry smoke verification succeeded."

echo "===> 10) CloudBridge smoke"
bash Tools/StressTest/cloudbridge_smoke_test.sh
echo "PASS: CloudBridge smoke verification succeeded."

echo "===> Preflight completed successfully."
