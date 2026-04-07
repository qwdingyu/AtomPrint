# AtomPrint WebAgent 配置参数说明_2026-02-10

## 1. 目的

本文档是 `WebAgent/appsettings.json` 与 `WebAgent/appsettings.Development.json` 的参数说明，重点覆盖工业化上线常用参数，避免后续遗忘参数含义与影响。

适用范围：
- `WebAgent`
- 重点模块：鉴权、安全、队列分发、协议防护

---

## 2. 配置总览（当前）

当前核心配置节：
1. `Logging`
2. `AllowedHosts`
3. `Security`
4. `Cors`
5. `PrintDispatch`
6. `ProtocolGuard`
7. `SystemParameters: Diagnostic.*`（数据库运行时参数）

---

## 3. 参数详解

### 3.1 `Logging`

| 参数 | 默认值 | 说明 | 生产建议 |
|---|---:|---|---|
| `Logging:LogLevel:Default` | `Information` | 全局日志级别 | 生产建议 `Information`，故障排查短时改 `Debug` |
| `Logging:LogLevel:Microsoft.AspNetCore` | `Warning` | ASP.NET Core 框架日志级别 | 生产建议保持 `Warning`，减少噪音 |

---

### 3.2 `AllowedHosts`

| 参数 | 默认值 | 说明 | 生产建议 |
|---|---:|---|---|
| `AllowedHosts` | `*` | Host 过滤 | 生产可按域名收紧 |

---

### 3.3 `Security`

| 参数 | 默认值 | 说明 | 生产建议 |
|---|---:|---|---|
| `Security:StrictMode` | `true`（prod）/`false`（dev） | 严格鉴权开关；开启后必须 API Key 或 Bearer Token | 生产必须 `true` |
| `Security:SessionTokenDays` | `3650` | 登录 token 有效期天数；`<=0` 表示不过期 | 工业现场建议长周期或 `<=0`（结合网络隔离） |
| `Security:TokenIssuer` | `AtomPrint.WebAgent` | token 发行者标识 | 按环境区分（prod/dev） |
| `Security:TokenSigningKey` | `CHANGE_ME_IN_PRODUCTION` | token 签名密钥 | 生产必须替换 |
| `Security:ApiKeys[]` | 占位项 | API Key 列表（Key/Name/Role/Enabled） | 生产建议仅保留真实 key，禁用占位 key |

补充：
- `ATOMPRINT_API_KEYS`（环境变量）支持批量注入 key，格式：`name:key:role;name2:key2:role2`
- `ATOMPRINT_API_KEYS` 会与 `Security:ApiKeys` 合并，按 key 去重。

---

### 3.4 `Cors`

| 参数 | 默认值 | 说明 | 生产建议 |
|---|---:|---|---|
| `Cors:AllowedOrigins[]` | 示例域名/本地端口 | 允许跨域来源 | 生产必须明确白名单，不要 `*` |

说明：
- 开发环境当前允许任意来源（代码中有 dev 特判）。
- 生产环境若未配置 `Cors:AllowedOrigins`，程序会启动失败（故意 fail-fast）。

---

### 3.5 `PrintDispatch`（队列分发核心）

| 参数 | 默认值 | 说明 | 生产建议（起步值） |
|---|---:|---|---|
| `DispatchMode` | `queued` | 默认分发模式：`inline`/`queued` | 工业场景建议 `queued` |
| `DefaultMaxAttempts` | `3` | 默认最大重试次数 | `3~5` |
| `PollIntervalMs` | `300` | Worker 拉取队列间隔（毫秒） | `80~300` 视吞吐 |
| `BatchSize` | `20` | 每轮最多拉取任务数 | `20~100` |
| `RetryBaseDelaySeconds` | `2`（dev=1） | 指数退避起始秒数 | `1~3` |
| `RetryMaxDelaySeconds` | `30`（dev=10） | 指数退避最大秒数 | `10~60` |
| `ProcessingTimeoutSeconds` | `180` | Processing 超时回收阈值 | `120~300` |
| `RecoveryIntervalSeconds` | `30` | 陈旧任务回收扫描周期 | `15~60` |
| `MinIntervalMsPerPartition` | `60`（dev=40） | 同分组最小发送间隔 | 设备易堵塞时适当调大 |
| `MaxConsecutiveJobsPerPartition` | `2` | 公平调度：单分组连续最多任务数 | `1~3` |
| `ArchiveEnabled` | `true` | 是否启用完成任务归档 | 生产建议开启 |
| `ArchiveIntervalSeconds` | `600` | 归档扫描周期（秒） | `300~1800` |
| `ArchiveRetentionDays` | `7` | 完成任务保留天数 | `7~30` |
| `ArchiveBatchSize` | `200` | 单次归档最大任务数 | `200~2000` |
| `ArchiveDirectory` | `dispatch-archive` | 归档目录 | 独立磁盘更稳妥 |

关键行为说明：
1. “不可重试错误”（参数/协议/载荷错误）将直接进入 `DeadLetter`，不走指数重试。
2. “可重试错误”（链路抖动等）才走退避重试。
3. 若配置了分组键，调度会结合 `MinIntervalMsPerPartition` 和 `MaxConsecutiveJobsPerPartition` 控制公平性与节流。

---

### 3.6 `ProtocolGuard`（协议防护核心）

| 参数 | 默认值 | 说明 | 生产建议 |
|---|---:|---|---|
| `ProtocolGuard:Enabled` | `true` | 是否启用协议防护 | 生产建议开启 |
| `ProtocolGuard:StrictVendorCompatibility` | `false` | 是否强制品牌-协议严格匹配 | 已知设备矩阵清晰时建议开启 |
| `ProtocolGuard:MaxPayloadBytes` | `1048576` | 最大载荷字节数（<=0 不限） | 按标签内容调优 |
| `ProtocolGuard:VendorProtocolOverrides` | `{}` | 覆盖品牌协议矩阵（优先于内置） | 新机型优先在此配置 |
| `ProtocolGuard:VendorKeywordOverrides` | `{}` | 覆盖品牌识别关键词（优先于内置） | 非标准命名设备建议配置 |

内置矩阵说明（默认）：
- Zebra：`ZPL, CPCL`
- TSC：`TSPL`
- Honeywell：`ZPL, CPCL, TSPL`
- Godex：`EZPL, GEPL, GZPL, ZPL`
- SATO：`SBPL, ZPL`
- Epson：`ESCPOS, ESC/POS`

---

### 3.7 `SystemParameters` 中的 `Diagnostic.*`（Sentinel 运行时策略）

说明：
- 这组参数不在 `appsettings.json`，而是在数据库表 `SystemParameters` 中（启动时由 `DbSeeder` 初始化，`DiagnosticOrchestrator.SyncSettingsAsync` 读取）。
- 主要用于在线调优 Sentinel 诊断行为，避免每次改配置重发版本。
- 运行期热同步机制：
  - 管理端保存/删除 `Diagnostic.*` 参数后会立即触发一次同步。
  - 后台 `DiagnosticSettingsWatcherService` 每 20 秒轮询兜底（处理外部脚本直接改库场景，当前轮询周期为固定值）。

| 参数 | 默认值 | 说明 | 建议范围 |
|---|---:|---|---|
| `Diagnostic.RetryCount` | `2` | 诊断命令重试次数 | `0~3` |
| `Diagnostic.TimeoutMs` | `2000` | 诊断命令全局超时上限（毫秒） | `300~5000` |
| `Diagnostic.ProbeEnabled` | `true` | 是否启用能力探测 | 产线高并发可灰度关 |
| `Diagnostic.FallbackEnabled` | `true` | 失败时是否允许降级返回部分结果 | 生产建议 `true` |
| `Diagnostic.HealthCheckTimeoutMs` | `350` | 后台健康探测单次命令超时（毫秒） | `200~800` |

关键行为：
1. `Diagnostic.TimeoutMs` 会作为所有诊断命令的超时上限（即使协议内部写了更大超时，也会被上限约束）。
2. `Diagnostic.ProbeEnabled=false` 时，完整诊断会跳过主动探测，直接按协议声明执行（降低链路负担）。
3. `Diagnostic.HealthCheckTimeoutMs` 仅用于后台健康探测，不影响手动完整诊断接口。

---

## 4. 覆盖配置示例（推荐）

### 4.1 通过 JSON 覆盖品牌协议

```json
{
  "ProtocolGuard": {
    "StrictVendorCompatibility": true,
    "VendorProtocolOverrides": {
      "Zebra": [ "ZPL", "TSPL" ],
      "Honeywell": [ "ZPL" ]
    }
  }
}
```

### 4.2 通过 JSON 覆盖品牌关键词

```json
{
  "ProtocolGuard": {
    "VendorKeywordOverrides": {
      "Zebra": [ "acme-zebra-oem", "zt" ],
      "TSC": [ "acme-tsc", "tx" ]
    }
  }
}
```

### 4.3 通过环境变量覆盖（容器/现场更常用）

```bash
ProtocolGuard__StrictVendorCompatibility=true
ProtocolGuard__VendorProtocolOverrides__Zebra__0=ZPL
ProtocolGuard__VendorProtocolOverrides__Zebra__1=TSPL
ProtocolGuard__VendorKeywordOverrides__Zebra__0=acme-zebra-oem
```

---

## 5. 工业上线建议基线

建议作为生产起步配置：

1. 鉴权：
- `Security:StrictMode=true`
- 使用 `ATOMPRINT_API_KEYS` 注入真实 key
- 替换 `Security:TokenSigningKey`

2. 队列：
- `PrintDispatch:DispatchMode=queued`
- `DefaultMaxAttempts=3`
- `MaxConsecutiveJobsPerPartition=2`

3. 协议防护：
- `ProtocolGuard:Enabled=true`
- 初期 `StrictVendorCompatibility=false`（灰度阶段）
- 设备矩阵稳定后再切到 `true`

4. 运维：
- 保持归档开启（`ArchiveEnabled=true`）
- 周期复核 `dispatch-archive` 目录容量

---

## 6. 变更记录建议

每次修改以下参数建议记录变更单：
1. `Security:*`
2. `PrintDispatch:DefaultMaxAttempts`
3. `PrintDispatch:MaxConsecutiveJobsPerPartition`
4. `ProtocolGuard:StrictVendorCompatibility`
5. `ProtocolGuard:VendorProtocolOverrides`
6. `ProtocolGuard:VendorKeywordOverrides`

建议记录内容：
- 修改前后值
- 修改原因
- 验证命令
- 回滚方案
