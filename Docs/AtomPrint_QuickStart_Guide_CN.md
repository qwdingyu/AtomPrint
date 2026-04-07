# AtomPrint Industry X 快速入门指南 (Marketing & QuickStart)

> **"让指令集回归图形本质，让每一台打印机都懂中文。"**

AtomPrint 是一款针对工业级打印场景设计的**全协议调度中台**。它解决了工业现场最头疼的：品牌闭源、中文乱码、协议复杂、连接不稳四大痛点。

---

## 🚀 核心价值：为什么选择 AtomPrint？

1.  **全品牌兼容**：一套代码驱动 Zebra (ZPL), TSC/佳博 (TSPL), 汉印 (CPCL), 爱普生 (ESC/POS)。
2.  **100% 拒绝乱码**：内置 **Font Fallback** 技术，自动在边缘侧渲染 Unicode 字符，物理打印不依赖固件字库。
3.  **工业级连接池**：自研 TCP/Serial/USB 自动收割与重连机制，支持 7x24 高频不间断打印。
4.  **像素级还原**：图像、二维码、条码经过 **Atkinson 抖动算法**处理，在热敏纸上依然清晰锐利。

---

## 🛠️ 三分钟上手 (C# 示例)

### 1. 初始化服务
```csharp
// 创建打印资源管理器（负责连接池与心跳）
var printerManager = new PrinterManager(logger);

// 创建渲染引擎（负责将 JSON 布局转为像素比特流）
var layoutService = new LayoutRenderService(logger);
```

### 2. 定义标签布局
AtomPrint 使用简单的 JSON 结构来描述标签，就像写 HTML 一样简单。
```csharp
var myLabel = new AtomLayoutModel {
    Width = 100, Height = 60,
    Elements = new List<LayoutElement> {
        new LayoutElement { Type = "text", X = 5, Y = 5, Content = "产品标牌", FontSize = 24 },
        new LayoutElement { Type = "qrcode", X = 70, Y = 10, Width = 20, Height = 20, Content = "https://atom.ink" }
    }
};
```

### 3. 执行物理打印
```csharp
// 渲染并下发
using var bitmap = layoutService.RenderToBitmap(myLabel);
var protocol = new ZplProtocol(); // 指定 ZPL 协议
byte[] cmd = protocol.GenerateImageCommand(bitmap, 0, 0);

// 发送至物理 IP（自动管理连接）
await printerManager.SendRawBytesAsync("ZPL", "192.168.1.100:9100", cmd);
```

---

## 📦 常见应用场景

| 场景 | 核心组件 | 优势 |
| :--- | :--- | :--- |
| **物流面单** | Code 128 + 101x152mm 布局 | 支持复杂的快递单渲染，无拉伸。 |
| **工业溯源** | DataMatrix + 中文描述 | 解决工业零部件规格型号中小字符的清晰度。 |
| **零售价签** | QR Code + 自定义字体 | 可打印任意精美的 TTF/OTF 艺术字体。 |
| **PLC 映射** | Modbus -> Trigger | 通过工业信号直接驱动预设模板打印。 |

---

## 💡 开发者建议
*   **如果要兼容性**：请使用 `LayoutRenderService`。它能保证在任何品牌的打印机上效果完全一致。
*   **如果要极致速度**：可以混入 `SendRawBytesAsync` 发送原生协议脚本，适合简单的流水号跳号。

---
**ZL.Print Engine v2.0-Pro**
*Powering the future of Industrial Printing.*
