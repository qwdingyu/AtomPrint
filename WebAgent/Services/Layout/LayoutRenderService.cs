using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using ZL.Print.WebAgent.Models.Layout;
using ZL.Print.WebAgent.Services.Layout.Calibration;
using ZXing;
using ZXing.QrCode;
using ZXing.Common;
using ZXing.Datamatrix;

namespace ZL.Print.WebAgent.Services.Layout
{
    public class LayoutRenderService
    {
        private readonly ILogger<LayoutRenderService> _logger;
        private readonly PrinterCalibrationService? _calibrationService;

        private const float MM_PER_INCH = 25.4f;
        private static readonly int[] STANDARD_DPI_VALUES = { 203, 300, 600 };

        public LayoutRenderService(
            ILogger<LayoutRenderService> logger,
            PrinterCalibrationService? calibrationService = null)
        {
            _logger = logger;
            _calibrationService = calibrationService;
        }

        private AtomLayoutModel ResolveVariables(AtomLayoutModel original, IDictionary<string, string>? variables)
        {
            var layout = new AtomLayoutModel
            {
                Width = original.Width,
                Height = original.Height,
                Unit = original.Unit,
                Elements = new List<LayoutElement>()
            };

            foreach (var el in original.Elements)
            {
                var newEl = el.Clone();

                if (newEl.SourceMode == "variable" && !string.IsNullOrEmpty(newEl.VariableName))
                {
                    if (variables != null && variables.TryGetValue(newEl.VariableName, out var val))
                    {
                        newEl.Content = val;
                    }
                }
                else if (newEl.SourceMode == "datetime")
                {
                    newEl.Content = DateTime.Now.ToString(newEl.DateFormat ?? "yyyy-MM-dd HH:mm:ss");
                }
                else if (newEl.SourceMode == "counter")
                {
                    if (variables != null && variables.TryGetValue(newEl.VariableName ?? "Counter", out var currentVal) && int.TryParse(currentVal, out int val))
                    {
                        newEl.Content = val.ToString().PadLeft(newEl.CounterPadding ?? 0, '0');
                    }
                    else
                    {
                        newEl.Content = (newEl.CounterStart ?? 0).ToString().PadLeft(newEl.CounterPadding ?? 0, '0');
                    }
                }

                layout.Elements.Add(newEl);
            }
            return layout;
        }

        /// <summary>
        /// Renders the layout model to a SKBitmap with precision guarantees.
        /// Supports physical-size-first rendering for cross-device consistency.
        /// </summary>
        /// <param name="layout">The layout model to render</param>
        /// <param name="targetDpi">Target DPI (203, 300, or 600)</param>
        /// <param name="variables">Optional variables for dynamic content</param>
        /// <param name="options">Optional render options for advanced control</param>
        public SKBitmap RenderToBitmap(
            AtomLayoutModel layout, 
            int targetDpi = 203, 
            IDictionary<string, string>? variables = null,
            RenderOptions? options = null)
        {
            options ??= RenderOptions.Default;
            
            var processedLayout = ResolveVariables(layout, variables);

            // 应用打印机校准（如果可用且启用）
            if (_calibrationService != null && options.UsePrinterCalibration)
            {
                // 尝试从布局或变量中获取打印机地址
                // 这里需要调用方传入 printerAddress，或通过其他方式获取
            }

            // DPI 验证
            targetDpi = ValidateDpi(targetDpi);
            options.TargetDpi = targetDpi;

            // 计算统一的单位到像素缩放因子
            float unitToPxScaleFactor = CalculateScaleFactor(processedLayout.Unit, targetDpi);
            var symbolMatrixCache = BuildSymbolMatrixCache(processedLayout);

            // 根据渲染模式计算尺寸
            int widthPx, heightPx;
            ErrorBudget? errorBudget = null;

            switch (options.Mode)
            {
                case RenderMode.PhysicalSizeFirst:
                    (widthPx, heightPx, errorBudget) = CalculateDimensionsPhysicalFirst(
                        processedLayout.Width, 
                        processedLayout.Height, 
                        unitToPxScaleFactor, 
                        options.ErrorBudgetMm,
                        targetDpi);
                    break;

                case RenderMode.BarcodeOptimized:
                    (widthPx, heightPx, errorBudget) = CalculateDimensionsBarcodeOptimized(
                        processedLayout, 
                        unitToPxScaleFactor, 
                        options,
                        targetDpi);
                    break;

                case RenderMode.HighPrecision:
                    (widthPx, heightPx, errorBudget) = CalculateDimensionsHighPrecision(
                        processedLayout.Width,
                        processedLayout.Height,
                        unitToPxScaleFactor,
                        targetDpi);
                    break;

                case RenderMode.PixelPrecisionFirst:
                default:
                    // 传统模式：使用 Ceiling（保留向后的兼容性）
                    widthPx = (int)Math.Ceiling(processedLayout.Width * unitToPxScaleFactor);
                    heightPx = (int)Math.Ceiling(processedLayout.Height * unitToPxScaleFactor);
                    break;
            }

            // 安全限制
            int unclampedWidthPx = widthPx;
            int unclampedHeightPx = heightPx;
            widthPx = Math.Clamp(widthPx, 1, 4000);
            heightPx = Math.Clamp(heightPx, 1, 4000);
            bool canvasClamped = widthPx != unclampedWidthPx || heightPx != unclampedHeightPx;

            if (canvasClamped && options.FailOnReadabilityRisk)
            {
                throw new RenderReadabilityException(
                    $"布局超出渲染画布上限: 期望 {unclampedWidthPx}x{unclampedHeightPx}px，实际被限制为 {widthPx}x{heightPx}px",
                    "RENDER_CANVAS_CLAMPED",
                    new RenderReadabilityAdvice
                    {
                        SymbolCategory = "layout",
                        TargetDpi = targetDpi,
                        CurrentModulePx = 0,
                        RequiredModulePx = 0,
                        SuggestedAction = "Reduce layout size or split into multiple labels."
                    });
            }

            if (options.FailOnReadabilityRisk)
            {
                ValidateReadabilityOrThrow(processedLayout, unitToPxScaleFactor, options, targetDpi, symbolMatrixCache);
            }

            _logger.LogInformation(
                "Rendering layout: {Width}{Unit}x{Height}{Unit} @ {Dpi} DPI. Mode: {Mode}. Output: {OutputWidth}x{OutputHeight} px",
                processedLayout.Width, processedLayout.Unit, processedLayout.Height, processedLayout.Unit, targetDpi, 
                options.Mode, widthPx, heightPx);

            _logger.LogDebug("DPI Scale Strategy: Web-First (96 DPI base). ScaleFactor: {Scale}", unitToPxScaleFactor);

            if (errorBudget != null && !errorBudget.IsWithinBudget)
            {
                _logger.LogWarning(
                    "Dimensions exceed error budget: {WidthError}mm x {HeightError}mm (budget: {Budget}mm)",
                    errorBudget.WidthErrorMm, errorBudget.HeightErrorMm, errorBudget.MaxAllowedMm);
            }

            var info = new SKImageInfo(widthPx, heightPx);
            var bmp = new SKBitmap(info);

            using (var canvas = new SKCanvas(bmp))
            {
                canvas.Clear(SKColors.White);

                // 传递缩放因子和选项给每个元素
                for (int i = 0; i < processedLayout.Elements.Count; i++)
                {
                    var el = processedLayout.Elements[i];
                    DrawElement(canvas, el, i, targetDpi, unitToPxScaleFactor, options, symbolMatrixCache);
                }
            }

            return bmp;
        }

        private int ValidateDpi(int dpi)
        {
            if (dpi <= 0)
            {
                _logger.LogWarning("Invalid DPI {Dpi}, defaulting to 203", dpi);
                return 203;
            }

            bool isStandard = STANDARD_DPI_VALUES.Contains(dpi);
            if (!isStandard)
            {
                _logger.LogWarning(
                    "DPI {Dpi} is not a standard industrial value (203/300/600). Print consistency may vary across devices.",
                    dpi);
            }

            return dpi;
        }

        private float CalculateScaleFactor(string unit, int dpi)
        {
            return unit?.ToLower() switch
            {
                "mm" => dpi / MM_PER_INCH,
                "inch" => dpi,
                "px" => 1.0f,
                "pt" => dpi / 72.0f,
                _ => dpi / MM_PER_INCH
            };
        }

        /// <summary>
        /// 物理尺寸优先模式：使用 Round 而非 Ceiling，减少系统性向上偏置
        /// </summary>
        private (int widthPx, int heightPx, ErrorBudget budget) CalculateDimensionsPhysicalFirst(
            float layoutWidth, 
            float layoutHeight, 
            float scaleFactor,
            float maxErrorBudgetMm,
            int targetDpi)
        {
            float idealWidthPx = layoutWidth * scaleFactor;
            float idealHeightPx = layoutHeight * scaleFactor;

            // 使用 Round 而非 Ceiling
            int widthPx = (int)Math.Round(idealWidthPx);
            int heightPx = (int)Math.Round(idealHeightPx);

            // 计算误差
            float widthErrorPx = widthPx - idealWidthPx;
            float heightErrorPx = heightPx - idealHeightPx;

            float widthErrorMm = RenderPrecisionHelper.PixelsToMm(Math.Abs(widthErrorPx), targetDpi);
            float heightErrorMm = RenderPrecisionHelper.PixelsToMm(Math.Abs(heightErrorPx), targetDpi);

            return (widthPx, heightPx, new ErrorBudget
            {
                WidthErrorMm = widthErrorMm,
                HeightErrorMm = heightErrorMm,
                MaxAllowedMm = maxErrorBudgetMm
            });
        }

        /// <summary>
        /// 条码优化模式：专门优化条码模块宽度
        /// </summary>
        private (int widthPx, int heightPx, ErrorBudget budget) CalculateDimensionsBarcodeOptimized(
            AtomLayoutModel layout,
            float scaleFactor,
            RenderOptions options,
            int targetDpi)
        {
            // 检查是否有条码元素需要特殊处理
            var barcodeElements = layout.Elements
                .Where(e => e.Type.Equals("barcode", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (barcodeElements.Count == 0)
            {
                return CalculateDimensionsPhysicalFirst(layout.Width, layout.Height, scaleFactor, options.ErrorBudgetMm, targetDpi);
            }

            // 优先保证条码区域尺寸准确
            float barcodeAreaWidth = barcodeElements.Max(e => e.X + e.Width);
            float barcodeAreaHeight = barcodeElements.Max(e => e.Y + e.Height);

            // 计算整体尺寸，确保条码区域有足够像素
            int barcodeAreaWidthPx = (int)Math.Ceiling(barcodeAreaWidth * scaleFactor);
            int barcodeAreaHeightPx = (int)Math.Ceiling(barcodeAreaHeight * scaleFactor);

            // 确保关键条码模块至少达到最小宽度
            int minModuleWidthPx = options.MinBarcodeModuleWidthPx;
            int adjustedBarcodeWidthPx = Math.Max(barcodeAreaWidthPx, minModuleWidthPx * 10); // 至少 10 个模块

            // 根据条码区域调整整体尺寸
            float layoutWidth = Math.Max(layout.Width, adjustedBarcodeWidthPx / scaleFactor);
            float layoutHeight = Math.Max(layout.Height, barcodeAreaHeight / scaleFactor);

            var result = CalculateDimensionsPhysicalFirst(layoutWidth, layoutHeight, scaleFactor, options.ErrorBudgetMm, targetDpi);

            return result;
        }

        /// <summary>
        /// 高精度模式：使用误差扩散算法
        /// </summary>
        private (int widthPx, int heightPx, ErrorBudget budget) CalculateDimensionsHighPrecision(
            float layoutWidth,
            float layoutHeight,
            float scaleFactor,
            int targetDpi)
        {
            // 对于高精度模式，我们仍然使用 Round，但记录更详细的误差信息
            return CalculateDimensionsPhysicalFirst(layoutWidth, layoutHeight, scaleFactor, 0.05f, targetDpi);
        }

        private void DrawElement(
            SKCanvas canvas, 
            LayoutElement el, 
            int elementIndex,
            int dpi, 
            float unitToPxScaleFactor,
            RenderOptions options,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            float x = (float)Math.Round(el.X * unitToPxScaleFactor);
            float y = (float)Math.Round(el.Y * unitToPxScaleFactor);
            float w = (float)Math.Round(el.Width * unitToPxScaleFactor);
            float h = (float)Math.Round(el.Height * unitToPxScaleFactor);

            // 工业级修复：文本元素预测量，确保中心点和包围盒绝对准确，消除重叠
            if ((el.Type.Equals("text", StringComparison.OrdinalIgnoreCase) ||
                 el.Type.Equals("textbox", StringComparison.OrdinalIgnoreCase)) && 
                 !string.IsNullOrEmpty(el.Content))
            {
                float fontSizePx = (el.FontSize ?? 12f) * (dpi / 96.0f);
                var weight = el.FontWeight?.ToLower() == "bold" ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
                var measurement = MeasureText(el.Content, el.FontFamily, fontSizePx, weight);
                
                if (w <= 0) w = (float)Math.Round(measurement.width);
                if (h <= 0) h = (float)Math.Round(measurement.height);
            }
            
            // 对于 Text 元素，如果没有设置 Width 或 Height，根据实际字体度量估算
            // 必须在计算相对坐标之前完成尺寸估算！


            canvas.Save();

            float centerX = x + w / 2;
            float centerY = y + h / 2;

            canvas.Translate(centerX, centerY);
            canvas.RotateDegrees(el.Rotation);

            // 计算相对坐标（相对于变换后的原点）
            float relX = -w / 2;
            float relY = -h / 2;

            // 裁剪区域（相对于变换后的坐标系）
            if (el.Type.Equals("text", StringComparison.OrdinalIgnoreCase) ||
                el.Type.Equals("textbox", StringComparison.OrdinalIgnoreCase) ||
                el.Type.Equals("i-text", StringComparison.OrdinalIgnoreCase))
            {
                                // 工业级修复：自动尺寸文本不进行裁剪
                // 如果用户没有显式设置宽度或高度，则跳过裁剪，防止任何形式的截断
                bool isAutoSizeText = (el.Width <= 0 || el.Height <= 0);
                if (!isAutoSizeText)
                {
                    float bufferW = Math.Max(w * 0.2f, 20f); 
                    float bufferH = Math.Max(h * 0.1f, 5f);
                    SKRect elasticClipRect = SKRect.Create(relX - 2, relY - 2, w + bufferW, h + bufferH);
                    canvas.ClipRect(elasticClipRect);
                }
            }

            switch (el.Type.ToLower())
            {
                case "text":
                case "textbox":
                case "i-text":
                    DrawText(canvas, el, relX, relY, w, h, dpi);
                    break;
                case "rect":
                    DrawRect(canvas, el, relX, relY, w, h);
                    break;
                case "barcode":
                    DrawBarcode(canvas, el, elementIndex, relX, relY, w, h, options, symbolMatrixCache);
                    break;
                case "qrcode":
                    DrawQRCode(canvas, el, elementIndex, relX, relY, w, h, options, symbolMatrixCache);
                    break;
                case "datamatrix":
                    DrawDataMatrix(canvas, el, elementIndex, relX, relY, w, h, options, symbolMatrixCache);
                    break;
                case "image":
                    DrawImage(canvas, el, relX, relY, w, h);
                    break;
                default:
                    _logger.LogWarning("Unsupported element type: {ElementType} at ({X}, {Y})", el.Type, el.X, el.Y);
                    DrawErrorRect(canvas, el, relX, relY, w, h, "Unknown Type");
                    break;
            }

            canvas.Restore();
        }

        private void DrawRect(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h)
        {
            try
            {
                float strokeWidth = el.LineWeight > 0 ? el.LineWeight : 1f;

                if (el.Inverse)
                {
                    using var fillPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    canvas.DrawRect(SKRect.Create(
                        (float)Math.Round(x),
                        (float)Math.Round(y),
                        (float)Math.Round(w),
                        (float)Math.Round(h)),
                        fillPaint);
                }

                using var paint = new SKPaint
                {
                    Color = el.Inverse ? SKColors.White : SKColors.Black,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)Math.Round(strokeWidth),
                    IsAntialias = false
                };
                canvas.DrawRect(SKRect.Create(
                    (float)Math.Round(x),
                    (float)Math.Round(y),
                    (float)Math.Round(w),
                    (float)Math.Round(h)),
                    paint);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw rect element at ({X}, {Y})", el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "Rect Error");
            }
        }

                private void DrawText(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h, int dpi)
        {
            if (string.IsNullOrEmpty(el.Content)) return;

            try
            {
                float fontSizePx = (el.FontSize ?? 12f) * (dpi / 96.0f);
                var weight = el.FontWeight?.ToLower() == "bold" ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
                var measurement = MeasureText(el.Content, el.FontFamily, fontSizePx, weight);
                
                using var paint = new SKPaint
                {
                    Color = el.Inverse ? SKColors.White : SKColors.Black,
                    IsAntialias = false,
                    Style = SKPaintStyle.Fill,
                    TextSize = fontSizePx,
                    SubpixelText = false
                };

                SKFontMetrics metrics = paint.FontMetrics;
                float actualTextHeight = metrics.Descent - metrics.Ascent;
                
                // 精准基线计算：在容器内垂直居中
                float baselineY = (float)Math.Round(y - metrics.Ascent + (h > actualTextHeight ? (h - actualTextHeight) / 2f : 0));

                if (el.Inverse)
                {
                    // 工业级反色块：紧贴文字边缘，增加 4px 呼吸感
                    float bgW = Math.Max(w, measurement.width + 4);
                    float bgH = Math.Max(h, actualTextHeight + 2);
                    float bgY = y + (h > bgH ? (h - bgH) / 2f : 0);
                    
                    var bgRect = SKRect.Create((float)Math.Round(x), (float)Math.Round(bgY), (float)Math.Round(bgW), (float)Math.Round(bgH));
                    using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    canvas.DrawRect(bgRect, bgPaint);
                }

                // 水平对齐支持
                float curX = (float)Math.Round(x + (el.TextAlign?.ToLower() switch {
                    "center" => (w - measurement.width) / 2f,
                    "right" => (w - measurement.width),
                    _ => 0
                }));

                foreach (var item in measurement.runes)
                {
                    paint.Typeface = item.Typeface;
                    canvas.DrawText(item.Text, curX, baselineY, paint);
                    curX += (float)Math.Round(item.Width);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw text: {Content}", el.Content);
            }
        }


        private static bool IsSymbolElement(LayoutElement el)
        {
            var type = el.Type?.ToLowerInvariant() ?? string.Empty;
            return type is "barcode" or "qrcode" or "datamatrix";
        }

        private Dictionary<int, BitMatrix> BuildSymbolMatrixCache(AtomLayoutModel layout)
        {
            var cache = new Dictionary<int, BitMatrix>();
            for (int i = 0; i < layout.Elements.Count; i++)
            {
                var el = layout.Elements[i];
                if (!IsSymbolElement(el) || string.IsNullOrWhiteSpace(el.Content))
                {
                    continue;
                }

                BarcodeFormat format = el.Type?.ToLowerInvariant() switch
                {
                    "qrcode" => BarcodeFormat.QR_CODE,
                    "datamatrix" => BarcodeFormat.DATA_MATRIX,
                    _ => ResolveBarcodeFormat(el.BarcodeType)
                };

                var matrix = EncodeMatrix(el.Content, format);
                if (matrix != null)
                {
                    cache[i] = matrix;
                }
            }

            return cache;
        }

        private void DrawBarcode(
            SKCanvas canvas,
            LayoutElement el,
            int elementIndex,
            float x,
            float y,
            float w,
            float h,
            RenderOptions options,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            if (string.IsNullOrEmpty(el.Content))
            {
                _logger.LogWarning("Barcode element has no content to draw at ({X}, {Y})", el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "No Barcode Content");
                return;
            }

            try
            {
                var barcodeFormat = ResolveBarcodeFormat(el.BarcodeType);
                if (barcodeFormat == BarcodeFormat.QR_CODE)
                {
                    DrawQRCode(canvas, el, elementIndex, x, y, w, h, options, symbolMatrixCache);
                    return;
                }

                if (barcodeFormat == BarcodeFormat.DATA_MATRIX || barcodeFormat == BarcodeFormat.PDF_417)
                {
                    if (!symbolMatrixCache.TryGetValue(elementIndex, out var matrix2D))
                    {
                        matrix2D = EncodeMatrix(el.Content, barcodeFormat);
                    }

                    if (matrix2D == null)
                    {
                        DrawErrorRect(canvas, el, x, y, w, h, "2D Encode Error");
                        return;
                    }

                    Draw2DMatrixOptimized(canvas, el, matrix2D, x, y, w, h, options, barcodeFormat);
                    return;
                }

                if (!symbolMatrixCache.TryGetValue(elementIndex, out var matrix))
                {
                    matrix = EncodeMatrix(el.Content, barcodeFormat);
                }

                if (matrix == null)
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "1D Encode Error");
                    return;
                }
                
                // 使用改进的条码绘制方法
                Draw1DMatrixOptimized(canvas, el, matrix, x, y, w, h, options, barcodeFormat);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to encode or draw barcode ({BarcodeType}) for content: '{Content}' at ({X}, {Y})", el.BarcodeType ?? "CODE_128", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "Barcode Error");
            }
        }

        private static BarcodeFormat ResolveBarcodeFormat(string? barcodeType)
        {
            if (string.IsNullOrWhiteSpace(barcodeType))
            {
                return BarcodeFormat.CODE_128;
            }

            return barcodeType.Trim().ToUpperInvariant() switch
            {
                "CODE39" or "CODE_39" => BarcodeFormat.CODE_39,
                "EAN13" or "EAN_13" => BarcodeFormat.EAN_13,
                "EAN8" or "EAN_8" => BarcodeFormat.EAN_8,
                "ITF" => BarcodeFormat.ITF,
                "UPCA" or "UPC_A" => BarcodeFormat.UPC_A,
                "UPCE" or "UPC_E" => BarcodeFormat.UPC_E,
                "CODABAR" => BarcodeFormat.CODABAR,
                "QRCODE" or "QR_CODE" or "QR" => BarcodeFormat.QR_CODE,
                "DATAMATRIX" or "DATA_MATRIX" => BarcodeFormat.DATA_MATRIX,
                "PDF417" or "PDF_417" => BarcodeFormat.PDF_417,
                _ => BarcodeFormat.CODE_128
            };
        }

        private static BitMatrix? EncodeMatrix(string content, BarcodeFormat format)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            var writer = new BarcodeWriterGeneric
            {
                Format = format,
                Options = format == BarcodeFormat.QR_CODE
                    ? new QrCodeEncodingOptions
                    {
                        Margin = 0,
                        ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M
                    }
                    : format == BarcodeFormat.DATA_MATRIX
                        ? new DatamatrixEncodingOptions { Margin = 0 }
                        : new EncodingOptions { Margin = 0 }
            };

            return writer.Encode(content);
        }

        private static int GetStandardQuietZoneModules(BarcodeFormat format)
        {
            return format switch
            {
                BarcodeFormat.QR_CODE => 4,
                BarcodeFormat.DATA_MATRIX => 1,
                BarcodeFormat.PDF_417 => 2,
                _ => 10
            };
        }

        private static int GetMinReadable1DModuleWidthPx(RenderOptions options, int dpi)
        {
            // 203 DPI 低分辨场景需要更保守的 1D 模块宽度，避免“能画但难扫”。
            var dpiFloor = dpi <= 203 ? 3 : 2;
            return Math.Max(options.MinReadable1DModuleWidthPx, dpiFloor);
        }

        private static int GetMinReadable2DModuleSizePx(RenderOptions options, int dpi)
        {
            // 2D 在低 DPI 下对模块尺寸更敏感，设置更保守下限。
            var dpiFloor = dpi <= 203 ? 3 : 2;
            return Math.Max(options.MinReadable2DModuleSizePx, dpiFloor);
        }

        private static bool TryCompute1DLayout(
            float totalWidthPx,
            int matrixWidthModules,
            int requestedQuietPx,
            int standardQuietModules,
            out int moduleWidthPx,
            out int quietZonePx,
            out float leftPaddingPx)
        {
            moduleWidthPx = 0;
            quietZonePx = 0;
            leftPaddingPx = 0;
            if (matrixWidthModules <= 0)
            {
                return false;
            }

            float widthPx = Math.Max(1f, totalWidthPx);
            int byRequested = requestedQuietPx > 0
                ? (int)Math.Floor((widthPx - requestedQuietPx * 2f) / matrixWidthModules)
                : int.MaxValue;
            int byStandard = (int)Math.Floor(widthPx / (matrixWidthModules + standardQuietModules * 2f));
            int fit = Math.Min(byRequested, byStandard);
            if (fit < 1)
            {
                return false;
            }

            moduleWidthPx = fit;
            int quietFromModules = standardQuietModules * moduleWidthPx;
            quietZonePx = Math.Max(Math.Max(0, requestedQuietPx), quietFromModules);
            float usedWidth = matrixWidthModules * moduleWidthPx + quietZonePx * 2f;
            leftPaddingPx = Math.Max(0f, (widthPx - usedWidth) / 2f);
            return true;
        }

        private static bool TryCompute2DLayout(
            float totalWidthPx,
            float totalHeightPx,
            int matrixWidthModules,
            int matrixHeightModules,
            int requestedQuietPx,
            int standardQuietModules,
            out int moduleSizePx,
            out int quietZonePx,
            out float leftPaddingPx,
            out float topPaddingPx)
        {
            moduleSizePx = 0;
            quietZonePx = 0;
            leftPaddingPx = 0;
            topPaddingPx = 0;
            if (matrixWidthModules <= 0 || matrixHeightModules <= 0)
            {
                return false;
            }

            float widthPx = Math.Max(1f, totalWidthPx);
            float heightPx = Math.Max(1f, totalHeightPx);
            int byRequestedW = requestedQuietPx > 0
                ? (int)Math.Floor((widthPx - requestedQuietPx * 2f) / matrixWidthModules)
                : int.MaxValue;
            int byRequestedH = requestedQuietPx > 0
                ? (int)Math.Floor((heightPx - requestedQuietPx * 2f) / matrixHeightModules)
                : int.MaxValue;

            int byStandardW = (int)Math.Floor(widthPx / (matrixWidthModules + standardQuietModules * 2f));
            int byStandardH = (int)Math.Floor(heightPx / (matrixHeightModules + standardQuietModules * 2f));

            int fit = Math.Min(Math.Min(byRequestedW, byRequestedH), Math.Min(byStandardW, byStandardH));
            if (fit < 1)
            {
                return false;
            }

            moduleSizePx = fit;
            int quietFromModules = standardQuietModules * moduleSizePx;
            quietZonePx = Math.Max(Math.Max(0, requestedQuietPx), quietFromModules);

            float usedWidth = matrixWidthModules * moduleSizePx + quietZonePx * 2f;
            float usedHeight = matrixHeightModules * moduleSizePx + quietZonePx * 2f;
            leftPaddingPx = Math.Max(0f, (widthPx - usedWidth) / 2f);
            topPaddingPx = Math.Max(0f, (heightPx - usedHeight) / 2f);
            return true;
        }

        private static RenderReadabilityAdvice BuildElementAdvice(
            LayoutElement el,
            int elementIndex,
            string symbolCategory,
            int targetDpi,
            int currentModulePx,
            int requiredModulePx)
        {
            var preview = el.Content ?? string.Empty;
            if (preview.Length > 48)
            {
                preview = preview.Substring(0, 48);
            }

            return new RenderReadabilityAdvice
            {
                SymbolCategory = symbolCategory,
                ElementIndex = elementIndex,
                ElementType = el.Type,
                ContentPreview = preview,
                XMm = el.X,
                YMm = el.Y,
                WidthMm = el.Width,
                HeightMm = el.Height,
                TargetDpi = targetDpi,
                CurrentModulePx = currentModulePx,
                RequiredModulePx = requiredModulePx
            };
        }

        private void ValidateReadabilityOrThrow(
            AtomLayoutModel layout,
            float unitToPxScaleFactor,
            RenderOptions options,
            int targetDpi,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            for (int i = 0; i < layout.Elements.Count; i++)
            {
                var el = layout.Elements[i];
                if (string.IsNullOrWhiteSpace(el.Content))
                {
                    continue;
                }

                string type = el.Type?.ToLowerInvariant() ?? string.Empty;
                if (type is "barcode")
                {
                    var format = ResolveBarcodeFormat(el.BarcodeType);
                    if (format == BarcodeFormat.QR_CODE)
                    {
                        Validate2DReadability(el, i, unitToPxScaleFactor, options, format, "RENDER_QR_TOO_DENSE", targetDpi, symbolMatrixCache);
                    }
                    else if (format == BarcodeFormat.DATA_MATRIX || format == BarcodeFormat.PDF_417)
                    {
                        Validate2DReadability(el, i, unitToPxScaleFactor, options, format, "RENDER_2D_TOO_DENSE", targetDpi, symbolMatrixCache);
                    }
                    else
                    {
                        Validate1DReadability(el, i, unitToPxScaleFactor, options, format, targetDpi, symbolMatrixCache);
                    }
                    continue;
                }

                if (type is "qrcode")
                {
                    Validate2DReadability(el, i, unitToPxScaleFactor, options, BarcodeFormat.QR_CODE, "RENDER_QR_TOO_DENSE", targetDpi, symbolMatrixCache);
                    continue;
                }

                if (type is "datamatrix")
                {
                    Validate2DReadability(el, i, unitToPxScaleFactor, options, BarcodeFormat.DATA_MATRIX, "RENDER_2D_TOO_DENSE", targetDpi, symbolMatrixCache);
                }
            }
        }

        private void Validate1DReadability(
            LayoutElement el,
            int elementIndex,
            float scaleFactor,
            RenderOptions options,
            BarcodeFormat format,
            int targetDpi,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            float widthPx = Math.Max(1f, (float)Math.Round(el.Width * scaleFactor));
            if (!symbolMatrixCache.TryGetValue(elementIndex, out var matrix))
            {
                matrix = EncodeMatrix(el.Content ?? string.Empty, format);
            }
            if (matrix == null || matrix.Width <= 0)
            {
                return;
            }

            int quietModules = GetStandardQuietZoneModules(format);
            if (!TryCompute1DLayout(
                    widthPx,
                    matrix.Width,
                    Math.Max(0, options.QuietZone1DPx),
                    quietModules,
                    out var fitModuleWidth,
                    out _,
                    out _))
            {
                fitModuleWidth = 0;
            }

            int minReadable = GetMinReadable1DModuleWidthPx(options, targetDpi);
            if (fitModuleWidth < minReadable)
            {
                int requiredWidthPx = Math.Max(
                    matrix.Width * minReadable + Math.Max(0, options.QuietZone1DPx) * 2,
                    (matrix.Width + quietModules * 2) * minReadable);
                float requiredWidthMm = RenderPrecisionHelper.PixelsToMm(requiredWidthPx, targetDpi);
                var advice = BuildElementAdvice(el, elementIndex, "1D", targetDpi, fitModuleWidth, minReadable);
                advice.SuggestedMinWidthMm = (float)Math.Round(requiredWidthMm, 2);
                advice.SuggestedAction = "Increase barcode width, raise DPI, or shorten content.";
                throw new RenderReadabilityException(
                    $"1D 条码可读性不足: '{el.Content}', 当前模块宽度 {fitModuleWidth}px < {minReadable}px；建议最小宽度约 {Math.Round(requiredWidthMm, 2)}mm @ {targetDpi}DPI",
                    "RENDER_1D_TOO_DENSE",
                    advice);
            }
        }

        private void Validate2DReadability(
            LayoutElement el,
            int elementIndex,
            float scaleFactor,
            RenderOptions options,
            BarcodeFormat format,
            string errorCode,
            int targetDpi,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            float widthPx = Math.Max(1f, (float)Math.Round(el.Width * scaleFactor));
            float heightPx = Math.Max(1f, (float)Math.Round(el.Height * scaleFactor));
            if (!symbolMatrixCache.TryGetValue(elementIndex, out var matrix))
            {
                matrix = EncodeMatrix(el.Content ?? string.Empty, format);
            }
            if (matrix == null || matrix.Width <= 0 || matrix.Height <= 0)
            {
                return;
            }

            int quietModules = GetStandardQuietZoneModules(format);
            if (!TryCompute2DLayout(
                    widthPx,
                    heightPx,
                    matrix.Width,
                    matrix.Height,
                    Math.Max(0, options.QuietZone2DPx),
                    quietModules,
                    out var fitModuleSize,
                    out _,
                    out _,
                    out _))
            {
                fitModuleSize = 0;
            }

            int minReadable = GetMinReadable2DModuleSizePx(options, targetDpi);
            if (fitModuleSize < minReadable)
            {
                int requiredWidthPx = Math.Max(
                    matrix.Width * minReadable + Math.Max(0, options.QuietZone2DPx) * 2,
                    (matrix.Width + quietModules * 2) * minReadable);
                int requiredHeightPx = Math.Max(
                    matrix.Height * minReadable + Math.Max(0, options.QuietZone2DPx) * 2,
                    (matrix.Height + quietModules * 2) * minReadable);
                float requiredWidthMm = RenderPrecisionHelper.PixelsToMm(requiredWidthPx, targetDpi);
                float requiredHeightMm = RenderPrecisionHelper.PixelsToMm(requiredHeightPx, targetDpi);
                var advice = BuildElementAdvice(el, elementIndex, "2D", targetDpi, fitModuleSize, minReadable);
                advice.SuggestedMinWidthMm = (float)Math.Round(requiredWidthMm, 2);
                advice.SuggestedMinHeightMm = (float)Math.Round(requiredHeightMm, 2);
                advice.SuggestedAction = "Increase symbol size or raise DPI.";
                throw new RenderReadabilityException(
                    $"2D 码可读性不足: '{el.Content}', 当前模块尺寸 {fitModuleSize}px < {minReadable}px；建议最小尺寸约 {Math.Round(requiredWidthMm, 2)}x{Math.Round(requiredHeightMm, 2)}mm @ {targetDpi}DPI",
                    errorCode,
                    advice);
            }
        }

        /// <summary>
        /// 优化的 1D 条码绘制：使用 Round 确保模块宽度一致
        /// </summary>
        private void Draw1DMatrixOptimized(
            SKCanvas canvas, 
            LayoutElement el, 
            BitMatrix matrix, 
            float x, 
            float y, 
            float w, 
            float h,
            RenderOptions options,
            BarcodeFormat format)
        {
            if (matrix == null || matrix.Width == 0)
            {
                DrawErrorRect(canvas, el, x, y, w, h, "Empty Barcode Matrix");
                return;
            }

            int saveCount = -1;
            try
            {
                using var paint = new SKPaint { Color = el.Inverse ? SKColors.White : SKColors.Black, IsAntialias = false };
                float absWidth = Math.Abs(w);
                float absHeight = Math.Abs(h);
                float left = Math.Min(x, x + w);
                float top = Math.Min(y, y + h);
                int quietModules = GetStandardQuietZoneModules(format);
                if (!TryCompute1DLayout(
                        absWidth,
                        matrix.Width,
                        Math.Max(0, options.QuietZone1DPx),
                        quietModules,
                        out var fitModuleWidth,
                        out var quietZone,
                        out var leftPad))
                {
                    DrawErrorRect(canvas, el, left, top, absWidth, absHeight, "1D Too Dense");
                    return;
                }

                saveCount = canvas.Save();
                canvas.ClipRect(SKRect.Create(
                    (float)Math.Round(left),
                    (float)Math.Round(top),
                    Math.Max(1f, (float)Math.Round(absWidth)),
                    Math.Max(1f, (float)Math.Round(absHeight))));

                if (el.Inverse)
                {
                    using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    canvas.DrawRect(SKRect.Create(
                        (float)Math.Round(left),
                        (float)Math.Round(top),
                        (float)Math.Round(absWidth),
                        (float)Math.Round(absHeight)),
                        bgPaint);
                }

                int moduleWidth = fitModuleWidth;
                int minReadable = GetMinReadable1DModuleWidthPx(options, options.TargetDpi <= 0 ? 203 : options.TargetDpi);
                if (options.EnforceReadabilityGate && fitModuleWidth < minReadable)
                {
                    _logger.LogWarning(
                        "1D barcode readability risk. Content: '{Content}', fit module width: {Fit}px, target minimum: {Min}px, container: {Container}px",
                        el.Content, fitModuleWidth, minReadable, Math.Round(absWidth));
                    DrawErrorRect(canvas, el, left, top, absWidth, absHeight, "1D Too Dense");
                    return;
                }

                float totalRenderedWidth = matrix.Width * moduleWidth;
                float startX = left + quietZone + leftPad;
                float drawY = (float)Math.Round(top);
                float drawH = Math.Max(1f, (float)Math.Round(absHeight));

                for (int c = 0; c < matrix.Width; c++)
                {
                    if (matrix[c, 0])
                    {
                        // 使用 Round 确保位置准确
                        float x1 = (float)Math.Round(startX + c * moduleWidth);
                        float x2 = (float)Math.Round(startX + (c + 1) * moduleWidth);
                        float rectWidth = x2 - x1;
                        
                        // 确保至少 1 像素宽
                        if (rectWidth < 1) rectWidth = 1;

                        canvas.DrawRect(SKRect.Create(x1, drawY, rectWidth, drawH), paint);
                    }
                }

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw 1D barcode matrix for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "1D Barcode Error");
            }
            finally
            {
                if (saveCount >= 0)
                {
                    canvas.RestoreToCount(saveCount);
                }
            }
        }

        private void DrawQRCode(
            SKCanvas canvas,
            LayoutElement el,
            int elementIndex,
            float x,
            float y,
            float w,
            float h,
            RenderOptions options,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            if (string.IsNullOrEmpty(el.Content))
            {
                DrawErrorRect(canvas, el, x, y, w, h, "No QR Content");
                return;
            }

            try
            {
                if (!symbolMatrixCache.TryGetValue(elementIndex, out var matrix))
                {
                    matrix = EncodeMatrix(el.Content, BarcodeFormat.QR_CODE);
                }
                if (matrix == null)
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "QR Encode Error");
                    return;
                }
                
                Draw2DMatrixOptimized(canvas, el, matrix, x, y, w, h, options, BarcodeFormat.QR_CODE);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw QR Code for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "QR Error");
            }
        }

        private void DrawDataMatrix(
            SKCanvas canvas,
            LayoutElement el,
            int elementIndex,
            float x,
            float y,
            float w,
            float h,
            RenderOptions options,
            IReadOnlyDictionary<int, BitMatrix> symbolMatrixCache)
        {
            if (string.IsNullOrEmpty(el.Content))
            {
                DrawErrorRect(canvas, el, x, y, w, h, "No DataMatrix Content");
                return;
            }

            try
            {
                if (!symbolMatrixCache.TryGetValue(elementIndex, out var matrix))
                {
                    matrix = EncodeMatrix(el.Content, BarcodeFormat.DATA_MATRIX);
                }
                if (matrix == null)
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "DM Encode Error");
                    return;
                }
                Draw2DMatrixOptimized(canvas, el, matrix, x, y, w, h, options, BarcodeFormat.DATA_MATRIX);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw Data Matrix for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "Data Matrix Error");
            }
        }

        /// <summary>
        /// 优化的 2D 矩阵绘制：使用 Round 确保正方形模块
        /// 修复：确保 QR 码位置与布局坐标一致
        /// </summary>
        private void Draw2DMatrixOptimized(
            SKCanvas canvas,
            LayoutElement el,
            BitMatrix matrix,
            float x,
            float y,
            float w,
            float h,
            RenderOptions options,
            BarcodeFormat format)
        {
            if (matrix == null || matrix.Width == 0 || matrix.Height == 0)
            {
                DrawErrorRect(canvas, el, x, y, w, h, "Empty Matrix");
                return;
            }

            int saveCount = -1;
            try
            {
                using var paint = new SKPaint { Color = el.Inverse ? SKColors.White : SKColors.Black, IsAntialias = false };
                float absWidth = Math.Abs(w);
                float absHeight = Math.Abs(h);
                float left = Math.Min(x, x + w);
                float top = Math.Min(y, y + h);
                int quietModules = GetStandardQuietZoneModules(format);
                if (!TryCompute2DLayout(
                        absWidth,
                        absHeight,
                        matrix.Width,
                        matrix.Height,
                        Math.Max(0, options.QuietZone2DPx),
                        quietModules,
                        out var moduleSize,
                        out var quietZone,
                        out var leftPad,
                        out var topPad))
                {
                    DrawErrorRect(canvas, el, left, top, absWidth, absHeight, "2D Too Dense");
                    return;
                }

                saveCount = canvas.Save();
                canvas.ClipRect(SKRect.Create(
                    (float)Math.Round(left),
                    (float)Math.Round(top),
                    Math.Max(1f, (float)Math.Round(absWidth)),
                    Math.Max(1f, (float)Math.Round(absHeight))));

                if (el.Inverse)
                {
                    using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    canvas.DrawRect(SKRect.Create(
                        (float)Math.Round(left),
                        (float)Math.Round(top),
                        (float)Math.Round(absWidth),
                        (float)Math.Round(absHeight)),
                        bgPaint);
                }

                int minReadable = GetMinReadable2DModuleSizePx(options, options.TargetDpi <= 0 ? 203 : options.TargetDpi);
                if (options.EnforceReadabilityGate && moduleSize < minReadable)
                {
                    _logger.LogWarning(
                        "2D barcode readability risk. Content: '{Content}', fit module size: {Fit}px, target minimum: {Min}px, container: {Width}x{Height}px",
                        el.Content, moduleSize, minReadable, Math.Round(absWidth), Math.Round(absHeight));
                    DrawErrorRect(canvas, el, left, top, absWidth, absHeight, "2D Too Dense");
                    return;
                }

                float totalRenderedWidth = matrix.Width * moduleSize;
                float totalRenderedHeight = matrix.Height * moduleSize;

                float startX = left + quietZone + leftPad;
                float startY = top + quietZone + topPad;

                for (int r = 0; r < matrix.Height; r++)
                {
                    float moduleY = (float)Math.Round(startY + r * moduleSize);
                    float moduleY2 = (float)Math.Round(startY + (r + 1) * moduleSize);
                    float rectHeight = moduleY2 - moduleY;

                    for (int c = 0; c < matrix.Width; c++)
                    {
                        if (matrix[c, r])
                        {
                            float moduleX = (float)Math.Round(startX + c * moduleSize);
                            float moduleX2 = (float)Math.Round(startX + (c + 1) * moduleSize);
                            float rectWidth = moduleX2 - moduleX;

                            // 确保至少 1x1 像素
                            if (rectWidth < 1) rectWidth = 1;
                            if (rectHeight < 1) rectHeight = 1;

                            canvas.DrawRect(SKRect.Create(moduleX, moduleY, rectWidth, rectHeight), paint);
                        }
                    }
                }

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw 2D barcode matrix for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "2D Barcode Error");
            }
            finally
            {
                if (saveCount >= 0)
                {
                    canvas.RestoreToCount(saveCount);
                }
            }
        }

        private static int CalculateQuietZonePx(float spanPx, int requestedPx, int maxShareDivisor)
        {
            if (requestedPx <= 0 || spanPx <= 0)
            {
                return 0;
            }

            int maxAllowed = Math.Max(0, (int)Math.Floor(spanPx / maxShareDivisor));
            return Math.Max(0, Math.Min(requestedPx, maxAllowed));
        }

        private void DrawImage(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h)
        {
            if (string.IsNullOrEmpty(el.Content))
            {
                DrawErrorRect(canvas, el, x, y, w, h, "No Image Data");
                return;
            }

            try
            {
                byte[] imgData;
                if (el.Content.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                {
                    var base64 = el.Content.Split(',').Skip(1).FirstOrDefault();
                    if (string.IsNullOrEmpty(base64))
                    {
                        DrawErrorRect(canvas, el, x, y, w, h, "Invalid Image Data URI");
                        return;
                    }
                    imgData = Convert.FromBase64String(base64);
                }
                else
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "Invalid Image URI");
                    return;
                }

                using var skData = SKData.CreateCopy(imgData);
                if (skData == null)
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "SKData Creation Failed");
                    return;
                }

                using var codec = SKCodec.Create(skData);
                if (codec == null)
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "Image Codec Error");
                    return;
                }

                using var bitmap = SKBitmap.Decode(codec);
                if (bitmap == null)
                {
                    DrawErrorRect(canvas, el, x, y, w, h, "Image Decode Error");
                    return;
                }

                var destRect = SKRect.Create(
                    (float)Math.Round(x),
                    (float)Math.Round(y),
                    (float)Math.Round(w),
                    (float)Math.Round(h));
                canvas.DrawBitmap(bitmap, destRect, new SKPaint { IsAntialias = false });
            }
            catch (System.FormatException fex)
            {
                _logger.LogError(fex, "Base64 decoding failed for image element at ({X}, {Y})", el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "Base64 Format Error");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw image element at ({X}, {Y})", el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "Image Render Error");
            }
        }

        private (float width, float height, List<(string Text, SKTypeface Typeface, float Width)> runes) MeasureText(string content, string? fontFamily, float fontSizePx, SKFontStyleWeight weight)
        {
            using var paint = new SKPaint { TextSize = fontSizePx };
            var runes = new List<(string Text, SKTypeface Typeface, float Width)>();
            float totalWidth = 0;

            foreach (var rune in content.EnumerateRunes())
            {
                int cp = rune.Value;
                SKTypeface tf = SKFontManager.Default.MatchCharacter(fontFamily, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                        ?? SKFontManager.Default.MatchCharacter("PingFang SC", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                        ?? SKFontManager.Default.MatchCharacter("Microsoft YaHei", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                        ?? SKFontManager.Default.MatchCharacter("SimSun", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                        ?? SKFontManager.Default.MatchCharacter("Songti SC", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                        ?? SKTypeface.Default;
                
                paint.Typeface = tf;
                float charW = paint.MeasureText(rune.ToString());
                runes.Add((rune.ToString(), tf, charW));
                totalWidth += charW;
            }

            SKFontMetrics metrics = paint.FontMetrics;
            return (totalWidth, metrics.Descent - metrics.Ascent, runes);
        }

        private void DrawErrorRect(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h, string message)
        {
            float safeW = Math.Max(w, 20);
            float safeH = Math.Max(h, 20);
            float safeX = (float)Math.Round(x);
            float safeY = (float)Math.Round(y);

            if (w < 20) safeX = (float)Math.Round(x + (w - safeW) / 2);
            if (h < 20) safeY = (float)Math.Round(y + (h - safeH) / 2);

            using var paint = new SKPaint
            {
                Color = SKColors.Red,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = false
            };
            canvas.DrawRect(SKRect.Create(safeX, safeY, safeW, safeH), paint);

            using var textPaint = new SKPaint
            {
                Color = SKColors.Red,
                TextSize = Math.Min(12f, safeH / 2),
                IsAntialias = false,
                TextAlign = SKTextAlign.Center,
                Typeface = SKTypeface.Default
            };

            canvas.DrawText(message, safeX + safeW / 2, safeY + safeH / 2 - (textPaint.FontMetrics.Ascent + textPaint.FontMetrics.Descent) / 2, textPaint);
        }
    }
}
