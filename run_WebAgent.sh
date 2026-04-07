#!/usr/bin/env bash

# ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5056 \
# dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile

# # 1) 生成一个随机 key（推荐）
# export ATOMPRINT_API_KEY="$(openssl rand -hex 32)"

# # 2) 启动 WebAgent（脚本会自动把它转成 ATOMPRINT_API_KEYS）
# TOKEN_SIGNING_KEY="$(openssl rand -hex 32)" \
# WEB_ENV=Production STRICT_MODE=true WEB_PORT=5056 \
# ./run_WebAgent.sh start

# # 3) 验证 key 是否可用
# curl -s http://127.0.0.1:5056/api/auth/me -H "X-Atom-ApiKey: ${ATOMPRINT_API_KEY}"

# ATOMPRINT_API_KEY="APIKey" \
# TOKEN_SIGNING_KEY="ATOMPRINT" \
# ALLOWED_ORIGIN="https://127.0.0.1:5056" \
# WEB_ENV=Production \
# WEB_PORT=5056 \
# STRICT_MODE=true \
# ./run_WebAgent.sh start

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_PATH="${ROOT_DIR}/WebAgent/ZL.Print.WebAgent.csproj"
APP_NAME="ZL.Print.WebAgent"
DEPLOY_BASE="${ROOT_DIR}/deploy/WebAgent"
CURRENT_LINK="${DEPLOY_BASE}/current"
RUN_DIR="${ROOT_DIR}/.run/webagent"
PID_FILE="${RUN_DIR}/webagent.pid"
LOG_FILE="${RUN_DIR}/webagent.log"

CONFIGURATION="${CONFIGURATION:-Release}"
RUNTIME="${RUNTIME:-}"
SELF_CONTAINED="${SELF_CONTAINED:-true}"
SINGLE_FILE="${SINGLE_FILE:-true}"
INCLUDE_NATIVE_EXTRACT="${INCLUDE_NATIVE_EXTRACT:-true}"

WEB_ENV="${WEB_ENV:-Production}"
WEB_HOST="${WEB_HOST:-0.0.0.0}"
WEB_PORT="${WEB_PORT:-5056}"
WEB_URL="${WEB_URL:-http://${WEB_HOST}:${WEB_PORT}}"
READY_URL="${READY_URL:-http://127.0.0.1:${WEB_PORT}/api/auth/me}"
STRICT_MODE="${STRICT_MODE:-true}"
STARTUP_TIMEOUT_SECONDS="${STARTUP_TIMEOUT_SECONDS:-60}"

usage() {
  cat <<'EOF'
Usage:
  ./run_WebAgent.sh deploy
  ./run_WebAgent.sh start
  ./run_WebAgent.sh stop
  ./run_WebAgent.sh restart
  ./run_WebAgent.sh status
  ./run_WebAgent.sh logs [line_count]

Deploy environment variables:
  CONFIGURATION=Release|Debug
  RUNTIME=linux-x64|linux-arm64|osx-arm64|osx-x64|win-x64 (auto detect if empty)
  SELF_CONTAINED=true|false
  SINGLE_FILE=true|false
  INCLUDE_NATIVE_EXTRACT=true|false

Start environment variables:
  WEB_ENV=Production|Development
  WEB_HOST=0.0.0.0
  WEB_PORT=5056
  WEB_URL=http://0.0.0.0:5056
  READY_URL=http://127.0.0.1:5056/api/auth/me
  STRICT_MODE=true|false
  STARTUP_TIMEOUT_SECONDS=60
  ATOMPRINT_API_KEYS="MES:your_api_key:Admin;WMS:key2:Operator"
  ATOMPRINT_API_KEY="single_api_key" (auto converted to ATOMPRINT_API_KEYS)
  TOKEN_SIGNING_KEY="strong_signing_key"
  ALLOWED_ORIGIN="https://your-frontend.example.com"

Examples:
  ./run_WebAgent.sh deploy
  ATOMPRINT_API_KEY="mes_prod_key_2026" TOKEN_SIGNING_KEY="very_long_key" ./run_WebAgent.sh start
  ./run_WebAgent.sh status
  ./run_WebAgent.sh logs 200
EOF
}

ensure_dirs() {
  mkdir -p "${RUN_DIR}" "${DEPLOY_BASE}"
}

detect_runtime() {
  local os arch
  os="$(uname -s)"
  arch="$(uname -m)"

  case "${os}" in
    Linux)
      case "${arch}" in
        x86_64) echo "linux-x64" ;;
        aarch64|arm64) echo "linux-arm64" ;;
        *) echo "unsupported" ;;
      esac
      ;;
    Darwin)
      case "${arch}" in
        arm64) echo "osx-arm64" ;;
        x86_64) echo "osx-x64" ;;
        *) echo "unsupported" ;;
      esac
      ;;
    MINGW*|MSYS*|CYGWIN*)
      echo "win-x64"
      ;;
    *)
      echo "unsupported"
      ;;
  esac
}

is_running() {
  if [[ ! -f "${PID_FILE}" ]]; then
    return 1
  fi

  local pid
  pid="$(cat "${PID_FILE}")"
  if [[ -z "${pid}" ]]; then
    return 1
  fi

  if kill -0 "${pid}" >/dev/null 2>&1; then
    return 0
  fi

  rm -f "${PID_FILE}"
  return 1
}

deploy() {
  ensure_dirs

  local runtime output_dir
  runtime="${RUNTIME}"
  if [[ -z "${runtime}" ]]; then
    runtime="$(detect_runtime)"
  fi

  if [[ "${runtime}" == "unsupported" ]]; then
    echo "Unsupported platform. Set RUNTIME manually."
    exit 1
  fi

  output_dir="${DEPLOY_BASE}/${runtime}"
  rm -rf "${output_dir}"
  mkdir -p "${output_dir}"

  echo "Publishing WebAgent..."
  echo "  project: ${PROJECT_PATH}"
  echo "  runtime: ${runtime}"
  echo "  config:  ${CONFIGURATION}"
  echo "  output:  ${output_dir}"

  dotnet publish "${PROJECT_PATH}" \
    -c "${CONFIGURATION}" \
    -r "${runtime}" \
    --self-contained "${SELF_CONTAINED}" \
    -p:PublishSingleFile="${SINGLE_FILE}" \
    -p:IncludeNativeLibrariesForSelfExtract="${INCLUDE_NATIVE_EXTRACT}" \
    -o "${output_dir}"

  ln -sfn "${output_dir}" "${CURRENT_LINK}"
  echo "Deploy completed: ${CURRENT_LINK} -> ${output_dir}"
}

start() {
  ensure_dirs

  if is_running; then
    echo "WebAgent is already running. pid=$(cat "${PID_FILE}")"
    exit 0
  fi

  local api_keys runtime_cmd work_dir
  api_keys="${ATOMPRINT_API_KEYS:-}"
  if [[ -z "${api_keys}" && -n "${ATOMPRINT_API_KEY:-}" ]]; then
    api_keys="MES:${ATOMPRINT_API_KEY}:Admin"
  fi

  runtime_cmd=("dotnet" "run" "--project" "${PROJECT_PATH}" "--no-launch-profile")
  work_dir="${ROOT_DIR}"

  if [[ -L "${CURRENT_LINK}" || -d "${CURRENT_LINK}" ]]; then
    if [[ -x "${CURRENT_LINK}/${APP_NAME}" ]]; then
      runtime_cmd=("${CURRENT_LINK}/${APP_NAME}")
      work_dir="${CURRENT_LINK}"
    elif [[ -f "${CURRENT_LINK}/${APP_NAME}.dll" ]]; then
      runtime_cmd=("dotnet" "${CURRENT_LINK}/${APP_NAME}.dll")
      work_dir="${CURRENT_LINK}"
    fi
  fi

  echo "Starting WebAgent..."
  echo "  env:      ${WEB_ENV}"
  echo "  url:      ${WEB_URL}"
  echo "  ready:    ${READY_URL}"
  echo "  strict:   ${STRICT_MODE}"
  echo "  command:  ${runtime_cmd[*]}"
  echo "  log file: ${LOG_FILE}"

  (
    cd "${work_dir}"
    ASPNETCORE_ENVIRONMENT="${WEB_ENV}" \
    ASPNETCORE_URLS="${WEB_URL}" \
    Security__StrictMode="${STRICT_MODE}" \
    ATOMPRINT_API_KEYS="${api_keys}" \
    Security__TokenSigningKey="${TOKEN_SIGNING_KEY:-}" \
    Cors__AllowedOrigins__0="${ALLOWED_ORIGIN:-}" \
    nohup "${runtime_cmd[@]}" >>"${LOG_FILE}" 2>&1 &
    echo $! >"${PID_FILE}"
  )

  local retries
  retries="${STARTUP_TIMEOUT_SECONDS}"
  while [[ "${retries}" -gt 0 ]]; do
    if ! is_running; then
      echo "WebAgent exited unexpectedly. Check log: ${LOG_FILE}"
      tail -n 100 "${LOG_FILE}" || true
      exit 1
    fi

    if curl -sf "${READY_URL}" >/dev/null 2>&1; then
      echo "WebAgent started. pid=$(cat "${PID_FILE}")"
      return
    fi

    sleep 1
    retries=$((retries - 1))
  done

  echo "Startup timeout after ${STARTUP_TIMEOUT_SECONDS}s. Check log: ${LOG_FILE}"
  exit 1
}

stop() {
  if ! is_running; then
    echo "WebAgent is not running."
    return
  fi

  local pid
  pid="$(cat "${PID_FILE}")"
  echo "Stopping WebAgent pid=${pid}..."
  kill "${pid}" >/dev/null 2>&1 || true

  for _ in $(seq 1 20); do
    if ! kill -0 "${pid}" >/dev/null 2>&1; then
      rm -f "${PID_FILE}"
      echo "WebAgent stopped."
      return
    fi
    sleep 0.5
  done

  echo "Graceful stop timeout, force killing pid=${pid}."
  kill -9 "${pid}" >/dev/null 2>&1 || true
  rm -f "${PID_FILE}"
  echo "WebAgent stopped."
}

status() {
  if is_running; then
    echo "WebAgent is running. pid=$(cat "${PID_FILE}")"
    echo "URL: ${WEB_URL}"
    echo "Log: ${LOG_FILE}"
  else
    echo "WebAgent is not running."
    echo "Log: ${LOG_FILE}"
  fi
}

logs() {
  local lines="${1:-100}"
  ensure_dirs
  if [[ ! -f "${LOG_FILE}" ]]; then
    echo "No log file yet: ${LOG_FILE}"
    return
  fi
  tail -n "${lines}" "${LOG_FILE}"
}

command="${1:-}"
case "${command}" in
  deploy) deploy ;;
  start) start ;;
  stop) stop ;;
  restart) stop; start ;;
  status) status ;;
  logs) logs "${2:-100}" ;;
  help|-h|--help|"") usage ;;
  *)
    echo "Unknown command: ${command}"
    usage
    exit 1
    ;;
esac
