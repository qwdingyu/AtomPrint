# AtomPrint 工业化上线执行报告（阶段）_2026-02-10

## 1. 审核范围与方法

本报告仅基于代码与本地构建/运行结果，不以文档描述作为判断依据。

补充总结与测试工具梳理见：`Docs/Industrialization_Testing_Summary_2026-02-10.md`。
上线冻结检查清单见：`Docs/GoLive_Freeze_Checklist_2026-02-10.md`。

覆盖核心应用：
- `WebAgent`
- `ZL.Print`
- `ZL.Print.Sentinel`

验证命令（本次已执行）：
- `dotnet build ZL.Print/ZL.Print.csproj`（通过）
- `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj`（通过）
- `dotnet build WebAgent/ZL.Print.WebAgent.csproj`（通过）
- `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test`（通过）
- `ASPNETCORE_ENVIRONMENT=Development dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-build --no-launch-profile`（启动烟雾验证通过）
- `ASPNETCORE_ENVIRONMENT=Development dotnet run --project WebAgent/ZL.Print.WebAgent.csproj --no-build --no-launch-profile`（包含健康检查周期的运行烟雾验证通过）

## 2. P0/P1 修复落地状态（代码证据）

### P0-01 / P0-02 认证与 API Key 严格模式

已落地：
- API Key 严格模式与启动时校验：`WebAgent/Services/Security/ApiKeyService.cs:35`, `WebAgent/Services/Security/ApiKeyService.cs:50`
- Token 改为签名令牌（HMAC），支持长会话：`WebAgent/Services/Security/AuthTokenService.cs:24`, `WebAgent/Services/Security/AuthTokenService.cs:87`
- 启动时强制校验安全配置：`WebAgent/Program.cs:77`

### P0-03 关键控制接口鉴权

已落地（本轮相关）：
- 打印核心接口全部 API Key 防护：`WebAgent/Controllers/PrintController.cs:40`, `WebAgent/Controllers/PrintController.cs:81`, `WebAgent/Controllers/PrintController.cs:139`, `WebAgent/Controllers/PrintController.cs:171`, `WebAgent/Controllers/PrintController.cs:242`

### P0-04 CORS 收口

已落地：
- 生产环境必须配置白名单，否则启动失败：`WebAgent/Program.cs:21`, `WebAgent/Program.cs:32`

### P1（高优先）

已落地：
- Webhook 事件语义修复（按事件类型路由 URL）
- 连接池键修复（address + type + protocol）与状态键统一
- Seeder 幂等补种修复
- 校准文件名安全（地址哈希）
- DPI 校验/误差换算修复
- 错误信息外部脱敏
- License 门控修复
- `LogKit` 轮转修复

与本轮新增强相关的核心证据：
- 多打印机连接池隔离键：`ZL.Print/Services/PrinterManager.cs:59`
- TCP/串口地址鲁棒解析：`ZL.Print/Services/PrinterManager.cs:70`, `ZL.Print/Services/PrinterManager.cs:141`
- 驱动/文件链路禁止状态指令误发（避免打印垃圾状态命令）：`ZL.Print/Services/PrinterManager.cs:64`, `ZL.Print/Services/PrinterManager.cs:212`, `ZL.Print/Services/PrinterManager.cs:319`, `ZL.Print/Services/PrinterManager.cs:440`
- QueryStatus 不再把非 ZPL 连接“打开即 Ready”：`ZL.Print/Services/PrinterManager.cs:446`
- Odometer 查询对非双向链路直接短路：`ZL.Print/Services/PrinterManager.cs:488`
- 串口 Open 超时与故障释放：`ZL.Print/Transports/SerialConnection.cs:38`
- WinSpool 写入完整性校验（失败/部分写入显式抛错）：`ZL.Print/Transports/WinSpoolConnection.cs:80`, `ZL.Print/Transports/WinSpoolConnection.cs:86`
- 监控快照按 address+type+protocol 精确匹配：`WebAgent/Controllers/MonitoringController.cs:34`, `WebAgent/Services/HealthCheckService.cs:106`
- 打印 API 输入校验（降低 500 误报，提升工业调用稳定性）：`WebAgent/Controllers/PrintController.cs:44`, `WebAgent/Controllers/PrintController.cs:90`, `WebAgent/Controllers/PrintController.cs:180`, `WebAgent/Controllers/PrintController.cs:246`
- TCP 半开连接识别与异常快速摘除：`ZL.Print/Transports/TcpConnection.cs:19`, `ZL.Print/Transports/TcpConnection.cs:186`, `ZL.Print/Transports/TcpConnection.cs:205`
- TCP 读写失败显式转为 I/O 错误并触发连接重建路径：`ZL.Print/Transports/TcpConnection.cs:102`, `ZL.Print/Transports/TcpConnection.cs:150`
- 健康检查写库降频（仅状态变化/周期心跳写库）：`WebAgent/Services/HealthCheckService.cs:83`, `WebAgent/Services/HealthCheckService.cs:145`
- 过期日志清理改为间隔执行（避免每轮全表清理）：`WebAgent/Services/HealthCheckService.cs:102`, `WebAgent/Services/HealthCheckService.cs:172`
- 串口链路空引用防护增强：`ZL.Print/Transports/SerialConnection.cs:12`, `ZL.Print/Transports/SerialConnection.cs:66`
- `WebAgent` 高风险 DTO/日志空引用防护增强：`WebAgent/Controllers/PrintController.cs:266`, `WebAgent/Services/LiveLogService.cs:13`, `WebAgent/Controllers/MonitoringController.cs:63`
- P1 收尾完成后，三核心项目 Rebuild 告警已清零（`WebAgent` / `ZL.Print` / `ZL.Print.Sentinel` 均为 `0 warning, 0 error`）

## 3. 工业场景 Auth 结论（API 长稳调用）

结论：**工业 MES/PLC/产线调度系统应优先使用 API Key，不依赖短期登录会话 Token。**

理由（代码依据）：
- API Key 无会话过期问题，适合长期无人值守调用：`WebAgent/Services/Security/ApiKeyService.cs:66`
- Token 已支持长周期或永不过期（`SessionTokenDays <= 0`）：`WebAgent/Services/Security/AuthTokenService.cs:27`

上线建议配置：
- `Security:StrictMode=true`
- 使用环境变量 `ATOMPRINT_API_KEYS` 注入生产密钥（避免写入仓库）
- 每个调用系统独立 key，按角色最小授权（Operator/Admin）

## 4. ZL.Print 多打印机工业级判断

### 当前阶段达到

- 多设备并发隔离、协议隔离、连接类型隔离已具备（连接池键）
- 双向与单向链路行为已区分，避免状态探测造成副作用
- 串口/WinSpool 的关键失败路径可控
- TCP 半开连接场景识别与重连路径更可靠
- 状态面板聚合口径与连接池一致性显著提升
- 健康检查对数据库的持续写压显著降低

### 尚未“完全工业级封顶”的点（建议下一阶段继续）

1. `TcpConnection` 已具备半开识别与摘除，但当前仍是 socket 轮询启发式，建议补充“主动探活 + 失败指标统计”用于弱网场景长期观测。
2. 全仓库仍有较多 nullability 警告（构建可过，但代表潜在 NRE 风险），建议按模块分批清零。
3. `HealthCheckService` 写库压力已显著下降，但大规模设备下的“全量状态轮询 + 全量广播”仍需按设备规模分层节流。

结论：
- **可以进入“受控上线”阶段（Go with guardrails）**。
- 当前核心链路已从“可用”提升到“可工业运行”，但离“长期无人值守最优态”还差一轮稳定性深挖（主要是网络半开检测与 nullability 清零）。

## 5. 下一阶段最小闭环（建议 3~5 天）

1. 为 `TcpConnection` 增加主动探活统计（失败次数、重连次数、平均恢复时长）并输出可观测指标。
2. 清理 `WebAgent` + `ZL.Print` 的高风险 nullability 警告（先处理请求 DTO、核心服务、传输层）。
3. 为多打印机并发打印 + 状态轮询建立最小自动化回归（至少 tcp/serial/winspool 三类），并补一个弱网/断网场景测试。

## 6. 当日增量修复（第二轮）

本轮继续基于代码落地以下稳定性修复：

- Webhook 按 URL 独立容错（单个失败不影响其他通知）：
  - `WebAgent/Services/WebhookService.cs:54`
- 打印失败状态语义修复（仅链路异常标记 `Offline`，避免业务异常误判设备离线）：
  - `ZL.Print/Services/PrinterManager.cs:72`
  - `ZL.Print/Services/PrinterManager.cs:385`
- 串口连接关闭/异常回收强化（关闭即释放句柄，读写失败触发连接重建）：
  - `ZL.Print/Transports/SerialConnection.cs:54`
  - `ZL.Print/Transports/SerialConnection.cs:81`
  - `ZL.Print/Transports/SerialConnection.cs:119`
- 文件链路打开模式修正（设备文件按 `Open`，防止误创建）并补空引用防护：
  - `ZL.Print/Transports/FileConnection.cs:65`
  - `ZL.Print/Transports/FileConnection.cs:95`
- 健康广播计算优化（字典索引替代循环匹配）：
  - `WebAgent/Services/HealthCheckService.cs:132`
- 追踪服务停机噪音收敛（取消异常安静退出）：
  - `WebAgent/Services/PhysicalTracingService.cs:118`

二次实测：
- `StressTester` 默认压测通过（10/10）。
- `StressTester --cross-dpi-test` 通过。
- `stress_test.js`（StrictMode + API Key）通过，`30/30` 成功，平均延迟 `795.90ms`，吞吐 `6.93 req/s`。

## 7. P1 收尾完成确认

新增执行（详细测试）：
- 严格鉴权正反用例：
  - 无 Key -> `401`
  - 错 Key -> `401`
  - 正确 Key -> `200`
- `stress_test.js`（StrictMode + API Key, `60` 请求，`10` 并发）：
  - `60/60` 成功，`0` 失败，成功率 `100%`
  - 平均延迟 `1257.63ms`
  - 吞吐 `7.36 req/s`
- `StressTester` 默认链路、`--cross-dpi-test` 均通过

阶段结论更新：
- P1 收尾已完成，可进入上线前最终变更冻结与生产配置核验阶段。

## 8. 上线冻结执行项（已落地）

- 已新增可重复执行的一键预检脚本：
  - `Tools/Preflight/preflight_release_check.sh`
- 脚本已实跑通过（含仿真打印联调）：
  - `Tools/Preflight/preflight_release_check.sh --with-simulator`
- 详细步骤与结果归档于：
  - `Docs/GoLive_Freeze_Checklist_2026-02-10.md`

## 9. 持续优化（P1+ 第三轮）

本轮针对“工业现场可观测性 + 监控接口性能”继续做了小而实用的增强，不引入新架构：

- 增加连接级稳定性指标（重连次数、传输失败次数、连续失败次数、最近失败时间）：
  - `ZL.Print/Contracts/CommonModels.cs:24`
  - `ZL.Print/Services/PrinterManager.cs:412`
  - `ZL.Print/Services/PrinterManager.cs:657`
- 在打印执行与状态探测路径落地指标计数逻辑：
  - 连接成功计重连：`ZL.Print/Services/PrinterManager.cs:315`
  - 发送成功计任务：`ZL.Print/Services/PrinterManager.cs:374`
  - 传输异常计失败：`ZL.Print/Services/PrinterManager.cs:392`
  - 状态查询失败计失败：`ZL.Print/Services/PrinterManager.cs:482`
- 监控接口由线性匹配改为字典索引（降低多设备场景 CPU 开销），并透出新增指标：
  - `WebAgent/Controllers/MonitoringController.cs:18`
  - `WebAgent/Controllers/MonitoringController.cs:39`
  - `WebAgent/Controllers/MonitoringController.cs:92`

第三轮实测结果：

- 三核心项目构建：
  - `dotnet build ZL.Print/ZL.Print.csproj -v minimal` -> `0 warning, 0 error`
  - `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj -v minimal` -> `0 warning, 0 error`
  - `dotnet build WebAgent/ZL.Print.WebAgent.csproj -v minimal` -> `0 warning, 0 error`
- 严格鉴权正反用例：
  - 无 Key -> `401`
  - 错 Key -> `401`
  - 正确 Key -> `200`
- 高并发压测（StrictMode + API Key）：
  - `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5096/api/print/text --address=127.0.0.1:9100 --total=150 --concurrency=20 --apiKey=mes_key_2026 --timeout=10000`
  - 结果：`150/150` 成功，`0` 失败，平均延迟 `2547.75ms`，吞吐 `7.35 req/s`
- 工具链回归：
  - `dotnet run --project Tools/StressTester/StressTester.csproj` 通过
  - `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test` 通过
- 上线预检复跑：
  - `Tools/Preflight/preflight_release_check.sh --with-simulator` 通过

## 10. 持续优化（P1+ 第四轮：弱网/断网恢复）

本轮新增一键回归脚本，直接验证工业现场最关键的“断链可恢复”能力：

- 新增脚本：`Tools/Preflight/network_recovery_check.sh`
- 覆盖流程：
  1. `StrictMode` 鉴权验证（无 Key=401）
  2. 正常打印成功（基线）
  3. 关闭 `PrinterSimulator` 模拟链路中断
  4. 触发打印失败并校验 `transportFailureCount` 增加
  5. 重启 `PrinterSimulator` 并校验打印恢复
  6. 校验 `reconnectCount`、`totalJobs` 增加

本地实跑结果（2026-02-10）：

- 执行命令：
  - `Tools/Preflight/network_recovery_check.sh`
- 结果摘要：
  - 基线：`reconnect=0, failures=0, jobs=1`
  - 断链后：首轮即出现 `500`，`failures` 增长为 `1`
  - 恢复后：第 `2` 次尝试恢复 `200`，`reconnect=1`，`jobs=2`
  - 结论：断链失败可观测、恢复重连可观测、业务调用可恢复

## 11. 最终上线判定（ZL.Print：多打印机 + 多条码）

本轮新增代码修复（直接影响“多打印 + 多条码”）：

1. `LayoutPrint` 增加连接类型透传，不再固定 `tcp`：
   - `WebAgent/Models/Layout/AtomLayoutModels.cs:55`
   - `WebAgent/Controllers/LayoutController.cs:108`
2. 布局条码渲染支持 `BarcodeType`（`CODE_128/EAN_13/EAN_8/CODE_39/ITF/UPC/CODABAR/QR_CODE/DATA_MATRIX/PDF_417`）：
   - `WebAgent/Services/Layout/LayoutRenderService.cs:557`
   - `WebAgent/Services/Layout/LayoutRenderService.cs:613`

本地实测（2026-02-10）：

- 双打印机并发（`127.0.0.1:9100` + `127.0.0.1:9101`，ZPL/TSPL 混合）：
  - 共 `120` 请求，`120` 个 `200`，成功率 `100%`
  - 连接池统计：`tcp|ZPL|127.0.0.1:9100 totalJobs=60`，`tcp|TSPL|127.0.0.1:9101 totalJobs=60`
- 多条码类型预览（`layout/preview`）：
  - `CODE_128` -> `200`
  - `EAN_13` -> `200`
  - `QR_CODE` -> `200`
  - `DATA_MATRIX` -> `200`
  - `PDF_417` -> `200`
- 非 TCP LayoutPrint（file 通道）：
  - `POST /api/layout/print` with `type=file,address=/tmp/layout_print_file.zpl` -> `200`
  - 输出文件写入成功（非空）

最终判定：

- **Go（可受控上线）**：ZL.Print 当前代码已满足工业 API 场景下的多打印机并发与主流条码打印需求。
- 仍需明确边界（上线说明）：
  1. 1D 条码语义校验（如 EAN 校验位）依赖业务侧输入质量，当前主要在渲染阶段兜底。
  2. `WinSpool` 仍是写优先模型，深度状态回读不作为当前上线阻断项。

## 12. SDK / Demo 上手能力补强

- 已完成 `Tools/SDK_Demo` 与 `Tools/Demo` 的工业化上手改造（SDK v2、双机并发 Demo、一键全链路脚本）。
- 详细分析与执行结果见：
  - `Docs/SDK_Demo_Optimization_2026-02-10.md`

## 13. 轻量队列化打印闭环（本轮新增）

- 已在 `WebAgent` 落地“持久化队列 + 后台重试分发 + 任务状态查询”最小闭环，并与 SDK/压测工具联动验证。
- 详细实现与测试报告见：
  - `Docs/Lightweight_Printing_Execution_2026-02-10.md`

## 14. 轻量调度与归档补强（第二阶段）

为进一步贴近工业现场稳定性，已继续完成以下最小增强：

1. 调度增强（不引入复杂中间件）：
   - `Priority` 高优先级先出队
   - `PartitionKey` 分组调度
   - 分组最小发送间隔限速（`MinIntervalMsPerPartition`）
2. 稳定性增强：
   - `Processing` 超时自动回收（防卡死）
3. 长周期增强：
   - 完成任务归档压缩 `.jsonl.gz` + 主表清理

关键代码：
- `WebAgent/Services/PrintDispatchService.cs`
- `WebAgent/Services/PrintDispatchWorker.cs`
- `WebAgent/Services/PrintDispatchArchiveService.cs`
- `WebAgent/Data/PrintDbContext.cs`

关键实测：
- 优先级顺序验证通过（高优先级后入队但先完成）
- 分组限速验证通过（同分组任务完成间隔符合配置）
- 陈旧 `Processing` 回收验证通过
- 归档压缩与主表清理验证通过

## 15. 协议语义防护与工具链复测（第三阶段）

本轮在不增加复杂中间件的前提下，补齐“协议防护可执行闭环”：

1. 协议 guard 正式接入执行链路：
   - `WebAgent/Services/PrintExecutionService.cs`
2. 运行时配置与注入：
   - `WebAgent/Program.cs`
   - `WebAgent/appsettings.json`
   - `WebAgent/appsettings.Development.json`
3. 多配置同地址的品牌识别修复（优先可识别品牌记录）：
   - `WebAgent/Services/PrintProtocolGuardService.cs`
4. API 错误码收敛（协议不兼容 / 载荷超限返回 400）：
   - `WebAgent/Controllers/PrintController.cs`

针对性实测（`Security__StrictMode=true`, `ProtocolGuard__StrictVendorCompatibility=true`）：

- 无 Key：`401`
- Zebra + ZPL：`200`
- Zebra + TSPL：`400`（明确返回允许协议集合）
- Payload 超限：`400`（明确返回字节上限）

工具链复测（本轮）：

1. `dotnet run --project Tools/StressTester/StressTester.csproj --no-build`：
   - 10/10 任务成功下发
2. `dotnet run --project Tools/StressTester/StressTester.csproj --no-build -- --cross-dpi-test`：
   - 跨 DPI 一致性通过，批量一致性优秀（范围 < 0.05mm）
3. `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5123/api/print/text --address=127.0.0.1:9100 --total=20 --concurrency=5 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=10000 --jobTimeout=20000 --jobPollInterval=300`：
   - 成功 `20/20`
   - 失败 `0`
   - 平均延迟 `838.75ms`
   - 吞吐 `5.48 req/s`

阶段结论更新：
- 协议不兼容与超限场景已具备“可预期快失败”能力，利于工业调用方快速纠错与稳定运行。

## 16. 第四阶段：P1 收尾补强（队列非重试死信 + 分组公平）

新增代码（本轮）：

1. 不可重试异常类型与队列处理：
   - `WebAgent/Services/PrintRequestRejectedException.cs`
   - `WebAgent/Services/PrintProtocolGuardService.cs`
   - `WebAgent/Services/PrintExecutionService.cs`
   - `WebAgent/Services/PrintDispatchService.cs`
   - `WebAgent/Services/PrintDispatchWorker.cs`
2. 分组公平调度配置：
   - `WebAgent/Models/PrintRequestModels.cs`
   - `WebAgent/appsettings.json`
   - `WebAgent/appsettings.Development.json`

行为变化：

1. 协议不兼容、payload 超限、无效 payload、不支持 jobType 等“确定性错误”：
   - 由“按重试策略反复重试”改为“首轮直接 DeadLetter”
2. 队列批次调度：
   - 支持 `MaxConsecutiveJobsPerPartition`，限制单分组连续占用批次

本地实测（2026-02-10）：

1. 非重试死信验证（queued）：
   - Zebra 设备投递 TSPL 任务 -> `DeadLetter`
   - `AttemptCount=1`
2. 公平调度验证：
   - 入队分组：`AAAABB`
   - 完成顺序：`ABABAA`
   - 说明：分组轮转生效
3. 回归压测：
   - `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5125/api/print/text --address=127.0.0.1:9100 --total=30 --concurrency=6 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=10000 --jobTimeout=20000 --jobPollInterval=250`
   - 结果：`30/30` 成功，`0` 失败，平均 `908.17ms`，吞吐 `6.04 req/s`

结论：
- P1 收尾阶段的“无效重试浪费”问题已解决；
- 多分组并行场景的调度公平性进一步增强；
- 当前实现继续保持轻量，不引入额外中间件或复杂调度器。

## 17. 第五阶段：协议矩阵配置化（避免代码发版适配）

本轮新增：

1. `ProtocolGuard` 支持品牌协议覆盖配置（`VendorProtocolOverrides`）：
   - `WebAgent/Services/PrintProtocolGuardService.cs`
2. 校验逻辑优先读取覆盖配置，未命中时回退内置矩阵：
   - `WebAgent/Services/PrintProtocolGuardService.cs`
3. 默认配置补齐：
   - `WebAgent/appsettings.json`
   - `WebAgent/appsettings.Development.json`

实测（2026-02-10）：

- 启用严格模式与覆盖：
  - `ProtocolGuard__StrictVendorCompatibility=true`
  - `ProtocolGuard__VendorProtocolOverrides__Zebra__0=ZPL`
  - `ProtocolGuard__VendorProtocolOverrides__Zebra__1=TSPL`
- 结果：
  - `Zebra + TSPL` -> `200`
  - `Zebra + CPCL` -> `400`，返回 `Allowed: ZPL, TSPL`

结论：
- 品牌差异矩阵具备现场可配置扩展能力，减少“新增机型必须改代码”的维护成本。

配置文档：
- `Docs/WebAgent_Config_Reference_2026-02-10.md`

## 18. 第六阶段：品牌关键词配置化与关键代码可维护性补强

本轮聚焦“长期可维护”，保持轻量实现：

1. 品牌识别关键词可配置覆盖：
   - 新增 `ProtocolGuard:VendorKeywordOverrides`
   - 代码：`WebAgent/Services/PrintProtocolGuardService.cs`
2. 关键代码补充详细中文注释（协议防护、执行、队列调度、状态流转）：
   - `WebAgent/Services/PrintProtocolGuardService.cs`
   - `WebAgent/Services/PrintExecutionService.cs`
   - `WebAgent/Services/PrintDispatchWorker.cs`
   - `WebAgent/Services/PrintDispatchService.cs`
   - `WebAgent/Models/PrintRequestModels.cs`
3. 新增专用参数文档：
   - `Docs/WebAgent_Config_Reference_2026-02-10.md`

验证（2026-02-10）：
- 关键词覆盖：`VendorKeywordOverrides: Zebra -> [acme-zebra-oem]`
- 协议覆盖：`VendorProtocolOverrides: Zebra -> [ZPL]`
- 打印机名：`ACME-Zebra-OEM Model X`
- 结果：
  - `ZPL` -> `200`
  - `TSPL` -> `400`（Allowed: ZPL）

结论：
- 现场新增 OEM 命名设备可通过配置快速适配，不再依赖代码改动。

## 13. 最终冲刺补强（分发运维闭环）_2026-02-10

本轮新增“上线后可运维”能力，保持轻量实现：

1. 队列总览：`GET /api/maintenance/dispatch/overview`
2. 死信重放：`POST /api/maintenance/dispatch/deadletter/replay`
3. 手动回收陈旧 Processing：`POST /api/maintenance/dispatch/recover-stale`
4. Worker 分组限速缓存过期清理（避免长周期运行键膨胀）

代码落地：
- `WebAgent/Services/PrintDispatchService.cs`
- `WebAgent/Controllers/MaintenanceController.cs`
- `WebAgent/Services/PrintDispatchWorker.cs`

回归结果：
- `dotnet build WebAgent/ZL.Print.WebAgent.csproj -v minimal`：通过（0 warning, 0 error）
- `Tools/StressTest/dispatch_ops_smoke_test.sh`：通过
- `Tools/StressTest/sentinel_maintenance_smoke_test.sh`：通过
- `stress_test.js` 并发回归：`30/30` 成功，`0` 失败，成功率 `100%`

配套运维文档：
- `Docs/Dispatch_Operations_Guide_2026-02-10.md`
