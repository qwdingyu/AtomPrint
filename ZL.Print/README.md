# AtomPrint 核心库 (ZL.Print)

[![NuGet](https://img.shields.io/nuget/v/ZL.Print.svg)](https://www.nuget.org/packages/ZL.Print)

高性能、跨平台的工业标签打印引擎，专为 .NET 构建。

## 特性

- **跨平台支持**：支持 Windows、macOS 和 Linux（包括 Docker 容器环境）。
- **多协议支持**：原生支持 ZPL、TSPL、CPCL 和 ESC/POS 打印指令协议。
- **智能渲染引擎**：
  - **多级字体回退**：自动匹配系统字体 -> 嵌入式回退字体 -> 系统默认字体，确保中文字符永不乱码。
  - **DPI 感知**：支持 203/300/600 DPI 的精准物理尺寸转换。
  - **高质量算法**：内置先进的单色抖动 (Dithering) 算法，提升图片打印清晰度。
- **高可靠性**：内置连接管理与重试策略，适配工业现场不稳定的网络环境。

## 快速上手

```csharp
using ZL.Print.Core;
using ZL.Print.Transports;

// 1. 设置连接（例如通过 TCP 连接打印机）
var connection = new TcpConnection("192.168.1.100", 9100);

// 2. 创建打印机实例
var printer = new Printer(connection);

// 3. 以图像方式发送文本（完美支持中文和多平台）
printer.SendAsImage("你好, AtomPrint!", "微软雅黑", 24, 10, 10);
```

## 核心优势

### 智能字体回退 (Font Fallback)

AtomPrint 自动处理不同平台上的缺失字体：

1.  **系统原生优先**：macOS 使用 `苹方`, Windows 使用 `微软雅黑`, Linux 使用 `文泉驿`。
2.  **嵌入式回退**：若系统未安装中文字体，自动加载内置的 `DefaultFont.ttc`。

### 精准 DPI 处理

工业打印机通常工作在 203、300 或 600 DPI。AtomPrint 提供高精度的单位转换逻辑，确保打印出的物理尺寸与设计一致。

## 许可证

MIT
