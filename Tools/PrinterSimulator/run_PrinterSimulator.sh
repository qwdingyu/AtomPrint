#!/usr/bin/env bash
set -euo pipefail

PORT="${1:-9100}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "${SCRIPT_DIR}/../.." && pwd)"

cd "${ROOT_DIR}"
echo "[PrinterSimulator] Starting on port ${PORT} ..."
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- "${PORT}"
