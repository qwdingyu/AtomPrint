# ZL.Print 多协议重构方案 (Multi-Protocol Refactoring Plan)

## 1. 背景与目标
目前 `ZL.Print` 库已完成 .NET Standard 2.0 的迁移，但架构上仍深度绑定 ZPL (斑马) 协议。为了支持 TSPL (TSC)、CPCL (移动打印机) 等更多品牌，必须引入 **协议抽象层 (Protocol Abstraction Layer)**，将 "打印数据通道" 与 "打印指令生成" 彻底解耦。

## 2. 核心设计思想
**"通道(Transport) 与 语言(Protocol) 分离"**

*   **Transport (管道)**: 负责搬运字节 (TCP, Serial, USB)。不关心传输的内容是 ZPL 还是 TSPL。
*   **Protocol (语言)**: 负责生成指令 (如 `^XA` vs `SIZE 40,60`) 和解析反馈。不关心数据是通过网线还是蓝牙发送的。
*   **Printer (执行者)**: 这是用户操作的入口，它组合一个 `Transport` 和一个 `Protocol`，协调两者的工作。

## 3. 抽象层定义 (Contracts)

### 3.1 IPrinterProtocol (新接口)
所有打印机语言必须实现此接口。

```csharp
public interface IPrinterProtocol
{
    string ProtocolName { get; }
    
    // 1. 状态查询
    byte[] GetStatusCommand();
    PrinterStatus ParseStatus(byte[] receivedData);

    // 2. 图像/中文处理 (将图像转换为对应协议的指令)
    string GenerateImageCommand(Bitmap image, int x, int y);

    // 3. 基础指令 (可选，用于构建更高级的 Fluent API)
    string GenerateTextCommand(string content, int x, int y, Font font);
    byte[] GetResetCommand();
}
```

## 4. 目录结构重构

```
ZL.Print/
├── Contracts/              
│   ├── IConnection.cs      (不变)
│   ├── IPrinter.cs         (不变，但实现需调整)
│   ├── IPrinterProtocol.cs (★新增: 协议核心契约)
│   └── PrinterStatus.cs    (通用化: 需兼容不同品牌的状态位)
├── Protocols/              (★新增: 协议实现库)
│   ├── Zpl/                (原 ZPL 逻辑迁移至此)
│   │   ├── ZplProtocol.cs
│   │   └── ZplUtils.cs
│   ├── Tspl/               (★新增: TSC 支持)
│   │   ├── TsplProtocol.cs
│   │   └── TsplUtils.cs
│   └── Cpcl/               (预留)
├── Transports/             (不变)
├── Core/
│   └── Printer.cs          (★重构: 依赖 IPrinterProtocol)
└── Templates/              (不变)
```

## 5. 协议差异分析 (ZPL vs TSPL)

| 功能 | Zebra (ZPL) | TSC (TSPL) | 适配策略 |
| :--- | :--- | :--- | :--- |
| **状态查询** | 发送 `~HS`<br>返回 文本 (逗号分隔) | 发送 `!?`<br>返回 1字节 (位掩码) | `GetStatusCommand` 返回不同字节<br>`ParseStatus` 处理不同格式 |
| **图像指令** | `^GFA` (Hex 压缩) | `BITMAP` (XOR 模式) | `GenerateImageCommand` 内部实现不同算法 |
| **单位** | 点 (Dots) | 点 (Dots) / 毫米 | 统一使用 Dots，由上层计算 |
| **起始符** | `^XA` / `^XZ` | 无显式起始，行指令为主 | Protocol 提供 `GetHeader/Footer` |

## 6. 实施步骤

1.  **定义接口**: 创建 `IPrinterProtocol`。
2.  **迁移 ZPL**: 将现有的 `ZplImageConverter` 和 `PrinterStatusParser` 封装进 `ZplProtocol`。
3.  **通用化 Core**: 修改 `Printer` 类，构造函数增加 `IPrinterProtocol` 参数。
    ```csharp
    var printer = new Printer(new TcpConnection("1.2.3.4"), new ZplProtocol());
    ```
4.  **实现 TSPL**: 新增 `TsplProtocol`，实现 `!?` 解析和 `BITMAP` 生成。
5.  **验证**: 测试状态回读和图片打印功能。

## 7. 示例代码 (TSPL 预览)

```csharp
public class TsplProtocol : IPrinterProtocol
{
    public byte[] GetStatusCommand() => new byte[] { 0x1B, 0x21, 0x3F }; // ESC ! ?

    public PrinterStatus ParseStatus(byte[] data)
    {
        if (data.Length == 0) return PrinterStatus.Unknown;
        byte status = data[0];
        // Bit 0: Head open
        // Bit 1: Paper jam
        // ...
    }
}
```

此方案确保了系统的**开放性**（Open-Closed Principle），增加新打印机只需增加新的 Protocol 类，无需修改核心代码。
