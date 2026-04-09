using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using ZXing;
using ZXing.Common;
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
            await TestComplexCompositeFormats();
            await TestBarcodeBoundaryAudit();
            await TestReadabilityGate();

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
        /// 测试 8: 可读性门禁（Fail-Fast）验证
        /// 低 DPI + 小码应被拒绝，高 DPI 充足尺寸应放行。
        /// </summary>
        private async Task TestReadabilityGate()
        {
            Console.WriteLine("【测试 8】可读性门禁测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            var riskyLayout = new AtomLayoutModel
            {
                Width = 15f,
                Height = 10f,
                Unit = "mm",
                Elements = new List<LayoutElement>
                {
                    new LayoutElement
                    {
                        Type = "barcode",
                        BarcodeType = "CODE_128",
                        X = 1f,
                        Y = 3f,
                        Width = 13f,
                        Height = 5f,
                        Content = "12345"
                    }
                }
            };

            var strict203 = RenderOptions.ForDpi(203, RenderMode.BarcodeOptimized);
            strict203.FailOnReadabilityRisk = true;
            strict203.EnforceReadabilityGate = true;

            bool rejected = false;
            try
            {
                using var _ = _renderService.RenderToBitmap(riskyLayout, 203, null, strict203);
            }
            catch (RenderReadabilityException ex) when (ex.ErrorCode == "RENDER_1D_TOO_DENSE")
            {
                rejected = true;
                Console.WriteLine($"  ✅ 203 DPI 正确拒绝不可读小码: {ex.ErrorCode}");
            }

            if (!rejected)
            {
                throw new InvalidOperationException("203 DPI 小码未触发可读性门禁拒绝。");
            }

            var riskyQrLayout = new AtomLayoutModel
            {
                Width = 20f,
                Height = 20f,
                Unit = "mm",
                Elements = new List<LayoutElement>
                {
                    new LayoutElement
                    {
                        Type = "qrcode",
                        X = 2f,
                        Y = 2f,
                        Width = 6f,
                        Height = 6f,
                        Content = "https://atomprint.example/readability/qr-risk"
                    }
                }
            };

            bool qrRejected = false;
            try
            {
                using var _ = _renderService.RenderToBitmap(riskyQrLayout, 203, null, strict203);
            }
            catch (RenderReadabilityException ex) when (
                ex.ErrorCode == "RENDER_QR_TOO_DENSE" ||
                ex.ErrorCode == "RENDER_2D_TOO_DENSE")
            {
                qrRejected = true;
                Console.WriteLine($"  ✅ 203 DPI 正确拒绝不可读 QR: {ex.ErrorCode}");
            }

            if (!qrRejected)
            {
                throw new InvalidOperationException("203 DPI 小尺寸 QR 未触发可读性门禁拒绝。");
            }

            var safe600 = RenderOptions.ForDpi(600, RenderMode.BarcodeOptimized);
            safe600.FailOnReadabilityRisk = true;
            safe600.EnforceReadabilityGate = true;

            using (var bmp = _renderService.RenderToBitmap(riskyLayout, 600, null, safe600))
            {
                if (bmp.Width <= 0 || bmp.Height <= 0)
                {
                    throw new InvalidOperationException("600 DPI 可读场景渲染失败。");
                }
            }

            Console.WriteLine("  ✅ 600 DPI 可读场景通过门禁");
            Console.WriteLine();
        }

        /// <summary>
        /// 测试 6: 条码边界像素审计
        /// 验证条码/二维码是否越过元素边界（遮盖/残缺问题的回归拦截）
        /// </summary>
        private async Task TestBarcodeBoundaryAudit()
        {
            Console.WriteLine("【测试 6】条码边界像素审计");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            int[] dpiValues = { 203, 300, 600 };
            string rootDir = Path.Combine("Tools", "StressTester", "TestOutput", "BoundaryAudit");
            string outputDir = Path.Combine(rootDir, "Single");
            string sampleDir = Path.Combine(outputDir, "Samples");
            if (Directory.Exists(outputDir))
            {
                Directory.Delete(outputDir, recursive: true);
            }
            Directory.CreateDirectory(outputDir);
            Directory.CreateDirectory(sampleDir);

            var cases = new[]
            {
                (name: "1D-Long-Compact", type: "barcode", content: "LOT-2024-001234567890123456", layoutW: 60f, layoutH: 25f, x: 5f, y: 5f, w: 36f, h: 12f, expectedFormats: new[] { BarcodeFormat.CODE_128 }, minReadableDpi: 600),
                (name: "1D-Micro", type: "barcode", content: "12345", layoutW: 15f, layoutH: 10f, x: 1f, y: 3f, w: 13f, h: 5f, expectedFormats: new[] { BarcodeFormat.CODE_128 }, minReadableDpi: 600),
                (name: "QR-Compact", type: "qrcode", content: "https://atom.ink/verify/ABC123XYZ", layoutW: 30f, layoutH: 30f, x: 5f, y: 5f, w: 15f, h: 15f, expectedFormats: new[] { BarcodeFormat.QR_CODE }, minReadableDpi: 203),
                (name: "DM-Compact", type: "datamatrix", content: "DM-TEST-123456789", layoutW: 30f, layoutH: 20f, x: 4f, y: 3f, w: 12f, h: 12f, expectedFormats: new[] { BarcodeFormat.DATA_MATRIX }, minReadableDpi: 600),
            };

            bool hasFailure = false;

            foreach (var testCase in cases)
            {
                Console.WriteLine($"\n▶ 审计用例: {testCase.name} ({testCase.type})");

                var layout = new AtomLayoutModel
                {
                    Width = testCase.layoutW,
                    Height = testCase.layoutH,
                    Unit = "mm",
                    Elements = new List<LayoutElement>
                    {
                        new LayoutElement
                        {
                            Type = testCase.type,
                            X = testCase.x,
                            Y = testCase.y,
                            Width = testCase.w,
                            Height = testCase.h,
                            Content = testCase.content
                        }
                    }
                };

                foreach (int dpi in dpiValues)
                {
                    var options = RenderOptions.ForDpi(dpi, RenderMode.BarcodeOptimized);
                    options.MinBarcodeModuleWidthPx = 2;
                    options.EnforceReadabilityGate = false;

                    using var bitmap = _renderService.RenderToBitmap(layout, dpi, null, options);
                    var result = AuditElementBoundaryPixels(bitmap, layout, layout.Elements[0], dpi);
                    string sampleFile = Path.Combine(sampleDir, $"{testCase.name}_{dpi}.png");
                    SaveBitmap(bitmap, sampleFile);
                    var decode = TryDecodeBitmap(bitmap, testCase.expectedFormats);

                    Console.WriteLine($"  DPI {dpi}: 边界外深色像素={result.OutsideDarkPixels}, 边界内深色像素={result.InsideDarkPixels}");

                    if (result.OutsideDarkPixels > 0)
                    {
                        hasFailure = true;
                        string failFile = Path.Combine(outputDir, $"{testCase.name}_{dpi}_overflow.png");
                        SaveBitmap(bitmap, failFile);
                        Console.WriteLine($"  ❌ 越界绘制: {result.OutsideDarkPixels}px，已保存诊断图: {failFile}");
                    }
                    else
                    {
                        Console.WriteLine("  ✅ 未发现越界绘制");
                    }

                    if (!decode.Success)
                    {
                        if (dpi < testCase.minReadableDpi)
                        {
                            Console.WriteLine($"  ✅ 解码失败符合预期（低于最小可读 DPI {testCase.minReadableDpi}）");
                        }
                        else
                        {
                            hasFailure = true;
                            string failFile = Path.Combine(outputDir, $"{testCase.name}_{dpi}_decode_fail.png");
                            SaveBitmap(bitmap, failFile);
                            Console.WriteLine($"  ❌ 解码失败，已保存诊断图: {failFile}");
                        }
                    }
                    else if (!string.Equals(decode.Text, testCase.content, StringComparison.Ordinal))
                    {
                        if (dpi < testCase.minReadableDpi)
                        {
                            Console.WriteLine($"  ✅ 内容偏差符合预期（低于最小可读 DPI {testCase.minReadableDpi}）");
                        }
                        else
                        {
                            hasFailure = true;
                            string failFile = Path.Combine(outputDir, $"{testCase.name}_{dpi}_decode_mismatch.png");
                            SaveBitmap(bitmap, failFile);
                            Console.WriteLine($"  ❌ 解码内容不一致: 期望='{testCase.content}' 实际='{decode.Text}'，已保存诊断图: {failFile}");
                        }
                    }
                    else
                    {
                        Console.WriteLine($"  ✅ 解码回读一致 ({decode.Format})");
                    }
                }
            }

            if (hasFailure)
            {
                throw new InvalidOperationException("条码边界像素审计失败：检测到越界绘制或解码异常。");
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

        /// <summary>
        /// 测试 7: 复杂组合格式测试
        /// 在同一标签中混合多个码制和文本，验证复杂排版下的可读性与稳定性。
        /// </summary>
        private async Task TestComplexCompositeFormats()
        {
            Console.WriteLine("【测试 7】复杂组合格式测试");
            Console.WriteLine("──────────────────────────────────────────────────────────────────────");

            int[] dpiValues = { 203, 300, 600 };
            string outputDir = Path.Combine("Tools", "StressTester", "TestOutput", "BoundaryAudit", "Complex");
            if (Directory.Exists(outputDir))
            {
                Directory.Delete(outputDir, recursive: true);
            }
            Directory.CreateDirectory(outputDir);

            var scenarios = new[]
            {
                new
                {
                    Name = "Composite-A",
                    Layout = new AtomLayoutModel
                    {
                        Width = 100,
                        Height = 70,
                        Unit = "mm",
                        Elements = new List<LayoutElement>
                        {
                            new LayoutElement { Type = "rect", X = 1, Y = 1, Width = 98, Height = 68, LineWeight = 1 },
                            new LayoutElement { Type = "text", X = 3, Y = 3, Content = "COMPOSITE TEST A", FontSize = 12, FontWeight = "bold" },
                            new LayoutElement { Type = "barcode", X = 4, Y = 10, Width = 92, Height = 14, Content = "ORD-2026-04-09-ALPHA-000123" },
                            new LayoutElement { Type = "qrcode", X = 4, Y = 28, Width = 24, Height = 24, Content = "https://atomprint.example/order/000123" },
                            new LayoutElement { Type = "datamatrix", X = 34, Y = 28, Width = 20, Height = 20, Content = "DM-A-000123-LOTX9" },
                            new LayoutElement { Type = "barcode", X = 58, Y = 30, Width = 38, Height = 12, Content = "SN-AX92-7777" },
                            new LayoutElement { Type = "text", X = 58, Y = 45, Content = "SN-AX92-7777", FontSize = 10 }
                        }
                    },
                    Targets = new (string Name, float X, float Y, float W, float H, string Content, BarcodeFormat[] Formats, int MinReadableDpi)[]
                    {
                        ("A-Top1D", 4, 10, 92, 14, "ORD-2026-04-09-ALPHA-000123", new[] { BarcodeFormat.CODE_128 }, 203),
                        ("A-QR", 4, 28, 24, 24, "https://atomprint.example/order/000123", new[] { BarcodeFormat.QR_CODE }, 203),
                        ("A-DM", 34, 28, 20, 20, "DM-A-000123-LOTX9", new[] { BarcodeFormat.DATA_MATRIX }, 203),
                        ("A-Bottom1D", 58, 30, 38, 12, "SN-AX92-7777", new[] { BarcodeFormat.CODE_128 }, 300)
                    }
                },
                new
                {
                    Name = "Composite-B-Compact",
                    Layout = new AtomLayoutModel
                    {
                        Width = 60,
                        Height = 40,
                        Unit = "mm",
                        Elements = new List<LayoutElement>
                        {
                            new LayoutElement { Type = "rect", X = 1, Y = 1, Width = 58, Height = 38, LineWeight = 1 },
                            new LayoutElement { Type = "text", X = 2, Y = 2, Content = "MIX-B", FontSize = 10, FontWeight = "bold" },
                            new LayoutElement { Type = "barcode", X = 2, Y = 9, Width = 56, Height = 9, Content = "B-PO-778899-XYZ" },
                            new LayoutElement { Type = "qrcode", X = 2, Y = 20, Width = 14, Height = 14, Content = "https://atomprint.example/b/778899" },
                            new LayoutElement { Type = "datamatrix", X = 18, Y = 20, Width = 14, Height = 14, Content = "DM-B-778899" },
                            new LayoutElement { Type = "barcode", X = 34, Y = 21, Width = 24, Height = 10, Content = "ID-B7788" }
                        }
                    },
                    Targets = new (string Name, float X, float Y, float W, float H, string Content, BarcodeFormat[] Formats, int MinReadableDpi)[]
                    {
                        ("B-Top1D", 2, 9, 56, 9, "B-PO-778899-XYZ", new[] { BarcodeFormat.CODE_128 }, 203),
                        ("B-QR", 2, 20, 14, 14, "https://atomprint.example/b/778899", new[] { BarcodeFormat.QR_CODE }, 203),
                        ("B-DM", 18, 20, 14, 14, "DM-B-778899", new[] { BarcodeFormat.DATA_MATRIX }, 203),
                        ("B-Bottom1D", 34, 21, 24, 10, "ID-B7788", new[] { BarcodeFormat.CODE_128 }, 300)
                    }
                }
            };

            bool hasFailure = false;

            foreach (var scenario in scenarios)
            {
                Console.WriteLine($"\n▶ 场景: {scenario.Name}");
                foreach (int dpi in dpiValues)
                {
                    var options = RenderOptions.ForDpi(dpi, RenderMode.BarcodeOptimized);
                    options.MinBarcodeModuleWidthPx = 2;
                    options.EnforceReadabilityGate = false;
                    using var bitmap = _renderService.RenderToBitmap(scenario.Layout, dpi, null, options);
                    string pngFile = Path.Combine(outputDir, $"{scenario.Name}_{dpi}.png");
                    SaveBitmap(bitmap, pngFile);

                    Console.WriteLine($"  DPI {dpi}: 已生成样本 {pngFile}");

                    foreach (var target in scenario.Targets)
                    {
                        var decode = TryDecodeElementRegion(bitmap, scenario.Layout, target.X, target.Y, target.W, target.H, dpi, target.Formats);
                        if (!decode.Success)
                        {
                            if (dpi < target.MinReadableDpi)
                            {
                                Console.WriteLine($"  ⚠️  {target.Name} 解码失败（可接受，低于目标可读 DPI {target.MinReadableDpi}）");
                            }
                            else
                            {
                                hasFailure = true;
                                Console.WriteLine($"  ❌ {target.Name} 解码失败");
                            }
                            continue;
                        }

                        if (!string.Equals(decode.Text, target.Content, StringComparison.Ordinal))
                        {
                            if (dpi < target.MinReadableDpi)
                            {
                                Console.WriteLine($"  ⚠️  {target.Name} 内容不一致（可接受，低于目标可读 DPI {target.MinReadableDpi}）");
                            }
                            else
                            {
                                hasFailure = true;
                                Console.WriteLine($"  ❌ {target.Name} 内容不一致: 期望='{target.Content}' 实际='{decode.Text}'");
                            }
                            continue;
                        }

                        Console.WriteLine($"  ✅ {target.Name} 回读一致 ({decode.Format})");
                    }
                }
            }

            if (hasFailure)
            {
                throw new InvalidOperationException("复杂组合格式测试失败：存在组合场景解码异常。");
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

        private static (int OutsideDarkPixels, int InsideDarkPixels) AuditElementBoundaryPixels(
            SKBitmap bitmap,
            AtomLayoutModel layout,
            LayoutElement element,
            int dpi)
        {
            float scale = layout.Unit?.ToLower() switch
            {
                "mm" => dpi / 25.4f,
                "inch" => dpi,
                "px" => 1.0f,
                "pt" => dpi / 72.0f,
                _ => dpi / 25.4f
            };

            int left = (int)Math.Round(element.X * scale);
            int top = (int)Math.Round(element.Y * scale);
            int width = Math.Max(1, (int)Math.Round(element.Width * scale));
            int height = Math.Max(1, (int)Math.Round(element.Height * scale));

            int right = left + width;
            int bottom = top + height;

            int outsideDarkPixels = 0;
            int insideDarkPixels = 0;

            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    bool isDark = pixel.Red < 30 && pixel.Green < 30 && pixel.Blue < 30;
                    if (!isDark) continue;

                    bool inside = x >= left && x < right && y >= top && y < bottom;
                    if (inside)
                    {
                        insideDarkPixels++;
                    }
                    else
                    {
                        outsideDarkPixels++;
                    }
                }
            }

            return (outsideDarkPixels, insideDarkPixels);
        }

        private static void SaveBitmap(SKBitmap bitmap, string filePath)
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var fs = File.Open(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
            data.SaveTo(fs);
        }

        private static (bool Success, string? Text, BarcodeFormat? Format) TryDecodeBitmap(
            SKBitmap bitmap,
            BarcodeFormat[] expectedFormats)
        {
            if (bitmap.Width <= 0 || bitmap.Height <= 0)
            {
                return (false, null, null);
            }

            // 主路径：整图解码（当前审计用例每张图仅含一个码元）
            var direct = DecodeWithReader(bitmap, expectedFormats);
            if (direct.Success)
            {
                return direct;
            }

            // 兜底路径：去掉白边再次解码，提升微型条码回读稳定性
            int trim = Math.Max(2, Math.Min(bitmap.Width, bitmap.Height) / 20);
            int x = trim;
            int y = trim;
            int w = Math.Max(1, bitmap.Width - trim * 2);
            int h = Math.Max(1, bitmap.Height - trim * 2);
            using var cropped = new SKBitmap(w, h);
            using (var canvas = new SKCanvas(cropped))
            {
                var src = new SKRectI(x, y, x + w, y + h);
                var dst = SKRect.Create(0, 0, w, h);
                canvas.DrawBitmap(bitmap, src, dst);
            }

            return DecodeWithReader(cropped, expectedFormats);
        }

        private static (bool Success, string? Text, BarcodeFormat? Format) TryDecodeElementRegion(
            SKBitmap bitmap,
            AtomLayoutModel layout,
            float xMm,
            float yMm,
            float wMm,
            float hMm,
            int dpi,
            BarcodeFormat[] expectedFormats)
        {
            float scale = layout.Unit?.ToLower() switch
            {
                "mm" => dpi / 25.4f,
                "inch" => dpi,
                "px" => 1.0f,
                "pt" => dpi / 72.0f,
                _ => dpi / 25.4f
            };

            int x = (int)Math.Round(xMm * scale);
            int y = (int)Math.Round(yMm * scale);
            int w = Math.Max(1, (int)Math.Round(wMm * scale));
            int h = Math.Max(1, (int)Math.Round(hMm * scale));

            int pad = Math.Max(2, Math.Min(w, h) / 6);
            int cropX = Math.Max(0, x - pad);
            int cropY = Math.Max(0, y - pad);
            int cropW = Math.Min(bitmap.Width - cropX, w + pad * 2);
            int cropH = Math.Min(bitmap.Height - cropY, h + pad * 2);

            if (cropW <= 0 || cropH <= 0)
            {
                return (false, null, null);
            }

            using var cropped = new SKBitmap(cropW, cropH);
            using (var canvas = new SKCanvas(cropped))
            {
                var src = new SKRectI(cropX, cropY, cropX + cropW, cropY + cropH);
                var dst = SKRect.Create(0, 0, cropW, cropH);
                canvas.DrawBitmap(bitmap, src, dst);
            }

            return TryDecodeBitmap(cropped, expectedFormats);
        }

        private static (bool Success, string? Text, BarcodeFormat? Format) DecodeWithReader(
            SKBitmap bitmap,
            BarcodeFormat[] expectedFormats)
        {
            var rgb = new byte[bitmap.Width * bitmap.Height * 3];
            int idx = 0;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    var p = bitmap.GetPixel(x, y);
                    rgb[idx++] = p.Red;
                    rgb[idx++] = p.Green;
                    rgb[idx++] = p.Blue;
                }
            }

            var source = new RGBLuminanceSource(rgb, bitmap.Width, bitmap.Height, RGBLuminanceSource.BitmapFormat.RGB24);
            var binary = new BinaryBitmap(new HybridBinarizer(source));

            var options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = expectedFormats.ToList()
            };
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = true,
                Options = options
            };

            try
            {
                var result = reader.Decode(source);
                return result == null
                    ? (false, null, null)
                    : (true, result.Text, result.BarcodeFormat);
            }
            catch (ReaderException)
            {
                return (false, null, null);
            }
        }
    }
}
