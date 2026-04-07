# SDK / Demo 工业化优化报告_2026-02-10

## 1. 目标

围绕两类上手路径优化：

1. 仅拿 DLL（`ZL.Print`）即可快速验证多打印机、多协议、多任务。
2. 开启 WebAgent 后，前端通过 SDK 直接调 API，并可配合 `Tools/PrinterSimulator` 完整回归。

## 2. 发现的问题（改造前）

1. `Tools/SDK_Demo/atomprint-sdk.js` 认证模型落后，默认走旧 `Authorization`，对 `StrictMode + API Key` 不友好。
2. `Tools/SDK_Demo/index.html` 使用旧调试 token 话术，不符合当前工业调用主路径（API Key）。
3. SDK 场景覆盖不完整，缺 `layout preview/print` 与监控接口封装。
4. `Tools/Demo/Program.cs` 偏单机场景，缺双机并发与连接池可观测验证。
5. 文档与脚本缺少“一键跑通全链路（Web + 双模拟器 + SDK 页）”能力。

## 3. 已落地改造

### 3.1 SDK 升级（v2）

文件：
- `Tools/SDK_Demo/atomprint-sdk.js`
- `WebAgent/wwwroot/atomprint-sdk.js`

关键升级：
1. 新增 API Key / Bearer / timeout 支持。
2. 统一请求封装（超时、HTTP 错误、JSON/Blob 安全解析）。
3. 新增接口：
   - `authMe()`
   - `printLayout()`
   - `previewLayout()`
   - `getPool()`
   - `getPrintersStatus()`
4. 保留向后兼容：`setToken()` 仍可用。

### 3.2 SDK Demo 页面重构

文件：
- `Tools/SDK_Demo/index.html`

新增场景卡片：
1. 连接与认证检查（`/api/auth/me`）
2. 单机 Raw/Template 打印
3. 双机并发回归（交替下发到 9100/9101）
4. 条码预览 + 布局打印（支持多条码类型）

### 3.3 DLL Demo 工程升级

文件：
- `Tools/Demo/Program.cs`
- `Tools/Demo/README.md`
- `Tools/Demo/run_demo_quick.sh`

新增模式：
1. `single`：单机快速打印
2. `multi`：双机并发任务
3. `status`：状态与里程查询
4. `interactive`：菜单模式（默认）

并发模式基于 `PrinterManager`，可直接观察连接池统计：
- `TotalJobs`
- `ReconnectCount`
- `TransportFailureCount`

### 3.4 一键脚本与指南

文件：
- `Tools/SDK_Demo/run_sdk_demo.sh`
- `Tools/SDK_Demo/run_full_stack_demo.sh`
- `Tools/SDK_Demo/README.txt`
- `Tools/SDK_Demo/Simulator_Guide.txt`

`run_full_stack_demo.sh` 一键启动：
- `PrinterSimulator` (9100, 9101)
- `WebAgent` (`StrictMode=true`)
- SDK Demo 静态页 (`http://127.0.0.1:8088`)

## 4. 实测结果

### 4.1 DLL Demo

命令：
```bash
Tools/Demo/run_demo_quick.sh
```

结果：
- `success=80, failed=0`
- 连接池统计：
  - `tcp|ZPL|127.0.0.1:9100 jobs=40`
  - `tcp|TSPL|127.0.0.1:9101 jobs=40`

### 4.2 SDK v2（Node 调用）

实测调用：
1. `authMe` -> `success=true`
2. `printRaw` -> `success=true`
3. `previewLayout` -> `success=true` + 非空 blob
4. 双机并发两请求（ZPL/TSPL） -> 全部 `success=true`

### 4.3 编译检查

- `dotnet build Tools/Demo/ZL.Print.Demo.csproj -v minimal` -> `0 warning, 0 error`

## 5. 当前可交付能力

1. **DLL 路径**：开发者可直接执行 `Tools/Demo`，验证多打印机并发和状态链路。
2. **Web + SDK 路径**：开发者可执行 `run_full_stack_demo.sh` 后直接打开浏览器调试。
3. **模拟器联调路径**：可覆盖单机、双机、条码预览、layout 打印、状态查询。

## 6. 建议（下一轮可选）

1. 为 SDK 增加 TypeScript 声明文件（`atomprint-sdk.d.ts`）。
2. 在 SDK Demo 页面加入“结果导出（JSON）”，便于测试归档。
3. 增加 Windows PowerShell 版本的一键脚本（当前脚本主要面向 macOS/Linux）。
