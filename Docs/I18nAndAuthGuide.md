# AtomPrint 国际化 (i18n) 与 权限 (RBAC) 深度开发指南

本文档旨在为开发人员提供关于 AtomPrint WebAgent 系统的多语言支持与角色访问控制系统的详细技术说明及演示案例。

---

## 1. 国际化 (i18n) 体系

### 1.1 前端：双轨翻译机制

前端通过 `/wwwroot/js/i18n.js` 实现无刷新语言切换。

#### 1.1.1 静态标签绑定
在 HTML 中使用 `data-i18n` 属性标记需要翻译的元素：
```html
<!-- 文本项 -->
<span data-i18n="nav_jobs">作业执行</span>
<!-- 输入项 (自动翻译 placeholder) -->
<input data-i18n="ph_filter_tpl" placeholder="模板名称...">
```

#### 1.1.2 逻辑脚本调用
在 JavaScript 逻辑中，使用 `T()` 函数处理变量弹窗：
```javascript
// 简单提示
showToast(T('msg_save_ok'), 'success');

// 带参数的格式化提示 (词库定义为: "执行失败: {0}")
showToast(T('msg_exec_fail', error.message), 'error');
```

---

### 1.2 后端：请求头驱动

后端通过 `ZL.Print.WebAgent.Services.I18n` 类提供翻译服务，其语言由前端请求中的 `Accept-Language` 头部决定。

#### 1.2.1 调用方法
```csharp
// 在异步方法中返回国际化错误
return BadRequest(ApiResult<object>.Fail(I18n.T("InvalidCredentials")));

// 带有参数的权限拒绝消息
string message = I18n.T("AccessDenied", "Admin", userRole);
```

---

## 2. 权限控制 (RBAC) 体系

系统采用极简的基于角色的访问控制，预设角色包括：`Admin` (超级管理), `Operator` (操作员), `Visitor` (访客)。

### 2.1 后端权限拦截器
通过 `[AuthorizeRole]` 特性对 Controller 动作进行保护。

**示例代码：**
```csharp
[ApiController]
[Route("api/config")]
public class ConfigController : ControllerBase
{
    // 只有 Admin 可以同步配置
    [HttpPost("sync")]
    [AuthorizeRole("Admin")] 
    public async Task<IActionResult> Sync() { ... }

    // Operator 和 Admin 都可以触发打印
    [HttpPost("print")]
    [AuthorizeRole("Admin", "Operator")]
    public async Task<IActionResult> Print() { ... }
}
```

### 2.2 前端权限适配
`app.js` 中的 `updateAuthUI()` 根据当前登录用户的角色，动态显示或隐藏功能。

**示例代码：**
```javascript
function updateAuthUI() {
    const role = authStatus.role;
    // 非管理员隐藏同步配置按钮
    const syncBtn = document.getElementById('btn-sync');
    if (syncBtn) {
        syncBtn.style.display = (role === 'Admin') ? 'block' : 'none';
    }
}
```

---

## 3. 开发演示 (Development Demo)

### 场景：新增一个“重置连接池”的功能
1.  **后端实现**：
    在 `MaintenanceController.cs` 增加 Action：
    ```csharp
    [HttpPost("reset-pool")]
    [AuthorizeRole("Admin")] // 仅限管理员
    public IActionResult ResetPool() {
        _pool.Clear();
        return Ok(ApiResult<object>.Success(I18n.T("MsgResetSuccess"))); // 使用国际化 Key
    }
    ```

2.  **词库增加**：
    在 `i18n.js` 中添加词条：
    ```javascript
    zh: { MsgResetSuccess: "连接池已重置" },
    en: { MsgResetSuccess: "Connection pool has been reset" }
    ```

3.  **前端调用**：
    ```javascript
    async function doReset() {
        const res = await apiFetch('/api/maintenance/reset-pool', { method: 'POST' });
        const json = await res.json();
        if (json.success) {
            showToast(T('MsgResetSuccess')); // 优先展示后端返回的翻译，或前端 T() 处理
        }
    }
    ```

---

## 4. UI 交互规范：Toast vs Alert


---

## 5. 安全模式 (Security Mode) 配置

为了适应工业现场多样化的部署场景（从单机调试到企业级集群），系统引入了 **混合安全架构 (Hybrid Security Architecture)**。

### 5.1 模式说明

#### 5.1.1 游客模式 (Visitor Mode / StrictMode: false)
*   **适用场景**：单机工作站、开发调试、内网隔离的生产线。
*   **行为**：所有打印 API (`PrintText`, `PrintPdf`, `PrintTemplate` 等) **无需鉴权**，直接开放调用。
*   **配置**：`appsettings.json` 中 `"StrictMode": false` (默认)。

#### 5.1.2 严格模式 (Strict Mode / StrictMode: true)
*   **适用场景**：连接到外网的代理服务器、多系统共享的集中式打印服务、需要审计追踪的场景。
*   **行为**：
    *   调用打印接口**必须**携带 API Key。
    *   请求头 Header 需包含: `X-Atom-ApiKey: <Your-Key>`。
    *   若 Key 不匹配或缺失，返回 `401 Unauthorized` 或 `403 Forbidden`。

### 5.2 配置文件 (`appsettings.json`)

```json
{
  "Security": {
    "StrictMode": false, // true = 开启强制鉴权
    "ApiKeys": [
      // 白名单列表 (仅 StrictMode=true 时生效)
      { "Key": "atom_default_key", "Name": "DefaultClient" },
      { "Key": "atom_mes_key", "Name": "MES_System_A" },
      { "Key": "atom_wms_key", "Name": "WMS_Warehouse_1" }
    ]
  }
}
```

### 5.3 审计 (Audit)
当开启严格模式时，系统会在日志中记录发起请求的客户端名称（如 `MES_System_A`），便于追踪：“谁在什么时候打印了什么”。

---

## 6. [Partner View] 战略评估：UI Layout Editor & AI Vision

> *Note from Partner: 针对 `Docs/UIEditor构想.md` 的深度评估与建议*

关于 **"AI 拍照 -> 自动生成打印指令"** 这一构想，这是一把双刃剑。如果做得太重，会是研发泥潭；如果做得巧妙，则是市场大杀器。

### 6.1 核心价值：降维打击 (High Value)
*   **替换成本归零**：工业软件替换的最大阻力是“迁移旧资产”。如果能拍照迁移，我们将直接击穿 BarTender 等老牌软件的护城河。
*   **营销爆点**：在 Demo 环节，没有比“现场拍一张客户的标签，立刻用我们的机器打出来”更具说服力的了。

### 6.2 风险评估：无尽调试的陷阱 (High Risk)
*   **像素级对齐的诅咒**：不同品牌打印机的 DPI (203/300/600) 和字体渲染机制完全不同。试图用一套 ZPL 指令完美复刻 BarTender 的排版，会让团队陷入无穷无尽的微调泥潭。
*   **复杂控件**：富文本、圆形、并排表格、动态换行……这些在 Web 上很容易，在打印指令里极难。

### 6.3 破局方案：JSON 中间件 + 混合渲染 (The Only Way Out)

**千万不要试图做一个全功能的“编辑器”。** 我们的战略路径应为：

1.  **AI 负责“大致还原”**：
    *   AI 只负责生成一个 `JSON` 描述文件（包含元素类型、相对坐标、内容）。
    *   不要让 AI 写 ZPL！让 AI 写 JSON。

2.  **Web 负责“微调确认” (Fabric.js)**：
    *   提供一个极其简单的 Web 画布（基于 Fabric.js），加载 AI 生成的 JSON。
    *   让**人**来完成最后 1mm 的对齐拖拽（Human-in-the-loop）。

3.  **ZL.Print 负责“混合渲染” (Hybrid Rendering)**：
    *   **条码/二维码** -> 编译为原生指令（保证识别率）。
    *   **文字/表格/Logo** -> 统统渲染为**位图 (Graphics)** 发送。
    *   *理由*：这是跨品牌（Zebra/TSC/Honeywell）保持外观一致的**唯一**低成本方案。放弃“原生字体”，拥抱“全图形化”，是避开开发黑洞的关键。

**结论**：这个功能**非常有必要**，它是 AtomPrint 从“工具”跃升为“平台”的关键。但必须严格限制在 **"Migration Tool" (迁移工具)** 的定位，而非通用设计器，并采用“全图形化文字渲染”策略来规避底层协议的无底洞。

---
*文档更新于: 2026-01-03 | 开发者指南 A2*
