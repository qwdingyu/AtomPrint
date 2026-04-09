using System;

namespace ZL.Print.WebAgent.Services.Layout.Calibration
{
    /// <summary>
    /// 打印机校准配置模型
    /// 存储每台打印机的物理校准参数，用于确保跨设备一致性
    /// </summary>
    public class PrinterCalibrationProfile
    {
        /// <summary>
        /// 打印机唯一标识（地址）
        /// </summary>
        public string PrinterAddress { get; set; } = string.Empty;

        /// <summary>
        /// 标称 DPI（从打印机协议获取或手动配置）
        /// </summary>
        public int NominalDpi { get; set; } = 203;

        /// <summary>
        /// 实际测量的横向 DPI（用于校准）
        /// </summary>
        public float MeasuredDpiX { get; set; }

        /// <summary>
        /// 实际测量的纵向 DPI（用于校准）
        /// </summary>
        public float MeasuredDpiY { get; set; }

        /// <summary>
        /// X 方向补偿系数（默认 1.0 = 无补偿）
        /// </summary>
        public float XCompensation { get; set; } = 1.0f;

        /// <summary>
        /// Y 方向补偿系数（默认 1.0 = 无补偿）
        /// </summary>
        public float YCompensation { get; set; } = 1.0f;

        /// <summary>
        /// 纸张进纸补偿系数（考虑摩擦滑移）
        /// </summary>
        public float PaperFeedCompensation { get; set; } = 1.0f;

        /// <summary>
        /// 条码模块宽度微调（像素）- 用于条码可扫性优化
        /// </summary>
        public int BarcodeModuleOffset { get; set; } = 0;

        /// <summary>
        /// 水平偏移校准（毫米）
        /// </summary>
        public float HorizontalOffsetMm { get; set; }

        /// <summary>
        /// 垂直偏移校准（毫米）
        /// </summary>
        public float VerticalOffsetMm { get; set; }

        /// <summary>
        /// 是否已校准
        /// </summary>
        public bool IsCalibrated { get; set; }

        /// <summary>
        /// 最后校准时间
        /// </summary>
        public DateTime? LastCalibrationTime { get; set; }

        /// <summary>
        /// 校准版本（用于版本控制）
        /// </summary>
        public int CalibrationVersion { get; set; } = 1;

        /// <summary>
        /// 备注
        /// </summary>
        public string? Notes { get; set; }

        /// <summary>
        /// 获取有效的 DPI（优先使用测量值）
        /// </summary>
        public (int x, int y) GetEffectiveDpi()
        {
            if (IsCalibrated && MeasuredDpiX > 0 && MeasuredDpiY > 0)
            {
                return ((int)Math.Round(MeasuredDpiX), (int)Math.Round(MeasuredDpiY));
            }
            return (NominalDpi, NominalDpi);
        }

        /// <summary>
        /// 获取补偿后的渲染 DPI
        /// </summary>
        public (float x, float y) GetCompensatedDpi()
        {
            var (effectiveX, effectiveY) = GetEffectiveDpi();
            return (effectiveX * XCompensation, effectiveY * YCompensation);
        }
    }

    /// <summary>
    /// 校准结果详情
    /// </summary>
    public class CalibrationResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public float MeasuredDpiX { get; set; }
        public float MeasuredDpiY { get; set; }
        public float XErrorPercent { get; set; }
        public float YErrorPercent { get; set; }
        public float XCompensation { get; set; }
        public float YCompensation { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public string? ErrorDetails { get; set; }
    }

    /// <summary>
    /// 渲染选项配置
    /// </summary>
    public class RenderOptions
    {
        /// <summary>
        /// 目标 DPI（默认 203）
        /// </summary>
        public int TargetDpi { get; set; } = 203;

        /// <summary>
        /// 渲染模式
        /// </summary>
        public RenderMode Mode { get; set; } = RenderMode.PhysicalSizeFirst;

        /// <summary>
        /// 强制物理宽度（毫米）- 覆盖布局定义
        /// </summary>
        public float? OverrideWidthMm { get; set; }

        /// <summary>
        /// 强制物理高度（毫米）- 覆盖布局定义
        /// </summary>
        public float? OverrideHeightMm { get; set; }

        /// <summary>
        /// 误差预算（毫米）- 物理尺寸优先模式下的最大允许误差
        /// </summary>
        public float ErrorBudgetMm { get; set; } = 0.2f;

        /// <summary>
        /// 是否启用条码模块宽度优化
        /// </summary>
        public bool OptimizeBarcodeModules { get; set; } = true;

        /// <summary>
        /// 最小条码模块宽度（像素）- 确保可扫性
        /// </summary>
        public int MinBarcodeModuleWidthPx { get; set; } = 2;

        /// <summary>
        /// 1D 条码最小可读模块宽度（像素）- 低于该值视为高风险
        /// </summary>
        public int MinReadable1DModuleWidthPx { get; set; } = 2;

        /// <summary>
        /// 2D 码（QR/DataMatrix）最小可读模块尺寸（像素）- 低于该值视为高风险
        /// </summary>
        public int MinReadable2DModuleSizePx { get; set; } = 2;

        /// <summary>
        /// 1D 条码静区（每侧像素）
        /// </summary>
        public int QuietZone1DPx { get; set; } = 8;

        /// <summary>
        /// 2D 码静区（每侧像素）
        /// </summary>
        public int QuietZone2DPx { get; set; } = 4;

        /// <summary>
        /// 是否启用可读性门禁日志
        /// </summary>
        public bool EnforceReadabilityGate { get; set; } = true;

        /// <summary>
        /// 当检测到不可读风险时，直接抛出异常而不是继续渲染
        /// </summary>
        public bool FailOnReadabilityRisk { get; set; } = false;

        /// <summary>
        /// 是否使用打印机校准配置
        /// </summary>
        public bool UsePrinterCalibration { get; set; } = true;

        /// <summary>
        /// 调试模式 - 输出额外日志
        /// </summary>
        public bool DebugMode { get; set; } = false;

        /// <summary>
        /// 创建默认渲染选项
        /// </summary>
        public static RenderOptions Default => new RenderOptions();

        /// <summary>
        /// 创建适用于指定 DPI 的渲染选项
        /// </summary>
        public static RenderOptions ForDpi(int dpi, RenderMode mode = RenderMode.PhysicalSizeFirst)
        {
            return new RenderOptions
            {
                TargetDpi = dpi,
                Mode = mode
            };
        }
    }

    /// <summary>
    /// 渲染模式
    /// </summary>
    public enum RenderMode
    {
        /// <summary>
        /// 物理尺寸优先（推荐生产环境）
        /// 确保输出物理尺寸准确，像素可能为小数
        /// </summary>
        PhysicalSizeFirst,

        /// <summary>
        /// 像素精度优先（仅用于预览）
        /// 确保像素为整数，物理尺寸可能有偏差
        /// </summary>
        PixelPrecisionFirst,

        /// <summary>
        /// 条码优化模式 - 专门优化条码可扫性
        /// </summary>
        BarcodeOptimized,

        /// <summary>
        /// 高精度模式 - 最小化所有误差
        /// </summary>
        HighPrecision
    }

    /// <summary>
    /// 误差预算分配
    /// </summary>
    public class ErrorBudget
    {
        public float WidthErrorMm { get; set; }
        public float HeightErrorMm { get; set; }
        public float TotalErrorMm => WidthErrorMm + HeightErrorMm;
        public float MaxAllowedMm { get; set; }
        public bool IsWithinBudget => TotalErrorMm <= MaxAllowedMm;

        public void Reset(float maxAllowedMm)
        {
            MaxAllowedMm = maxAllowedMm;
            WidthErrorMm = 0;
            HeightErrorMm = 0;
        }
    }

    /// <summary>
    /// 校准测试图案配置
    /// </summary>
    public class CalibrationPatternConfig
    {
        /// <summary>
        /// 图案宽度（毫米）
        /// </summary>
        public float WidthMm { get; set; } = 50f;

        /// <summary>
        /// 图案高度（毫米）
        /// </summary>
        public float HeightMm { get; set; } = 50f;

        /// <summary>
        /// 标尺间隔（毫米）
        /// </summary>
        public float RulerIntervalMm { get; set; } = 10f;

        /// <summary>
        /// 条码区域宽度（毫米）
        /// </summary>
        public float BarcodeAreaWidthMm { get; set; } = 30f;

        /// <summary>
        /// 条码区域高度（毫米）
        /// </summary>
        public float BarcodeAreaHeightMm { get; set; } = 15f;

        /// <summary>
        /// 角标位置（用于视觉对齐）
        /// </summary>
        public bool IncludeCornerMarks { get; set; } = true;

        /// <summary>
        /// 生成默认配置
        /// </summary>
        public static CalibrationPatternConfig Default => new CalibrationPatternConfig();
    }
}
