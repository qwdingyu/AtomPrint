#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="${SCRIPT_DIR}"
cd "${ROOT_DIR}"
LOCK_DIR="${ROOT_DIR}/.publish_lock"

# =============================================================================
# publish_all.sh
#
# 目标:
#   为企业版 WebAgent 生成多平台可分发产物。
#
# 维护约束(请勿随意删除):
# 1) 必须兼容 macOS 默认 bash 3.2（因此禁用 mapfile / 关联数组等新特性）。
# 2) 默认行为必须“零参数可用”。
# 3) 脚本失败要尽早退出，避免输出半成品（由 `set -euo pipefail` 保证）。
# 4) 只清理可安全删除文件（默认删除 .pdb，不删除 appsettings 等运行文件）。
# 5) 参数风格需要与 publish_simpleagent.sh 保持一致，降低运维学习成本。
#
# 修改脚本后最低验证:
#   bash -n publish_all.sh
#   ./publish_all.sh --runtime osx-x64
# =============================================================================

# AtomPrint WebAgent 多平台发布脚本
# 默认发布: win-x64, linux-x64, osx-x64, osx-arm64
#
# 常用示例:
#   ./publish_all.sh
#   ./publish_all.sh --host-only
#   ./publish_all.sh --runtime osx-x64 --runtime osx-arm64
#   CONFIGURATION=Debug ./publish_all.sh --runtime linux-x64
#
# 设计目标:
# 1) 统一多平台发布入口（避免维护多份分散脚本）
# 2) 默认行为“开箱即用”，高级行为通过参数/环境变量开启
# 3) 在 macOS 默认 bash(3.2) 可运行，不依赖 mapfile 等新语法
# 4) 不删除运行必需配置文件，仅可选清理符号文件

# 产物主程序名（不同 RID 下后缀由 runtime 自动决定）
APP_NAME="ZL.Print.WebAgent"
# 项目入口 csproj
PROJECT_PATH="WebAgent/ZL.Print.WebAgent.csproj"
# 发布根目录（每个 runtime 会生成一个子目录）
OUTPUT_BASE="publish/webagent"

# 发布模式（Release / Debug）
CONFIGURATION="${CONFIGURATION:-Release}"
# 是否自包含运行时（true 时用户机器无需安装 dotnet runtime）
SELF_CONTAINED="${SELF_CONTAINED:-true}"
# 是否单文件发布
PUBLISH_SINGLE_FILE="${PUBLISH_SINGLE_FILE:-true}"
# 单文件模式下是否允许原生库解压
INCLUDE_NATIVE_EXTRACT="${INCLUDE_NATIVE_EXTRACT:-true}"
# 发布前是否清空 OUTPUT_BASE
CLEAN_OUTPUT="${CLEAN_OUTPUT:-true}"
# 是否保留 .pdb（默认删除，减少分发体积）
KEEP_SYMBOLS="${KEEP_SYMBOLS:-false}"
# 是否校验产物完整性并生成 SHA256 清单
VERIFY_OUTPUT="${VERIFY_OUTPUT:-true}"
# 是否为每个 runtime 生成压缩包
PACKAGE_ARCHIVE="${PACKAGE_ARCHIVE:-true}"
# 压缩格式: auto | zip | tar.gz
ARCHIVE_FORMAT="${ARCHIVE_FORMAT:-auto}"
# dotnet 可执行文件（默认自动探测）
DOTNET_BIN="${DOTNET_BIN:-dotnet}"

# 默认发布矩阵（覆盖主流目标平台）
DEFAULT_RUNTIMES=("win-x64" "linux-x64" "osx-x64" "osx-arm64")
# 用户通过 --runtime 传入的目标列表
RUNTIMES=()
# 是否仅发布当前主机架构
HOST_ONLY="false"

# CLI 帮助文档。保持简洁且包含最关键示例。
# 维护建议:
# - 新增参数时，必须同步更新 usage() + parse_args() + 根目录说明文档。
usage() {
    cat <<'EOF'
Usage:
  ./publish_all.sh [options]

Options:
  --runtime <rid>      Add a target runtime (repeatable), e.g. osx-x64
  --host-only          Publish only current host runtime
  --no-clean           Do not clean output directory before publish
  --no-pack            Skip archive packaging step
  -h, --help           Show help

Env vars:
  CONFIGURATION=Release|Debug
  SELF_CONTAINED=true|false
  PUBLISH_SINGLE_FILE=true|false
  INCLUDE_NATIVE_EXTRACT=true|false
  CLEAN_OUTPUT=true|false
  KEEP_SYMBOLS=true|false
  VERIFY_OUTPUT=true|false
  PACKAGE_ARCHIVE=true|false
  ARCHIVE_FORMAT=auto|zip|tar.gz
  DOTNET_BIN=/custom/path/to/dotnet
EOF
}

fail() {
    echo "FAIL: $*"
    exit 1
}

require_file() {
    [[ -f "$1" ]] || fail "required file not found: $1"
}

assert_safe_output_base() {
    [[ -n "${OUTPUT_BASE}" ]] || fail "OUTPUT_BASE must not be empty"
    [[ "${OUTPUT_BASE}" != "/" ]] || fail "refuse to use / as OUTPUT_BASE"
    [[ "${OUTPUT_BASE}" != "." ]] || fail "refuse to use . as OUTPUT_BASE"
}

validate_runtime() {
    local runtime="$1"
    [[ "${runtime}" =~ ^[a-z0-9]+(-[a-z0-9]+)+$ ]] || fail "invalid runtime format: ${runtime}"
}

release_lock() {
    rm -rf "${LOCK_DIR}" >/dev/null 2>&1 || true
}

acquire_lock() {
    local retry
    for retry in $(seq 1 30); do
        if mkdir "${LOCK_DIR}" 2>/dev/null; then
            echo "$$" > "${LOCK_DIR}/pid"
            trap release_lock EXIT
            return
        fi

        local running_pid=""
        if [[ -f "${LOCK_DIR}/pid" ]]; then
            running_pid="$(cat "${LOCK_DIR}/pid" 2>/dev/null || true)"
        fi

        if [[ -n "${running_pid}" ]] && kill -0 "${running_pid}" >/dev/null 2>&1; then
            fail "another publish process is running (pid=${running_pid})."
        fi

        # 锁目录存在但没有有效 PID：可能是僵尸锁或正在初始化，先短暂等待再尝试回收。
        sleep 0.1
        if [[ ! -f "${LOCK_DIR}/pid" ]]; then
            rm -rf "${LOCK_DIR}" >/dev/null 2>&1 || true
        fi
    done

    fail "unable to acquire publish lock: ${LOCK_DIR}"
}

resolve_dotnet() {
    if command -v "${DOTNET_BIN}" >/dev/null 2>&1; then
        DOTNET_BIN="$(command -v "${DOTNET_BIN}")"
        return
    fi

    local candidate
    for candidate in "/usr/local/share/dotnet/dotnet" "/opt/homebrew/bin/dotnet" "/usr/bin/dotnet"; do
        if [[ -x "${candidate}" ]]; then
            DOTNET_BIN="${candidate}"
            return
        fi
    done

    fail "dotnet not found. Set DOTNET_BIN or add dotnet to PATH."
}

# 根据当前机器 OS + CPU 架构推断 RID。
# 仅在 --host-only 时使用；若无法识别，要求用户手动指定 --runtime。
# 返回值:
# - stdout: RID 字符串
# - exit 1: 无法识别的系统或架构
detect_host_runtime() {
    local os arch
    os="$(uname -s)"
    arch="$(uname -m)"
    case "${os}" in
        Darwin)
            case "${arch}" in
                arm64) echo "osx-arm64" ;;
                x86_64) echo "osx-x64" ;;
                *) return 1 ;;
            esac
            ;;
        Linux)
            case "${arch}" in
                x86_64) echo "linux-x64" ;;
                aarch64|arm64) echo "linux-arm64" ;;
                *) return 1 ;;
            esac
            ;;
        MINGW*|MSYS*|CYGWIN*)
            echo "win-x64"
            ;;
        *)
            return 1
            ;;
    esac
}

# 去重 runtime 列表，保留输入顺序。
# 实现方式使用字符串匹配，兼容 bash 3.2。
# 示例:
# input : osx-x64 osx-arm64 osx-x64
# output: osx-x64 osx-arm64
remove_duplicate_runtimes() {
    local unique=""
    local runtime
    for runtime in "$@"; do
        if [[ -z "${runtime}" ]]; then
            continue
        fi
        case " ${unique} " in
            *" ${runtime} "*) ;;
            *) unique="${unique}${runtime} " ;;
        esac
    done
    echo "${unique}"
}

# 参数解析规则：
# --runtime 可重复传入
# --host-only 覆盖 runtime 列表
# --no-clean 禁止清理输出目录
# 注意:
# - 未知参数直接失败，防止错误参数被静默忽略。
parse_args() {
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --runtime)
                [[ $# -lt 2 ]] && { echo "Missing value for --runtime"; exit 1; }
                validate_runtime "$2"
                RUNTIMES+=("$2")
                shift 2
                ;;
            --host-only)
                HOST_ONLY="true"
                shift
                ;;
            --no-clean)
                CLEAN_OUTPUT="false"
                shift
                ;;
            --no-pack)
                PACKAGE_ARCHIVE="false"
                shift
                ;;
            -h|--help)
                usage
                exit 0
                ;;
            *)
                echo "Unknown option: $1"
                usage
                exit 1
                ;;
        esac
    done
}

resolve_archive_format() {
    if [[ "${PACKAGE_ARCHIVE}" != "true" ]]; then
        echo "none"
        return
    fi

    case "${ARCHIVE_FORMAT}" in
        zip|tar.gz)
            echo "${ARCHIVE_FORMAT}"
            return
            ;;
        auto)
            if command -v zip >/dev/null 2>&1; then
                echo "zip"
                return
            fi
            if command -v tar >/dev/null 2>&1; then
                echo "tar.gz"
                return
            fi
            ;;
    esac

    echo "none"
}

package_runtime_output() {
    local runtime="$1"
    local archive_kind="$2"
    local output_dir="${OUTPUT_BASE}/${runtime}"

    if [[ "${archive_kind}" == "none" ]]; then
        if [[ "${PACKAGE_ARCHIVE}" == "true" ]]; then
            echo "WARN: package step skipped, no zip/tar command available."
        fi
        return
    fi

    local archive_path=""
    case "${archive_kind}" in
        zip) archive_path="${OUTPUT_BASE}/${APP_NAME}-${runtime}.zip" ;;
        tar.gz) archive_path="${OUTPUT_BASE}/${APP_NAME}-${runtime}.tar.gz" ;;
        *) fail "unsupported archive format: ${archive_kind}" ;;
    esac

    rm -f "${archive_path}"
    if [[ "${archive_kind}" == "zip" ]]; then
        (
            cd "${OUTPUT_BASE}"
            zip -qr "$(basename "${archive_path}")" "$(basename "${output_dir}")"
        )
    else
        (
            cd "${OUTPUT_BASE}"
            tar -czf "$(basename "${archive_path}")" "$(basename "${output_dir}")"
        )
    fi

    echo "PACK: ${archive_path}"
}

compute_sha256() {
    local target="$1"
    if command -v shasum >/dev/null 2>&1; then
        shasum -a 256 "${target}" | awk '{print $1}'
        return 0
    fi

    if command -v sha256sum >/dev/null 2>&1; then
        sha256sum "${target}" | awk '{print $1}'
        return 0
    fi

    echo "UNAVAILABLE"
}

write_checksums() {
    local output_dir="$1"
    local extension="$2"
    local checksum_file="${output_dir}/SHA256SUMS.txt"
    : > "${checksum_file}"

    local rel
    for rel in "${APP_NAME}${extension}" "appsettings.json" "appsettings.Development.json" "wwwroot/index.html" "wwwroot/atomprint-sdk.js"; do
        local target="${output_dir}/${rel}"
        if [[ -f "${target}" ]]; then
            printf "%s  %s\n" "$(compute_sha256 "${target}")" "${rel}" >> "${checksum_file}"
        fi
    done
}

verify_runtime_output() {
    local output_dir="$1"
    local runtime="$2"
    local extension="$3"

    [[ -f "${output_dir}/${APP_NAME}${extension}" ]] || fail "missing output binary ${output_dir}/${APP_NAME}${extension}"
    [[ -f "${output_dir}/appsettings.json" ]] || fail "missing appsettings.json in ${output_dir}"
    [[ -f "${output_dir}/wwwroot/index.html" ]] || fail "missing wwwroot/index.html in ${output_dir}"
    [[ -f "${output_dir}/wwwroot/atomprint-sdk.js" ]] || fail "missing wwwroot/atomprint-sdk.js in ${output_dir}"

    if [[ "${runtime}" != win-* && ! -x "${output_dir}/${APP_NAME}${extension}" ]]; then
        chmod +x "${output_dir}/${APP_NAME}${extension}" || true
    fi
}

# 单个 runtime 的发布动作。
# 关注点：
# 1) dotnet publish 参数统一
# 2) 结果存在性校验（避免 silent failure）
# 3) 仅删除可选符号文件，不影响运行配置
# 失败策略:
# - 任一 runtime 发布失败，脚本立刻退出，防止继续生成不一致产物。
publish_runtime() {
    local runtime="$1"
    local archive_kind="$2"
    local extension=""
    local output_dir="${OUTPUT_BASE}/${runtime}"

    if [[ "${runtime}" == win-* ]]; then
        extension=".exe"
    fi

    echo "-------------------------------------------------------"
    echo "Publishing WebAgent: ${runtime}"
    echo "Output: ${output_dir}"
    echo "-------------------------------------------------------"

    mkdir -p "${output_dir}"
    "${DOTNET_BIN}" publish "${PROJECT_PATH}" \
        -c "${CONFIGURATION}" \
        -r "${runtime}" \
        --self-contained "${SELF_CONTAINED}" \
        -p:PublishSingleFile="${PUBLISH_SINGLE_FILE}" \
        -p:IncludeNativeLibrariesForSelfExtract="${INCLUDE_NATIVE_EXTRACT}" \
        -o "${output_dir}"

    if [[ "${VERIFY_OUTPUT}" == "true" ]]; then
        verify_runtime_output "${output_dir}" "${runtime}" "${extension}"
        write_checksums "${output_dir}" "${extension}"
    fi

    if [[ "${KEEP_SYMBOLS}" != "true" ]]; then
        find "${output_dir}" -maxdepth 1 -type f -name "*.pdb" -delete
    fi

    package_runtime_output "${runtime}" "${archive_kind}"
    echo "OK: ${output_dir}/${APP_NAME}${extension}"
}

# 脚本主流程：
# 1) 解析参数
# 2) 解析 runtime 目标矩阵（host-only / default / manual）
# 3) 清理输出（可选）
# 4) 循环发布
# 兼容性说明:
# - `read -r -a` 与字符串拼接方案用于兼容 bash 3.2。
main() {
    resolve_dotnet
    require_file "${PROJECT_PATH}"
    assert_safe_output_base
    parse_args "$@"
    acquire_lock

    if [[ "${HOST_ONLY}" == "true" ]]; then
        local host_runtime
        if ! host_runtime="$(detect_host_runtime)"; then
            echo "Unable to detect host runtime. Use --runtime manually."
            exit 1
        fi
        RUNTIMES=("${host_runtime}")
    fi

    if [[ ${#RUNTIMES[@]} -eq 0 ]]; then
        RUNTIMES=("${DEFAULT_RUNTIMES[@]}")
    fi

    read -r -a RUNTIMES <<< "$(remove_duplicate_runtimes "${RUNTIMES[@]}")"
    local runtime
    for runtime in "${RUNTIMES[@]}"; do
        validate_runtime "${runtime}"
    done
    local archive_kind
    archive_kind="$(resolve_archive_format)"

    if [[ "${CLEAN_OUTPUT}" == "true" ]]; then
        rm -rf "${OUTPUT_BASE}"
    fi
    mkdir -p "${OUTPUT_BASE}"

    echo "Project      : ${PROJECT_PATH}"
    echo "Dotnet       : ${DOTNET_BIN}"
    echo "Configuration: ${CONFIGURATION}"
    echo "Runtimes     : ${RUNTIMES[*]}"
    echo "Output base  : ${OUTPUT_BASE}"
    echo "Package      : ${PACKAGE_ARCHIVE} (${archive_kind})"

    for runtime in "${RUNTIMES[@]}"; do
        publish_runtime "${runtime}" "${archive_kind}"
    done

    echo "-------------------------------------------------------"
    echo "Done. WebAgent packages are under: ${OUTPUT_BASE}"
    echo "-------------------------------------------------------"
}

main "$@"
