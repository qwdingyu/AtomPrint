# ZL.Print 使用指南 / User Guide

## 1. 简介 (Introduction)
**ZL.Print** 是一个高性能、跨平台、多协议的工业打印中间件。它旨在为 .NET 开发者提供统一的接口来控制 ZPL (斑马)、TSPL (TSC)、CPCL (移动打印) 和 ESC/POS (票据) 打印机。

核心特性：
- **跨平台**: 支持 Windows, Linux, Docker (.NET Standard 2.0)。
- **多协议**: 双核引擎支持 ZPL, TSPL, CPCL, ESC/POS。
- **真正的中文支持**: 内置图形化渲染引擎，不依赖打印机字库，完美解决中文乱码。
- **状态监控**: 统一的状态查询接口 (缺纸、开盖、暂停)。
- **连接抽象**: 支持 TCP/IP, 串口 (Serial), USB (WinSpool), 及 Linux原生文件流。

## 2. 快速开始 (Quick Start)

### 2.1 安装
引用 `ZL.Print.dll` 或安装 NuGet 包。

### 2.2 基础打印 (Hello World)

```csharp
using ZL.Print.Core;
using ZL.Print.Transports;
using ZL.Print.Protocols.Zpl; // 选择 ZPL 协议
using System.Drawing;

// 1. 创建连接 (TCP)
using (var connection = new TcpConnection("192.168.1.200", 9100))
{
    // 2. 创建打印机实例 (注入 ZPL 协议)
    var printer = new Printer(connection, new ZplProtocol());
    
    // 3. 连接
    printer.Connect();

    // 4. 检查状态
    var status = printer.GetStatus();
    if (status == Contracts.PrinterStatus.Ready)
    {
        // 5. 发送指令 (ZPL)
        printer.Send("^XA^FO100,100^A0N,50,50^FDHello World^FS^XZ");
    }
}
```

## 3. 多协议支持 (Multi-Protocol)

只需更换 `IPrinterProtocol` 的实现类，即可适配不同品牌的打印机。

| 品牌/类型 | 推荐协议类 | 命名空间 |
| :--- | :--- | :--- |
| **Zebra (斑马)** | `ZplProtocol` | `ZL.Print.Protocols.Zpl` |
| **TSC / 佳博** | `TsplProtocol` | `ZL.Print.Protocols.Tspl` |
| **Zebra Mobile (移动)** | `CpclProtocol` | `ZL.Print.Protocols.Cpcl` |
| **Epson (票据)** | `EscPosProtocol` | `ZL.Print.Protocols.EscPos` |

### 示例：切换到 TSC 打印机

```csharp
using ZL.Print.Protocols.Tspl;

var printer = new Printer(connection, new TsplProtocol());
// 发送 TSPL 指令
printer.Send("SIZE 40 mm, 30 mm\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"Hello TSC\"\r\nPRINT 1\r\n");
```

## 4. 中文与图片打印 (Advanced)

无论使用何种协议，`ZL.Print` 都提供了统一的 **图片生成指令** 接口。这对于打印中文或 Logo 至关重要。

### 原理
ZL.Print 使用 `System.Drawing` 在内存中将文字或图片渲染为黑白位图，然后根据协议（如 ZPL 的 ^GFA 或 TSPL 的 BITMAP）将其转换为打印机能识别的指令。

### 示例：打印中文标签

```csharp
// 1. 准备中文位图 (使用 ZL.Print 内部未公开的 Helper 或自己生成 Bitmap)
// 为了方便，建议自行封装一个 TextToBitmap 方法
Bitmap bmp = CreateBitmapFromText("你好，世界", new Font("宋体", 24));

// 2. 生成跨协议指令
// protocol 会自动决定是生成 ^GFA (ZPL) 还是 BITMAP (TSPL)
byte[] imgCmd = printer.Protocol.GenerateImageCommand(bmp, 50, 50);

// 3. 发送
printer.Send("^XA"); // ZPL 头
printer.Send(imgCmd); // 图片
printer.Send("^XZ"); // ZPL 尾
```

**注意**: 不同协议的坐标系单位不同（Zebra 为 Dots, TSPL 也可以是 mm）。

## 5. 状态监控 (Status Monitoring)

```csharp
var status = printer.GetStatus();

if ((status & PrinterStatus.PaperOut) != 0) 
{
    Console.WriteLine("缺纸警告！");
}
if ((status & PrinterStatus.HeadOpen) != 0)
{
    Console.WriteLine("打印头未锁紧！");
}
```

## 6. 连接方式 (Transports)

| 类名 | 说明 | 平台支持 |
| :--- | :--- | :--- |
| `TcpConnection` | 网口打印 (推荐) | 全平台 |
| `SerialConnection` | 串口 (COM) | 全平台 |
| `WinSpoolConnection`| 驱动共享名 (USB/LPT) | **Windows Only** |

```csharp
// 串口连接
var conn = new SerialConnection("COM1", 9600);

// Windows 驱动连接 (USB)
var conn = new WinSpoolConnection("Zebra ZT410");
```
