using System;
using System.Collections.Generic;
using System.Linq;
using ZL.Print.WebAgent.Models.Layout;

namespace ZL.Print.WebAgent.Services.Layout.Calibration
{
    /// <summary>
    /// 渲染精度保障辅助类
    /// 实现误差扩散算法，确保跨DPI打印的物理尺寸一致性
    /// </summary>
    public static class RenderPrecisionHelper
    {
        private const float MM_PER_INCH = 25.4f;

        /// <summary>
        /// 标准工业 DPI 值
        /// </summary>
        public static readonly int[] StandardDpiValues = { 203, 300, 600 };

        /// <summary>
        /// 将毫米转换为像素（使用 Round 而非 Ceiling）
        /// </summary>
        public static int MmToPixels(float mm, int dpi)
        {
            if (mm <= 0) return 0;
            return (int)Math.Round(mm * dpi / MM_PER_INCH);
        }

        /// <summary>
        /// 将像素转换为毫米
        /// </summary>
        public static float PixelsToMm(float pixels, int dpi)
        {
            if (dpi <= 0) return 0;
            return pixels * MM_PER_INCH / dpi;
        }

        /// <summary>
        /// 计算毫米到像素的缩放因子
        /// </summary>
        public static float CalculateScaleFactor(string unit, int dpi)
        {
            return unit?.ToLower() switch
            {
                "mm" => dpi / MM_PER_INCH,
                "inch" => dpi,
                "px" => 1.0f,
                "pt" => dpi / 72.0f,
                _ => dpi / MM_PER_INCH // 默认 mm
            };
        }

        /// <summary>
        /// 误差扩散位置计算
        /// 对连续元素的位置进行误差均衡，避免累积误差
        /// </summary>
        /// <param name="idealPositions">理想位置列表（按顺序）</param>
        /// <param name="scaleFactor">缩放因子</param>
        /// <param name="totalWidth">总宽度约束</param>
        /// <returns>优化后的整数位置</returns>
        public static int[] CalculatePositionsWithErrorDiffusion(
            float[] idealPositions,
            float scaleFactor,
            float totalWidth)
        {
            if (idealPositions == null || idealPositions.Length == 0)
                return Array.Empty<int>();

            int n = idealPositions.Length;
            var result = new int[n];

            // 第一遍：将理想位置转换为像素并取整
            float[] rawPixelPositions = new float[n];
            for (int i = 0; i < n; i++)
            {
                rawPixelPositions[i] = idealPositions[i] * scaleFactor;
            }

            // 计算总理想像素宽度
            float idealTotalWidthPx = totalWidth * scaleFactor;
            float actualTotalWidthPx = rawPixelPositions[n - 1] + 1; // 简化的总宽度

            // 第二遍：应用误差扩散
            float accumulatedError = 0;
            for (int i = 0; i < n; i++)
            {
                float positionWithError = rawPixelPositions[i] + accumulatedError;
                int roundedPosition = (int)Math.Round(positionWithError);

                result[i] = roundedPosition;
                accumulatedError = rawPixelPositions[i] - roundedPosition;
            }

            return result;
        }

        /// <summary>
        /// 计算条码模块宽度（确保整数且符合规范）
        /// </summary>
        public static int CalculateBarcodeModuleWidth(
            float availableWidthMm,
            int moduleCount,
            int dpi,
            int minModuleWidthPx = 1)
        {
            if (moduleCount <= 0 || availableWidthMm <= 0)
                return minModuleWidthPx;

            float idealModuleWidthMm = availableWidthMm / moduleCount;
            float idealModuleWidthPx = idealModuleWidthMm * dpi / MM_PER_INCH;

            // 至少 1 像素
            int moduleWidth = Math.Max(minModuleWidthPx, (int)Math.Round(idealModuleWidthPx));

            // 验证：计算实际占用的物理宽度
            float actualWidthMm = PixelsToMm(moduleWidth * moduleCount, dpi);

            // 如果实际宽度超出可用范围，尝试减小模块宽度
            if (actualWidthMm > availableWidthMm * 1.02f) // 允许 2% 超限
            {
                moduleWidth = Math.Max(minModuleWidthPx, (int)Math.Floor(idealModuleWidthPx));
            }

            return moduleWidth;
        }

        /// <summary>
        /// 计算二维码模块大小（正方形约束）
        /// </summary>
        public static int CalculateQrModuleSize(
            float availableWidthMm,
            float availableHeightMm,
            int matrixWidth,
            int matrixHeight,
            int dpi)
        {
            if (matrixWidth <= 0 || matrixHeight <= 0)
                return 1;

            float maxModuleWidthMm = Math.Min(availableWidthMm / matrixWidth, availableHeightMm / matrixHeight);
            float idealModuleSizePx = maxModuleWidthMm * dpi / MM_PER_INCH;

            // 使用 Floor 确保不超出边界，但至少 1 像素
            int moduleSize = Math.Max(1, (int)Math.Floor(idealModuleSizePx));

            // 如果模块太小（<2像素），提升到 2 像素以确保可读性
            if (moduleSize < 2)
            {
                moduleSize = 2;
            }

            return moduleSize;
        }

        /// <summary>
        /// 计算中心对齐偏移
        /// </summary>
        public static float CalculateCenterOffset(
            float containerSizeMm,
            float contentSizeMm,
            float scaleFactor)
        {
            float containerSizePx = containerSizeMm * scaleFactor;
            float contentSizePx = contentSizeMm * scaleFactor;

            return (containerSizePx - contentSizePx) / 2f;
        }

        /// <summary>
        /// 验证尺寸是否在容差范围内
        /// </summary>
        public static bool ValidateDimensions(
            float actualMm,
            float expectedMm,
            float tolerancePercent = 0.5f)
        {
            float toleranceMm = expectedMm * tolerancePercent / 100f;
            return Math.Abs(actualMm - expectedMm) <= toleranceMm;
        }

        /// <summary>
        /// 计算尺寸误差百分比
        /// </summary>
        public static float CalculateErrorPercent(float actualMm, float expectedMm)
        {
            if (expectedMm <= 0) return 0;
            return Math.Abs(actualMm - expectedMm) / expectedMm * 100f;
        }

        /// <summary>
        /// 生成渲染质量报告
        /// </summary>
        public static RenderQualityReport AnalyzeRenderQuality(
            AtomLayoutModel layout,
            int targetDpi,
            int renderedWidthPx,
            int renderedHeightPx)
        {
            float scaleFactor = CalculateScaleFactor(layout.Unit, targetDpi);
            float expectedWidthMm = layout.Width;
            float expectedHeightMm = layout.Height;
            float actualWidthMm = PixelsToMm(renderedWidthPx, targetDpi);
            float actualHeightMm = PixelsToMm(renderedHeightPx, targetDpi);

            var report = new RenderQualityReport
            {
                TargetDpi = targetDpi,
                ScaleFactor = scaleFactor,
                ExpectedWidthMm = expectedWidthMm,
                ExpectedHeightMm = expectedHeightMm,
                ActualWidthMm = actualWidthMm,
                ActualHeightMm = actualHeightMm,
                WidthErrorMm = actualWidthMm - expectedWidthMm,
                HeightErrorMm = actualHeightMm - expectedHeightMm,
                WidthErrorPercent = CalculateErrorPercent(actualWidthMm, expectedWidthMm),
                HeightErrorPercent = CalculateErrorPercent(actualHeightMm, expectedHeightMm)
            };

            // 分析元素级别的精度
            foreach (var element in layout.Elements)
            {
                float idealElementWidthPx = element.Width * scaleFactor;
                float idealElementHeightPx = element.Height * scaleFactor;

                report.ElementAnalyses.Add(new ElementQualityAnalysis
                {
                    ElementType = element.Type,
                    IdealWidthPx = idealElementWidthPx,
                    IdealHeightPx = idealElementHeightPx,
                    IdealAreaPx = idealElementWidthPx * idealElementHeightPx,
                    WillBeRounded = Math.Abs(idealElementWidthPx - Math.Round(idealElementWidthPx)) > 0.01f ||
                                   Math.Abs(idealElementHeightPx - Math.Round(idealElementHeightPx)) > 0.01f
                });
            }

            // 总体评估
            report.IsWithinTolerance = 
                report.WidthErrorPercent <= 0.5f && 
                report.HeightErrorPercent <= 0.5f;

            report.OverallScore = CalculateOverallScore(report);

            return report;
        }

        /// <summary>
        /// 计算总体质量分数 (0-100)
        /// </summary>
        private static int CalculateOverallScore(RenderQualityReport report)
        {
            float avgError = (report.WidthErrorPercent + report.HeightErrorPercent) / 2f;
            
            // 误差越小分数越高
            float score = Math.Max(0, 100 - avgError * 10); // 1% 误差扣 10 分
            
            // 元素精度扣分
            int roundedElements = report.ElementAnalyses.Count(e => e.WillBeRounded);
            float elementPenalty = (float)roundedElements / Math.Max(1, report.ElementAnalyses.Count) * 10;
            
            return (int)Math.Max(0, score - elementPenalty);
        }

        /// <summary>
        /// 获取推荐的 DPI（基于标签尺寸）
        /// </summary>
        public static int RecommendDpi(float labelWidthMm, float labelHeightMm)
        {
            // 微型标签 (< 15mm)：推荐 203 DPI 以获得更清晰的模块宽度
            if (labelWidthMm < 15 || labelHeightMm < 15)
            {
                return 203;
            }

            // 中型标签：推荐 300 DPI
            if (labelWidthMm < 80 && labelHeightMm < 80)
            {
                return 300;
            }

            // 大型标签或需要高精度场景：推荐 600 DPI
            return 600;
        }

        /// <summary>
        /// 计算最优模块宽度（考虑打印机 DPI 和条码规范）
        /// </summary>
        public static OptimalModuleResult CalculateOptimalModuleWidth(
            BarcodeSpec spec,
            float availableWidthMm,
            int targetDpi)
        {
            // 根据条码类型确定最小模块宽度
            int minModules = spec switch
            {
                BarcodeSpec.Code128 => 11, // 紧凑模式
                BarcodeSpec.Code39 => 9,
                BarcodeSpec.Ean13 => 30, // EAN-13 最小模块数
                BarcodeSpec.QrCode => 21, // 最小版本
                BarcodeSpec.DataMatrix => 10, // 最小尺寸
                _ => 11
            };

            // 计算理想模块宽度
            float idealModuleWidthMm = availableWidthMm / minModules;
            float idealModuleWidthPx = idealModuleWidthMm * targetDpi / MM_PER_INCH;

            // 使用 Round 而非 Floor，确保模块足够宽
            int moduleWidthPx = Math.Max(1, (int)Math.Round(idealModuleWidthPx));

            // 计算实际占用的宽度
            float actualWidthMm = PixelsToMm(moduleWidthPx * minModules, targetDpi);
            float widthUtilization = actualWidthMm / availableWidthMm;

            return new OptimalModuleResult
            {
                ModuleWidthPx = moduleWidthPx,
                MinModules = minModules,
                ActualWidthMm = actualWidthMm,
                WidthUtilization = widthUtilization,
                IsOptimal = widthUtilization >= 0.95f && widthUtilization <= 1.0f,
                Recommendation = widthUtilization < 0.95f 
                    ? "Consider using smaller barcode data or wider label" 
                    : widthUtilization > 1.0f 
                        ? "Consider reducing module width or increasing label size"
                        : "Optimal"
            };
        }
    }

    /// <summary>
    /// 条码规格枚举
    /// </summary>
    public enum BarcodeSpec
    {
        Code128,
        Code39,
        Ean13,
        QrCode,
        DataMatrix
    }

    /// <summary>
    /// 最优模块计算结果
    /// </summary>
    public class OptimalModuleResult
    {
        public int ModuleWidthPx { get; set; }
        public int MinModules { get; set; }
        public float ActualWidthMm { get; set; }
        public float WidthUtilization { get; set; }
        public bool IsOptimal { get; set; }
        public string Recommendation { get; set; } = string.Empty;
    }

    /// <summary>
    /// 渲染质量报告
    /// </summary>
    public class RenderQualityReport
    {
        public int TargetDpi { get; set; }
        public float ScaleFactor { get; set; }
        public float ExpectedWidthMm { get; set; }
        public float ExpectedHeightMm { get; set; }
        public float ActualWidthMm { get; set; }
        public float ActualHeightMm { get; set; }
        public float WidthErrorMm { get; set; }
        public float HeightErrorMm { get; set; }
        public float WidthErrorPercent { get; set; }
        public float HeightErrorPercent { get; set; }
        public bool IsWithinTolerance { get; set; }
        public int OverallScore { get; set; }
        public List<ElementQualityAnalysis> ElementAnalyses { get; set; } = new List<ElementQualityAnalysis>();
    }

    /// <summary>
    /// 元素质量分析
    /// </summary>
    public class ElementQualityAnalysis
    {
        public string ElementType { get; set; } = string.Empty;
        public float IdealWidthPx { get; set; }
        public float IdealHeightPx { get; set; }
        public float IdealAreaPx { get; set; }
        public bool WillBeRounded { get; set; }
    }
}
