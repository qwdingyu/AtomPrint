#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT_DIR"

dotnet run --project Tools/Demo/ZL.Print.Demo.csproj -- \
  --mode=multi \
  --a1=127.0.0.1:9100 --t1=tcp --p1=ZPL \
  --a2=127.0.0.1:9101 --t2=tcp --p2=TSPL \
  --count=80 --concurrency=12
