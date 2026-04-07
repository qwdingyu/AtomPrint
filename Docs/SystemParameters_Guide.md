# 系统参数架构设计与使用指南 (System Parameters Guide)

## 1. 设计初衷与架构理念

在从单一电检项目演化为通用工控打印中台的过程中，系统需要面对复杂多变的现场配置需求。**SystemParameters** 表的设计初衷是为了提供一个轻量级、高扩展性的配置存储中心。

始终秉承 **“不过度设计，不过度开发，确保是小而美的瑞士军刀”** 的核心原则，我们摒弃了传统的“一功能一表”的重型设计，采用了通用的 Key-Value 存储结构。

### 架构优势

*   **极简主义 (Small & Beautiful)**
    *   通过一张表即可支撑系统内所有的软配置需求，避免了数据库 Schema 的无限膨胀。
    *   **统一入口**：无论是功能开关、系统超时配置，还是业务层常量，均通过统一的数据模型访问。

*   **高扩展性 (Extensibility)**
    *   **零代码变更**：未来如果需要增加 `CloudSync.Enabled` 或 `AutoUpdate.Interval` 等新特性，只需在数据库通过 SQL 插入一条 KV 记录，无需修改任何 Entity 定义或重新发布数据库迁移脚本。
    *   支持热更：配合后台服务的缓存刷新机制（如 `IoTriggerService` 中的 10秒 刷新策略），配置变更可即时生效，无需重启服务。

*   **广泛兼容性 (Compatibility)**
    *   Key-Value 是最基础的数据结构，能够在 SQLite (当前)、SQL Server、PostgreSQL 甚至 Redis 中无缝迁移，符合 .NET Standard 2.0 及工控领域对数据持久化的通用要求。

---

## 2. 数据模型定义

该表设计非常精简，仅包含核心的键值对与分类描述字段。

| 字段名 | 类型 | 描述 | 示例 |
| :--- | :--- | :--- | :--- |
| **Key** | String (PK) | 唯一参数标识，建议使用点号分层命名 | `Feature.IoTrigger.Enabled` |
| **Value** | String | 参数值，统一存储为字符串，使用时按需转换 | `true`, `30`, `COM1` |
| **Category** | String | 分类标签，用于 UI 分组展示或批量查询 | `Feature`, `Config`, `Const` |
| **Description** | String | 对参数作用的人性化描述 | `试验性功能：启用 IO 边缘触发引擎` |
| **UpdatedAt** | DateTime | 最后修改时间 | `2026-01-04 12:00:00` |

---

## 3. 命名与使用规范

为了维护配置的可读性，Key 的命名必须遵循以下分层规范：

### 3.1 功能开关 (`Feature.*`)
用于控制试验性功能、灰度发布特性或根据 License 授权的功能模块。

*   `Feature.IoTrigger.Enabled` = `true` / `false`
*   `Feature.CloudSync.Enabled` = `false`
*   `Feature.DebugMode.Allowed` = `true`

### 3.2 系统配置 (`Config.*`)
用于调整系统运行时的行为参数，通常涉及性能、超时、重试策略等。

*   `Config.Modbus.PollingIntervalMs` = `200` (Modbus 轮询间隔)
*   `Config.PrintJob.RetentionDays` = `30` (日志保留天数)
*   `Config.Network.ConnectTimeout` = `5000`

### 3.3 业务常量 (`Const.*`)
用于存储不易变更但需要统一管理的业务常量。

*   `Const.Plant.Name` = `苏州一厂`
*   `Const.Line.Code` = `L-01`

---

## 4. 开发使用示例

### 4.1 在 Service 中读取配置

```csharp
// 依赖注入 PrintDbContext
using (var scope = _scopeFactory.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
    
    // 1. 获取开关配置 (默认值处理)
    var feature = await db.SystemParameters.FindAsync("Feature.IoTrigger.Enabled");
    bool isEnabled = feature != null && feature.Value.ToLower() == "true";

    if (!isEnabled) 
    {
        _logger.LogInformation("试验性功能已禁用，服务进入休眠模式...");
        return;
    }
    
    // 2. 获取数值配置
    var intervalParam = await db.SystemParameters.FindAsync("Config.Modbus.PollingIntervalMs");
    int interval = int.Parse(intervalParam?.Value ?? "200");
}
```

### 4.2 初始化/预置数据 (Seeding)

在 `DbSeeder.cs` 中，应当预置系统运行所需的默认参数：

```csharp
if (!await db.SystemParameters.AnyAsync())
{
    db.SystemParameters.Add(new SystemParameter
    {
        Key = "Feature.IoTrigger.Enabled",
        Value = "true",
        Description = "试验性功能：启用 IO 边缘触发引擎 (Master Polling)",
        Category = "Feature"
    });
    
    await db.SaveChangesAsync();
}
```

---

## 5. 最佳实践 (Best Practices)

1.  **容错处理**：读取参数时，务必处理数据库中记录不存在的情况（即 `null` 检查），并在代码中提供合理的 **Hardcoded Default Value**（硬编码默认值）。
2.  **类型转换**：由于 `Value` 存储为字符串，在转换为 `int`, `bool`, `double` 时建议使用 `TryParse` 或封装好的扩展方法，防止因配置格式错误导致服务崩溃。
3.  **缓存策略**：对于高频访问的参数（如轮询间隔），不要每次循环都查询数据库。建议在 Service 内部维护一个带过期时间的内存缓存（如 10s ~ 60s 刷新一次）。

> **总结**
> SystemParameters 将作为 AtomPrint 系统的“神经中枢”，承载所有可变参数。保持它的纯净与规范，是确保系统长期稳定演进的关键。
