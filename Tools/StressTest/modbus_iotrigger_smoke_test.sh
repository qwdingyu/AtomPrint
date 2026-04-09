#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_URL="${ATOMPRINT_MODBUS_SMOKE_WEB_URL:-http://127.0.0.1:5110}"
WEB_PORT="${WEB_URL##*:}"
SIM_PORT="${ATOMPRINT_MODBUS_SMOKE_SIM_PORT:-19131}"
IO_PORT="${ATOMPRINT_MODBUS_SMOKE_IO_PORT:-15021}"
API_KEY="${ATOMPRINT_MODBUS_SMOKE_API_KEY:-dev_local_api_key_change_it}"
DB_PATH="${ATOMPRINT_MODBUS_SMOKE_DB_PATH:-/tmp/atomprint_modbus_iotrigger_smoke.db}"
WEB_LOG="/tmp/atomprint_modbus_iotrigger_web.log"
SIM_LOG="/tmp/atomprint_modbus_iotrigger_sim.log"
IO_LOG="/tmp/atomprint_modbus_iotrigger_io.log"
WEB_PID=""
SIM_PID=""
IO_PID=""

cleanup() {
  if [[ -n "$WEB_PID" ]]; then
    kill "$WEB_PID" >/dev/null 2>&1 || true
    wait "$WEB_PID" >/dev/null 2>&1 || true
  fi
  if [[ -n "$SIM_PID" ]]; then
    kill "$SIM_PID" >/dev/null 2>&1 || true
    wait "$SIM_PID" >/dev/null 2>&1 || true
  fi
  if [[ -n "$IO_PID" ]]; then
    kill "$IO_PID" >/dev/null 2>&1 || true
    wait "$IO_PID" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

wait_http_ready() {
  local retries="${1:-80}"
  for _ in $(seq 1 "$retries"); do
    local code
    code=$(curl -s -o /tmp/modbus_smoke_ready.json -w "%{http_code}" "${WEB_URL}/api/auth/me" || true)
    if [[ "$code" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  return 1
}

api_json() {
  local method="$1"
  local path="$2"
  local body_file="${3:-}"
  if [[ -n "$body_file" ]]; then
    curl -sS -X "$method" "${WEB_URL}${path}" \
      -H "Content-Type: application/json" \
      -H "X-Atom-ApiKey: ${API_KEY}" \
      --data-binary @"$body_file"
  else
    curl -sS -X "$method" "${WEB_URL}${path}" \
      -H "X-Atom-ApiKey: ${API_KEY}"
  fi
}

echo "[1/9] Start printer simulator..."
cd "$ROOT_DIR"
rm -f "$DB_PATH"
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "$SIM_PORT" >"$SIM_LOG" 2>&1 &
SIM_PID=$!

echo "[2/9] Start fake remote IO server..."
node >"$IO_LOG" 2>&1 <<'NODE' &
const net = require('net');
const port = Number(process.env.IO_PORT || 15021);
let readCount = 0;
const server = net.createServer(socket => {
  socket.on('data', buf => {
    if (!buf || buf.length < 12) return;
    const tx0 = buf[0], tx1 = buf[1], unit = buf[6], fn = buf[7];
    if (fn === 0x01 || fn === 0x02) {
      readCount += 1;
      const value = readCount >= 2 ? 1 : 0;
      const resp = Buffer.from([tx0, tx1, 0x00, 0x00, 0x00, 0x04, unit, fn, 0x01, value]);
      socket.write(resp);
    }
  });
});
server.listen(port, '127.0.0.1');
process.on('SIGTERM', () => server.close(() => process.exit(0)));
NODE
IO_PID=$!

echo "[3/9] Start WebAgent..."
IO_PORT="$IO_PORT" \
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="$WEB_URL" \
ConnectionStrings__DefaultConnection="Data Source=${DB_PATH}" \
dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-launch-profile >"$WEB_LOG" 2>&1 &
WEB_PID=$!

if ! wait_http_ready 80; then
  echo "FAIL: WebAgent startup timeout."
  tail -n 120 "$WEB_LOG" || true
  exit 1
fi
echo "[OK] WebAgent is ready."

echo "[4/9] Point default warehouse printer to simulator..."
cat > /tmp/modbus_smoke_printer.json <<JSON
{
  "name": "仓库-1号网络打印机",
  "address": "127.0.0.1:${SIM_PORT}",
  "type": "tcp",
  "groupName": "Main_Warehouse",
  "priority": 10,
  "protocol": "ZPL"
}
JSON
printer_resp=$(api_json POST /api/config/printers /tmp/modbus_smoke_printer.json)
echo "$printer_resp" | rg -q '"success":true' || { echo "FAIL: printer save failed"; echo "$printer_resp"; exit 1; }

echo "[5/9] Configure Modbus mapping for default template..."
cat > /tmp/modbus_smoke_mapping.json <<'JSON'
{
  "templateName": "成品合格证 (生产线)",
  "variableName": "MaterialName",
  "registerAddress": 40001,
  "length": 8,
  "isEnabled": true,
  "dataType": "ASCII"
}
JSON
mapping_resp=$(api_json POST /api/modbusconfig/mappings /tmp/modbus_smoke_mapping.json)
echo "$mapping_resp" | rg -q '"success":true' || { echo "FAIL: modbus mapping save failed"; echo "$mapping_resp"; exit 1; }

echo "[6/9] Trigger Modbus bridge end-to-end..."
node <<'NODE'
const net = require('net');
const portCandidates = [5020, 502];
function buildWriteSingle(regAddr, value) {
  return Buffer.from([0x12,0x34,0x00,0x00,0x00,0x06,0x01,0x06,(regAddr>>8)&0xff,regAddr&0xff,(value>>8)&0xff,value&0xff]);
}
function buildWriteMultiple(regAddr, regs) {
  const count = regs.length;
  const bytes = [];
  regs.forEach(v => { bytes.push((v>>8)&0xff, v&0xff); });
  return Buffer.from([0x22,0x22,0x00,0x00,0x00,7+bytes.length,0x01,0x10,(regAddr>>8)&0xff,regAddr&0xff,0x00,count,bytes.length,...bytes]);
}
async function connectPort(port) {
  return await new Promise((resolve, reject) => {
    const socket = net.createConnection({ host: '127.0.0.1', port }, () => resolve(socket));
    socket.once('error', reject);
  });
}
(async () => {
  let socket = null;
  for (const p of portCandidates) {
    try { socket = await connectPort(p); break; } catch {}
  }
  if (!socket) throw new Error('modbus bridge port not reachable');
  const payload = 'SMOKE-A'.padEnd(16, ' ');
  const regs = [];
  for (let i = 0; i < payload.length; i += 2) {
    regs.push((payload.charCodeAt(i) << 8) | payload.charCodeAt(i + 1));
  }
  socket.write(buildWriteMultiple(0, regs));
  await new Promise(r => setTimeout(r, 80));
  socket.write(buildWriteSingle(92, 0)); // 40093 template index => 0
  await new Promise(r => setTimeout(r, 80));
  socket.write(buildWriteSingle(90, 1)); // 40091 trigger => 1
  await new Promise(r => setTimeout(r, 300));
  socket.end();
})().catch(err => { console.error(err.message); process.exit(1); });
NODE

sleep 2
logs_resp=$(api_json GET "/api/monitoring/logs?page=1&pageSize=20&template=%E6%88%90%E5%93%81%E5%90%88%E6%A0%BC%E8%AF%81%20(%E7%94%9F%E4%BA%A7%E7%BA%BF)&status=Success")
echo "$logs_resp" | rg -q '"success":true' || { echo "FAIL: monitoring logs fetch failed"; echo "$logs_resp"; exit 1; }
echo "$logs_resp" | rg -q 'SMOKE-A|Delivered to|Success' || { echo "FAIL: modbus bridge did not produce success evidence"; echo "$logs_resp"; exit 1; }

echo "[7/9] Configure IoTrigger..."
cat > /tmp/modbus_smoke_iotrigger.json <<JSON
{
  "name": "smoke-io-trigger",
  "isEnabled": true,
  "remoteIp": "127.0.0.1",
  "remotePort": ${IO_PORT},
  "slaveId": 1,
  "ioType": "DI",
  "address": 0,
  "triggerValue": 1,
  "templateName": "成品合格证 (生产线)",
  "targetPrinterId": "p-net-01"
}
JSON
io_resp=$(api_json POST /api/iotrigger /tmp/modbus_smoke_iotrigger.json)
echo "$io_resp" | rg -q '"success":true' || { echo "FAIL: io trigger save failed"; echo "$io_resp"; exit 1; }

echo "[8/9] Wait for IoTrigger poll and fire..."
success=0
for _ in $(seq 1 30); do
  trig_resp=$(api_json GET /api/iotrigger)
  if echo "$trig_resp" | rg -q '"success":true'; then
    if echo "$trig_resp" | rg -q 'Triggered -> Success'; then
      success=1
      break
    fi
  fi
  sleep 1
done

if [[ "$success" -ne 1 ]]; then
  echo "FAIL: IoTrigger did not reach success state."
  echo "$trig_resp"
  exit 1
fi

echo "[9/9] Verify logs contain triggered smart print..."
trigger_logs=$(api_json GET "/api/monitoring/logs?page=1&pageSize=20&template=%E6%88%90%E5%93%81%E5%90%88%E6%A0%BC%E8%AF%81%20(%E7%94%9F%E4%BA%A7%E7%BA%BF)&status=Success")
echo "$trigger_logs" | rg -q '"success":true' || { echo "FAIL: triggered logs fetch failed"; echo "$trigger_logs"; exit 1; }
echo "$trigger_logs" | rg -q 'Success' || { echo "FAIL: triggered success log missing"; echo "$trigger_logs"; exit 1; }

echo "[PASS] Modbus / IoTrigger smoke test passed."
echo "WebAgent log: $WEB_LOG"
echo "Printer simulator log: $SIM_LOG"
echo "IO simulator log: $IO_LOG"
