# ZL.Print.Sentinel 诊断能力工业化增强评审（代码实审）- 2026-02-10

## 1. 评审范围与方法
- 范围：`ZL.Print.Sentinel` 诊断核心、`WebAgent` 诊断接入链路、`PrinterManager` 运行期耦合点。
- 方法：仅基于代码实审，不以文档声明为依据。
- 关键文件：
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs`
  - `ZL.Print.Sentinel/DiagnosticStrategy.cs`
  - `ZL.Print.Sentinel/Implementations/*.cs`
  - `WebAgent/Services/DiagnosticOrchestrator.cs`
  - `WebAgent/Controllers/MaintenanceController.cs`
  - `WebAgent/Program.cs`
  - `ZL.Print/Services/PrinterManager.cs`

## 2. 结论（先说结论）
`ZL.Print.Sentinel` 已具备“可用”的协议诊断骨架，但距离工业现场“可依赖诊断”还有明显差距：
- 当前更像“能力演示版诊断”，不是“生产可依赖诊断”。
- 主要风险不在“能不能查到一些状态”，而在“状态是否可信、是否会影响主打印链路、失败是否可定位”。

建议：以“小而美瑞士军刀”原则做 P0/P1 收敛，不引入重型架构也能明显提升价值。

## 3. 代码证据级问题清单（按优先级）

### P0-1：诊断策略配置未被完整执行，线上可调参数与实际行为不一致
- 证据：`DiagnosticStrategy` 有 `EnableProbing/EnableFallback/GlobalTimeoutMs/EnableHeartbeat/EnableResponseNormalization`，但实际仅 `RetryCount` 在基类生效。
  - `ZL.Print.Sentinel/DiagnosticStrategy.cs:113`
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs:150`
- 证据：`RunFullDiagnosticAsync` 固定先探测能力，没有读取 `EnableProbing`。
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs:90`
- 证据：各协议仍大量使用硬编码超时（1000/1500/2000ms），未统一走 `GlobalTimeoutMs`。
  - `ZL.Print.Sentinel/Implementations/ZplDiagnostic.cs:55`
  - `ZL.Print.Sentinel/Implementations/TsplDiagnostic.cs:55`
  - `ZL.Print.Sentinel/Implementations/CpclDiagnostic.cs:52`
  - `ZL.Print.Sentinel/Implementations/EscPosDiagnostic.cs:48`
- 影响：现场无法通过系统参数可靠调优诊断行为（误以为改了配置，实际无效）。

### P0-2：后台健康探测可能与主打印争锁，造成延迟或卡顿感
- 证据：后台监控拿到打印机锁后，在锁内执行 `StatusInspector`。
  - `ZL.Print/Services/PrinterManager.cs:233`
  - `ZL.Print/Services/PrinterManager.cs:248`
- 证据：`StatusInspector` 直接调用 Sentinel 传感器查询，无超时保护。
  - `WebAgent/Program.cs:97`
  - `WebAgent/Program.cs:106`
- 证据：单次查询可能触发多命令+重试+退避（最坏数秒级）。
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs:156`
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs:167`
- 影响：产线高峰时，状态探测可能拖慢打印任务（用户体感“偶发卡住”）。

### P0-3：诊断数据“可用性语义”不清，存在把“不支持/未知”误当“0值正常”的风险
- 证据：`RunFullDiagnosticAsync` 按 `ProbeLevel` 决定是否读取里程，而不是按 `SupportsOdometer`。
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs:115`
- 证据：ESC/POS Level3 探测直接返回 `true`，但声明不支持里程，里程返回空对象（默认 0）。
  - `ZL.Print.Sentinel/Implementations/EscPosDiagnostic.cs:27`
  - `ZL.Print.Sentinel/Implementations/EscPosDiagnostic.cs:73`
  - `ZL.Print.Sentinel/Implementations/EscPosDiagnostic.cs:140`
- 证据：CPCL 也声明不支持里程，但返回默认空对象。
  - `ZL.Print.Sentinel/Implementations/CpclDiagnostic.cs:28`
  - `ZL.Print.Sentinel/Implementations/CpclDiagnostic.cs:158`
- 影响：维护人员可能误判设备寿命和保养窗口。

### P0-4：完整诊断接口重复探测，增加时延和链路噪音
- 证据：Controller 先手动探测一次，再调用 `RunFullDiagnosticAsync`（内部再次探测）。
  - `WebAgent/Controllers/MaintenanceController.cs:353`
  - `WebAgent/Controllers/MaintenanceController.cs:357`
  - `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs:90`
- 影响：诊断时长增加，且对老旧设备额外施压。

### P1-1：大量 `catch { }` 吞异常，现场问题难复盘
- 典型证据：
  - `ZL.Print.Sentinel/Implementations/ZplDiagnostic.cs:64`
  - `ZL.Print.Sentinel/Implementations/TsplDiagnostic.cs:76`
  - `ZL.Print.Sentinel/Implementations/CpclDiagnostic.cs:138`
  - `ZL.Print.Sentinel/Implementations/EscPosDiagnostic.cs:120`
- 影响：只能看到“失败”，看不到“为什么失败”（超时/协议不兼容/报文异常/链路抖动）。

### P1-2：高风险维护命令“写入即成功”，缺乏确认与保护
- 证据：`Calibrate/FactoryReset/ClearBuffer` 多处直接 `Write` 后返回 `true`。
  - `ZL.Print.Sentinel/Implementations/ZplDiagnostic.cs:175`
  - `ZL.Print.Sentinel/Implementations/TsplDiagnostic.cs:188`
  - `ZL.Print.Sentinel/Implementations/CpclDiagnostic.cs:176`
- 影响：现场会出现“API 返回成功但设备没执行/执行失败”的争议，且重置类命令缺乏二次保护。

### P1-3：遥测链路仍是空实现，无法沉淀品牌兼容矩阵
- 证据：仅日志，不真实上报；上传接口固定返回 Sent=true。
  - `WebAgent/Services/TelemetryService.cs:44`
  - `WebAgent/Controllers/MaintenanceController.cs:400`
- 影响：无法形成“真实设备-固件-协议-错误码”的资产沉淀。

### P1-4：License 与硬件指纹机制存在长期可维护风险（诊断产品化相关）
- 证据：默认签名密钥硬编码回退。
  - `ZL.Print.Sentinel/Licensing/LicenseManager.cs:20`
  - `ZL.Print.Sentinel/Licensing/LicenseManager.cs:112`
- 证据：硬件指纹取“首个可用网卡”，在云主机/多网卡环境可能漂移。
  - `ZL.Print.Sentinel/Core/HardwareIdProvider.cs:58`
- 影响：授权稳定性与安全性不足，后期商用容易出现“误过期/误失效/可伪造”。

## 4. 面向真实场景的增强方向（不重设计）

### 场景A：产线停线时，运维需要 3 分钟定位故障
要增强：
- 输出统一错误分类码（如 `TIMEOUT/UNSUPPORTED/MALFORMED_RESPONSE/TRANSPORT_DOWN`）。
- 每次诊断保留“命令级执行轨迹”到 `RawData`（命令、耗时、结果码，不存敏感原文）。
- 失败必须区分“设备不支持”与“暂时读不到”。

### 场景B：多品牌混合部署，协议兼容差异明显
要增强：
- 将品牌差异从硬编码 `Contains` 升级为轻量 Profile（JSON 配置即可，不上复杂规则引擎）。
- Probe 阶段记录 `VendorConfidence`，避免低置信度下执行高风险命令。

### 场景C：远程支持与售后
要增强：
- 生成“诊断快照包”（设备指纹、关键状态、错误分类、最近N次失败摘要），便于售后直接复现。
- 维护命令增加安全门：`RequireForce=true` + `RiskLevel` 明示。

### 场景D：长期运行与稳定性
要增强：
- 背景健康探测设置硬上限（例如 300~500ms）和冷却时间，绝不阻塞主打印锁。
- 失败计数与退避策略对齐 `PrinterManager`，避免“诊断抖动导致状态噪声”。

## 5. 建议实施路线（小步快跑）

### P0（建议 3~5 天完成）
1. 让策略“真的生效”
- 在 `DiagnosticProviderBase` 引入统一 `ExecuteCommandAsync`，集中应用 `GlobalTimeoutMs/RetryCount/EnableProbing`。
- 如果 `EnableProbing=false`，直接按能力声明执行最小诊断路径。

2. 保障主链路优先级
- `StatusInspector` 增加硬超时与快速失败（超时返回空摘要，不抛阻塞异常）。
- 背景探测从“每轮全量”改为“按设备冷却窗口采样”。

3. 修正数据语义
- 新增 `DataAvailability`（`Available/Unsupported/Unavailable/Timeout`）并用于里程与传感器结果。
- ESC/POS 的 Level3 探测改为 `false`；不支持项显式标注 `Unsupported`，禁止用默认 0 伪装。

4. 去掉重复探测
- `diagnostic/full` 只保留一次探测；Controller 复用 `RunFullDiagnosticAsync` 输出的上下文。

### P1（建议 1~2 周完成）
1. 异常可观测性
- 替换 `catch { }` 为结构化日志（含协议、命令、超时、异常类别）。
- 为 API 返回补充 `ErrorCode`，前端按码展示。

2. 维护命令安全化
- 高风险命令加入确认参数与审计日志（谁在何时对哪台设备做了什么）。
- 返回值从 `bool` 升级为 `OperationResult`（`Accepted/Executed/Failed/Unsupported`）。

3. 兼容矩阵沉淀
- Telemetry 最小落地：先本地落库（Outbox），后续再异步上传。
- 形成 `品牌-型号-固件-命令支持率` 报表。

### P2（按商业节奏推进）
- 预测性维护（趋势而非单点）：打印头温升趋势、失败率趋势、切刀寿命预测。
- 远程诊断工单闭环：一键导出诊断包、工单引用、回放工具。

## 6. 测试补强建议（针对诊断）
当前诊断链路缺少针对性自动化测试，建议最小补齐：
1. 协议契约测试
- 针对 `ZPL/TSPL/CPCL/ESC-POS` 的探测、指纹、状态解析分别做输入输出断言。

2. 故障注入测试
- 基于 `Tools/PrinterSimulator` 注入：超时、半包、乱序、非法字节、慢响应。

3. 长稳测试
- 24h 循环运行：打印任务 + 周期诊断并发，观察锁等待、失败率、平均时延。

4. 回归门禁
- 至少把“策略生效、不卡打印、不误判0值”作为发布前必过项。

## 7. 最小可落地价值总结
如果只做 P0，不做大改，也能立即解决三类核心痛点：
- 诊断结果更可信（避免误判）
- 打印主链路更稳（避免诊断拖慢生产）
- 现场排障更快（失败原因可见）

这三点是 `ZL.Print.Sentinel` 从“有功能”走向“有行业价值”的关键跃迁。

## 8. 本轮实施进度（已完成）
已按 P0 顺序完成首轮落地：
1. 策略生效与统一超时
- `DiagnosticProviderBase` 增加策略开关落地（`EnableProbing/EnableFallback/GlobalTimeoutMs`）与统一超时解析。
2. 主链路优先
- `DiagnosticOrchestrator` 增加轻量健康探测路径（瞬时 provider + 快速超时 + 无探测 + 无重试）。
- `Program` 的 `StatusInspector` 改为走轻量路径，减少后台状态探测对打印锁的占用时间。
3. 数据可用性语义
- 增加 `DataAvailability`，并在四个协议实现中落地 `Available/Unsupported/Unavailable/Timeout`。
- 修正 ESC/POS Level3 探测返回，避免误判高级能力。
4. 去重探测
- `MaintenanceController` 的 `diagnostic/full` 去掉重复 `ProbeCapabilitiesAsync`，只保留一次完整诊断。
5. 可观测性补强（轻量 P1）
- Probe 失败命令会写入 `DiagnosticContext.FailedCommands`，并最终输出到 `RawData["FailedCommands"]`，便于现场排障。
6. 老环境参数补齐
- `DbSeeder` 从“仅空表初始化”升级为“缺项补齐”，老版本升级后也能直接看到新增 `Diagnostic.*` 参数。
7. 维护命令安全化与错误码标准化（轻量 P1）
- `diagnostic/self-test`、`diagnostic/clear-buffer`、`diagnostic/factory-reset` 已落地。
- `clear-buffer/factory-reset` 增加 `Force + Confirmation` 双保险，避免误操作。
- 诊断相关接口失败返回 `ErrorCode`，便于前端/MES 做自动判定与告警路由。
8. 诊断参数热同步增强
- `ConfigController` 在保存/删除 `Diagnostic.*` 参数后立即触发同步。
- 新增 `DiagnosticSettingsWatcherService`，每 20 秒轮询兜底外部改库场景。

对应核心代码文件：
- `ZL.Print.Sentinel/DiagnosticModels.cs`
- `ZL.Print.Sentinel/Core/DiagnosticProviderBase.cs`
- `ZL.Print.Sentinel/Implementations/ZplDiagnostic.cs`
- `ZL.Print.Sentinel/Implementations/TsplDiagnostic.cs`
- `ZL.Print.Sentinel/Implementations/CpclDiagnostic.cs`
- `ZL.Print.Sentinel/Implementations/EscPosDiagnostic.cs`
- `WebAgent/Services/DiagnosticOrchestrator.cs`
- `WebAgent/Program.cs`
- `WebAgent/Controllers/MaintenanceController.cs`
- `WebAgent/Controllers/ConfigController.cs`
- `WebAgent/Services/DiagnosticSettingsWatcherService.cs`
- `WebAgent/Services/DbSeeder.cs`

## 9. 本轮联调验证（已执行）
联调环境：
- `Tools/PrinterSimulator` 端口 `19100`
- `WebAgent` 开发环境本地启动（监听 `http://localhost:5056`）

验证请求（均携带 `X-Atom-ApiKey`）：
1. `POST /api/maintenance/diagnostic/self-test`（ZPL）-> 成功，`success=true`
2. `POST /api/maintenance/diagnostic/factory-reset`（无确认）-> 失败，`errorCode=SENTINEL_SAFETY_CONFIRMATION_REQUIRED`
3. `POST /api/maintenance/diagnostic/factory-reset`（`Force=true, Confirmation=FACTORY_RESET`）-> 成功
4. `POST /api/maintenance/diagnostic/clear-buffer`（无确认）-> 失败，`errorCode=SENTINEL_SAFETY_CONFIRMATION_REQUIRED`
5. `POST /api/maintenance/diagnostic/clear-buffer`（`Force=true, Confirmation=CLEAR_BUFFER`）-> 成功
6. `POST /api/maintenance/diagnostic/calibrate`（ESC/POS）-> 失败，`errorCode=SENTINEL_CAPABILITY_UNSUPPORTED`

验证结论：
- 安全确认机制生效。
- 错误码可稳定返回。
- 新增维护接口在模拟器场景下闭环可用。

## 10. 自动化冒烟脚本（新增）
脚本路径：
- `Tools/StressTest/sentinel_maintenance_smoke_test.sh`

执行命令：
- `Tools/StressTest/sentinel_maintenance_smoke_test.sh`

脚本覆盖点：
1. 启动 `PrinterSimulator` + `WebAgent`（Development）并等待就绪。
2. 修改 `Diagnostic.TimeoutMs` 后校验热同步日志增加（验证无重启生效）。
3. 校验 `factory-reset/clear-buffer` 的二次确认保护。
4. 校验 `self-test` 成功路径。
5. 校验 `ESC/POS calibrate` 的 `SENTINEL_CAPABILITY_UNSUPPORTED` 返回。
