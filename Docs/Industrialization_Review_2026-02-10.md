# AtomPrint 工业化上线前代码审查报告（2026-02-10）

> 审查对象：`WebAgent`、`ZL.Print`、`ZL.Print.Sentinel`  
> 审查原则：只看代码与可复现运行结果，不以文档结论代替代码事实。  
> 设计哲学：不过度设计，优先“小而美、可落地、可上线”。

## 1. 审查方式与证据范围

- 代码扫描：三大核心项目共 `109` 个 `.cs` 文件（`WebAgent 48`、`ZL.Print 45`、`ZL.Print.Sentinel 16`）。
- 构建验证：
  - `dotnet build WebAgent/ZL.Print.WebAgent.csproj` -> `0 warning / 0 error`
  - `dotnet build ZL.Print/ZL.Print.csproj` -> `0 warning / 0 error`
  - `dotnet build ZL.Print.Sentinel/ZL.Print.Sentinel.csproj` -> `0 warning / 0 error`
- 运行验证：
  - `dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test`
  - 结果：测试最终通过，但日志中大量 `Dimensions exceed error budget` 告警（与误差换算实现不一致，见问题 P1-06）。

## 2. 总体结论（上线判断）

- 当前代码可编译、可运行，但存在若干 **上线阻断级别（P0）** 风险，主要集中在认证鉴权与接口暴露。
- 建议：先完成 P0，再上线；P1 可在上线前后 1 周内完成。

## 3. P0（上线阻断，必须先修）

### P0-01 认证可伪造，等价于无认证
- 代码证据：
  - `WebAgent/Controllers/AuthController.cs:29` 明文密码比较。
  - `WebAgent/Controllers/AuthController.cs:38` token 直接拼接 `username:role`。
  - `WebAgent/Attributes/AuthorizeRoleAttribute.cs:25`、`WebAgent/Attributes/AuthorizeRoleAttribute.cs:31` 只解析 header 字符串。
  - `WebAgent/Program.cs:143` 仅 `UseAuthorization()`，没有真正认证中间件。
- 实际风险：任意客户端可伪造 `Authorization: any:Admin` 获得管理员权限。
- 最小改造建议（不做重架构）：
  - 增加一个轻量签名 token（HMAC + 过期时间），服务端验证签名与过期。
  - 保留现有角色模型，不引入复杂 OAuth/JWT 基础设施。

### P0-02 API Key 严格模式默认关闭，且默认密钥硬编码
- 代码证据：
  - `WebAgent/appsettings.json:10` `StrictMode: false`
  - `WebAgent/appsettings.json:12`、`WebAgent/appsettings.json:13` 明文默认 key
  - `WebAgent/Attributes/AuthorizeApiKeyAttribute.cs:19`、`WebAgent/Attributes/AuthorizeApiKeyAttribute.cs:20` 严格模式关闭即放行
- 实际风险：被 `[AuthorizeApiKey]` 标记的接口在默认配置下可匿名访问。
- 最小改造建议：
  - 生产环境强制 `StrictMode=true`。
  - API Key 从环境变量或密钥管理注入，删除仓库默认 key。

### P0-03 关键控制接口大量未加鉴权
- 代码证据（示例）：
  - `WebAgent/Controllers/IoTriggerController.cs:22`、`WebAgent/Controllers/IoTriggerController.cs:29`、`WebAgent/Controllers/IoTriggerController.cs:66`
  - `WebAgent/Controllers/ModbusConfigController.cs:19`、`WebAgent/Controllers/ModbusConfigController.cs:26`、`WebAgent/Controllers/ModbusConfigController.cs:82`
  - `WebAgent/Controllers/MaintenanceController.cs:46`、`WebAgent/Controllers/MaintenanceController.cs:159`、`WebAgent/Controllers/MaintenanceController.cs:214`、`WebAgent/Controllers/MaintenanceController.cs:429`
  - `WebAgent/Controllers/MonitoringController.cs:23`
  - `WebAgent/Controllers/AnalysisController.cs:19`
  - `WebAgent/Controllers/PrintController.cs:163`
  - `WebAgent/Controllers/ConfigController.cs:20`、`WebAgent/Controllers/ConfigController.cs:66`、`WebAgent/Controllers/ConfigController.cs:108`
- 实际风险：外部可读状态、改触发规则、改寄存器映射、读系统配置，存在产线控制面被接管风险。
- 最小改造建议：
  - 统一策略：`GET` 最低 `Operator`，写操作 `Admin`。
  - 对设备控制/配置写接口一律加管理员校验。

### P0-04 CORS 全开放
- 代码证据：
  - `WebAgent/Program.cs:21` `AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()`
- 实际风险：浏览器场景下可被任意站点跨域调用放大攻击面。
- 最小改造建议：
  - 生产改为 Origin 白名单；开发环境保持宽松。

## 4. P1（高优先级，建议 1 周内完成）

### P1-01 Webhook 调用参数语义错误，导致回调不可用
- 代码证据：
  - `WebAgent/Services/SmartPrintService.cs:74`、`WebAgent/Services/SmartPrintService.cs:98` 调用 `NotifyAsync("JobSuccess"/"JobError", payload)`
  - `WebAgent/Services/WebhookService.cs:21` 方法签名是 `NotifyAsync(string url, object payload)`
- 实际风险：`"JobSuccess"` 被当作 URL，回调基本失效。
- 最小改造建议：
  - 改为 `NotifyAsync(eventType, payload)`，内部从数据库读取该事件启用的 URL 后逐个发送。

### P1-02 连接池 key 仅按 address，协议/连接类型可能串用
- 代码证据：
  - `ZL.Print/Services/PrinterManager.cs:109`
  - `ZL.Print/Services/PrinterManager.cs:249`
  - `ZL.Print/Services/PrinterManager.cs:327`
- 实际风险：同地址不同协议场景复用错误对象，导致状态误判或发送错误指令。
- 最小改造建议：
  - 连接池 key 改为组合键：`{type}|{protocol}|{address}`。

### P1-03 扩展健康状态写入键与读取键不一致
- 代码证据：
  - 写入：`ZL.Print/Services/PrinterManager.cs:80`（`ConnectionString`）
  - 读取：`ZL.Print/Services/PrinterManager.cs:230`（`p.Key`）
- 实际风险：`HealthSummary` 可能长期为空，监控信息丢失。
- 最小改造建议：
  - 统一使用连接池同一 key（建议 address 组合键）。

### P1-04 Seeder 早退逻辑过粗，可能跳过关键初始化
- 代码证据：
  - `WebAgent/Services/DbSeeder.cs:11` `LabelTemplates` 非空即 return。
- 实际风险：某些库已初始化但 `SystemUsers/SystemParameters` 缺失时不会补种。
- 最小改造建议：
  - 按表幂等补齐，不用“单表非空=全局已完成”。

### P1-05 校准配置文件名直接使用 `PrinterAddress`
- 代码证据：
  - `WebAgent/Services/Layout/Calibration/PrinterCalibrationService.cs:110`
- 实际风险：
  - Windows 地址含 `:` 时可能写文件失败。
  - 地址若含路径分隔符有路径风险。
- 最小改造建议：
  - 文件名改为 `SHA256(address).json`，原地址保存在 JSON 字段中。

### P1-06 DPI 校验与误差告警计算存在实现偏差
- 代码证据：
  - `WebAgent/Services/Layout/LayoutRenderService.cs:100` 调用 `ValidateDpi(targetDpi)` 但无返回值。
  - `WebAgent/Services/Layout/LayoutRenderService.cs:176`~`WebAgent/Services/Layout/LayoutRenderService.cs:191` 仅在局部变量修改 dpi。
  - `WebAgent/Services/Layout/LayoutRenderService.cs:225`、`WebAgent/Services/Layout/LayoutRenderService.cs:226` 通过 `scaleFactor` 反推 DPI，误差换算不可靠。
- 运行证据：
  - `cross-dpi-test` 日志显示尺寸统计稳定，但误差告警频繁且数值偏大。
- 最小改造建议：
  - `ValidateDpi` 改为返回校验后的 dpi。
  - 误差换算直接使用 `targetDpi`。

### P1-07 错误信息直接暴露外部（泄露内部实现）
- 代码证据（示例）：
  - `WebAgent/Controllers/PrintController.cs:65`、`WebAgent/Controllers/PrintController.cs:104`、`WebAgent/Controllers/PrintController.cs:125`、`WebAgent/Controllers/PrintController.cs:159`、`WebAgent/Controllers/PrintController.cs:173`
  - `WebAgent/Controllers/MaintenanceController.cs:109`、`WebAgent/Controllers/MaintenanceController.cs:145`、`WebAgent/Controllers/MaintenanceController.cs:205`、`WebAgent/Controllers/MaintenanceController.cs:224`
  - `WebAgent/Controllers/TemplateController.cs:78`
- 实际风险：把内部异常细节直接暴露给调用方，增加攻击面与误用风险。
- 最小改造建议：
  - 对外返回统一错误码和通用文案；详细错误只记录日志。

### P1-08 License 校验当前恒为放行
- 代码证据：
  - `ZL.Print.Sentinel/Licensing/LicenseManager.cs:41`~`ZL.Print.Sentinel/Licensing/LicenseManager.cs:50`
- 实际风险：增值能力门控失效，商业策略不可执行。
- 最小改造建议：
  - 最小离线版：签名校验 + 到期时间校验 + 功能位校验。

### P1-09 `LogKit` 轮转存在引用传递 bug
- 代码证据：
  - `ZL.Print/LogKit.cs:146` `EnsureWriter(ref sw)`
  - `ZL.Print/LogKit.cs:150` `TryRoll(sw)`（非 ref）
  - `ZL.Print/LogKit.cs:169` 在 `TryRoll` 内 `sw = null` 不会回写调用方
- 实际风险：轮转后仍可能持有已释放 writer，后台日志线程异常中断。
- 最小改造建议：
  - `TryRoll(ref StreamWriter sw)`，并在轮转后立即重建 writer。

## 5. P2（可排到上线后快修）

### P2-01 健康检查写库频率高，后期会产生 DB 压力
- 代码证据：
  - `WebAgent/Services/HealthCheckService.cs:26` 每 20 秒轮询
  - `WebAgent/Services/HealthCheckService.cs:75`~`WebAgent/Services/HealthCheckService.cs:88` 每台设备每轮都写心跳事件
- 建议：仅状态变化时落库，心跳聚合计数即可。

### P2-02 `System.Drawing` 依赖增加跨平台运行负担
- 代码证据：
  - `ZL.Print/ZL.Print.csproj:24` 依赖 `System.Drawing.Common`
  - `ZL.Print/BarcodeHelper.cs:3`、`ZL.Print/BarcodeHelper.cs:25`、`ZL.Print/BarcodeHelper.cs:105`
- 建议：逐步迁移到 SkiaSharp/ZXing 非 GDI 路径，或明确该模块 Windows-only。

### P2-03 仓库中存在运行产物与打包产物
- 代码证据：
  - `WebAgent/trace.log`
  - `WebAgent/print_agent.db`
  - `ZL.Print/bin/Debug/ZL.Print.1.0.0.nupkg`
  - `ZL.Print/bin/Release/ZL.Print.1.0.0.nupkg`
  - `ZL.Print.Sentinel/bin/Debug/ZL.Print.Sentinel.1.0.0.nupkg`
  - `ZL.Print.Sentinel/bin/Release/ZL.Print.Sentinel.1.0.0.nupkg`
- 建议：清理并完善 `.gitignore` 与发布打包过滤。

## 6. 上线前最小执行清单（建议 3 天）

### Day 1（安全封口）
- 完成 token 签名校验与过期机制（替换 header split 角色识别）。
- 生产强制 `StrictMode=true`，移除仓库明文 API Key。
- 给控制面接口补齐鉴权策略（读 `Operator`、写 `Admin`）。
- CORS 改白名单。

### Day 2（可用性与稳定性）
- 修复 Webhook 事件路由逻辑。
- 修复 `PrinterManager` 连接池 key 和健康状态 key 一致性。
- 修复 `LogKit` 轮转。
- 修复 DPI 校验与误差换算。

### Day 3（工业化收尾）
- Seeder 改幂等补种。
- 错误输出改统一错误码。
- 清理仓库运行产物并补 `.gitignore`。
- 回归：`build + cross-dpi-test + 关键 API smoke test`。

## 7. Go/No-Go 建议

- **No-Go 条件（任一命中即不建议上线）**：
  - P0 未清零。
  - 控制面接口仍可匿名调用。
  - 认证 token 仍可伪造。
- **Go 条件**：
  - P0 全部关闭并完成一轮回归。
  - P1 至少完成 `Webhook`、`PrinterManager key`、`LogKit` 三项。

---

本报告所有问题与建议均由当前仓库代码和本地运行结果直接得出，可直接拆分为工程任务执行。
