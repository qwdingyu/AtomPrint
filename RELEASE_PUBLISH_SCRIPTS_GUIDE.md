# AtomPrint 发布脚本说明与维护手册

本手册用于指导以下两个脚本的日常使用、上线发布与后续维护：

- `publish_all.sh`（企业版 `WebAgent` 发布）
- `publish_simpleagent.sh`（标准版 `SimpleAgent` 发布）

目标：让后续维护者在不了解历史背景的情况下，也能稳定完成多平台发布和问题定位。

---

## 1. 发布脚本总体设计

### 1.1 设计原则

1. **统一入口**：不同产品线共享相同操作习惯，减少误操作。  
2. **默认可用**：不传参数即可发布主流平台。  
3. **可扩展**：通过 `--runtime` 和环境变量扩展，避免硬编码。  
4. **跨机器兼容**：脚本兼容 macOS 默认 `bash 3.2`。  
5. **发布安全**：不删除运行必需文件，只可选删除符号文件。  
6. **并发防护**：脚本带发布锁，避免并行发布导致文件占用与产物污染。  

### 1.2 默认发布矩阵

默认会发布以下 RID：

- `win-x64`
- `linux-x64`
- `osx-x64`（Intel Mac）
- `osx-arm64`（Apple Silicon）

说明：在 macOS 上可以交叉发布 `osx-x64` 和 `osx-arm64`。  

### 1.3 两个脚本的分工边界（非常重要）

- `publish_all.sh`：面向 **企业版 WebAgent**，关注企业功能包发布。
- `publish_simpleagent.sh`：面向 **标准版 SimpleAgent**，只做最小打印能力发布，且默认带上线前 smoke。

维护规则：

- 不要让标准版脚本“顺手”带入企业版特有逻辑。
- 两个脚本的参数风格、命名和输出结构要尽量一致，降低运维成本。
- 共性能力可同步演进；产品差异能力必须清晰隔离。  

---

## 2. 脚本文件职责

### 2.1 `publish_all.sh`

用于发布企业版 `WebAgent`（付费版能力）。

- 项目：`WebAgent/ZL.Print.WebAgent.csproj`
- 输出目录：`publish/webagent/<rid>/`

### 2.2 `publish_simpleagent.sh`

用于发布标准版 `SimpleAgent`（最小打印能力）。

- 项目：`SimpleAgent/ZL.Print.WebAgent.Simple.csproj`
- 输出目录：`publish/simpleagent/<rid>/`
- 默认会先执行 `SimpleAgent` smoke（可关闭）

### 2.3 源码函数级导读（维护者重点）

两个脚本均采用相同结构，建议按下面顺序阅读和修改：

1. `usage()`  
   作用：定义对外帮助信息。  
   维护要求：新增参数必须同步更新此函数。  

2. `detect_host_runtime()`  
   作用：`--host-only` 时将当前机器映射成 RID。  
   维护要求：新增架构支持时先改这里，并补测试。  

3. `remove_duplicate_runtimes()`  
   作用：参数去重并保持输入顺序。  
   维护要求：保持 bash 3.2 兼容，不用关联数组。  

4. `parse_args()`  
   作用：解析 CLI 参数并设置行为开关。  
   维护要求：未知参数必须失败退出，避免静默误发布。  

5. `publish_runtime()`  
   作用：执行单个 RID 的 `dotnet publish` 并校验主程序存在。  
   维护要求：不要在这里删除配置文件，仅允许处理可选文件（如 `.pdb`）。  

6. `main()`  
   作用：串联完整流程（参数、预检、矩阵、清理、发布）。  
   维护要求：任何失败应立即退出，禁止继续生成残缺产物。  

---

## 3. 常用命令（推荐直接复制）

### 3.1 一键发布所有默认平台

```bash
./publish_all.sh
./publish_simpleagent.sh
```

### 3.2 仅发布当前机器架构

```bash
./publish_all.sh --host-only
./publish_simpleagent.sh --host-only
```

### 3.3 指定发布平台（推荐 CI 或紧急热修）

```bash
./publish_all.sh --runtime osx-x64 --runtime osx-arm64
./publish_simpleagent.sh --runtime linux-x64
```

### 3.4 跳过 SimpleAgent 预检（仅限调试）

```bash
RUN_PREFLIGHT=false ./publish_simpleagent.sh --runtime osx-x64
```

### 3.5 Debug 发布

```bash
CONFIGURATION=Debug ./publish_all.sh --runtime osx-x64
CONFIGURATION=Debug ./publish_simpleagent.sh --runtime osx-x64
```

### 3.6 发布命令速查（运维值班可直接看）

- 企业版全平台：`./publish_all.sh`
- 标准版全平台：`./publish_simpleagent.sh`
- 仅当前主机架构：`./publish_all.sh --host-only`
- 标准版跳过预检：`./publish_simpleagent.sh --no-preflight`
- 不清空历史输出：`./publish_all.sh --no-clean`
- 跳过压缩包生成：`./publish_all.sh --no-pack`
- 指定多个平台：`./publish_simpleagent.sh --runtime osx-x64 --runtime osx-arm64`

### 3.7 SimpleAgent 快速体验页

SimpleAgent 发布包内已包含零门槛体验页：

- 入口：`/`（即 `wwwroot/index.html`）
- SDK：`/atomprint-sdk.js`
- 能力声明：`/api/capabilities` 中 `sdk.quickStartPage="/"`  

可用于给终端用户快速体验四类打印 API（text/template/image/pdf）和任务状态查询。  

---

## 4. 输出结构与产物验证

### 4.1 输出目录

- WebAgent：`publish/webagent/<rid>/`
- SimpleAgent：`publish/simpleagent/<rid>/`

### 4.2 快速验证二进制架构

```bash
file publish/simpleagent/osx-x64/ZL.Print.WebAgent.Simple
file publish/simpleagent/osx-arm64/ZL.Print.WebAgent.Simple
```

预期：

- `osx-x64` -> `Mach-O ... x86_64`
- `osx-arm64` -> `Mach-O ... arm64`

### 4.3 启动验证（示例）

```bash
cd publish/simpleagent/osx-x64
./ZL.Print.WebAgent.Simple
```

注意：建议在发布目录内启动，确保读取同目录 `appsettings.json`。  

### 4.4 发布后最小验收标准（建议固化到流程）

每次发布最少满足：

1. 主程序可执行文件存在（每个 RID）。  
2. `appsettings*.json` 存在。  
3. `wwwroot/atomprint-sdk.js` 存在（SimpleAgent）。  
4. `file` 检查架构正确（尤其 macOS 双架构）。  
5. 至少一台目标机器完成启动冒烟。  

---

## 5. 关键参数说明（环境变量）

两个脚本均支持：

- `CONFIGURATION=Release|Debug`
- `SELF_CONTAINED=true|false`
- `PUBLISH_SINGLE_FILE=true|false`
- `INCLUDE_NATIVE_EXTRACT=true|false`
- `CLEAN_OUTPUT=true|false`
- `KEEP_SYMBOLS=true|false`
- `VERIFY_OUTPUT=true|false`
- `DOTNET_BIN=/path/to/dotnet`
- `PACKAGE_ARCHIVE=true|false`
- `ARCHIVE_FORMAT=auto|zip|tar.gz`

`publish_simpleagent.sh` 额外支持：

- `RUN_PREFLIGHT=true|false`
- `BUILD_FRONTEND_PORTABLE=true|auto|false`（默认 `true`，推荐保持默认）
- `NODE_BIN=/path/to/node`

说明：

- `SELF_CONTAINED=true`：目标机器无需安装 .NET 运行时（推荐发布使用）。
- `KEEP_SYMBOLS=false`：默认删除 `.pdb` 以减小体积。  
- `CLEAN_OUTPUT=true`：默认先清空该产品线输出目录，避免旧文件混入。  
- `VERIFY_OUTPUT=true`：默认校验关键产物存在，并生成 `SHA256SUMS.txt`。  
- `DOTNET_BIN`：可手工指定 dotnet 路径；未设置时脚本会自动探测常见安装路径。  
- `PACKAGE_ARCHIVE=true`：默认会为每个 runtime 生成压缩包（便于交付与归档）。  
- `ARCHIVE_FORMAT=auto`：优先使用 `zip`，若不可用则回退 `tar.gz`。  
- `BUILD_FRONTEND_PORTABLE=true`：默认强制执行 SimpleAgent 前端 portable 打包，避免“静默跳过前端打包”。
- `BUILD_FRONTEND_PORTABLE=auto`：仅用于本地调试。Node 不存在时会跳过并告警，不建议用于正式发布。

### 5.1 前端离线策略（工厂内网强约束）

发布与运行必须满足：

1. 不依赖 Google Fonts / CDNJS / jsDelivr / unpkg 等外网资源。  
2. `SimpleAgent` 与 `WebAgent` 默认页面（`wwwroot/*.html`）不包含外链字体。  
3. `SimpleAgent` portable 页面由 `build_simpleagent_portable.js` 生成并内联本地资源。  
4. `SimpleAgent` SDK 来源统一为 `SimpleAgent/wwwroot/atomprint-sdk.js`，通过脚本与 `WebAgent` 同步，避免重复注册和构建冲突。  
5. `AtomEditor/index.html` 仅允许本地 `vendor/*` 依赖；`build_portable.js` 会在输出前强制检查，若仍有外链会直接失败。  
6. 统一外链检查脚本为 `Tools/Preflight/check_no_external_frontend_refs.sh`，用于本地与 CI 同口径校验。  

参数变更纪律：

- 新增环境变量时，必须同步更新：
  1. 脚本顶部注释
  2. `usage()` 文案
  3. 本文档第 5 节
  4. 回归验证命令

并发说明：

- 两个发布脚本共享根目录锁 `.publish_lock`。
- 同一时间仅允许一个发布流程执行，若检测到并发会直接失败并提示正在运行的 PID。  

---

## 6. 与预检脚本关系

### 6.1 SimpleAgent 预检

`publish_simpleagent.sh` 默认会调用：

- `Tools/Preflight/simpleagent_smoke_check.sh`

它会验证：

- 鉴权
- 4 类打印 API（text/template/image/pdf）
- 状态查询
- SDK 路由可用
- 企业接口隔离（404）
- 数据库最小表结构

内网适配说明：

- 预检默认使用本地 PDF 样本：`Tools/Preflight/samples/dummy.pdf`。  
- 仅当显式设置 `ATOMPRINT_SIMPLE_SMOKE_PDF_URL` 时才会走网络下载。  
- `preflight_release_check.sh` 默认将 SimpleAgent smoke 运行在 `18095`（可用 `ATOMPRINT_PREFLIGHT_SIMPLE_SMOKE_PORT` 覆盖），避免与本机常驻 `5097` 调试实例冲突。  

### 6.2 总预检

统一预检入口：

- `Tools/Preflight/preflight_release_check.sh`

默认会先验企业版，再验标准版。  

建议：正式发版前固定执行一次：

```bash
bash Tools/Preflight/check_no_external_frontend_refs.sh
bash Tools/Preflight/preflight_release_check.sh
```

---

## 7. 常见问题与排查

### 7.1 `bad CPU type in executable`

原因：可执行文件架构与本机 CPU 不一致。  

例子：Intel Mac 运行 `osx-arm64` 必然失败。  

解决：使用匹配架构的产物：

- Intel Mac -> `osx-x64`
- Apple Silicon -> `osx-arm64`

### 7.2 启动时报 CORS 配置错误

如果生产模式下 `AllowAnyOrigin=false` 且未配置 `AllowedOrigins`，应用会拒绝启动。  

请在 `appsettings.json` 或环境变量中设置允许来源。  

补充（SimpleAgent）：

- 旧版本在某些场景下会受“当前工作目录”影响，导致未读取到发布目录配置并误报 CORS。  
- 新版本已修复：生产模式默认以可执行文件目录为内容根目录，可从任意路径启动。  

### 7.3 发布后缺少配置文件

当前脚本不会删除 `appsettings*.json`。  

若遇到缺失，通常是人工二次清理导致。  

### 7.4 macOS 脚本执行失败（`mapfile` 不存在）

已兼容 macOS bash 3.2；若出现类似问题，确认不是使用旧脚本副本。  

### 7.5 交叉发布成功但运行失败

可能原因：

- 目标平台缺少系统依赖（如图形/字体相关库）
- 运行目录错误导致配置未加载
- CORS/鉴权配置未按生产环境设置

排查顺序建议：

1. 先看脚本日志是否输出 `OK: <binary>`  
2. 再看 `file` 架构是否正确  
3. 最后在目标环境查看应用启动日志  

---

## 8. 维护与扩展指南

### 8.1 新增目标平台（例如 `linux-arm64`）

修改两个脚本中的 `DEFAULT_RUNTIMES`，追加：

```bash
DEFAULT_RUNTIMES=("win-x64" "linux-x64" "linux-arm64" "osx-x64" "osx-arm64")
```

然后执行单平台试发：

```bash
./publish_simpleagent.sh --runtime linux-arm64
./publish_all.sh --runtime linux-arm64
```

同时必须补充：

1. `usage()` 示例  
2. 本文档默认矩阵说明  
3. 至少一次真实机器验证记录  

### 8.2 调整发布策略（非自包含）

```bash
SELF_CONTAINED=false ./publish_all.sh --runtime osx-x64
```

注意：目标机器需安装对应 .NET runtime。  

### 8.3 脚本修改后最低回归要求

每次修改脚本后，至少执行：

```bash
bash -n publish_all.sh
bash -n publish_simpleagent.sh
./publish_simpleagent.sh --runtime osx-x64 --no-preflight
./publish_all.sh --runtime osx-x64
```

并确认 `file` 输出架构正确。  

另外建议检查：

```bash
cat publish/simpleagent/osx-x64/SHA256SUMS.txt
cat publish/webagent/osx-x64/SHA256SUMS.txt
```

### 8.4 脚本代码审查清单（PR 审核用）

1. 是否保持了 bash 3.2 兼容？  
2. 是否引入了破坏性清理（误删配置/静态资源）？  
3. usage、参数解析、文档是否同步？  
4. 失败场景是否会立即退出？  
5. 是否覆盖了 Intel/Apple 芯片场景？  

---

## 9. CI 集成建议（推荐）

建议拆分两个 Job：

1. `release-webagent`
2. `release-simpleagent`

建议流程：

1. 执行预检脚本  
2. 执行“无外网资源”检查（禁止 `fonts.googleapis.com` / `cdnjs` / `jsdelivr` / `unpkg`，并覆盖 `SimpleAgent/WebAgent/AtomEditor`）  
   建议统一调用：`bash Tools/Preflight/check_no_external_frontend_refs.sh`
3. 调用发布脚本生成多平台产物（`BUILD_FRONTEND_PORTABLE=true`）  
4. 对生成的 portable 输出追加校验：`bash Tools/Preflight/check_no_external_frontend_refs.sh --include-portable`
5. 对每个产物做 `file` / hash 校验  
6. 上传制品仓库（按 `product/runtime/version` 分层）  

---

## 10. 发布负责人操作清单（可打印）

1. 确认当前分支与版本号。  
2. 运行 `Tools/Preflight/preflight_release_check.sh`。  
3. 运行 `./publish_simpleagent.sh` 与 `./publish_all.sh`。  
4. 用 `file` 检查 macOS 双架构产物。  
5. 在目标平台做一次最小启动验证。  
6. 归档发布日志与产物 SHA256。  
7. 对外发布并记录回滚包位置。  

---

## 11. 版本与维护记录

建议每次脚本变更后，在此文档补一条记录：

- 日期
- 变更人
- 变更点
- 是否影响命令兼容性
- 是否影响产物目录结构

（当前版本已统一脚本参数风格，支持 macOS Intel/Apple 芯片双产物发布。）  

---

## 12. 建议的维护记录模板（可直接复制）

```md
### YYYY-MM-DD / 修改人
- 变更脚本: publish_all.sh / publish_simpleagent.sh
- 变更类型: 参数新增 | 行为调整 | 兼容性修复 | 文档同步
- 主要改动:
  - ...
- 兼容性影响:
  - 命令是否兼容历史版本: 是/否
  - 目录结构是否变化: 是/否
- 回归验证:
  - bash -n ...
  - 单平台发布 ...
  - 双架构验证 ...
```

## 13. 一句话维护原则

发布脚本不是“个人工具”，而是“可持续交接的基础设施”：任何改动都必须可读、可回归、可追责。  
