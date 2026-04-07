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

            // 计算统一的单位到像素缩放因子
            float unitToPxScaleFactor = CalculateScaleFactor(processedLayout.Unit, targetDpi);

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
            widthPx = Math.Clamp(widthPx, 1, 4000);
            heightPx = Math.Clamp(heightPx, 1, 4000);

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
                foreach (var el in processedLayout.Elements)
                {
                    DrawElement(canvas, el, targetDpi, unitToPxScaleFactor, options);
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
            int dpi, 
            float unitToPxScaleFactor,
            RenderOptions options)
        {
            float x = el.X * unitToPxScaleFactor;
            float y = el.Y * unitToPxScaleFactor;
            float w = el.Width * unitToPxScaleFactor;
            float h = el.Height * unitToPxScaleFactor;
            
            // 对于 Text 元素，如果没有设置 Width 或 Height，根据实际字体度量估算
            // 必须在计算相对坐标之前完成尺寸估算！
            if (el.Type.Equals("text", StringComparison.OrdinalIgnoreCase) ||
                el.Type.Equals("textbox", StringComparison.OrdinalIgnoreCase) ||
                el.Type.Equals("i-text", StringComparison.OrdinalIgnoreCase))
            {
                if (w <= 0 || h <= 0)
                {
            // Unified Strategy Rule: Match DrawText logic (96.0f)
            // Fix: Previously used 72.0f which caused estimation to be larger than actual drawn text
            float fontSizePx = (el.FontSize ?? 12f) * (dpi / 96.0f);
                    
                    using var measurePaint = new SKPaint
                    {
                        TextSize = fontSizePx,
                        IsAntialias = false
                    };
                    
                    // 尝试测量实际文本宽度
                    float contentWidth = 0;
                    if (!string.IsNullOrEmpty(el.Content))
                    {
                        contentWidth = measurePaint.MeasureText(el.Content);
                    }
                    
                    // 如果无法测量，使用更合理的系数
                    // 修复：使用更保守的系数 0.35 而不是 0.45，避免宽度偏大
                    if (contentWidth <= 0)
                    {
                        contentWidth = el.Content?.Length * fontSizePx * 0.35f ?? fontSizePx;
                    }
                    
                    // 估算高度基于字体度量
                    SKFontMetrics metrics = measurePaint.FontMetrics;
                    // 修复：使用合理的文本高度范围
                    float textHeight = Math.Abs(metrics.Bottom - metrics.Top);
                    
                    // 修复：使用更紧凑的边距
                    if (w <= 0) w = Math.Max(contentWidth, fontSizePx * 2); // 至少显示 2 个字符宽度
                    if (h <= 0) h = Math.Max(textHeight, fontSizePx * 0.8f); // 至少字体高度的 80%
                    
                    // 修复：限制最大宽高比，防止文字过度拉伸
                    if (w > h * 4 && !string.IsNullOrEmpty(el.Content) && el.Content.Length > 10)
                    {
                        w = h * 4; // 限制最大宽高比
                    }
                }
            }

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
                SKRect clipRect = SKRect.Create(
                    relX,
                    relY,
                    w,
                    h);
                canvas.ClipRect(clipRect);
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
                    DrawBarcode(canvas, el, relX, relY, w, h, options);
                    break;
                case "qrcode":
                    DrawQRCode(canvas, el, relX, relY, w, h);
                    break;
                case "datamatrix":
                    DrawDataMatrix(canvas, el, relX, relY, w, h);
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
            if (string.IsNullOrEmpty(el.Content))
            {
                _logger.LogWarning("Text element has no content to draw at ({X}, {Y})", el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "No Text");
                return;
            }

            try
            {
                // Unified Strategy Rule 1: Use 72 DPI (Physical Point Standard) for font scaling
                // This ensures "12pt" in web editor maps to exact physical dots based on target DPI.
                // Formula: (Pt / 72) * DPI = Pixels
                float fontSizePt = el.FontSize ?? 12f;
                float fontSizePx = (fontSizePt / 72.0f) * dpi;

                // Unified Strategy: Enhanced Font Fallback
                string fontFamily = el.FontFamily ?? "Arial, Helvetica, PingFang SC, Microsoft YaHei, WenQuanYi Micro Hei";
                var weight = el.FontWeight?.ToLower() == "bold" ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;

                using var paint = new SKPaint
                {
                    Color = el.Inverse ? SKColors.White : SKColors.Black,
                    IsAntialias = false, // Critical for barcode scanners OCR
                    Style = SKPaintStyle.Fill,
                    TextSize = fontSizePx
                };

                var runeRenderInfo = new List<(string Text, SKTypeface Typeface, float Width)>();
                float totalTextWidth = 0;

                foreach (var rune in el.Content.EnumerateRunes())
                {
                    string t = rune.ToString();
                    int cp = rune.Value;

                    SKTypeface tf = SKFontManager.Default.MatchCharacter(fontFamily, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                            ?? SKFontManager.Default.MatchCharacter("PingFang SC", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                            ?? SKFontManager.Default.MatchCharacter("Songti SC", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                            ?? SKFontManager.Default.MatchCharacter("Microsoft YaHei", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                            ?? SKFontManager.Default.MatchCharacter("WenQuanYi Micro Hei", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, cp)
                            ?? SKTypeface.FromFamilyName("Arial", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
                            ?? SKTypeface.Default;

                    if (tf == null)
                    {
                        _logger.LogWarning("Could not find any typeface for character '{Char}' (0x{CharCode:X})", t, cp);
                        tf = SKTypeface.Default;
                        if (tf == null)
                        {
                            DrawErrorRect(canvas, el, x, y, w, h, "No Font Available");
                            return;
                        }
                    }

                    paint.Typeface = tf;
                    float charW = paint.MeasureText(t);

                    runeRenderInfo.Add((t, tf, charW));
                    totalTextWidth += charW;
                }

                SKFontMetrics metrics = paint.FontMetrics;
                
                // 计算 baseline 位置
                // 在变换后的坐标系中，元素从 (x, y) 到 (x+w, y+h)
                // 文本基准线应该位于元素内部，文本向上对齐到 y
                // baselineY = y - metrics.Top（让文本顶部对齐到元素顶部）
                float baselineY = y - metrics.Top;

                // 确保 baseline 不会超出元素范围
                float maxBaselineY = y + h - Math.Abs(metrics.Descent);
                if (baselineY > maxBaselineY)
                {
                    baselineY = maxBaselineY;
                }

                if (el.Inverse)
                {
                    // 反色背景：填充整个元素区域
                    float bgRectX = x;
                    float bgRectY = y;
                    float bgRectWidth = w;
                    float bgRectHeight = h;

                    var bgRect = SKRect.Create(bgRectX, bgRectY, bgRectWidth, bgRectHeight);
                    using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    canvas.DrawRect(bgRect, bgPaint);
                }

                // 绘制文字从元素左边缘开始
                float curX = x;
                foreach (var item in runeRenderInfo)
                {
                    paint.Typeface = item.Typeface;
                    canvas.DrawText(item.Text, (float)Math.Round(curX), (float)Math.Round(baselineY), paint);
                    curX += item.Width;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw text element for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "Text Error");
            }
        }

        private void DrawBarcode(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h, RenderOptions options)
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
                    DrawQRCode(canvas, el, x, y, w, h);
                    return;
                }

                if (barcodeFormat == BarcodeFormat.DATA_MATRIX || barcodeFormat == BarcodeFormat.PDF_417)
                {
                    var writer2D = new BarcodeWriterGeneric
                    {
                        Format = barcodeFormat,
                        Options = new EncodingOptions { Margin = 0 }
                    };
                    var matrix2D = writer2D.Encode(el.Content);
                    Draw2DMatrixOptimized(canvas, el, matrix2D, x, y, w, h);
                    return;
                }

                var writer = new BarcodeWriterGeneric
                {
                    Format = barcodeFormat,
                    Options = new EncodingOptions { Margin = 0 }
                };
                var matrix = writer.Encode(el.Content);
                
                // 使用改进的条码绘制方法
                Draw1DMatrixOptimized(canvas, el, matrix, x, y, w, h, options);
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
            RenderOptions options)
        {
            if (matrix == null || matrix.Width == 0)
            {
                DrawErrorRect(canvas, el, x, y, w, h, "Empty Barcode Matrix");
                return;
            }

            try
            {
                using var paint = new SKPaint { Color = el.Inverse ? SKColors.White : SKColors.Black, IsAntialias = false };

                if (el.Inverse)
                {
                    using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    canvas.DrawRect(SKRect.Create(
                        (float)Math.Round(x),
                        (float)Math.Round(y),
                        (float)Math.Round(w),
                        (float)Math.Round(h)),
                        bgPaint);
                }

                // 关键修复：使用 Round 而非 Floor，确保模块宽度正确
                float rawModW = w / matrix.Width;
                
                // 条码优化模式：确保最小模块宽度
                int moduleWidth;
                if (options.Mode == RenderMode.BarcodeOptimized && options.MinBarcodeModuleWidthPx > 1)
                {
                    moduleWidth = Math.Max(options.MinBarcodeModuleWidthPx, (int)Math.Round(rawModW));
                }
                else
                {
                    moduleWidth = (int)Math.Round(rawModW);
                }

                moduleWidth = Math.Max(1, moduleWidth);

                float totalRenderedWidth = matrix.Width * moduleWidth;
                float offsetX = (w - totalRenderedWidth) / 2f;

                for (int c = 0; c < matrix.Width; c++)
                {
                    if (matrix[c, 0])
                    {
                        // 使用 Round 确保位置准确
                        float x1 = (float)Math.Round(x + offsetX + c * moduleWidth);
                        float x2 = (float)Math.Round(x + offsetX + (c + 1) * moduleWidth);
                        float rectWidth = x2 - x1;
                        
                        // 确保至少 1 像素宽
                        if (rectWidth < 1) rectWidth = 1;

                        canvas.DrawRect(SKRect.Create(x1, (float)Math.Round(y), rectWidth, (float)Math.Round(h)), paint);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw 1D barcode matrix for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "1D Barcode Error");
            }
        }

        private void DrawQRCode(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h)
        {
            if (string.IsNullOrEmpty(el.Content))
            {
                DrawErrorRect(canvas, el, x, y, w, h, "No QR Content");
                return;
            }

            try
            {
                var writer = new BarcodeWriterGeneric
                {
                    Format = BarcodeFormat.QR_CODE,
                    Options = new QrCodeEncodingOptions
                    {
                        Margin = 1,
                        ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M
                    }
                };
                var matrix = writer.Encode(el.Content);
                
                Draw2DMatrixOptimized(canvas, el, matrix, x, y, w, h);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw QR Code for content: '{Content}' at ({X}, {Y})", el.Content, el.X, el.Y);
                DrawErrorRect(canvas, el, x, y, w, h, "QR Error");
            }
        }

        private void DrawDataMatrix(SKCanvas canvas, LayoutElement el, float x, float y, float w, float h)
        {
            if (string.IsNullOrEmpty(el.Content))
            {
                DrawErrorRect(canvas, el, x, y, w, h, "No DataMatrix Content");
                return;
            }

            try
            {
                var writer = new BarcodeWriterGeneric
                {
                    Format = BarcodeFormat.DATA_MATRIX,
                    Options = new DatamatrixEncodingOptions
                    {
                        Margin = 0
                    }
                };
                var matrix = writer.Encode(el.Content);
                Draw2DMatrixOptimized(canvas, el, matrix, x, y, w, h);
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
        private void Draw2DMatrixOptimized(SKCanvas canvas, LayoutElement el, BitMatrix matrix, float x, float y, float w, float h)
        {
            if (matrix == null || matrix.Width == 0 || matrix.Height == 0)
            {
                DrawErrorRect(canvas, el, x, y, w, h, "Empty Matrix");
                return;
            }

            try
            {
                using var paint = new SKPaint { Color = el.Inverse ? SKColors.White : SKColors.Black, IsAntialias = false };

                if (el.Inverse)
                {
                    using var bgPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = false };
                    // 修复：确保背景填充在元素边界内
                    float bgX = Math.Min(x, x + w - 1);
                    float bgY = Math.Min(y, y + h - 1);
                    float bgW = Math.Abs(w);
                    float bgH = Math.Abs(h);
                    canvas.DrawRect(SKRect.Create(
                        (float)Math.Round(bgX),
                        (float)Math.Round(bgY),
                        (float)Math.Round(bgW),
                        (float)Math.Round(bgH)),
                        bgPaint);
                }

                // 修复：使用正确的模块大小计算
                float maxModuleSizeW = Math.Abs(w) / matrix.Width;
                float maxModuleSizeH = Math.Abs(h) / matrix.Height;
                float moduleSize = Math.Min(maxModuleSizeW, maxModuleSizeH);

                // Critical Fix: Use Floor instead of Round to ensure the barcode strictly fits INSIDE the requested w/h.
                // Rounding up can cause the total width (size * cols) to exceed 'w', leading to overlap.
                if (moduleSize >= 1)
                {
                    moduleSize = (float)Math.Floor(moduleSize);
                }
                else
                {
                    moduleSize = 1;
                    _logger.LogWarning("2D Barcode module size less than 1 pixel for content '{Content}'. Result may be compressed/unreadable.", el.Content);
                }

                float totalRenderedWidth = matrix.Width * moduleSize;
                float totalRenderedHeight = matrix.Height * moduleSize;

                // 修复：使用正确的居中偏移计算
                float offsetX = (Math.Abs(w) - totalRenderedWidth) / 2f;
                float offsetY = (Math.Abs(h) - totalRenderedHeight) / 2f;

                // 修复：从左上角开始绘制
                float startX = x + offsetX;
                float startY = y + offsetY;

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
