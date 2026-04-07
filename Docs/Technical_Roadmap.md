# ZL.Print 技术演进路线图 (Technical Roadmap)

## 背景
随着 .NET 技术的快速迭代（.NET 8/9/10），微软正逐步移除对非 Windows 平台 `System.Drawing (GDI+)` 的支持。与此同时，存量的工业现场大量运行着基于 .NET Framework 4.6+ 的 WinForms 程序。
本路线图旨在规划 `ZL.Print` 核心库的演进，以达成 **"Write Once, Run Anywhere (Safely)"** 的目标。

## 架构原则
1.  **保持兼容性**：核心库必须保持 `netstandard2.0` 目标框架，确保能被 .NET 4.6 和 .NET 10 同时引用。
2.  **依赖剥离**：核心协议逻辑（拼接字符串、计算校验和）不应强依赖于特定的图形库对象（Bitmap/SKBitmap）。
3.  **按需适配**：通过重载 (Overloads) 或 扩展方法 (Extensions) 来适配不同的上层 UI 框架。

## 演进阶段

### 阶段 1：现状 (Current)
*   核心库依赖 `System.Drawing.Common`。
*   接口直接接收 `Bitmap` 对象。
*   **风险**：.NET 10 在 Linux/macOS 上将因找不到 GDI+ 而崩溃；但在 Windows (WinForms) 上依然稳健。

### 阶段 2：底层数据化 (Next Step)
在不破坏现有 API 的前提下，下沉核心逻辑。

```csharp
// 【新增】纯数据接口（核心）
// 无论是 GDI+ 还是 Skia，最终都把图片转成这个通过数组传进来
public interface IPrinterProtocol
{
    byte[] GenerateImage(byte[] bgraPixels, int width, int height); 
}
```

### 阶段 3：双轨适配 (Hybrid Support)

#### 3.1 兼容老用户 (Windows/GDI+)
保留现有方法，但内部实现改为**仅作为包装器**：

```csharp
// 依然存在于核心库，但在 Linux 上调用会报错
public byte[] GenerateImage(System.Drawing.Bitmap bmp) 
{
    // 1. LockBits 提取 byte[]
    var pixels = GetBytesFromBitmap(bmp); 
    // 2. 调用纯数据接口
    return GenerateImage(pixels, bmp.Width, bmp.Height);
}
```

#### 3.2 拥抱新架构 (Cross-Platform/Skia)
推荐通过扩展包 `ZL.Print.Skia` 提供支持，避免核心库体积膨胀（Skia 库比较大）。

```csharp
// 扩展方法
public static byte[] GenerateImage(this IPrinter printer, SkiaSharp.SKBitmap skBmp)
{
    // 1. Skia 提取 byte[] (skBmp.Bytes)
    // 2. 调用纯数据接口
    return printer.Protocol.GenerateImage(skBmp.Bytes, skBmp.Width, skBmp.Height);
}
```

## 总结
| 用户群体 | 运行环境 | 图形库 | 兼容性策略 |
| :--- | :--- | :--- | :--- |
| **传统工控** | WinForms / .NET 4.6 | System.Drawing | **完美兼容**。核心库不用变，Windows 自带 GDI+。 |
| **现代 Web/云** | Docker / Linux / .NET 10 | SkiaSharp | **完美兼容**。使用新的 Skia 扩展方法，避开 GDI+ 雷区。 |
| **Mac 开发** | macOS / .NET 9 | SkiaSharp | **完美兼容**。同上。 |

这一策略确保了我们不需要维护两个版本的代码库，而是通过**数据层+适配层**的设计解决跨平台冲突。
