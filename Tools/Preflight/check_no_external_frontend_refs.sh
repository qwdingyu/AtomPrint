#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "${ROOT_DIR}"

INCLUDE_PORTABLE="false"

if ! command -v rg >/dev/null 2>&1; then
  echo "FAIL: rg (ripgrep) not found. Please install ripgrep first."
  exit 1
fi

usage() {
  cat <<'EOF'
Usage:
  bash Tools/Preflight/check_no_external_frontend_refs.sh [--include-portable]

Options:
  --include-portable   Also check generated portable HTML outputs if they exist.
  -h, --help           Show help.
EOF
}

for arg in "$@"; do
  case "$arg" in
    --include-portable)
      INCLUDE_PORTABLE="true"
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown argument: ${arg}"
      usage
      exit 1
      ;;
  esac
done

SOURCE_DIRS=(
  "SimpleAgent/wwwroot"
  "WebAgent/wwwroot"
  "AtomEditor"
)

check_external_markup_in_dirs() {
  local failed="false"

  if rg -n '<(script|link)\b[^>]*(src|href)\s*=\s*["'"'"'](https?:)?//' "${SOURCE_DIRS[@]}" -g "*.html"; then
    echo "FAIL: external script/link refs found in frontend HTML sources."
    failed="true"
  fi

  if rg -n '@import\s+url\(\s*["'"'"']?(https?:)?//' "${SOURCE_DIRS[@]}" -g "*.html" -g "*.css"; then
    echo "FAIL: external CSS @import refs found in frontend sources."
    failed="true"
  fi

  if [[ "${failed}" == "true" ]]; then
    return 1
  fi
}

check_external_markup_in_files() {
  local files=("$@")
  local failed="false"

  if rg -n '<(script|link)\b[^>]*(src|href)\s*=\s*["'"'"'](https?:)?//' "${files[@]}"; then
    echo "FAIL: external script/link refs found in portable outputs."
    failed="true"
  fi

  if rg -n '@import\s+url\(\s*["'"'"']?(https?:)?//' "${files[@]}"; then
    echo "FAIL: external CSS @import refs found in portable outputs."
    failed="true"
  fi

  if [[ "${failed}" == "true" ]]; then
    return 1
  fi
}

echo "===> Checking frontend source files for external network refs"
check_external_markup_in_dirs

if [[ "${INCLUDE_PORTABLE}" == "true" ]]; then
  PORTABLE_FILES=()
  CANDIDATES=(
    "SimpleAgent/wwwroot/portable/index.portable.html"
    "SimpleAgent/wwwroot/portable/quick.portable.html"
    "publish/frontend/simpleagent-portable/index.portable.html"
    "publish/frontend/simpleagent-portable/quick.portable.html"
    "AtomPrint_Portable.html"
  )

  for candidate in "${CANDIDATES[@]}"; do
    if [[ -f "${candidate}" ]]; then
      PORTABLE_FILES+=("${candidate}")
    fi
  done

  if [[ "${#PORTABLE_FILES[@]}" -gt 0 ]]; then
    echo "===> Checking generated portable outputs for external network refs"
    check_external_markup_in_files "${PORTABLE_FILES[@]}"
  else
    echo "INFO: portable outputs not found; skip portable check."
  fi
fi

echo "PASS: no external network refs in checked frontend files."
