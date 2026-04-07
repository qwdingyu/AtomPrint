using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using ZL.Print.WebAgent.Models.Layout;
using ZL.Print.WebAgent.Services.Layout;
using ZL.Print.WebAgent.Services.Layout.Calibration;

namespace ZL.Print.Tools.StressTester
{
    /// <summary>
    /// 跨 DPI 一致性验证测试
    /// 验证同一布局在不同 DPI 打印机上的物理尺寸一致性
    /// </summary>
    class CrossDpiConsistencyTest
    {
        private readonly LayoutRenderService _renderService;
        private readonly ILogger _logger;

        public CrossDpiConsistencyTest(ILoggerFactory loggerFactory)
        {
            _logger = loggerFactory.CreateLogger<CrossDpiConsistencyTest>();
            _renderService = new LayoutRenderService(loggerFactory.CreateLogger<LayoutRenderService>());
        }

        public async Task RunAllTestsAsync()
        {
            Console.WriteLine("╔══════════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║         AtomPrint 跨 DPI 一致性验证测试套件                          ║");
            Console.WriteLine("╚══════════════════════════════════════════════════════════════════════╝\n");

            await TestPhysicalSizeAccuracy();
            await TestBarcodeModuleWidth();
            await TestQrCodeDimensions();
            await TestMicroLabelPrecision();
            await TestLargeLabelConsistency();

            Console.WriteLine("\n╔══════════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║                    所有测试完成 ✓                                   ║");
            Console.WriteLine("╚══════════════════════════════════════════════════════════════════════╝");
        }

        /// <summary>
        /// 测试 1: 物理尺寸精度
        /// 验证在不同 DPI 下输出的物理尺寸误差
        /// </summary>
        private async Task TestPhysicalSizeAccuracy()
        {
            Console.WriteLine("【测试 1】物理尺寸精度测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            var testLayouts = new[]
            {
                (name: "标准标签", width: 100f, height: 60f),
                (name: "小型标签", width: 50f, height: 30f),
                (name: "微型标签", width: 15f, height: 10f),
            };

            int[] dpiValues = { 203, 300, 600 };

            foreach (var (name, width, height) in testLayouts)
            {
                Console.WriteLine($"\n▶ 测试布局: {name} ({width}x{height}mm)");

                var layout = new AtomLayoutModel
                {
                    Width = width,
                    Height = height,
                    Unit = "mm",
                    Elements = new List<LayoutElement>
                    {
                        new LayoutElement { Type = "rect", X = 0, Y = 0, Width = width, Height = height, LineWeight = 2 }
                    }
                };

                var results = new Dictionary<int, (int px, float mm)>();

                foreach (int dpi in dpiValues)
                {
                    using var bitmap = _renderService.RenderToBitmap(layout, dpi, null, RenderOptions.ForDpi(dpi));
                    float actualMm = RenderPrecisionHelper.PixelsToMm(bitmap.Width, dpi);
                    results[dpi] = (bitmap.Width, actualMm);

                    float errorPercent = RenderPrecisionHelper.CalculateErrorPercent(actualMm, width);
                    Console.WriteLine($"  DPI {dpi}: {bitmap.Width}px → {actualMm:F3}mm (误差: {errorPercent:F3}%)");

                    if (errorPercent > 0.5)
                    {
                        Console.WriteLine($"  ⚠️  警告: 误差超过 0.5%");
                    }
                }

                // 验证跨 DPI 一致性
                var baseResult = results[203];
                bool consistent = true;
                foreach (int dpi in new[] { 300, 600 })
                {
                    float diff = Math.Abs(results[dpi].mm - baseResult.mm);
                    if (diff > 0.1f) // 跨 DPI 差异不应超过 0.1mm
                    {
                        consistent = false;
                        Console.WriteLine($"  ❌ DPI {dpi} 与 203 DPI 差异 {diff:F3}mm，超过阈值");
                    }
                }

                if (consistent)
                {
                    Console.WriteLine($"  ✅ 跨 DPI 一致性通过");
                }
            }

            Console.WriteLine();
        }

        /// <summary>
        /// 测试 2: 条码模块宽度优化
        /// 验证条码模块宽度在不同 DPI 下的一致性
        /// </summary>
        private async Task TestBarcodeModuleWidth()
        {
            Console.WriteLine("【测试 2】条码模块宽度测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            var testCases = new[]
            {
                (content: "123456789", widthMm: 40f, heightMm: 15f),
                (content: "ABC-12345-XYZ", widthMm: 50f, heightMm: 20f),
                (content: "LOT-2024-001234", widthMm: 60f, heightMm: 25f),
            };

            int[] dpiValues = { 203, 300, 600 };

            foreach (var (content, widthMm, heightMm) in testCases)
            {
                Console.WriteLine($"\n▶ 条码内容: {content} ({widthMm}x{heightMm}mm)");

                var layout = new AtomLayoutModel
                {
                    Width = widthMm,
                    Height = heightMm,
                    Unit = "mm",
                    Elements = new List<LayoutElement>
                    {
                        new LayoutElement
                        {
                            Type = "barcode",
                            X = 2,
                            Y = 2,
                            Width = widthMm - 4,
                            Height = heightMm - 4,
                            Content = content
                        }
                    }
                };

                foreach (int dpi in dpiValues)
                {
                    var options = RenderOptions.ForDpi(dpi, RenderMode.BarcodeOptimized);
                    options.MinBarcodeModuleWidthPx = 2;

                    using var bitmap = _renderService.RenderToBitmap(layout, dpi, null, options);

                    // 分析条码区域的模块宽度
                    int barcodeAreaPx = (int)((widthMm - 4) * dpi / 25.4f);
                    var optimal = RenderPrecisionHelper.CalculateOptimalModuleWidth(
                        BarcodeSpec.Code128, widthMm - 4, dpi);

                    Console.WriteLine($"  DPI {dpi}: 位图 {bitmap.Width}x{bitmap.Height}px, 推荐模块宽度: {optimal.ModuleWidthPx}px");
                    Console.WriteLine($"        实际利用率: {optimal.WidthUtilization:P1}, 状态: {optimal.Recommendation}");
                }
            }

            Console.WriteLine();
        }

        /// <summary>
        /// 测试 3: 二维码尺寸测试
        /// 验证 QR 码在不同 DPI 下的正方形模块
        /// </summary>
        private async Task TestQrCodeDimensions()
        {
            Console.WriteLine("【测试 3】二维码正方形模块测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            var testCases = new[]
            {
                (content: "HELLO", sizeMm: 15f),
                (content: "https://atom.ink/verify/12345", sizeMm: 20f),
                (content: "DATA-MATRIX-TEST-1234567890", sizeMm: 25f),
            };

            int[] dpiValues = { 203, 300, 600 };

            foreach (var (content, sizeMm) in testCases)
            {
                Console.WriteLine($"\n▶ 二维码: {content.Substring(0, Math.Min(20, content.Length))}... ({sizeMm}mm)");

                var layout = new AtomLayoutModel
                {
                    Width = sizeMm,
                    Height = sizeMm,
                    Unit = "mm",
                    Elements = new List<LayoutElement>
                    {
                        new LayoutElement
                        {
                            Type = "qrcode",
                            X = 0,
                            Y = 0,
                            Width = sizeMm,
                            Height = sizeMm,
                            Content = content
                        }
                    }
                };

                foreach (int dpi in dpiValues)
                {
                    using var bitmap = _renderService.RenderToBitmap(layout, dpi, null, RenderOptions.ForDpi(dpi));

                    float aspectRatio = (float)bitmap.Width / bitmap.Height;
                    float widthError = RenderPrecisionHelper.CalculateErrorPercent(
                        RenderPrecisionHelper.PixelsToMm(bitmap.Width, dpi), sizeMm);
                    float heightError = RenderPrecisionHelper.CalculateErrorPercent(
                        RenderPrecisionHelper.PixelsToMm(bitmap.Height, dpi), sizeMm);

                    Console.WriteLine($"  DPI {dpi}: {bitmap.Width}x{bitmap.Height}px, 长宽比: {aspectRatio:F4}");
                    Console.WriteLine($"        宽度误差: {widthError:F3}%, 高度误差: {heightError:F3}%");

                    if (Math.Abs(aspectRatio - 1.0f) > 0.01f)
                    {
                        Console.WriteLine($"  ⚠️  警告: 长宽比偏离 1.0");
                    }
                }
            }

            Console.WriteLine();
        }

        /// <summary>
        /// 测试 4: 微型标签精度测试
        /// 验证微型标签（<15mm）的条码可扫性
        /// </summary>
        private async Task TestMicroLabelPrecision()
        {
            Console.WriteLine("【测试 4】微型标签精度测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            var microLabels = new[]
            {
                (name: "珠宝标签", width: 10f, height: 8f),
                (name: "电子元件", width: 12f, height: 6f),
                (name: "微型追溯", width: 15f, height: 10f),
            };

            int[] dpiValues = { 203, 300, 600 };

            foreach (var (name, width, height) in microLabels)
            {
                Console.WriteLine($"\n▶ {name}: {width}x{height}mm");

                var layout = new AtomLayoutModel
                {
                    Width = width,
                    Height = height,
                    Unit = "mm",
                    Elements = new List<LayoutElement>
                    {
                        new LayoutElement { Type = "text", X = 1, Y = 1, Content = "ID:123", FontSize = 8 },
                        new LayoutElement
                        {
                            Type = "barcode",
                            X = 1,
                            Y = 3,
                            Width = width - 2,
                            Height = height - 4,
                            Content = "12345"
                        }
                    }
                };

                foreach (int dpi in dpiValues)
                {
                    var options = RenderOptions.ForDpi(dpi, RenderMode.BarcodeOptimized);
                    options.MinBarcodeModuleWidthPx = 2;

                    using var bitmap = _renderService.RenderToBitmap(layout, dpi, null, options);

                    float actualWidthMm = RenderPrecisionHelper.PixelsToMm(bitmap.Width, dpi);
                    float actualHeightMm = RenderPrecisionHelper.PixelsToMm(bitmap.Height, dpi);

                    // 计算条码模块宽度
                    float barcodeWidthMm = width - 2;
                    int expectedModules = 11; // Code 128 最小模块数
                    float moduleWidthIdeal = barcodeWidthMm / expectedModules;
                    float moduleWidthPx = moduleWidthIdeal * dpi / 25.4f;

                    Console.WriteLine($"  DPI {dpi}: {bitmap.Width}x{bitmap.Height}px ({actualWidthMm:F2}x{actualHeightMm:F2}mm)");
                    Console.WriteLine($"        理想模块宽度: {moduleWidthPx:F2}px, 实际条码区域: {(width-2)*dpi/25.4f:F1}px");

                    // 评估可扫性
                    if (moduleWidthPx >= 1.5f)
                    {
                        Console.WriteLine($"  ✅ 条码可扫性: 良好 (模块宽度 {moduleWidthPx:F1}px ≥ 1.5px)");
                    }
                    else if (moduleWidthPx >= 1.0f)
                    {
                        Console.WriteLine($"  ⚠️  条码可扫性: 一般 (模块宽度 {moduleWidthPx:F1}px)");
                    }
                    else
                    {
                        Console.WriteLine($"  ❌ 条码可扫性: 较差 (模块宽度 {moduleWidthPx:F1}px < 1.0px)");
                    }
                }
            }

            Console.WriteLine();
        }

        /// <summary>
        /// 测试 5: 大型标签一致性测试
        /// 验证大型标签在连续打印中的尺寸一致性
        /// </summary>
        private async Task TestLargeLabelConsistency()
        {
            Console.WriteLine("【测试 5】大型标签一致性测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            var largeLabel = (width: 120f, height: 80f, name: "物流面单");
            int dpi = 203;
            int batchSize = 10;

            Console.WriteLine($"\n▶ {largeLabel.name}: {largeLabel.width}x{largeLabel.height}mm (批量 {batchSize} 张)");

            var layout = new AtomLayoutModel
            {
                Width = largeLabel.width,
                Height = largeLabel.height,
                Unit = "mm",
                Elements = new List<LayoutElement>
                {
                    new LayoutElement { Type = "text", X = 5, Y = 5, Content = "批量测试标签", FontSize = 24 },
                    new LayoutElement { Type = "rect", X = 2, Y = 2, Width = largeLabel.width - 4, Height = largeLabel.height - 4, LineWeight = 2 },
                    new LayoutElement { Type = "qrcode", X = largeLabel.width - 25, Y = largeLabel.height - 25, Width = 20, Height = 20, Content = "BATCH-TEST-001" }
                }
            };

            var widths = new List<float>();
            var heights = new List<float>();

            for (int i = 0; i < batchSize; i++)
            {
                using var bitmap = _renderService.RenderToBitmap(layout, dpi, null, RenderOptions.ForDpi(dpi));
                widths.Add(RenderPrecisionHelper.PixelsToMm(bitmap.Width, dpi));
                heights.Add(RenderPrecisionHelper.PixelsToMm(bitmap.Height, dpi));
            }

            // 统计分析
            float avgWidth = widths.Count > 0 ? widths.Average() : 0;
            float avgHeight = heights.Count > 0 ? heights.Average() : 0;
            float widthStdDev = CalculateStdDev(widths);
            float heightStdDev = CalculateStdDev(heights);

            Console.WriteLine($"\n  尺寸统计 (批量 {batchSize} 张):");
            Console.WriteLine($"    宽度: 平均 {avgWidth:F3}mm, 标准差 {widthStdDev:F4}mm");
            Console.WriteLine($"    高度: 平均 {avgHeight:F3}mm, 标准差 {heightStdDev:F4}mm");
            Console.WriteLine($"    宽度范围: {widths.Min():F3} - {widths.Max():F3}mm");
            Console.WriteLine($"    高度范围: {heights.Min():F3} - {heights.Max():F3}mm");

            // 验证一致性
            float widthRange = widths.Max() - widths.Min();
            float heightRange = heights.Max() - heights.Min();

            if (widthRange < 0.05f && heightRange < 0.05f)
            {
                Console.WriteLine($"  ✅ 批量一致性: 优秀 (范围 < 0.05mm)");
            }
            else if (widthRange < 0.1f && heightRange < 0.1f)
            {
                Console.WriteLine($"  ✅ 批量一致性: 良好 (范围 < 0.1mm)");
            }
            else
            {
                Console.WriteLine($"  ⚠️  批量一致性: 需要关注 (范围 {widthRange:F3}x{heightRange:F3}mm)");
            }

            Console.WriteLine();
        }

        private static float CalculateStdDev(List<float> values)
        {
            if (values.Count < 2) return 0;
            float avg = values.Average();
            float sumSquares = values.Sum(v => (v - avg) * (v - avg));
            return (float)Math.Sqrt(sumSquares / (values.Count - 1));
        }
    }
}
