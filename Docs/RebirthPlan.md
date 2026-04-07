# ZL.Print 重生计划 (Rebirth Plan)

## 0. 现状与差距分析 (Gap Analysis)
通过对比 @[Docs/ZPL打印服务探讨.md] 的愿景与现有代码库，发现以下关键差距：

| 维度 | 愿景要求 | 现状 (Current State) | 差距 (Gap) |
| :--- | :--- | :--- | :--- |
| **基础架构** | **.NET Standard 2.0** (跨平台兼容) | .NET Standard 2.0 已迁移。 | **基本达成**。但部分代码依赖非托管 DLL (`fnthex32.dll`)，导致 Linux 不可用。 |
| **通讯层** | **多协议适配 (TCP/USB/Ser)** | 只有简单的 `Helper` 类，缺乏统一接口 `IPrinter`。USB/LPT 依赖 Windows API。 | **缺乏抽象层**。无法方便地扩展 Linux USB 支持或 Web Agent 代理模式。 |
| **核心能力(中文)** | **完美支持中文** (无乱码) | 依赖过时的 `fnthex32.dll` (Win32 Only) 或简单的 `ZPLHelper` 绘图。 | **严重依赖**。必须移除 `fnthex32.dll`，全面转向 "Text->Bitmap->ZPL" 的纯 C# 渲染方案。 |
| **核心能力(图片)** | **图片/Logo 打印** | 简单的 `Bitmap` 转 Hex 逻辑，硬编码字体 "宋体"。 | **不够灵活**。需支持流式图片输入，并优化压缩算法 (`LZ77`) 减少传输体积。 |
| **核心能力(状态)** | **双向通讯** (缺纸/状态监控) | **完全缺失**。目前是“发后即忘” (Fire & Forget)。 | **缺失**。需实现 `~HS` 指令解析器。 |
| **模板引擎** | **设计即运行** (变量替换) | 仅有简单的正则替换。 | **较弱**。需支持更复杂的变量注入 (如动态图片、条码参数动态修改)。 |

---

## 1. 架构重构方案 (Architectural Refactoring)

我们将项目分层为 **Core (契约层)**、**Transport (通讯层)**、**Protocol (协议层)**。

### 1.1 核心抽象 (Core)
```csharp
public interface IPrinter : IDisposable
{
    // 基础IO
    void Write(byte[] data);
    string Read(); // 用于获取状态返回

    // 高级功能
    bool CheckStatus(out PrinterStatus status);
}

public interface IPrintConnection : IDisposable
{
    void Open();
    void Close();
    bool IsOpen { get; }
    void Write(byte[] data);
    byte[] Read();
}
```

### 1.2 通讯适配 (Transports)
- **TcpConnection**: 基于 `System.Net.Sockets` (跨平台)。
- **SerialConnection**: 基于 `System.IO.Ports` (跨平台)。
- **SpoolConnection**: 基于 `Winspool` (Windows Only)。
- **RawFileConnection**: 基于 `/dev/usb/lp0` (Linux Only, 预留)。

---

## 2. 核心功能改造清单 (Action Items)

### 2.1 移除历史包袱
- [ ] **删除 `ConvertUnicodeKit.cs`**：依赖 `fnthex32.dll` 的非托管代码，彻底废弃。
- [ ] **移除 `libs/`**：确认所有 DLL 已替换为 NuGet 包。
- [ ] **清理 `Helper/`**：将零散的 Helper 重组为 Service 或 Engine。

### 2.2 增强 ZPL 引擎 (ZplEngine)
- [ ] **ZplImageConverter 2.0**:
    - 优化现有的 `ToZPL` 算法，支持 LZ77 压缩 (现有逻辑较乱)。
    - 提供 `TextToZplImage(string text, Font font)` 方法，替代 `fnthex32.dll`，实现跨平台中文打印。
- [ ] **TemplateEngine 2.0**:
    - 增强变量替换，支持 `${Var}` 和 `^FN` 字段映射。

### 2.3 实现双向通讯
- [ ] **StatusMonitor**:
    - 实现 `PrinterStatus` 类 (IsPaused, IsPaperOut, IsHeadOpen)。
    - 封装发送 `~HS` 并解析返回的字符串逻辑。

---

## 3. 改造后的目录结构 (Proposed Structure)

```
ZL.Print/
├── Contracts/              # 接口定义
│   ├── IPrinter.cs
│   ├── IConnection.cs
│   └── IStatusMonitor.cs
├── Transports/             # 通讯实现
│   ├── TcpConnection.cs
│   ├── SerialConnection.cs
│   └── WinSpoolConnection.cs
├── Protocol/               # ZPL 协议处理
│   ├── ZplCommandBuilder.cs
│   ├── ZplImageConverter.cs (原 ZPLHelper, 负责图/文转Hex)
│   └── StatusBarParser.cs   (负责解析 ~HS)
├── Templates/              # 模板处理
│   └── TemplateEngine.cs   (原 TemplateHelper)
├── Models/
│   └── PrinterStatus.cs
└── Legacy/                 # (可选) 存放由于兼容性暂时保留的代码
```

## 4. 执行路线图

1.  **Phase 1: 清理与分层** (Day 1)
    - 删除废弃代码 (`PrintBarCode`, `ConvertUnicodeKit`)。
    - 建立目录结构。
2.  **Phase 2: 通讯层实现** (Day 1-2)
    - 实现接口和 TCP/Serial 连接器。
3.  **Phase 3: 图像与中文引擎** (Day 2-3)
    - 移植并优化 `ZPLHelper` 到 `ZplImageConverter`。
    - 确保在 Linux 下通过 `System.Drawing.Common` (libgdiplus) 能正确生成中文位图。
4.  **Phase 4: 状态监控** (Day 3)
    - 实现 `~HS` 解析。

---

此方案将彻底解决 "Windows 依赖" 和 "中文支持难题" (通过转图方案)，并为未来的 "Web Agent" 提供坚实的底层 I/O 能力。
