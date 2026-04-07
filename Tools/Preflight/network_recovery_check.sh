#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT_DIR"

WEB_PORT="${ATOMPRINT_RECOVERY_WEB_PORT:-5098}"
SIM_PORT="${ATOMPRINT_RECOVERY_SIM_PORT:-9100}"
ADDRESS="${ATOMPRINT_RECOVERY_ADDRESS:-127.0.0.1:${SIM_PORT}}"
API_KEY="${ATOMPRINT_RECOVERY_API_KEY:-mes_recovery_2026}"
TOKEN_KEY="${ATOMPRINT_RECOVERY_TOKEN_KEY:-recovery_token_signing_key_2026}"
ALLOWED_ORIGIN="${ATOMPRINT_RECOVERY_ORIGIN:-http://127.0.0.1:5173}"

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
  local retries="${2:-60}"
  for _ in $(seq 1 "$retries"); do
    if curl -sf "$url" >/dev/null 2>&1; then
      return 0
    fi
    sleep 1
  done
  return 1
}

start_simulator() {
  dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "$SIM_PORT" \
    >/tmp/recovery_simulator.log 2>&1 &
  SIM_PID=$!
  sleep 1
}

stop_simulator() {
  if [[ -n "$SIM_PID" ]]; then
    kill "$SIM_PID" >/dev/null 2>&1 || true
    wait "$SIM_PID" >/dev/null 2>&1 || true
    SIM_PID=""
  fi
}

send_print() {
  local task_id="$1"
  curl -s -o /tmp/recovery_print_"$task_id".json -w "%{http_code}" \
    -X POST "http://127.0.0.1:${WEB_PORT}/api/print/text" \
    -H "Content-Type: application/json" \
    -H "X-Atom-ApiKey: ${API_KEY}" \
    -d "{\"TaskId\":\"${task_id}\",\"Type\":\"tcp\",\"Address\":\"${ADDRESS}\",\"Protocol\":\"ZPL\",\"Content\":\"^XA^FO50,50^FD${task_id}^FS^XZ\"}"
}

get_tcp_metrics() {
  local json
  json=$(curl -s -H "X-Atom-ApiKey: ${API_KEY}" "http://127.0.0.1:${WEB_PORT}/api/monitoring/pool")
  local metrics
  metrics=$(ADDR="$ADDRESS" node -e '
let buf = "";
process.stdin.on("data", d => buf += d);
process.stdin.on("end", () => {
  try {
    const payload = JSON.parse(buf);
    const data = Array.isArray(payload.data) ? payload.data : [];
    const addr = process.env.ADDR;
    const row = data.find(x =>
      String(x.address || "").trim() === addr &&
      String(x.type || "").toLowerCase() === "tcp" &&
      String(x.protocol || "ZPL").toUpperCase() === "ZPL");
    if (!row) {
      console.log("NA");
      return;
    }
    const out = [
      Number(row.reconnectCount || 0),
      Number(row.transportFailureCount || 0),
      Number(row.consecutiveTransportFailures || 0),
      Number(row.totalJobs || 0),
      row.lastConnectedAtUtc ? 1 : 0
    ];
    console.log(out.join(","));
  } catch {
    console.log("NA");
  }
});' <<<"$json")

  if [[ "$metrics" == "NA" ]]; then
    echo "NA"
    return
  fi
  echo "$metrics"
}

echo "===> Network recovery check: build core WebAgent"
dotnet build WebAgent/ZL.Print.WebAgent.csproj -v minimal >/tmp/recovery_web_build.log 2>&1
echo "PASS: Build completed."

echo "===> Start simulator and production-mode WebAgent (StrictMode)"
start_simulator

ASPNETCORE_ENVIRONMENT=Production \
ASPNETCORE_URLS="http://127.0.0.1:${WEB_PORT}" \
Security__StrictMode=true \
ATOMPRINT_API_KEYS="MES:${API_KEY}:Operator" \
Security__TokenSigningKey="${TOKEN_KEY}" \
Cors__AllowedOrigins__0="${ALLOWED_ORIGIN}" \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-build --no-launch-profile \
  >/tmp/recovery_web.log 2>&1 &
WEB_PID=$!

if ! wait_http_ready "http://127.0.0.1:${WEB_PORT}/api/auth/me" 60; then
  echo "FAIL: WebAgent did not become ready."
  tail -n 120 /tmp/recovery_web.log || true
  exit 1
fi
echo "PASS: WebAgent is ready."

echo "===> Verify strict auth"
no_key_code=$(curl -s -o /tmp/recovery_no_key.json -w "%{http_code}" \
  -X POST "http://127.0.0.1:${WEB_PORT}/api/print/text" \
  -H "Content-Type: application/json" \
  -d "{\"TaskId\":\"recovery_no_key\",\"Type\":\"tcp\",\"Address\":\"${ADDRESS}\",\"Protocol\":\"ZPL\",\"Content\":\"^XA^FO50,50^FDNO_KEY^FS^XZ\"}")
if [[ "$no_key_code" != "401" ]]; then
  echo "FAIL: No-key request expected 401, got ${no_key_code}."
  exit 1
fi
echo "PASS: Strict auth works."

echo "===> Warm-up print (expect success)"
warmup_code=$(send_print "recovery_warmup")
if [[ "$warmup_code" != "200" ]]; then
  echo "FAIL: Warm-up print expected 200, got ${warmup_code}."
  cat /tmp/recovery_print_recovery_warmup.json || true
  exit 1
fi
echo "PASS: Warm-up print succeeded."

before_metrics=$(get_tcp_metrics)
if [[ "$before_metrics" == "NA" ]]; then
  echo "FAIL: Could not read baseline pool metrics."
  exit 1
fi
IFS=',' read -r before_reconnect before_fail before_consecutive before_jobs before_connected <<<"$before_metrics"
echo "Baseline metrics: reconnect=${before_reconnect}, failures=${before_fail}, consecutive=${before_consecutive}, jobs=${before_jobs}"

echo "===> Simulate disconnect (stop simulator)"
stop_simulator
sleep 1

failed_after_down=0
for i in $(seq 1 8); do
  code=$(send_print "recovery_down_${i}")
  if [[ "$code" != "200" ]]; then
    failed_after_down=1
    echo "Observed failure after disconnect at attempt ${i} (status=${code})."
    break
  fi
  sleep 1
done

if [[ "$failed_after_down" -ne 1 ]]; then
  echo "FAIL: Did not observe print failure after simulator shutdown."
  exit 1
fi

after_down_metrics=$(get_tcp_metrics)
if [[ "$after_down_metrics" == "NA" ]]; then
  echo "FAIL: Could not read post-disconnect pool metrics."
  exit 1
fi
IFS=',' read -r down_reconnect down_fail down_consecutive down_jobs down_connected <<<"$after_down_metrics"
echo "After disconnect: reconnect=${down_reconnect}, failures=${down_fail}, consecutive=${down_consecutive}, jobs=${down_jobs}"

if (( down_fail <= before_fail )); then
  echo "FAIL: transportFailureCount did not increase after disconnect."
  exit 1
fi
echo "PASS: transportFailureCount increased."

echo "===> Recover link (restart simulator)"
start_simulator

recovered=0
for i in $(seq 1 20); do
  code=$(send_print "recovery_up_${i}")
  if [[ "$code" == "200" ]]; then
    recovered=1
    echo "Recovered with successful print at attempt ${i}."
    break
  fi
  sleep 1
done

if [[ "$recovered" -ne 1 ]]; then
  echo "FAIL: Did not recover to successful print after simulator restart."
  exit 1
fi

after_recovery_metrics=$(get_tcp_metrics)
if [[ "$after_recovery_metrics" == "NA" ]]; then
  echo "FAIL: Could not read post-recovery pool metrics."
  exit 1
fi
IFS=',' read -r up_reconnect up_fail up_consecutive up_jobs up_connected <<<"$after_recovery_metrics"
echo "After recovery: reconnect=${up_reconnect}, failures=${up_fail}, consecutive=${up_consecutive}, jobs=${up_jobs}"

if (( up_reconnect <= before_reconnect )); then
  echo "FAIL: reconnectCount did not increase after recovery."
  exit 1
fi

if (( up_jobs <= before_jobs )); then
  echo "FAIL: totalJobs did not increase after recovery."
  exit 1
fi

echo "PASS: reconnectCount and totalJobs increased after recovery."
echo "===> Network recovery check completed successfully."
