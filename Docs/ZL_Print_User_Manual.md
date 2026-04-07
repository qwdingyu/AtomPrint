# ZL.Print 开发者使用手册 (快速上手指南)

`ZL.Print` 是一个面向工业自动化、物流和仓促领域的 .NET 全栈打印中间件。它旨在屏蔽不同打印机协议（ZPL, TSPL, ESC/POS 等）和物理接口（TCP, Serial, USB）之间的差异，提供统一、稳健的编程接口。

## 1. 核心特性
- **全物理链路支持**: 支持 TCP (网络), Serial (串口), WinSpool (驱动队列), File (本地仿真)。
- **边缘渲染 (Edge Rendering)**: 独家保底技术。无需在打印机安装字库，由中间件自动将 HTML/文本转换为高锐度位图下派，完美解决中文乱码。
- **韧性通信机制**: 内置断线重连、发送重试与自愈逻辑，适应工业现场电磁干扰环境。
- **协议抽象化**: 一套代码通过更换协议实现类即可适配 Zebra, TSC, Honeywell 等多品牌打印机。

## 2. 快速上手演练
我们准备了一个交互式的 .NET 控制台演示程序，您可以直接运行并查看效果：
- **演示代码位置**: `Tools/Demo/Program.cs`
- **运行方式**: 
  ```bash
  cd Tools/Demo
  dotnet run
  ```
该演示程序包含了：TCP 握手、原始 ZPL 下发、中文字符边缘渲染以及状态实时解析的完整工作流。

## 3. 引用安装
直接引用 `ZL.Print` 项目或 DLL。
依赖项（通过 NuGet 安装）：
- `System.Drawing.Common`
- `Newtonsoft.Json`
- `System.IO.Ports` (如果使用串口)

## 3. 三大核心使用模式

### 模式一：原始指令模式 (Raw Commands)
适用于已经有现成标签模板（如 `.zpl` 格式）的场景。
```csharp
using ZL.Print.Core;
using ZL.Print.Protocols.Zpl;
using ZL.Print.Transports;

// 初始化：网络连接 + ZPL协议
var connection = new TcpConnection("192.168.1.100", 9100);
var protocol = new ZplProtocol();
var printer = new Printer(connection, protocol);

printer.Connect();
// 直接发送文本指令
printer.Send("^XA^FO50,50^A0N,50,50^FDHello World^FS^XZ");
```

### 模式二：边缘渲染模式 (保底中文解决方案)
**最推荐模式**。通过软件层渲染位图，解决打印机原生字体模糊、缺失或不兼容的问题。
```csharp
printer.Send("^XA");
// 参数：文本内容, 字体名称, 磅值, X坐标, Y坐标, 是否加粗
printer.SendAsImage("生产批次：20260103", "SimSun", 24, 50, 100, true);
printer.Send("^XZ");
```

### 模式三：状态反馈模式 (Safety First)
在打印前后检测物理状态，防范飞标、断纸等风险。
```csharp
var status = printer.GetStatus();
if (status.HasFlag(PrinterStatus.Ready)) {
    Console.WriteLine("打印机就绪");
} else {
    // status 是 Flag 枚举，可能同时包含 PaperOut | HeadOpen
    Console.WriteLine($"打印机警告: {status}"); 
}
```

## 4. 最佳实践
1. **使用 `using` 块**: 确保连接在用完后能被正确释放回收。
2. **连接复用**: `TcpConnection` 在 `Printer` 内部通过连接池机制管理，但在同一作业周期内建议保持 `Printer` 实例直到任务结束。
3. **坐标系适配**: `EdgeRenderer` 使用的是像素坐标，需要根据打印机的 DPI（203/300/600）进行简单换算（默认通常以 203 DPI 为准）。

## 5. 故障排查
- **无法连接**: 检查端口 9100 是否被占用，或网络防火墙是否阻断。
- **打印乱码**: 检查协议类是否匹配。如果是 Zebra 打印机请使用 `ZplProtocol`；如果是 TSC 打印机请使用 `TsplProtocol`。
- **中文打印为空白**: 请检查运行环境是否安装了对应字体（如 `SimSun`），或使用默认的模式二（边缘渲染）。

---
*ZL.Print - 为每一张标签的准确送达保驾护航。*
