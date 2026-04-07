#!/usr/bin/env bash
set -euo pipefail

PORT="${1:-8088}"
ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT_DIR"

if command -v python3 >/dev/null 2>&1; then
  echo "SDK Demo serving on http://127.0.0.1:${PORT}"
  exec python3 -m http.server "$PORT"
  exit 0
fi

echo "python3 not found. Please install python3 or use another static file server." >&2
exit 1
