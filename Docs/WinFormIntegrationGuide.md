# ZL.Print WinForm 集成指南

`ZL.Print` 核心库设计为 .NET Standard 2.0，完美兼容 .NET Framework 4.6.1+ 及 .NET Core/5+ 环境。本文档旨在指导开发者如何在 WinForm 桌面应用程序中集成打印与诊断功能。

## 1. 基础配置

在 WinForm 项目中引用 `ZL.Print.dll` 及其依赖项。确保已安装以下 NuGet 包：
- `Microsoft.Extensions.Logging.Abstractions`
- `System.IO.Ports` (如果需要串口支持)
- `System.Drawing.Common` (如果需要图像处理)

## 2. 初始化核心服务

通常建议在程序启动时初始化 `PrinterManager` 和 `DeviceDiscoveryService`。

```csharp
using ZL.Print.Services;
using Microsoft.Extensions.Logging;

public partial class MainForm : Form
{
    private PrinterManager _printerManager;
    private DeviceDiscoveryService _discoveryService;
    private DiagnosticOrchestrator _diagnostics;

    public MainForm()
    {
        InitializeComponent();
        
        // 初始化日志 (可选，此处使用空日志)
        ILoggerFactory loggerFactory = new LoggerFactory();
        var managerLogger = loggerFactory.CreateLogger<PrinterManager>();
        var discoveryLogger = loggerFactory.CreateLogger<DeviceDiscoveryService>();

        _printerManager = new PrinterManager(managerLogger);
        _discoveryService = new DeviceDiscoveryService(discoveryLogger);
        _diagnostics = new DiagnosticOrchestrator();
    }
}
```

## 3. 设备扫描与发现

```csharp
// 发现网络打印机 (9100 端口扫描)
var netDevices = await _discoveryService.DiscoverNetworkPrintersAsync();

// 发现本地 USB 打印机 (通过驱动名)
var usbDevices = _discoveryService.DiscoverUsbPrinters();

// 更新 UI 列表
foreach(var dev in netDevices) {
    listViewPrinters.Items.Add(new ListViewItem(new [] { dev.Name, dev.Address, dev.Type }));
}
```

## 4. 执行打印任务

使用 `ExecuteAsync` 确保连接并发安全。

```csharp
private async void btnPrint_Click(object sender, EventArgs e)
{
    string address = "192.168.1.100:9100";
    string protocol = "ZPL";
    string zpl = "^XA^FO50,50^A0N,50,50^FDWinForm Test^FS^XZ";

    try 
    {
        await _printerManager.ExecuteAsync(address, "tcp", protocol, async (printer) => 
        {
            printer.Send(zpl);
            await Task.CompletedTask;
        });
        MessageBox.Show("发送成功");
    }
    catch (Exception ex)
    {
        MessageBox.Show($"发送失败: {ex.Message}");
    }
}
```

## 5. 运行深度诊断

```csharp
private async void btnDiag_Click(object sender, EventArgs e)
{
    var provider = _diagnostics.GetProvider("ZPL");
    
    await _printerManager.ExecuteAsync(targetIp, "tcp", "ZPL", async (printer) => 
    {
        // 运行全量诊断（自动探测能力等级）
        var result = await provider.RunFullDiagnosticAsync(printer.Connection);
        
        // 显示结果
        txtFw.Text = result.Fingerprint.FirmwareVersion;
        txtSn.Text = result.Fingerprint.SerialNumber;
        lblStatus.Text = result.Sensors.IsPaperOut ? "缺纸" : "正常";
    });
}

// 核心库下沉后，WinForm 只需引用 ZL.Print 即可：
var manager = new PrinterManager(logger);
var diagnostics = new DiagnosticOrchestrator();

// 发起深度诊断，数据将自动通过后端 TelemetryService 参与改进计划
await manager.ExecuteAsync(ip, "tcp", "ZPL", async (printer) => {
    var result = await diagnostics.GetProvider("ZPL").RunFullDiagnosticAsync(printer.Connection);
    Console.WriteLine($"设备指纹已录入: {result.Fingerprint.ModelName}");
});
```

## 6. 注意事项

1. **单例模式**: 务必保持 `PrinterManager` 为单例，以复用 TCP 连接和信号量锁。
2. **串口清理**: 程序关闭时需调用 `_printerManager.Dispose()` 以释放串口和网络句柄。
3. **USB 权限**: 在 Linux 下直接访问 `/dev/usb/lp0` 需要 sudo 或 udev 规则权限；在 Windows 下通过 `WinSpool` 模式无需特殊权限。
