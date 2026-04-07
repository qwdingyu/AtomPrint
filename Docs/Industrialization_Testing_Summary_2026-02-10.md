# AtomPrint 工业化审核与优化总结_2026-02-10

## 1. 本轮目标与结论

目标：在不做过度设计的前提下，围绕核心上线链路（`WebAgent`、`ZL.Print`、`ZL.Print.Sentinel`）完成工业化可落地优化，并对测试工具进行可执行梳理。

结论：
- 核心链路可进入“受控上线”阶段。
- 多打印机兼容性/一致性/稳定性已明显增强（连接池隔离、链路异常自愈、状态口径统一）。
- 测试工具链已可直接用于上线前回归（`PrinterSimulator` + `StressTester` + `stress_test.js`）。

## 2. 已完成的关键优化（本轮新增）

### 2.1 连接稳定性（ZL.Print）

- TCP 半开连接识别与快速摘除、异常读写转 I/O 错误：
  - `ZL.Print/Transports/TcpConnection.cs:19`
  - `ZL.Print/Transports/TcpConnection.cs:102`
  - `ZL.Print/Transports/TcpConnection.cs:186`
- 串口链路空引用安全补强：
  - `ZL.Print/Transports/SerialConnection.cs:12`
- `PrinterManager` 可空成员与后台监控 CTS 生命周期收敛：
  - `ZL.Print/Services/PrinterManager.cs:30`
  - `ZL.Print/Services/PrinterManager.cs:176`

### 2.2 平台运行压力（WebAgent）

- 健康检查降写压：仅在“首次/状态变化/周期心跳”写库，历史清理改为间隔触发：
  - `WebAgent/Services/HealthCheckService.cs:83`
  - `WebAgent/Services/HealthCheckService.cs:102`
  - `WebAgent/Services/HealthCheckService.cs:145`

### 2.3 API 调用稳定性（WebAgent）

- 打印请求 DTO 与日志模型空引用防护增强：
  - `WebAgent/Controllers/PrintController.cs:266`
  - `WebAgent/Services/LiveLogService.cs:13`
  - `WebAgent/Controllers/MonitoringController.cs:63`

## 3. 测试工具梳理与优化

### 3.1 Tools/PrinterSimulator

定位：打印机仿真器，模拟 ZPL/TSPL 状态反馈与图像还原输出。

本轮改进：
- 修复按键切换状态后头部端口显示写死 9100 的问题：
  - `Tools/PrinterSimulator/Program.cs:17`
  - `Tools/PrinterSimulator/Program.cs:68`
- 补齐可执行启动脚本：
  - `Tools/PrinterSimulator/run_PrinterSimulator.sh`

建议用法：
- `Tools/PrinterSimulator/run_PrinterSimulator.sh 9100`

### 3.2 Tools/StressTester

定位：.NET 端压测+渲染一致性自检（包含跨 DPI 测试）。

执行入口：
- 默认链路压测：`dotnet run --project Tools/StressTester/StressTester.csproj`
- 跨 DPI 测试：`dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test`

### 3.3 Tools/StressTest/stress_test.js

定位：Web API 并发压测脚本（适合模拟工业调用方）。

本轮改进：
- 支持 API Key / Bearer Token（适配严格鉴权场景）
- 支持 URL/并发/超时等 CLI 参数与环境变量
- 增加超时控制、状态码统计、帮助信息

关键文件：
- `Tools/StressTest/stress_test.js`

示例：
- `node Tools/StressTest/stress_test.js --url=http://localhost:5088/api/print/text --address=127.0.0.1:9100 --total=30 --concurrency=6 --apiKey=load_test_key_2026 --timeout=8000`

## 4. 本轮测试执行结果（实测）

### 4.1 StressTester 默认链路

命令：
- `dotnet run --project Tools/StressTester/StressTester.csproj`

结果：
- 完成 10/10 轮任务下发成功
- 渲染图输出正常，仿真端可接收

### 4.2 StressTester 跨 DPI

命令：
- `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test`

结果：
- 全部测试通过
- 大标签批量一致性优秀（输出日志显示范围 < 0.05mm）

### 4.3 stress_test.js 并发压测（严格模式 + API Key）

联调环境：
- `PrinterSimulator` 监听 9100
- `WebAgent` 监听 5088，`Security__StrictMode=true`，通过 `ATOMPRINT_API_KEYS` 注入测试 key

命令：
- `node Tools/StressTest/stress_test.js --url=http://localhost:5088/api/print/text --address=127.0.0.1:9100 --total=30 --concurrency=6 --apiKey=load_test_key_2026 --timeout=8000`

结果：
- Total Requests: 30
- Successful: 30
- Failed: 0
- Success Rate: 100.00%
- Avg Latency: 799.17ms
- Throughput: 6.90 req/s
- HTTP Statuses: `200=30`

## 5. 当前风险与下一步（务实版）

仍建议继续收敛的点：
1. 持续清理剩余高风险 nullability 告警（优先 `SmartPrintService`、`TemplateController`、`IoTriggerController`）。
2. 增加弱网/断网场景自动化测试（连接抖动、短时不可达、恢复后吞吐回升）。

上线建议：
- 保持 `StrictMode=true` + 独立 API Key（按系统隔离）
- 上线前固定执行三项测试：`PrinterSimulator` 联调、`StressTester` 跨 DPI、`stress_test.js` 并发压测

## 6. 当日二次增量优化（2026-02-10）

### 6.1 新增修复（代码已落地）

- Webhook 多地址通知由“整体失败”改为“逐 URL 隔离失败”，避免单个回调故障拖垮整批通知：
  - `WebAgent/Services/WebhookService.cs:54`
  - `WebAgent/Services/WebhookService.cs:72`
- `PrinterManager` 失败状态分类修正：仅链路异常判定 `Offline`，业务异常改为 `Unknown`，降低误报离线：
  - `ZL.Print/Services/PrinterManager.cs:72`
  - `ZL.Print/Services/PrinterManager.cs:382`
- 串口连接关闭路径补全 `Dispose`，并在读写失败时强制断开重建，提升长期运行可靠性：
  - `ZL.Print/Transports/SerialConnection.cs:54`
  - `ZL.Print/Transports/SerialConnection.cs:73`
  - `ZL.Print/Transports/SerialConnection.cs:93`
- `FileConnection` 打开策略收敛（设备路径仅 `Open`，普通测试文件才 `OpenOrCreate`）并补空引用防护：
  - `ZL.Print/Transports/FileConnection.cs:12`
  - `ZL.Print/Transports/FileConnection.cs:65`
  - `ZL.Print/Transports/FileConnection.cs:95`
- 健康检查广播路径由 O(N×M) 改为字典索引，降低设备规模扩大时的 CPU 消耗：
  - `WebAgent/Services/HealthCheckService.cs:33`
  - `WebAgent/Services/HealthCheckService.cs:132`
- 物理追踪服务补 `OperationCanceledException` 的安静退出，减少停机阶段误报警日志：
  - `WebAgent/Services/PhysicalTracingService.cs:118`
  - `WebAgent/Services/PhysicalTracingService.cs:130`

### 6.2 二次复测结果（本地实测）

- `dotnet build ZL.Print/ZL.Print.csproj`：通过（有历史 nullable 警告）
- `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj`：通过（有历史 nullable 警告）
- `dotnet build WebAgent/ZL.Print.WebAgent.csproj`：通过（有历史 nullable 警告）
- `dotnet run --project Tools/StressTester/StressTester.csproj`：通过（10/10 打印任务下发成功）
- `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test`：通过（跨 DPI 与批量一致性通过）
- `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5093/api/print/text --address=127.0.0.1:9100 --total=30 --concurrency=6 --apiKey=load_test_key_2026 --timeout=8000`：
  - 成功 30 / 失败 0（100%）
  - 平均延迟 795.90ms
  - 吞吐 6.93 req/s
  - HTTP 状态码 `200=30`

### 6.3 当前可上线判断（阶段）

- 核心链路（API Key 调用打印、连接池复用、状态监控、压测工具链）可支撑“受控上线”。
- 仍需继续处理的不是功能缺陷，而是“工程整洁度风险”：全仓库 nullable 告警较多，建议按模块批次清零，优先 `ZL.Print` 的 `LogKit`、`LabelData`、`FileConnection` 与 `JobTracker`。

## 10. 第三阶段补测（协议矩阵 + 详细工具回归）

### 10.1 协议 guard 场景测试

运行配置：
- `Security__StrictMode=true`
- `ProtocolGuard__StrictVendorCompatibility=true`
- `ProtocolGuard__MaxPayloadBytes=64`

结果：
1. 无 Key 调用 `POST /api/print/text` -> `401`
2. `Zebra + ZPL` -> `200`
3. `Zebra + TSPL` -> `400`（返回协议不兼容原因）
4. 超限 payload -> `400`（返回上限信息）

说明：
- 多配置同地址时品牌识别已修复为“优先可识别品牌记录”，避免校验被无品牌配置绕过。

### 10.2 指定工具链回归（本轮实测）

1. `Tools/PrinterSimulator`
- 端口 `9100` 联调正常，压力/回归测试期间持续可用。

2. `Tools/StressTester`
- 命令：`dotnet run --project Tools/StressTester/StressTester.csproj --no-build`
- 结果：10/10 打印任务下发成功。

3. `Tools/StressTester` 跨 DPI
- 命令：`dotnet run --project Tools/StressTester/StressTester.csproj --no-build -- --cross-dpi-test`
- 结果：跨 DPI 一致性通过，批量一致性优秀（范围 < 0.05mm）。

4. `Tools/StressTest/stress_test.js`
- 命令：`node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5123/api/print/text --address=127.0.0.1:9100 --total=20 --concurrency=5 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=10000 --jobTimeout=20000 --jobPollInterval=300`
- 结果：
  - `20/20` 成功，`0` 失败，成功率 `100%`
  - 平均延迟 `838.75ms`
  - 吞吐 `5.48 req/s`

结论：
- 协议防护与工具链验证已形成“可执行、可复现”闭环，可继续推进上线前冻结与现场灰度。

## 11. 第四阶段补测（非重试死信与分组公平）

### 11.1 非重试死信验证（queued）

配置：
- `ProtocolGuard__StrictVendorCompatibility=true`
- `PrintDispatch__DispatchMode=queued`

步骤：
1. 向 `Zebra(127.0.0.1:9100)` 提交 `TSPL` 文本任务（故意不兼容）
2. 轮询 `GET /api/print/jobs/{taskId}`

结果：
- `Status=DeadLetter`
- `AttemptCount=1`

结论：
- 不可重试错误已不再进入指数退避重试，避免队列资源浪费。

### 11.2 分组公平调度验证

配置：
- `PrintDispatch__MaxConsecutiveJobsPerPartition=1`
- `PrintDispatch__MinIntervalMsPerPartition=0`

输入（同优先级）：
- 分组序列：`AAAABB`

输出：
- 完成顺序：`ABABAA`

结论：
- 分组公平调度生效，单分组不再长时间霸占批次。

### 11.3 回归压测

命令：
- `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5125/api/print/text --address=127.0.0.1:9100 --total=30 --concurrency=6 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=10000 --jobTimeout=20000 --jobPollInterval=250`

结果：
- 成功 `30/30`
- 失败 `0`
- 成功率 `100.00%`
- 平均延迟 `908.17ms`
- 吞吐 `6.04 req/s`

## 12. 第五阶段补测（品牌协议覆盖配置）

目标：
- 验证 `ProtocolGuard:VendorProtocolOverrides` 可在不改代码情况下改变品牌协议允许集合。

测试配置：
- `ProtocolGuard__StrictVendorCompatibility=true`
- `ProtocolGuard__VendorProtocolOverrides__Zebra__0=ZPL`
- `ProtocolGuard__VendorProtocolOverrides__Zebra__1=TSPL`

测试结果：
1. `Zebra + TSPL` 请求 -> `200`
2. `Zebra + CPCL` 请求 -> `400`
   - 返回：`Allowed: ZPL, TSPL`

结论：
- 覆盖配置生效，协议矩阵已可配置化扩展，满足“轻量、可落地”的持续演进要求。

## 13. 第六阶段补测（关键词覆盖 + 回归）

关键词覆盖验证：
1. 配置：
   - `ProtocolGuard__VendorKeywordOverrides__Zebra__0=acme-zebra-oem`
   - `ProtocolGuard__VendorProtocolOverrides__Zebra__0=ZPL`
   - `ProtocolGuard__StrictVendorCompatibility=true`
2. 打印机配置名：
   - `ACME-Zebra-OEM Model X`
3. 结果：
   - `ZPL` 请求 -> `200`
   - `TSPL` 请求 -> `400`（`Allowed: ZPL`）

回归压测（队列模式）：
- `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5128/api/print/text --address=127.0.0.1:9100 --total=10 --concurrency=3 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=8000 --jobTimeout=15000 --jobPollInterval=250`
- 结果：`10/10` 成功，`0` 失败，成功率 `100%`，平均延迟 `601.40ms`

补充：
- 参数专用文档：`Docs/WebAgent_Config_Reference_2026-02-10.md`

## 7. P1 收尾与详细测试（2026-02-10 第二轮）

### 7.1 P1 收尾结果

- P1 高风险空引用/非穷举问题已完成收敛：
  - `WebAgent` 请求入口与后台服务（`SmartPrintService`、`TemplateController`、`LayoutController`、`CloudBridgeService`、`LabelPreviewService`、`ModbusBridgeService`、`LayoutCalibrationController`、`MaintenanceController`）
  - `ZL.Print` 核心链路（`JobTracker`、`PrinterManager`、`LabelData`、`DeviceDiscoveryService`、`LogKit`）
  - `ZL.Print.Sentinel` 核心模型（`DiagnosticModels`、`HardwareIdProvider`、`DiagnosticProviderBase`）
- 三核心项目 Rebuild 告警已清零：
  - `dotnet build WebAgent/ZL.Print.WebAgent.csproj -t:Rebuild -v minimal` -> `0 warning, 0 error`
  - `dotnet build ZL.Print/ZL.Print.csproj -t:Rebuild -v minimal` -> `0 warning, 0 error`
  - `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj -t:Rebuild -v minimal` -> `0 warning, 0 error`

### 7.2 详细测试结果

联调环境：
- `PrinterSimulator` 监听 `9100`
- `WebAgent` 监听 `5094`
- `Security__StrictMode=true`
- `ATOMPRINT_API_KEYS="MES:mes_key_2026:Operator;ADMIN:admin_key_2026:Admin"`

鉴权正反用例：
- 无 API Key 调用 `POST /api/print/text` -> `401`（符合预期）
- 错误 API Key 调用 `POST /api/print/text` -> `401`（符合预期）
- 正确 API Key 调用 `POST /api/print/text` -> `200`（符合预期）
- `GET /api/auth/me` + API Key -> 返回 `MES / Operator`（身份解析正确）

并发压测（API Key 严格模式）：
- `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5094/api/print/text --address=127.0.0.1:9100 --total=60 --concurrency=10 --apiKey=mes_key_2026 --timeout=8000`
- 结果：
  - `60/60` 成功，`0` 失败
  - 成功率 `100.00%`
  - 平均延迟 `1257.63ms`
  - 吞吐 `7.36 req/s`
  - 状态码 `200=60`

工具链回归：
- `dotnet run --project Tools/StressTester/StressTester.csproj` -> 10/10 任务下发成功
- `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test` -> 全部通过，批量一致性优秀

## 8. 上线冻结预检补充

- 已新增上线预检脚本：`Tools/Preflight/preflight_release_check.sh`
- 已执行：`Tools/Preflight/preflight_release_check.sh --with-simulator`
- 结果：通过（包含 fail-fast、严格鉴权正反用例、带 Key 打印成功）
- 归档文档：`Docs/GoLive_Freeze_Checklist_2026-02-10.md`

## 9. 第三轮详细测试与可观测性闭环（2026-02-10）

### 9.1 本轮新增优化

- 连接池状态新增工业诊断指标：
  - `TotalJobs`
  - `ReconnectCount`
  - `TransportFailureCount`
  - `ConsecutiveTransportFailures`
  - `LastConnectedAtUtc`
  - `LastTransportFailureAtUtc`
  - `LastTransportFailureMessage`
- 代码落地：
  - `ZL.Print/Contracts/CommonModels.cs:24`
  - `ZL.Print/Services/PrinterManager.cs:412`
  - `WebAgent/Controllers/MonitoringController.cs:33`

### 9.2 本轮测试执行（实测）

构建验证：
- `dotnet build ZL.Print/ZL.Print.csproj -v minimal` -> `0 warning, 0 error`
- `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj -v minimal` -> `0 warning, 0 error`
- `dotnet build WebAgent/ZL.Print.WebAgent.csproj -v minimal` -> `0 warning, 0 error`

严格鉴权验证（`StrictMode=true`）：
- 无 Key -> `401`
- 错 Key -> `401`
- 正确 Key -> `200`

并发压测：
- 命令：
  - `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5096/api/print/text --address=127.0.0.1:9100 --total=150 --concurrency=20 --apiKey=mes_key_2026 --timeout=10000`
- 结果：
  - `150/150` 成功，`0` 失败
  - 成功率 `100.00%`
  - 平均延迟 `2547.75ms`
  - 吞吐 `7.35 req/s`

工具链回归：
- `dotnet run --project Tools/StressTester/StressTester.csproj` -> 通过
- `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test` -> 通过
- `Tools/Preflight/preflight_release_check.sh --with-simulator` -> 通过

### 9.3 监控接口验证

- `GET /api/monitoring/pool` 与 `GET /api/monitoring/printers-status` 已输出新增指标字段（camelCase）。
- 现场价值：可直接区分“持续离线设备”与“抖动后恢复设备”，便于运维快速判断是否链路问题而非业务问题。

## 10. 第四轮弱网/断网恢复测试（2026-02-10）

### 10.1 新增自动化脚本

- 路径：`Tools/Preflight/network_recovery_check.sh`
- 目的：验证“断网失败可观测 + 恢复后可重连 + API 调用恢复”的闭环

### 10.2 测试步骤（脚本内自动执行）

1. 启动 `PrinterSimulator` + `WebAgent(StrictMode=true)`。
2. 校验无 Key 打印请求返回 `401`。
3. 执行一次基线打印（`200`）。
4. 关闭 `PrinterSimulator`，连续触发打印请求直到出现失败。
5. 检查 `monitoring/pool` 中 `transportFailureCount` 增长。
6. 重启 `PrinterSimulator`，轮询打印直到恢复 `200`。
7. 检查 `reconnectCount` 和 `totalJobs` 增长。

### 10.3 实测结果

- 执行命令：
  - `Tools/Preflight/network_recovery_check.sh`
- 输出关键点：
  - Baseline：`reconnect=0, failures=0, consecutive=0, jobs=1`
  - 断链后：第 `1` 次请求返回 `500`
  - 指标变化：`transportFailureCount` 从 `0` 增至 `1`
  - 恢复后：第 `2` 次请求恢复 `200`
  - 最终指标：`reconnect=1, failures=4, consecutive=0, jobs=2`

结论：
- 工业链路“断开 -> 失败 -> 重连 -> 恢复”已可重复验证。
- 监控指标与实际恢复过程一致，可用于现场快速定位链路波动问题。

## 11. 第五轮多打印机+多条码测试（2026-02-10）

### 11.1 变更点

- `LayoutPrint` 请求新增 `Type` 字段，支持 `tcp/serial/file/usb` 路由：
  - `WebAgent/Models/Layout/AtomLayoutModels.cs:55`
  - `WebAgent/Controllers/LayoutController.cs:108`
- `LayoutRenderService` 条码类型映射生效，支持多种 1D/2D：
  - `WebAgent/Services/Layout/LayoutRenderService.cs:557`
  - `WebAgent/Services/Layout/LayoutRenderService.cs:613`

### 11.2 实测数据

多打印机并发（双模拟器）：
- 环境：`9100(ZPL)` + `9101(TSPL)`，`WebAgent:5099`，`StrictMode=true`
- 压测：交替投递 `120` 任务（并发 20）
- 结果：`120` 个 `200`，失败 `0`
- 连接池验证：
  - `tcp|ZPL|127.0.0.1:9100 totalJobs=60`
  - `tcp|TSPL|127.0.0.1:9101 totalJobs=60`

多条码类型渲染：
- `POST /api/layout/preview`
- `CODE_128`、`EAN_13`、`QR_CODE`、`DATA_MATRIX`、`PDF_417` 均返回 `200` 且生成非空 PNG

非 TCP 布局打印：
- `POST /api/layout/print`（`type=file,address=/tmp/layout_print_file.zpl`）
- 返回 `200`，输出文件非空（写入成功）

### 11.3 结论

- ZL.Print 主链路已满足“多打印机并发 + 多条码类型”上线要求，可进入上线窗口。
- 残余风险为可接受工程风险，非上线阻断项（主要是业务输入合法性与驱动侧深度状态回读能力）。

## 12. SDK / Demo 补充测试

- 本轮已补充 `Tools/SDK_Demo` 与 `Tools/Demo` 的可执行测试链路（含一键全栈脚本）。
- 详见：
  - `Docs/SDK_Demo_Optimization_2026-02-10.md`

## 13. 第六轮补测（分发运维能力）_2026-02-10

### 13.1 新增测试脚本

- `Tools/StressTest/dispatch_ops_smoke_test.sh`
- 覆盖点：
  1. `GET /api/maintenance/dispatch/overview`
  2. 通过超大 payload 构造确定性死信
  3. `POST /api/maintenance/dispatch/deadletter/replay`
  4. `POST /api/maintenance/dispatch/recover-stale`

### 13.2 实测结果

1. 分发运维脚本：
- 命令：`Tools/StressTest/dispatch_ops_smoke_test.sh`
- 结果：`PASS`

2. Sentinel 运维脚本回归：
- 命令：`Tools/StressTest/sentinel_maintenance_smoke_test.sh`
- 结果：`PASS`

3. 打印主链路并发回归：
- 命令：
  - `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5079/api/print/text --address=127.0.0.1:19102 --total=30 --concurrency=6 --dispatchMode=queued --waitJob=true --jobTimeout=20000 --jobPollInterval=250 --apiKey=dev_local_api_key_change_it --timeout=8000`
- 结果：
  - 成功 `30/30`
  - 失败 `0`
  - 成功率 `100%`
  - 平均延迟 `994.90ms`
  - 吞吐 `5.59 req/s`

结论：
- 新增分发运维能力已可重复验证，且未引入打印主链路回归风险。
