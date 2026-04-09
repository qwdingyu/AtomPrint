#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_URL="${ATOMPRINT_CLOUDBRIDGE_SMOKE_WEB_URL:-http://127.0.0.1:5114}"
BRIDGE_PORT="${ATOMPRINT_CLOUDBRIDGE_SMOKE_BRIDGE_PORT:-18082}"
SIM_PORT="${ATOMPRINT_CLOUDBRIDGE_SMOKE_SIM_PORT:-19151}"
API_KEY="${ATOMPRINT_CLOUDBRIDGE_SMOKE_API_KEY:-dev_local_api_key_change_it}"
DB_PATH="${ATOMPRINT_CLOUDBRIDGE_SMOKE_DB_PATH:-/tmp/atomprint_cloudbridge_smoke.db}"
WEB_LOG="/tmp/atomprint_cloudbridge_smoke_web.log"
BRIDGE_LOG="/tmp/atomprint_cloudbridge_smoke_bridge.log"
SIM_LOG="/tmp/atomprint_cloudbridge_smoke_sim.log"
WEB_PID=""
BRIDGE_PID=""
SIM_PID=""

cleanup() {
  if [[ -n "$WEB_PID" ]]; then
    kill "$WEB_PID" >/dev/null 2>&1 || true
    wait "$WEB_PID" >/dev/null 2>&1 || true
  fi
  if [[ -n "$BRIDGE_PID" ]]; then
    kill "$BRIDGE_PID" >/dev/null 2>&1 || true
    wait "$BRIDGE_PID" >/dev/null 2>&1 || true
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
    code=$(curl -s -o /tmp/cloudbridge_ready.json -w "%{http_code}" "$url" || true)
    if [[ "$code" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  return 1
}

echo "[1/6] Start printer simulator..."
cd "$ROOT_DIR"
rm -f "$DB_PATH" /tmp/cloudbridge_ack.json
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "$SIM_PORT" >"$SIM_LOG" 2>&1 &
SIM_PID=$!

echo "[2/6] Start fake cloud bridge server..."
SIM_PORT="$SIM_PORT" BRIDGE_PORT="$BRIDGE_PORT" node >"$BRIDGE_LOG" 2>&1 <<'NODE' &
const http = require('http');
const fs = require('fs');
const simPort = Number(process.env.SIM_PORT || 19151);
const port = Number(process.env.BRIDGE_PORT || 18082);
let claimed = false;
const job = {
  jobs: [
    {
      taskId: 'cloudbridge_smoke_job_1',
      jobType: 'text',
      address: `127.0.0.1:${simPort}`,
      type: 'tcp',
      protocol: 'ZPL',
      payloadJson: JSON.stringify({
        taskId: 'cloudbridge_smoke_job_1',
        address: `127.0.0.1:${simPort}`,
        type: 'tcp',
        protocol: 'ZPL',
        content: '^XA^FO40,40^A0N,30,30^FDCLOUDBRIDGE_SMOKE^FS^XZ'
      })
    }
  ]
};
const server = http.createServer((req, res) => {
  if (req.method === 'GET' && req.url.startsWith('/api/cloudbridge/jobs/claim')) {
    const body = claimed ? { jobs: [] } : job;
    claimed = true;
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(body));
    return;
  }
  if (req.method === 'POST' && req.url === '/api/cloudbridge/jobs/ack') {
    let data = '';
    req.on('data', chunk => data += chunk);
    req.on('end', () => {
      fs.writeFileSync('/tmp/cloudbridge_ack.json', data);
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ ok: true }));
    });
    return;
  }
  res.writeHead(404);
  res.end();
});
server.listen(port, '127.0.0.1');
process.on('SIGTERM', () => server.close(() => process.exit(0)));
NODE
BRIDGE_PID=$!

echo "[3/6] Start WebAgent with cloud bridge enabled..."
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="$WEB_URL" \
ConnectionStrings__DefaultConnection="Data Source=${DB_PATH}" \
CloudBridge__Enabled=true \
CloudBridge__ServerUrl="http://127.0.0.1:${BRIDGE_PORT}" \
CloudBridge__AgentId="cloudbridge-smoke-agent" \
CloudBridge__PollIntervalMs=1000 \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"$WEB_LOG" 2>&1 &
WEB_PID=$!

if ! wait_http_ready "${WEB_URL}/api/auth/me"; then
  echo "FAIL: WebAgent startup timeout."
  tail -n 120 "$WEB_LOG" || true
  exit 1
fi
echo "[OK] WebAgent is ready."

echo "[4/6] Wait for remote job acceptance..."
success=0
for _ in $(seq 1 30); do
  if [[ -f /tmp/cloudbridge_ack.json ]] && rg -q 'cloudbridge_smoke_job_1' /tmp/cloudbridge_ack.json; then
    job_resp=$(curl -sS "${WEB_URL}/api/print/jobs/cloudbridge_smoke_job_1" -H "X-Atom-ApiKey: ${API_KEY}")
    if echo "$job_resp" | rg -q '"status":"Success"|"Status":"Success"'; then
      success=1
      break
    fi
  fi
  sleep 1
done

if [[ "$success" -ne 1 ]]; then
  echo "FAIL: cloud bridge job did not complete successfully."
  [[ -f /tmp/cloudbridge_ack.json ]] && cat /tmp/cloudbridge_ack.json || true
  curl -sS "${WEB_URL}/api/maintenance/cloudbridge/status" -H "X-Atom-ApiKey: ${API_KEY}" || true
  exit 1
fi

echo "[5/6] Verify cloud bridge state..."
state_resp=$(curl -sS "${WEB_URL}/api/maintenance/cloudbridge/status" -H "X-Atom-ApiKey: ${API_KEY}")
echo "$state_resp" | rg -q 'cloudbridge-smoke-agent' || { echo "FAIL: cloud bridge state missing agent"; echo "$state_resp"; exit 1; }
echo "$state_resp" | rg -q '"acceptedJobs":1|"AcceptedJobs":1' || { echo "FAIL: acceptedJobs not updated"; echo "$state_resp"; exit 1; }

echo "[6/6] CloudBridge smoke passed."
echo "WebAgent log: ${WEB_LOG}"
echo "Bridge log: ${BRIDGE_LOG}"
echo "Simulator log: ${SIM_LOG}"
