#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_LOG="/tmp/atomprint_dispatch_ops_web.log"
SIM_LOG="/tmp/atomprint_dispatch_ops_sim.log"
WEB_URL="http://127.0.0.1:5078"
SIM_PORT="19101"
API_KEY="dev_local_api_key_change_it"
WEB_PID=""
SIM_PID=""
REQ_FILE=""

cleanup() {
  if [[ -n "${REQ_FILE}" && -f "${REQ_FILE}" ]]; then
    rm -f "${REQ_FILE}" || true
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

extract_json_field() {
  local json="$1"
  local field="$2"
  grep -o "\"${field}\":\"[^\"]*\"" <<<"${json}" | head -n1 | sed -E 's/.*"([^"]*)"/\1/'
}

wait_http_ready() {
  local retries=60
  while [[ "${retries}" -gt 0 ]]; do
    if curl -s -o /tmp/atomprint_dispatch_ready.json -w "%{http_code}" \
      "${WEB_URL}/api/maintenance/dispatch/overview" \
      -H "X-Atom-ApiKey: ${API_KEY}" | grep -q "200"; then
      return 0
    fi

    sleep 1
    retries=$((retries - 1))
  done

  echo "[FAIL] WebAgent startup timeout."
  exit 1
}

wait_dead_letter() {
  local task_id="$1"
  local retries=45
  while [[ "${retries}" -gt 0 ]]; do
    local resp
    resp=$(curl -sS "${WEB_URL}/api/print/jobs/${task_id}" -H "X-Atom-ApiKey: ${API_KEY}")
    local status
    status=$(extract_json_field "${resp}" "status")
    if [[ "${status}" == "DeadLetter" ]]; then
      return 0
    fi

    sleep 1
    retries=$((retries - 1))
  done

  echo "[FAIL] Task did not reach DeadLetter in time. TaskId=${task_id}"
  exit 1
}

echo "[1/7] Start simulator on ${SIM_PORT}..."
cd "${ROOT_DIR}"
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "${SIM_PORT}" >"${SIM_LOG}" 2>&1 &
SIM_PID=$!

echo "[2/7] Start WebAgent on ${WEB_URL}..."
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="${WEB_URL}" \
  dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"${WEB_LOG}" 2>&1 &
WEB_PID=$!

wait_http_ready
echo "[OK] Services are ready."

echo "[3/7] Verify dispatch overview endpoint..."
overview_resp=$(curl -sS "${WEB_URL}/api/maintenance/dispatch/overview" -H "X-Atom-ApiKey: ${API_KEY}")
assert_contains "${overview_resp}" "\"success\":true" "Dispatch overview should be available."

echo "[4/7] Create an oversized queued job to produce deterministic dead-letter..."
TASK_ID="dispatch_ops_deadletter_$(date +%s)"
REQ_FILE="$(mktemp /tmp/atomprint_dispatch_req.XXXXXX.json)"
{
  printf '{"taskId":"%s","type":"tcp","address":"127.0.0.1:%s","protocol":"ZPL","dispatchMode":"queued","content":"' "${TASK_ID}" "${SIM_PORT}"
  head -c 1100000 </dev/zero | tr '\0' 'A'
  printf '"}'
} >"${REQ_FILE}"

enqueue_resp=$(curl -sS -X POST "${WEB_URL}/api/print/text" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  --data-binary @"${REQ_FILE}")
assert_contains "${enqueue_resp}" "\"success\":true" "Oversized task should be accepted into queue first."

wait_dead_letter "${TASK_ID}"
echo "[OK] Dead-letter reached for ${TASK_ID}."

echo "[5/7] Replay dead-letter task..."
replay_resp=$(curl -sS -X POST "${WEB_URL}/api/maintenance/dispatch/deadletter/replay" \
  -H "Content-Type: application/json" \
  -H "X-Atom-ApiKey: ${API_KEY}" \
  -d "{\"taskId\":\"${TASK_ID}\",\"limit\":1}")
assert_contains "${replay_resp}" "\"replayedCount\":1" "Dead-letter replay should replay exactly one task."

echo "[6/7] Verify recover-stale endpoint..."
recover_resp=$(curl -sS -X POST "${WEB_URL}/api/maintenance/dispatch/recover-stale" \
  -H "X-Atom-ApiKey: ${API_KEY}")
assert_contains "${recover_resp}" "\"success\":true" "Recover-stale endpoint should return success."

echo "[7/7] Re-check dispatch overview..."
overview_after=$(curl -sS "${WEB_URL}/api/maintenance/dispatch/overview" -H "X-Atom-ApiKey: ${API_KEY}")
assert_contains "${overview_after}" "\"success\":true" "Dispatch overview should still be healthy after replay."

echo "[PASS] Dispatch ops smoke test passed."
echo "WebAgent log: ${WEB_LOG}"
echo "Simulator log: ${SIM_LOG}"
