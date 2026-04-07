# AtomPrint 轻量级打印实施与验证报告_2026-02-10

## 1. 本轮目标

围绕工业 API 打印场景，落地最小但可靠的“轻量队列化打印”闭环：

1. 请求持久化（进程重启不丢单）
2. 后台分发（避免前台调用长阻塞）
3. 失败重试与死信（可恢复、可观测）
4. API 长期稳定调用（API Key 优先，Token 兼容）
5. Demo/SDK/压测工具可直接验证闭环

## 2. 关键改动（代码）

### 2.1 持久化分发表（轻量队列）

- 新增分发表模型与索引：
  - `WebAgent/Data/PrintDbContext.cs`
  - `PrintDispatchJob`（`TaskId` 唯一）
  - 状态机：`Queued/Processing/Success/DeadLetter`
- 启动时自动建表建索引：
  - `WebAgent/Program.cs`
  - `PrintDispatchJobs` + 3 个索引（TaskId 唯一、状态+重试时间、创建时间）

### 2.2 队列服务与后台 Worker

- 新增分发服务（入队幂等、状态更新、指数退避、日志同步）：
  - `WebAgent/Services/PrintDispatchService.cs`
- 新增后台分发 Worker（拉取 -> 执行 -> 成功/重试/死信）：
  - `WebAgent/Services/PrintDispatchWorker.cs`
- 新增统一执行服务，复用打印执行逻辑，避免控制器与 Worker 逻辑分叉：
  - `WebAgent/Services/PrintExecutionService.cs`

### 2.3 Print API 改造（可配置 inline/queued）

- 抽离请求模型并支持 `DispatchMode`（`inline|queued`）：
  - `WebAgent/Models/PrintRequestModels.cs`
- `PrintController` 支持：
  1. 同步执行（inline）
  2. 入队执行（queued）
  3. 查询任务状态 `GET /api/print/jobs/{taskId}`
  - `WebAgent/Controllers/PrintController.cs`
- 默认分发策略配置：
  - `WebAgent/appsettings.json`
  - `WebAgent/appsettings.Development.json`
  - 默认 `DispatchMode=queued`

### 2.4 Auth 稳定性收敛（工业场景）

- `AuthorizeApiKey` 升级为：
  - API Key 优先
  - Bearer Token 兼容
  - 严格模式下无有效凭证返回 `401`
  - `WebAgent/Attributes/AuthorizeApiKeyAttribute.cs`

这满足工业调用“长期稳定不依赖短会话”的要求：设备/系统调用可持续使用 API Key，管理端可继续使用 Token。

### 2.5 SDK 与测试工具联动

- SDK 增加 `dispatchMode`、任务查询与等待：
  - `Tools/SDK_Demo/atomprint-sdk.js`
  - `WebAgent/wwwroot/atomprint-sdk.js`
- SDK Demo 页面增加默认分发模式与“等待任务完成”：
  - `Tools/SDK_Demo/index.html`
- 压测脚本支持队列模式与最终状态等待：
  - `Tools/StressTest/stress_test.js`
  - 新参数：`--dispatchMode --waitJob --jobTimeout --jobPollInterval`

## 3. 实测结果（代码+命令）

### 3.1 构建

- `dotnet build WebAgent/ZL.Print.WebAgent.csproj -v minimal` -> `0 warning, 0 error`
- `dotnet build ZL.Print/ZL.Print.csproj -v minimal` -> `0 warning, 0 error`
- `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj -v minimal` -> `0 warning, 0 error`

### 3.2 队列链路与鉴权

联调环境：
- `PrinterSimulator`：`9100` + `9101`
- `WebAgent`：`5110`
- `Security__StrictMode=true`
- `ATOMPRINT_API_KEYS=\"MES:mes_key_2026:Operator;ADMIN:admin_key_2026:Admin\"`

结果：
- 无 Key 调用 `POST /api/print/text` -> `401`
- 有 Key 调用 `POST /api/print/text` -> `200`
- 入队返回 `taskId`，`GET /api/print/jobs/{taskId}` 最终状态 -> `Success`

### 3.3 压测（队列模式 + 等待最终状态）

命令：
`node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5110/api/print/text --address=127.0.0.1:9100 --total=40 --concurrency=8 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --jobTimeout=30000 --jobPollInterval=500 --timeout=10000`

结果：
- `40/40` 成功，`0` 失败
- 成功率：`100%`
- 平均延迟：`1319.17ms`
- 吞吐：`5.62 req/s`

### 3.4 工具链回归

- `dotnet run --project Tools/StressTester/StressTester.csproj --no-build` -> 通过
- `dotnet run --project Tools/StressTester/StressTester.csproj --no-build -- --cross-dpi-test` -> 通过
- `dotnet run --project Tools/Demo/ZL.Print.Demo.csproj --no-build -- --mode=multi --count=20 --concurrency=4 --a1=127.0.0.1:9100 --p1=ZPL --a2=127.0.0.1:9101 --p2=TSPL` -> `success=20, failed=0`

## 4. 阶段结论（对标 BarTender 的务实判断）

已达成：
1. API 受理与打印执行解耦，避免调用方长阻塞
2. 失败重试与死信具备，现场异常可恢复、可定位
3. 多打印机多协议路径在当前测试场景下稳定
4. 工业调用建议路径清晰：`StrictMode=true + API Key`

仍与“BarTender 级全面能力”有差距（非本轮阻断）：
1. 任务调度高级策略（优先级、限速、分组隔离）尚未完整
2. 更深的设备协议语义校验与品牌差异矩阵仍需持续补齐
3. 长周期运行下的队列归档与历史压缩策略待增强

结论：
- 当前实现满足“轻量、稳定、可上线”的阶段目标，可用于工业 API 打印受控上线。

## 5. 第二阶段补强（逐步实现）_2026-02-10

本阶段按“小而美的瑞士军刀”原则继续补齐三项核心能力：

### 5.1 调度能力（Priority + Partition + RateLimit）

已落地：
- 队列模型新增 `Priority` 与 `PartitionKey`：
  - `WebAgent/Data/PrintDbContext.cs`
- 拉取顺序改为“高优先级优先”：
  - `WebAgent/Services/PrintDispatchService.cs`
- Worker 增加分组最小间隔限速（每 `PartitionKey`）：
  - `WebAgent/Services/PrintDispatchWorker.cs`
- API 请求支持 `priority/partitionKey` 透传：
  - `WebAgent/Models/PrintRequestModels.cs`
  - `WebAgent/Controllers/PrintController.cs`

### 5.2 稳定性（Processing 超时回收）

已落地：
- 增加 `ProcessingTimeoutSeconds` 与 `RecoveryIntervalSeconds`
- Worker 周期执行“陈旧 Processing 任务回收”：
  - `WebAgent/Services/PrintDispatchService.cs` `RecoverStaleProcessingJobsAsync`
  - `WebAgent/Services/PrintDispatchWorker.cs`

效果：
- 进程异常中断后，长期卡在 `Processing` 的任务可自动回到 `Queued` 继续执行。

### 5.3 历史归档与压缩

已落地：
- 新增归档后台服务：
  - `WebAgent/Services/PrintDispatchArchiveService.cs`
- 对完成任务（`Success/DeadLetter`）按保留天数归档为 `.jsonl.gz`，随后从主表删除。
- 支持配置：
  - `ArchiveEnabled`
  - `ArchiveIntervalSeconds`
  - `ArchiveRetentionDays`
  - `ArchiveBatchSize`
  - `ArchiveDirectory`

### 5.4 SDK/工具联动

已落地：
- SDK 增加 `priority/partitionKey`：
  - `Tools/SDK_Demo/atomprint-sdk.js`
  - `WebAgent/wwwroot/atomprint-sdk.js`
- 压测工具支持 `--priority --partitionKey`：
  - `Tools/StressTest/stress_test.js`
- Demo 页面可直接设置优先级与分组键：
  - `Tools/SDK_Demo/index.html`

### 5.5 针对性实测结果

1. 优先级顺序：
- 低优先级先入队，高优先级后入队，最终高优先级先完成（`PRIORITY_ORDER_OK=true`）

2. 分组限速：
- `MinIntervalMsPerPartition=1000` 下，同分组连续任务完成时间间隔约 `1462ms` 与 `1021ms`（`RATE_LIMIT_OK=true`）

3. Processing 回收：
- 人工注入陈旧 `Processing` 状态后，任务自动恢复并成功完成（`STALE_FINAL_STATUS=Success`）

4. 归档压缩：
- `DeadLetter` 任务改为历史时间后，归档周期触发：
  - 主表行数清零：`ARCHIVE_POST_ROW_COUNT=0`
  - 归档文件生成：`ARCHIVE_POST_FILE_COUNT=1`

## 6. 第三阶段补强（协议语义与品牌矩阵）_2026-02-10

本阶段聚焦“设备协议语义校验 + 失败快反馈”，保持轻量设计，不引入重型规则引擎。

### 6.1 已落地能力

1. 协议防护正式接入执行链路：
- `WebAgent/Services/PrintExecutionService.cs`
- 文本/模板：发送前做协议规范化（ZPL/TSPL/CPCL）
- PDF/图片：发送前做 payload 大小限制校验

2. 品牌-协议矩阵校验：
- `WebAgent/Services/PrintProtocolGuardService.cs`
- 品牌关键词识别（Zebra/TSC/Honeywell/Godex/SATO/Epson）
- 多配置同地址场景下，优先选择可识别品牌配置，避免误判

3. 配置与注入：
- `WebAgent/Program.cs`
- `WebAgent/appsettings.json`
- `WebAgent/appsettings.Development.json`

4. API 错误码语义修正：
- `WebAgent/Controllers/PrintController.cs`
- 协议不兼容与 payload 超限由 `500` 调整为 `400`，便于调用方快速修正

### 6.2 针对性实测（严格模式）

联调配置：
- `Security__StrictMode=true`
- `ProtocolGuard__StrictVendorCompatibility=true`
- `ProtocolGuard__MaxPayloadBytes=64`
- API: `http://127.0.0.1:5122`

结果：
1. 无 Key 调用 -> `401`
2. ZPL 兼容调用 -> `200`
3. Zebra 设备 + TSPL 请求 -> `400`（明确返回不兼容原因）
4. 超过 payload 限制 -> `400`（明确返回超限字节）

结论：
- “不兼容/不可执行”场景可在入口快速失败，不再混淆为内部故障。

## 7. 工具链详细复测（本轮）

1. `Tools/StressTester`
- 命令：`dotnet run --project Tools/StressTester/StressTester.csproj --no-build`
- 结果：10/10 任务下发成功

2. `Tools/StressTester` 跨 DPI
- 命令：`dotnet run --project Tools/StressTester/StressTester.csproj --no-build -- --cross-dpi-test`
- 结果：跨 DPI 一致性通过，批量一致性优秀（范围 < 0.05mm）

3. `Tools/StressTest/stress_test.js`
- 命令：`node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5123/api/print/text --address=127.0.0.1:9100 --total=20 --concurrency=5 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=10000 --jobTimeout=20000 --jobPollInterval=300`
- 结果：`20/20` 成功，`0` 失败，成功率 `100%`，平均延迟 `838.75ms`，吞吐 `5.48 req/s`

## 8. 与 BarTender 差距的当前状态（更新）

1. 任务调度高级策略（优先级、限速、分组隔离）：
- 已完成优先级/分组/最小间隔限速
- 待补：更细粒度“队列组隔离 + 配额策略”

2. 设备协议语义校验与品牌矩阵：
- 已完成基础品牌矩阵 + 协议兼容校验 + 命令规范化
- 待补：品牌型号级差异矩阵（按固件/机型细化）

3. 长周期归档与历史压缩：
- 已完成完成态任务归档 `.jsonl.gz` + 主表清理
- 待补：按时间窗分片、查询索引与归档回放工具

## 9. 第四阶段补强（不可重试快失败 + 分组公平调度）_2026-02-10

### 9.1 不可重试错误直达 DeadLetter

已落地：
- 新增不可重试异常类型：
  - `WebAgent/Services/PrintRequestRejectedException.cs`
- 协议不兼容 / payload 超限统一抛出不可重试异常：
  - `WebAgent/Services/PrintProtocolGuardService.cs`
- 队列 worker 对不可重试异常不再指数重试，直接 DeadLetter：
  - `WebAgent/Services/PrintDispatchWorker.cs`
  - `WebAgent/Services/PrintDispatchService.cs` `MarkDeadLetterAsync`

价值：
- 避免同一错误在现场连续重试占用队列资源。

### 9.2 分组公平调度（轻量）

已落地：
- 新增配置 `PrintDispatch:MaxConsecutiveJobsPerPartition`（默认 `2`）：
  - `WebAgent/Models/PrintRequestModels.cs`
  - `WebAgent/appsettings.json`
  - `WebAgent/appsettings.Development.json`
- Worker 在批次内按分组做轻量轮转，限制单分组连续占用：
  - `WebAgent/Services/PrintDispatchWorker.cs`

价值：
- 在多产线分组同时入队时，降低单分组“霸占队列”概率。

### 9.3 本轮实测结果

1. 非重试死信验证（queued + Zebra/TSPL 不兼容）：
- 最终状态：`DeadLetter`
- 尝试次数：`1`（不再重试）

2. 分组公平调度验证（`MaxConsecutiveJobsPerPartition=1`）：
- 入队分组序列：`AAAABB`
- 完成分组序列：`ABABAA`
- 结果：公平轮转生效

3. 回归压测：
- `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5125/api/print/text --address=127.0.0.1:9100 --total=30 --concurrency=6 --apiKey=mes_key_2026 --dispatchMode=queued --waitJob=true --timeout=10000 --jobTimeout=20000 --jobPollInterval=250`
- 结果：`30/30` 成功，`0` 失败，平均延迟 `908.17ms`，吞吐 `6.04 req/s`

## 10. 第五阶段补强（品牌协议矩阵可配置覆盖）_2026-02-10

为避免“每新增品牌/机型都要改代码发版”，在 `ProtocolGuard` 增加最小配置覆盖能力：

已落地：
1. `ProtocolGuardOptions` 新增 `VendorProtocolOverrides`：
- `WebAgent/Services/PrintProtocolGuardService.cs`
2. 协议兼容判断优先使用覆盖配置，未配置时回退内置矩阵：
- `WebAgent/Services/PrintProtocolGuardService.cs`
3. 默认配置补齐空对象（保持现有行为不变）：
- `WebAgent/appsettings.json`
- `WebAgent/appsettings.Development.json`

实测（严格模式）：
- 覆盖配置：`Zebra -> [ZPL, TSPL]`
- `Zebra + TSPL`：`200`（放行）
- `Zebra + CPCL`：`400`（拒绝，返回 Allowed: ZPL, TSPL）

结论：
- 品牌协议差异矩阵已具备“配置驱动”扩展能力，后续现场适配不需改代码。

参数说明文档：
- `Docs/WebAgent_Config_Reference_2026-02-10.md`

## 11. 第六阶段补强（品牌关键词配置化 + 关键代码注释）_2026-02-10

已落地：
1. 品牌关键词支持配置覆盖：
- `ProtocolGuard:VendorKeywordOverrides`
- 关键代码：`WebAgent/Services/PrintProtocolGuardService.cs`

2. 关键链路补充详细中文注释：
- 协议防护：`WebAgent/Services/PrintProtocolGuardService.cs`
- 执行入口：`WebAgent/Services/PrintExecutionService.cs`
- 队列调度：`WebAgent/Services/PrintDispatchWorker.cs`
- 状态流转：`WebAgent/Services/PrintDispatchService.cs`
- 调度参数模型：`WebAgent/Models/PrintRequestModels.cs`

3. 配置参数专用文档：
- `Docs/WebAgent_Config_Reference_2026-02-10.md`

实测：
- 使用 `VendorKeywordOverrides` 将 `ACME-Zebra-OEM` 识别为 `Zebra`
- 并结合 `VendorProtocolOverrides`（`Zebra -> ZPL`）验证：
  - `ZPL` 请求 -> `200`
  - `TSPL` 请求 -> `400`（返回 `Allowed: ZPL`）

## 12. 第七阶段补强（队列运维闭环）_2026-02-10

围绕“上线后可运维、可恢复、可观测”补充三项轻量能力：

1. 队列总览接口（Admin）
- `GET /api/maintenance/dispatch/overview`
- 输出队列核心指标：`queued/processing/deadLetter/dueQueued/staleProcessing/topQueuedPartitions`
- 代码：`WebAgent/Services/PrintDispatchService.cs`、`WebAgent/Controllers/MaintenanceController.cs`

2. 死信重放接口（Admin）
- `POST /api/maintenance/dispatch/deadletter/replay`
- 支持按 `taskId` 单条重放，或按 `limit` 批量重放（1-200）
- 代码：`WebAgent/Services/PrintDispatchService.cs`、`WebAgent/Controllers/MaintenanceController.cs`

3. 手动回收陈旧 Processing（Admin）
- `POST /api/maintenance/dispatch/recover-stale`
- 用于现场快速恢复“卡在 Processing”的任务
- 代码：`WebAgent/Controllers/MaintenanceController.cs`

补充稳定性修复：
- Worker 分组限速缓存增加过期清理，避免长周期运行键集合持续增长：
  - `WebAgent/Services/PrintDispatchWorker.cs`

### 12.1 本阶段实测

1. 新增分发运维脚本：
- `Tools/StressTest/dispatch_ops_smoke_test.sh`
- 结果：通过（覆盖总览、死信重放、回收接口）

2. Sentinel 运维脚本回归：
- `Tools/StressTest/sentinel_maintenance_smoke_test.sh`
- 结果：通过

3. 打印主链路回归：
- `node Tools/StressTest/stress_test.js --url=http://127.0.0.1:5079/api/print/text --address=127.0.0.1:19102 --total=30 --concurrency=6 --dispatchMode=queued --waitJob=true --jobTimeout=20000 --jobPollInterval=250 --apiKey=dev_local_api_key_change_it --timeout=8000`
- 结果：`30/30` 成功，`0` 失败，成功率 `100%`，平均延迟 `994.90ms`，吞吐 `5.59 req/s`

结论：
- 在保持“小而美”前提下，队列已具备“可看、可救、可恢复”的最小运维闭环，可支撑受控上线。
