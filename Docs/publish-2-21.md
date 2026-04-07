你好！作为一名具备运维与实施背景的编程顾问，我非常认真地审视了你提供的这两个脚本。

## 采纳执行结果（2026-02-21）

以下建议已在当前项目中落地：

1. `dotnet` 自动探测与可配置：新增 `DOTNET_BIN`，支持 PATH 缺失场景。
2. 发布完整性校验：保留并增强关键文件校验与 `SHA256SUMS.txt`。
3. 并发发布防护：新增 `.publish_lock`，避免并发发布导致文件占用冲突。
4. 交付打包能力：新增压缩包输出（`zip` / `tar.gz`，支持 `--no-pack`）。
5. 预检链路内网适配：SimpleAgent 预检默认使用本地 PDF 样本，不依赖外网下载。

未在本轮落地的项：

1. 公共发布库拆分（`common_publish_lib.sh`）暂未采用。当前优先保持脚本“单文件可读、可复制、可独立运行”的易用性，后续如发布矩阵继续扩展再统一重构。

**总体评价：**
这两个脚本编写得相当**专业且稳健**。

1.  **安全性高**：使用了 `set -euo pipefail`，这是编写 Bash 脚本的最佳实践，能防止错误的级联传播。
2.  **兼容性好**：刻意避开了 Bash 4.0+ 的特性（如关联数组），完美兼容 macOS 默认的旧版 Bash，这对跨平台开发团队非常重要。
3.  **逻辑闭环**：包含了环境检查、参数解析、清理、发布、校验、生成指纹（Checksum）的全流程。

但是，作为一个“标准发布脚本”，它们存在**严重的维护性问题**（代码重复）以及一些**实施交付层面的缺失**（如版本号管理、压缩打包）。

以下是我的详细分析报告和优化方案。

---

### 第一部分：代码审查与深度分析

#### 1. 存在的最大问题：代码重复 (Don't Repeat Yourself)

`publish_simpleagent.sh` 和 `publish_all.sh` 之间有 **90% 的代码是完全重复的**。

- **风险**：如果你想修改发布逻辑（例如：增加 `--no-self-contained` 选项，或者修改 `dotnet publish` 的参数），你必须同时修改两个文件。一旦漏改一个，会导致发布产物不一致，这在生产环境中是致命的。
- **建议**：必须提取公共逻辑。

#### 2. 实施交付层面的缺失

作为实施顾问，我注意到脚本目前的产物是**文件夹**。

- **问题**：在分发给客户或上传到制品库（如 Nexus/Artifactory）时，我们通常需要压缩包（`.zip` 或 `.tar.gz`）。直接拷贝文件夹容易丢失文件权限（尤其是 Linux 下的可执行权限），且传输不便。
- **问题**：产物路径中**没有版本号**。`publish/simpleagent/win-x64` 这种路径会覆盖旧版本，无法回溯。
- **建议**：发布后自动打包，并带上版本号（可从 Git Tag 或 csproj 读取）。

#### 3. 硬编码的校验列表

- **代码**：`verify_runtime_output` 和 `write_checksums` 中硬编码了文件名（如 `atomprint-sdk.js`）。
- **风险**：如果开发人员重构了前端代码，改了文件名，发布脚本就会报错，或者漏掉指纹校验。
- **建议**：将关键文件列表作为配置数组传入，或者改为校验“只要存在 .exe/.dll 和 appsettings.json 即可”。

#### 4. 细节优化点

- **`detect_host_runtime`**：目前只支持 macOS/Linux/Mingw。如果开发者在 Windows 的 PowerShell 或 CMD 中通过 Git Bash 运行，可能会遇到路径分隔符问题（虽然 Bash 脚本通常能处理）。
- **PDB 清理**：你使用了 `find ... -delete`，这很好。但有时候为了排查线上崩溃，我们可能需要将 PDB 单独打包存放（Symbols Package），而不是直接删除。

---

### 第二部分：标准化重构方案

为了将其做成一个标准的发布体系，我建议采用 **"公共库 + 配置文件"** 的模式。

#### 1. 目录结构建议

```text
repo_root/
├── scripts/
│   ├── common_publish_lib.sh   # 核心发布逻辑库（被 source 引用）
│   ├── publish_simpleagent.sh  # SimpleAgent 入口（配置 + 调用核心）
│   └── publish_webagent.sh     # WebAgent 入口
```

#### 2. 核心公共库 (`scripts/common_publish_lib.sh`)

这个文件包含了所有复杂的逻辑。

```bash
#!/usr/bin/env bash
# scripts/common_publish_lib.sh

# -----------------------------------------------------------------------------
# 公共发布逻辑库
# -----------------------------------------------------------------------------

# 核心函数：初始化与参数解析
lib_init() {
    set -euo pipefail

    # 默认值设置
    CONFIGURATION="${CONFIGURATION:-Release}"
    SELF_CONTAINED="${SELF_CONTAINED:-true}"
    PUBLISH_SINGLE_FILE="${PUBLISH_SINGLE_FILE:-true}"
    INCLUDE_NATIVE_EXTRACT="${INCLUDE_NATIVE_EXTRACT:-true}"
    CLEAN_OUTPUT="${CLEAN_OUTPUT:-true}"
    KEEP_SYMBOLS="${KEEP_SYMBOLS:-false}"
    VERIFY_OUTPUT="${VERIFY_OUTPUT:-true}"
    PACK_ARCHIVE="${PACK_ARCHIVE:-true}" # 新增：是否打包

    RUNTIMES=()
    HOST_ONLY="false"

    # 简单的日志函数
    log_info() { echo -e "\033[32m[INFO]\033[0m $*"; }
    log_warn() { echo -e "\033[33m[WARN]\033[0m $*"; }
    log_err()  { echo -e "\033[31m[ERR ]\033[0m $*" >&2; }
}

lib_usage() {
    cat <<EOF
Usage:
  $(basename "$0") [options]

Options:
  --runtime <rid>      Add target runtime (e.g., osx-x64)
  --host-only          Publish only current host runtime
  --no-clean           Keep output directory
  --no-pack            Skip creating .zip/.tar.gz archives
  -h, --help           Show help
EOF
}

lib_parse_args() {
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --runtime)
                [[ $# -lt 2 ]] && { log_err "Missing value for --runtime"; exit 1; }
                RUNTIMES+=("$2")
                shift 2
                ;;
            --host-only) HOST_ONLY="true"; shift ;;
            --no-clean)  CLEAN_OUTPUT="false"; shift ;;
            --no-pack)   PACK_ARCHIVE="false"; shift ;;
            --no-preflight)
                # 仅用于设置环境变量，具体逻辑由调用方处理
                export RUN_PREFLIGHT="false"
                shift
                ;;
            -h|--help)   lib_usage; exit 0 ;;
            *)           log_err "Unknown option: $1"; lib_usage; exit 1 ;;
        esac
    done
}

lib_detect_host_runtime() {
    local os arch
    os="$(uname -s)"
    arch="$(uname -m)"
    case "${os}" in
        Darwin)
            [[ "$arch" == "arm64" ]] && echo "osx-arm64" || echo "osx-x64" ;;
        Linux)
            [[ "$arch" == "x86_64" ]] && echo "linux-x64" || echo "linux-arm64" ;;
        MINGW*|MSYS*|CYGWIN*) echo "win-x64" ;;
        *) return 1 ;;
    esac
}

lib_compute_sha256() {
    if command -v shasum >/dev/null 2>&1; then shasum -a 256 "$1" | awk '{print $1}';
    elif command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | awk '{print $1}';
    else echo "UNAVAILABLE"; fi
}

lib_publish_single_runtime() {
    local runtime="$1"
    local output_dir="$2"
    local extension=""
    [[ "${runtime}" == win-* ]] && extension=".exe"

    log_info "Publishing to: ${runtime}..."

    mkdir -p "${output_dir}"

    # 捕获 dotnet 输出，失败时才显示，保持界面整洁（可选）
    dotnet publish "${PROJECT_PATH}" \
        -c "${CONFIGURATION}" \
        -r "${runtime}" \
        --self-contained "${SELF_CONTAINED}" \
        -p:PublishSingleFile="${PUBLISH_SINGLE_FILE}" \
        -p:IncludeNativeLibrariesForSelfExtract="${INCLUDE_NATIVE_EXTRACT}" \
        -o "${output_dir}" >/dev/null

    # 1. 清理 PDB
    if [[ "${KEEP_SYMBOLS}" != "true" ]]; then
        find "${output_dir}" -maxdepth 1 -type f -name "*.pdb" -delete
    fi

    # 2. 校验关键文件
    if [[ "${VERIFY_OUTPUT}" == "true" ]]; then
        # 基础校验：主程序和配置文件
        [[ -f "${output_dir}/${APP_NAME}${extension}" ]] || { log_err "Missing binary"; exit 1; }
        [[ -f "${output_dir}/appsettings.json" ]] || { log_err "Missing appsettings.json"; exit 1; }

        # 3. 生成 Checksum (自动扫描目录下所有文件，不再硬编码)
        log_info "Generating SHA256 checksums..."
        (
            cd "${output_dir}"
            find . -type f ! -name "SHA256SUMS.txt" -print0 | xargs -0 -I {} bash -c '
                filepath="{}"
                # 去掉开头的 ./
                relpath="${filepath:2}"
                hash=$(shasum -a 256 "$filepath" 2>/dev/null | awk "{print \$1}" || sha256sum "$filepath" | awk "{print \$1}")
                echo "$hash  $relpath"
            ' > SHA256SUMS.txt
        )
    fi

    # 4. 打包 (标准交付动作)
    if [[ "${PACK_ARCHIVE}" == "true" ]]; then
        local archive_name="${APP_NAME}-${runtime}.zip"
        log_info "Archiving -> ${OUTPUT_BASE}/${archive_name}"
        # 使用 pushd/popd 避免路径层级问题
        pushd "${output_dir}/.." >/dev/null
        # 跨平台 zip，如果没有 zip 命令需报错或 fallback
        if command -v zip >/dev/null; then
            zip -r -q "../${archive_name}" "$(basename "${output_dir}")"
        else
            log_warn "zip command not found, skipping archive."
        fi
        popd >/dev/null
    fi
}

# 核心执行流程
lib_main() {
    lib_init
    lib_parse_args "$@"

    # 1. 检查必要命令
    command -v dotnet >/dev/null || { log_err "dotnet not found"; exit 1; }
    [[ -f "${PROJECT_PATH}" ]] || { log_err "Project not found: ${PROJECT_PATH}"; exit 1; }

    # 2. 钩子：执行 Preflight (如果定义了函数)
    if [[ "$(type -t run_custom_preflight)" == "function" ]]; then
        run_custom_preflight
    fi

    # 3. 确定 Runtime 列表
    if [[ "${HOST_ONLY}" == "true" ]]; then
        local host_rt
        host_rt=$(lib_detect_host_runtime) || { log_err "Cannot detect host runtime"; exit 1; }
        RUNTIMES=("$host_rt")
    elif [[ ${#RUNTIMES[@]} -eq 0 ]]; then
        RUNTIMES=("${DEFAULT_RUNTIMES[@]}")
    fi

    # 4. 准备目录
    if [[ "${CLEAN_OUTPUT}" == "true" ]]; then
        log_info "Cleaning output directory: ${OUTPUT_BASE}"
        rm -rf "${OUTPUT_BASE}"
    fi
    mkdir -p "${OUTPUT_BASE}"

    # 5. 循环发布
    log_info "Target Runtimes: ${RUNTIMES[*]}"
    for rt in "${RUNTIMES[@]}"; do
        # 去重逻辑略，假设输入合法
        lib_publish_single_runtime "$rt" "${OUTPUT_BASE}/${rt}"
    done

    log_info "Build success! Artifacts located in: ${OUTPUT_BASE}"
}
```

#### 3. 优化后的 SimpleAgent 脚本 (`publish_simpleagent.sh`)

这个脚本现在变得非常干净，只包含配置和特有的 Preflight 逻辑。

```bash
#!/usr/bin/env bash
# publish_simpleagent.sh

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/scripts/common_publish_lib.sh"

# ================= 配置区 =================
APP_NAME="ZL.Print.WebAgent.Simple"
PROJECT_PATH="SimpleAgent/ZL.Print.WebAgent.Simple.csproj"
OUTPUT_BASE="publish/simpleagent"
DEFAULT_RUNTIMES=("win-x64" "linux-x64" "osx-x64" "osx-arm64")

# 特有配置
RUN_PREFLIGHT="${RUN_PREFLIGHT:-true}"

# ================= 特有逻辑 =================

# 定义 Preflight 钩子函数，lib_main 会自动调用
run_custom_preflight() {
    if [[ "${RUN_PREFLIGHT}" == "true" ]]; then
        local smoke_script="Tools/Preflight/simpleagent_smoke_check.sh"
        if [[ -f "$smoke_script" ]]; then
            log_info "===> Running SimpleAgent smoke preflight..."
            bash "$smoke_script" || { log_err "Preflight check failed!"; exit 1; }
        else
            log_warn "Preflight script not found: $smoke_script"
        fi
    else
        log_info "Skipping preflight check (RUN_PREFLIGHT=false)"
    fi
}

# ================= 执行入口 =================
cd "${SCRIPT_DIR}" # 确保在根目录执行
lib_main "$@"
```

#### 4. 优化后的 WebAgent 脚本 (`publish_all.sh`)

```bash
#!/usr/bin/env bash
# publish_all.sh

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/scripts/common_publish_lib.sh"

# ================= 配置区 =================
APP_NAME="ZL.Print.WebAgent"
PROJECT_PATH="WebAgent/ZL.Print.WebAgent.csproj"
OUTPUT_BASE="publish/webagent"
DEFAULT_RUNTIMES=("win-x64" "linux-x64" "osx-x64" "osx-arm64")

# WebAgent 可能不需要 Preflight，或者逻辑不同
run_custom_preflight() {
    : # Do nothing
}

# ================= 执行入口 =================
cd "${SCRIPT_DIR}"
lib_main "$@"
```

---

### 第三部分：优化总结

采用这套新方案的收益：

1.  **极低维护成本**：修改发布参数（如开启 `ReadyToRun` 编译优化）只需修改 `common_publish_lib.sh` 一处，所有 Agent 发布都会生效。
2.  **标准化产物**：自动增加了 ZIP 打包逻辑。交付给运维或客户时，直接给 `publish/webagent/ZL.Print.WebAgent-win-x64.zip`，看起来更专业。
3.  **智能 Checksum**：不再硬编码文件名列表，而是递归扫描输出目录生成 `SHA256SUMS.txt`，适应性更强。
4.  **清晰的扩展性**：通过 `run_custom_preflight` 钩子函数，优雅地处理了 SimpleAgent 需要冒烟测试而 WebAgent 不需要（或以后需要不同测试）的差异。
5.  **兼容性保持**：依然完全兼容 macOS Bash 3.2。

你可以直接复制这些代码进行验证。这套脚本结构已经符合中大型 .NET 项目的标准 DevOps 交付规范。
