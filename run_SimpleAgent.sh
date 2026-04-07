#!/usr/bin/env bash

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_PATH="${ROOT_DIR}/SimpleAgent/ZL.Print.WebAgent.Simple.csproj"
WORK_DIR="${ROOT_DIR}/SimpleAgent"
RUN_DIR="${ROOT_DIR}/.run/simpleagent"
PID_FILE="${RUN_DIR}/simpleagent.pid"
LOG_FILE="${RUN_DIR}/simpleagent.log"
BUILD_LOG_FILE="${RUN_DIR}/simpleagent_build.log"
KEY_FILE="${WORK_DIR}/simpleagent.apikey"
DOTNET_BIN="${DOTNET_BIN:-dotnet}"
RUNTIME_CMD=()

SIMPLE_ENV="${SIMPLE_ENV:-Production}"
SIMPLE_HOST="${SIMPLE_HOST:-127.0.0.1}"
SIMPLE_PORT="${SIMPLE_PORT:-5097}"
SIMPLE_URL="${SIMPLE_URL:-http://${SIMPLE_HOST}:${SIMPLE_PORT}}"
READY_URL="${READY_URL:-http://127.0.0.1:${SIMPLE_PORT}/api/runtime/info}"
STRICT_MODE="${STRICT_MODE:-true}"
ALLOW_LOOPBACK_ORIGINS="${ALLOW_LOOPBACK_ORIGINS:-true}"
ALLOWED_ORIGIN="${ALLOWED_ORIGIN:-}"
STARTUP_TIMEOUT_SECONDS="${STARTUP_TIMEOUT_SECONDS:-45}"
CONFIGURATION="${CONFIGURATION:-Debug}"
TARGET_FRAMEWORK="${TARGET_FRAMEWORK:-net10.0}"
AUTO_BUILD="${AUTO_BUILD:-true}"

usage() {
  cat <<'EOF'
用法:
  ./run_SimpleAgent.sh start
  ./run_SimpleAgent.sh stop
  ./run_SimpleAgent.sh restart
  ./run_SimpleAgent.sh status
  ./run_SimpleAgent.sh logs [行数]
  ./run_SimpleAgent.sh foreground

常用环境变量:
  SIMPLE_ENV=Production|Development
  SIMPLE_HOST=127.0.0.1
  SIMPLE_PORT=5097
  SIMPLE_URL=http://127.0.0.1:5097
  READY_URL=http://127.0.0.1:5097/api/runtime/info
  STRICT_MODE=true|false
  ALLOW_LOOPBACK_ORIGINS=true|false
  ALLOWED_ORIGIN=http://your-frontend.example.com
  STARTUP_TIMEOUT_SECONDS=45
  CONFIGURATION=Debug|Release
  TARGET_FRAMEWORK=net10.0
  AUTO_BUILD=true|false
  DOTNET_BIN=/usr/local/share/dotnet/dotnet

示例:
  ./run_SimpleAgent.sh start
  SIMPLE_ENV=Development SIMPLE_PORT=5000 ./run_SimpleAgent.sh foreground
  ./run_SimpleAgent.sh logs 200
EOF
}

ensure_dirs() {
  mkdir -p "${RUN_DIR}"
}

require_dotnet() {
  if command -v "${DOTNET_BIN}" >/dev/null 2>&1; then
    DOTNET_BIN="$(command -v "${DOTNET_BIN}")"
    return
  fi

  for candidate in "/usr/local/share/dotnet/dotnet" "/opt/homebrew/bin/dotnet" "/usr/bin/dotnet"; do
    if [[ -x "${candidate}" ]]; then
      DOTNET_BIN="${candidate}"
      return
    fi
  done

  if [[ -n "${DOTNET_BIN}" && -x "${DOTNET_BIN}" ]]; then
    return
  fi

  if [[ -n "${DOTNET_BIN}" ]]; then
    echo "dotnet 不可执行: ${DOTNET_BIN}"
    exit 1
  fi

  echo "未找到 dotnet，请先安装 .NET SDK，或通过 DOTNET_BIN 指定 dotnet 路径。"
  exit 1
}

find_listen_pids() {
  if ! command -v lsof >/dev/null 2>&1; then
    return 0
  fi
  lsof -tiTCP:"${SIMPLE_PORT}" -sTCP:LISTEN 2>/dev/null || true
}

ensure_port_free_for_start() {
  local listening_pids
  listening_pids="$(find_listen_pids | tr '\n' ' ' | xargs echo -n || true)"
  if [[ -z "${listening_pids}" ]]; then
    return
  fi

  echo "端口 ${SIMPLE_PORT} 已被占用，无法启动新的 SimpleAgent 进程。"
  echo "占用 PID: ${listening_pids}"
  echo "如需继续，请先停止占用进程，或切换 SIMPLE_PORT。"
  exit 1
}

is_pid_listening_port() {
  local pid="${1:-}"
  if [[ -z "${pid}" ]]; then
    return 1
  fi
  if ! command -v lsof >/dev/null 2>&1; then
    return 0
  fi

  lsof -tiTCP:"${SIMPLE_PORT}" -sTCP:LISTEN 2>/dev/null | grep -Fxq "${pid}"
}

resolve_runtime_cmd() {
  local app_host app_dll
  app_host="${WORK_DIR}/bin/${CONFIGURATION}/${TARGET_FRAMEWORK}/ZL.Print.WebAgent.Simple"
  app_dll="${WORK_DIR}/bin/${CONFIGURATION}/${TARGET_FRAMEWORK}/ZL.Print.WebAgent.Simple.dll"

  if [[ "${AUTO_BUILD}" == "true" ]]; then
    echo "编译 SimpleAgent (${CONFIGURATION}/${TARGET_FRAMEWORK})..."
    if ! "${DOTNET_BIN}" build "${PROJECT_PATH}" -c "${CONFIGURATION}" -f "${TARGET_FRAMEWORK}" >"${BUILD_LOG_FILE}" 2>&1; then
      echo "编译失败，请检查: ${BUILD_LOG_FILE}"
      tail -n 120 "${BUILD_LOG_FILE}" || true
      exit 1
    fi
  fi

  if [[ -x "${app_host}" ]]; then
    RUNTIME_CMD=("${app_host}")
    return
  fi

  if [[ -f "${app_dll}" ]]; then
    RUNTIME_CMD=("${DOTNET_BIN}" "${app_dll}")
    return
  fi

  echo "未找到可启动文件，请先编译项目:"
  echo "  ${app_host}"
  echo "  ${app_dll}"
  exit 1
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

mask_key() {
  local key="${1:-}"
  if [[ ${#key} -le 12 ]]; then
    echo "${key}"
    return
  fi

  echo "${key:0:6}******${key: -4}"
}

show_key_hint() {
  if [[ ! -f "${KEY_FILE}" ]]; then
    echo "Key 文件: ${KEY_FILE} (尚未生成)"
    return
  fi

  local key
  key="$(tr -d '\r\n[:space:]' < "${KEY_FILE}")"
  if [[ -z "${key}" ]]; then
    echo "Key 文件: ${KEY_FILE} (空文件，请检查)"
    return
  fi

  echo "Key 文件: ${KEY_FILE}"
  echo "Key 预览: $(mask_key "${key}")"
}

start() {
  ensure_dirs
  require_dotnet

  if is_running; then
    echo "SimpleAgent 已在运行. pid=$(cat "${PID_FILE}")"
    return
  fi

  if [[ ! -f "${PROJECT_PATH}" ]]; then
    echo "项目文件不存在: ${PROJECT_PATH}"
    exit 1
  fi

  ensure_port_free_for_start
  resolve_runtime_cmd

  echo "启动 SimpleAgent..."
  echo "  环境: ${SIMPLE_ENV}"
  echo "  地址: ${SIMPLE_URL}"
  echo "  健康: ${READY_URL}"
  echo "  StrictMode: ${STRICT_MODE}"
  echo "  命令: ${RUNTIME_CMD[*]}"
  echo "  日志: ${LOG_FILE}"

  (
    cd "${WORK_DIR}"
    ASPNETCORE_ENVIRONMENT="${SIMPLE_ENV}" \
    ASPNETCORE_URLS="${SIMPLE_URL}" \
    Security__StrictMode="${STRICT_MODE}" \
    Cors__AllowLoopbackOrigins="${ALLOW_LOOPBACK_ORIGINS}" \
    Cors__AllowedOrigins__0="${ALLOWED_ORIGIN}" \
    nohup "${RUNTIME_CMD[@]}" >>"${LOG_FILE}" 2>&1 &
    echo $! >"${PID_FILE}"
  )

  local retries
  retries="${STARTUP_TIMEOUT_SECONDS}"
  while [[ "${retries}" -gt 0 ]]; do
    if ! is_running; then
      echo "SimpleAgent 启动后异常退出，请检查日志: ${LOG_FILE}"
      tail -n 120 "${LOG_FILE}" || true
      exit 1
    fi

    if curl -sf "${READY_URL}" >/dev/null 2>&1; then
      local pid
      pid="$(cat "${PID_FILE}")"
      if ! is_pid_listening_port "${pid}"; then
        echo "检测到健康地址已可访问，但当前进程未占用目标端口，可能命中了旧实例或端口被其他进程占用。"
        echo "请检查端口占用后重试。"
        exit 1
      fi
      echo "SimpleAgent 启动成功. pid=$(cat "${PID_FILE}")"
      show_key_hint
      return
    fi

    sleep 1
    retries=$((retries - 1))
  done

  echo "启动超时(${STARTUP_TIMEOUT_SECONDS}s)，请检查日志: ${LOG_FILE}"
  tail -n 120 "${LOG_FILE}" || true
  exit 1
}

stop() {
  if ! is_running; then
    echo "SimpleAgent 未运行."
    return
  fi

  local pid
  pid="$(cat "${PID_FILE}")"
  echo "正在停止 SimpleAgent (pid=${pid})..."
  kill "${pid}" >/dev/null 2>&1 || true

  for _ in $(seq 1 20); do
    if ! kill -0 "${pid}" >/dev/null 2>&1; then
      rm -f "${PID_FILE}"
      echo "SimpleAgent 已停止."
      return
    fi
    sleep 0.5
  done

  echo "优雅停止超时，执行强制停止..."
  kill -9 "${pid}" >/dev/null 2>&1 || true
  rm -f "${PID_FILE}"
  echo "SimpleAgent 已强制停止."
}

status() {
  if is_running; then
    echo "SimpleAgent 运行中. pid=$(cat "${PID_FILE}")"
    echo "URL: ${SIMPLE_URL}"
  else
    echo "SimpleAgent 未运行."
    local listening_pids
    listening_pids="$(find_listen_pids | tr '\n' ' ' | xargs echo -n || true)"
    if [[ -n "${listening_pids}" ]]; then
      echo "提示: 端口 ${SIMPLE_PORT} 仍被占用 (PID: ${listening_pids})，可能是手工启动的实例。"
    fi
  fi
  echo "Log: ${LOG_FILE}"
  echo "Build Log: ${BUILD_LOG_FILE}"
  show_key_hint
}

logs() {
  ensure_dirs
  local lines="${1:-120}"
  if [[ ! -f "${LOG_FILE}" ]]; then
    echo "日志文件不存在: ${LOG_FILE}"
    return
  fi
  tail -n "${lines}" "${LOG_FILE}"
}

foreground() {
  require_dotnet
  resolve_runtime_cmd
  cd "${WORK_DIR}"
  ASPNETCORE_ENVIRONMENT="${SIMPLE_ENV}" \
  ASPNETCORE_URLS="${SIMPLE_URL}" \
  Security__StrictMode="${STRICT_MODE}" \
  Cors__AllowLoopbackOrigins="${ALLOW_LOOPBACK_ORIGINS}" \
  Cors__AllowedOrigins__0="${ALLOWED_ORIGIN}" \
  "${RUNTIME_CMD[@]}"
}

command="${1:-start}"
case "${command}" in
  start) start ;;
  stop) stop ;;
  restart) stop; start ;;
  status) status ;;
  logs) logs "${2:-120}" ;;
  foreground) foreground ;;
  help|-h|--help) usage ;;
  *)
    echo "未知命令: ${command}"
    usage
    exit 1
    ;;
esac
