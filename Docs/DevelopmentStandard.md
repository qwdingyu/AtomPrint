# ZL.Print WebAgent 开发规范与技术参考

## 1. 项目定位与核心原则
`ZL.Print` 是一款跨平台、小而美的工控打印中台，旨在作为“瑞士军刀”适配各种复杂工业环境。
*   **Minimalist (极简)**: 避免过度设计，保持核心代码简洁，启动速度快。
*   **Robust (鲁棒)**: 工业环境多波动，需具备强大的自动重连、状态自愈和异常捕获能力。
*   **Compatible (兼容)**: 基于 .NET Standard 2.0 核心逻辑，Web 端适配 .NET 9.0，向下兼容全系列工控设备。

---

## 2. 技术栈 (Technology Stack)

### 后端 (Backend)
*   **运行时**: .NET 9.0 SDK
*   **核心框架**: ASP.NET Core Web API
*   **数据持久化**: Entity Framework Core + SQLite (单文件轻量化)
*   **日志系统**: Serilog (输出至文件与控制台)
*   **通讯组件**: `System.IO.Ports` (串口), `System.Net.Sockets` (TCP 长连接)

### 前端 (Frontend)
*   **UI 架构**: Vanilla HTML5 + ES6 JavaScript (不使用 React/Vue 等重型框架)
*   **样式系统**: Vanilla CSS3 (Industry-X 设计语言)，支持深色模式、Glassmorphism 效果
*   **交互规范**: **严禁使用系统原生 `alert()` 弹窗**。必须使用 `app.js` 提供的 `showToast(message, type)` 函数（支持 `success`, `info`, `warning`, `error` 四种类型），确保工业生产流程不因阻塞式弹窗而中断。
*   **SDK**: `atomprint-sdk.js` (轻量化 API 调用包装)

---

## 3. 国际化与权限标准 (I18n & Auth)

### 3.1 多语言处理 (I18n)
*   **静态文案**: HTML 标签需添加 `data-i18n="key"` 属性。
*   **逻辑提示**: 前端使用 `T('key', args)` 函数获取翻译，支持占位符替换。
*   **后端反馈**: 所有的 API 返回消息需经过 `I18n.T("key", args)` 包装，根据请求头 `Accept-Language` 自动输出对应语言。
*   **词库维护**: 全局词库集中在 `/wwwroot/js/i18n.js`。

### 3.2 角色授权 (RBAC)
*   **前端**: 通过 `updateAuthUI()` 自动控制 Tab 页可见性及权限按钮状态。
*   **后端**: 在 Controller 行为上标记 `[AuthorizeRole("Admin", "Operator")]` 特性进行强校验。
*   **Token 存储**: 令牌存储于 `localStorage`，格式为 `Base64(Username:Role)`。

---

## 4. 目录结构 (Directory Structure)

```text
/ZL.Print
  /ZL.Print (Standard 2.0 核心库)
  /WebAgent (ASP.NET Core 运行环境)
    /Controllers (API 路由控制器)
    /Data (数据库定义与 Context)
    /Models (统一数据模型、ApiResult 等)
    /Services (业务逻辑：打印管理、自动发现、计数器等)
    /wwwroot (静态资源)
      /css (全局样式：industry-x.css)
      /js (核心逻辑：app.js)
      index.html (主控制台页面)
  /Docs (开发文档与架构说明)
```

---

## 4. 前后端交互规范 (API Standards)

### 4.1 统一响应包装器 (`ApiResult`)
所有 API 必须返回统一的 JSON 结构，以便前端处理和报错：

```csharp
public class ApiResult<T> {
    public bool Success { get; set; }  // 操作是否成功
    public string Message { get; set; } // 提示消息
    public T Data { get; set; }         // 实际负载
}
```

### 4.2 分页数据结构 (`PagedData`)
对于日志或长列表，使用分页包装：

```csharp
public class PagedData<T> {
    public int Total { get; set; }     // 总行数
    public IEnumerable<T> Items { get; set; } // 列表数据
    public int Page { get; set; }      // 当前页
    public int PageSize { get; set; }  // 每页大小
}
```

### 4.3 命名约定
*   **C#**: 传统的 PascalCase (如 `GetPrintersStatus`)。
*   **JSON**: 默认使用 camelCase (如 `success`, `data`, `items`)。调用端需根据后端配置确保对等。

---

## 5. 开发建议与扩展指南

### 5.1 数据库结构升级
由于采用 SQLite 且不强依赖 Migration，数据库字段变更需在 `Program.cs` 的初始化代码中通过 `ALTER TABLE` 语句实现“静默升级”，确保老版本数据库文件能平滑过渡。

### 5.2 状态监测逻辑
打印机状态监控分为两级：
1.  **Passive (被动)**: 只有用户请求时交互。
2.  **Active (主动)**: `app.js` 开启后台 `setInterval` 监测。
*注意*: 主动监测应仅记录状态切换（如 Ready -> Paper Out），避免海量日志堆积。

### 5.3 扩展新协议
若需支持新协议 (如 TSPL, CPCL)：
1.  在核心库中实现对应的 `IProtocol` 接口。
2.  在 `PrinterManager` 中注册协议工厂。
3.  在 Web 控制台的 `prn-type` 下拉框中增加相应选项。

---

## 6. 代码质量与语言
*   **语言**: 代码注释、日志记录、前端 UI 提示统一使用 **中文**。
*   **日志**: 核心流程必须记录 `_logger.LogInformation`，异常必须记录 `_logger.LogError`。
*   **防御编程**: 所有 `forEach` 循环前必须检查 `Array.isArray()` 或数据有效性。

---
*版本: 1.0.0 | 更新时间: 2026-01-02*
