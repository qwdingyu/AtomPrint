using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Models.Layout;
using ZL.Print.WebAgent.Services.Layout;
using ZL.Print.WebAgent.Services.Layout.Calibration;
using ZL.Print.WebAgent.Attributes;
using SkiaSharp;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/layout")]
    [AuthorizeRole("Operator", "Admin")]
    public class LayoutCalibrationController : ControllerBase
    {
        private readonly LayoutRenderService _renderService;
        private readonly PrinterCalibrationService _calibrationService;
        private readonly ILogger<LayoutCalibrationController> _logger;

        public LayoutCalibrationController(
            LayoutRenderService renderService,
            PrinterCalibrationService calibrationService,
            ILogger<LayoutCalibrationController> logger)
        {
            _renderService = renderService;
            _calibrationService = calibrationService;
            _logger = logger;
        }

        /// <summary>
        /// 生成并渲染校准图案
        /// </summary>
        [HttpPost("calibration/generate")]
        public IActionResult GenerateCalibrationPattern([FromBody] CalibrationPatternRequest request)
        {
            try
            {
                var config = new CalibrationPatternConfig
                {
                    WidthMm = request.WidthMm ?? 50f,
                    HeightMm = request.HeightMm ?? 50f,
                    RulerIntervalMm = request.RulerIntervalMm ?? 10f,
                    BarcodeAreaWidthMm = request.BarcodeAreaWidthMm ?? 30f,
                    BarcodeAreaHeightMm = request.BarcodeAreaHeightMm ?? 15f,
                    IncludeCornerMarks = request.IncludeCornerMarks ?? true
                };

                var layout = _calibrationService.GenerateCalibrationPattern(request.PrinterAddress ?? "test", config);

                return Ok(new ApiResult<object>
                {
                    Success = true,
                    Message = "校准图案生成成功",
                    Data = new
                    {
                        Layout = layout,
                        Config = config
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "生成校准图案失败");
                return Ok(new ApiResult<object>
                {
                    Success = false,
                    Message = "生成校准图案失败"
                });
            }
        }

        /// <summary>
        /// 渲染布局并返回质量报告
        /// </summary>
        [HttpPost("render/with-report")]
        public IActionResult RenderWithReport([FromBody] RenderReportRequest request)
        {
            try
            {
                var options = new RenderOptions
                {
                    TargetDpi = request.Dpi ?? 203,
                    Mode = request.RenderMode ?? RenderMode.PhysicalSizeFirst,
                    ErrorBudgetMm = request.ErrorBudgetMm ?? 0.2f,
                    OptimizeBarcodeModules = request.OptimizeBarcodeModules ?? true,
                    MinBarcodeModuleWidthPx = request.MinBarcodeModuleWidthPx ?? 2,
                    UsePrinterCalibration = request.UsePrinterCalibration ?? true,
                    DebugMode = request.DebugMode ?? false
                };

                using var bitmap = _renderService.RenderToBitmap(request.Layout, options.TargetDpi, request.Variables, options);

                // 生成质量报告
                var report = RenderPrecisionHelper.AnalyzeRenderQuality(
                    request.Layout,
                    options.TargetDpi,
                    bitmap.Width,
                    bitmap.Height);

                // 转换为 base64
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                string base64 = Convert.ToBase64String(data.ToArray());

                return Ok(new ApiResult<object>
                {
                    Success = true,
                    Message = "渲染完成",
                    Data = new
                    {
                        ImageBase64 = $"data:image/png;base64,{base64}",
                        Width = bitmap.Width,
                        Height = bitmap.Height,
                        QualityReport = report,
                        Options = options
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "渲染失败");
                return Ok(new ApiResult<object>
                {
                    Success = false,
                    Message = "渲染失败"
                });
            }
        }

        /// <summary>
        /// 获取推荐 DPI
        /// </summary>
        [HttpPost("recommend-dpi")]
        public IActionResult RecommendDpi([FromBody] RecommendDpiRequest request)
        {
            var recommendedDpi = RenderPrecisionHelper.RecommendDpi(request.LabelWidthMm, request.LabelHeightMm);
            
            var alternatives = RenderPrecisionHelper.StandardDpiValues
                .Select(dpi => new
                {
                    dpi,
                    recommendation = dpi == recommendedDpi ? "推荐" : "可选",
                    useCase = dpi switch
                    {
                        203 => "微型标签、标准条码",
                        300 => "中型标签、高密度条码",
                        600 => "超精细标签、微型二维码",
                        _ => "通用打印场景"
                    }
                })
                .ToList();

            return Ok(new ApiResult<object>
            {
                Success = true,
                Message = "DPI 推荐生成成功",
                Data = new
                {
                    RecommendedDpi = recommendedDpi,
                    LabelWidthMm = request.LabelWidthMm,
                    LabelHeightMm = request.LabelHeightMm,
                    Alternatives = alternatives
                }
            });
        }

        /// <summary>
        /// 计算最优条码模块宽度
        /// </summary>
        [HttpPost("barcode/optimal-module")]
        public IActionResult CalculateOptimalModule([FromBody] OptimalModuleRequest request)
        {
            var spec = (request.BarcodeSpec ?? "Code128").ToLower() switch
            {
                "code128" => BarcodeSpec.Code128,
                "code39" => BarcodeSpec.Code39,
                "ean13" => BarcodeSpec.Ean13,
                "qrcode" => BarcodeSpec.QrCode,
                "datamatrix" => BarcodeSpec.DataMatrix,
                _ => BarcodeSpec.Code128
            };

            var result = RenderPrecisionHelper.CalculateOptimalModuleWidth(
                spec,
                request.AvailableWidthMm,
                request.TargetDpi ?? 203);

            return Ok(new ApiResult<object>
            {
                Success = true,
                Message = "模块宽度计算成功",
                Data = new
                {
                    BarcodeSpec = request.BarcodeSpec,
                    AvailableWidthMm = request.AvailableWidthMm,
                    TargetDpi = request.TargetDpi ?? 203,
                    Result = result
                }
            });
        }

        /// <summary>
        /// 获取所有已校准打印机
        /// </summary>
        [HttpGet("calibration/list")]
        public IActionResult ListCalibratedPrinters()
        {
            var printers = _calibrationService.GetAllCalibratedPrinters();
            
            return Ok(new ApiResult<object>
            {
                Success = true,
                Message = $"找到 {printers.Count} 台已校准的打印机",
                Data = printers.Select(p => new
                {
                    p.PrinterAddress,
                    p.NominalDpi,
                    MeasuredDpiX = p.IsCalibrated ? p.MeasuredDpiX : p.NominalDpi,
                    MeasuredDpiY = p.IsCalibrated ? p.MeasuredDpiY : p.NominalDpi,
                    p.IsCalibrated,
                    p.LastCalibrationTime,
                    p.CalibrationVersion
                }).ToList()
            });
        }

        /// <summary>
        /// 重置打印机校准
        /// </summary>
        [HttpPost("calibration/reset")]
        public IActionResult ResetCalibration([FromBody] ResetCalibrationRequest request)
        {
            var success = _calibrationService.ResetCalibration(request.PrinterAddress);
            
            return Ok(new ApiResult<object>
            {
                Success = success,
                Message = success 
                    ? $"已重置打印机 {request.PrinterAddress} 的校准配置" 
                    : "重置校准失败"
            });
        }

        /// <summary>
        /// 验证渲染尺寸误差
        /// </summary>
        [HttpPost("validate/dimensions")]
        public IActionResult ValidateDimensions([FromBody] ValidateDimensionsRequest request)
        {
            var options = new RenderOptions
            {
                TargetDpi = request.Dpi ?? 203,
                Mode = RenderMode.PhysicalSizeFirst
            };

            using var bitmap = _renderService.RenderToBitmap(request.Layout, options.TargetDpi, null, options);

            var report = RenderPrecisionHelper.AnalyzeRenderQuality(
                request.Layout,
                options.TargetDpi,
                bitmap.Width,
                bitmap.Height);

            return Ok(new ApiResult<object>
            {
                Success = true,
                Message = "尺寸验证完成",
                Data = new
                {
                    ExpectedWidthMm = request.Layout.Width,
                    ExpectedHeightMm = request.Layout.Height,
                    ActualWidthMm = report.ActualWidthMm,
                    ActualHeightMm = report.ActualHeightMm,
                    WidthErrorMm = report.WidthErrorMm,
                    HeightErrorMm = report.HeightErrorMm,
                    WidthErrorPercent = report.WidthErrorPercent,
                    HeightErrorPercent = report.HeightErrorPercent,
                    IsWithinTolerance = report.IsWithinTolerance,
                    OverallScore = report.OverallScore,
                    TargetDpi = options.TargetDpi,
                    RenderMode = options.Mode
                }
            });
        }
    }

    #region 请求模型

    public class CalibrationPatternRequest
    {
        public string? PrinterAddress { get; set; }
        public float? WidthMm { get; set; }
        public float? HeightMm { get; set; }
        public float? RulerIntervalMm { get; set; }
        public float? BarcodeAreaWidthMm { get; set; }
        public float? BarcodeAreaHeightMm { get; set; }
        public bool? IncludeCornerMarks { get; set; }
    }

    public class RenderReportRequest
    {
        public AtomLayoutModel Layout { get; set; } = new();
        public int? Dpi { get; set; }
        public RenderMode? RenderMode { get; set; }
        public float? ErrorBudgetMm { get; set; }
        public bool? OptimizeBarcodeModules { get; set; }
        public int? MinBarcodeModuleWidthPx { get; set; }
        public bool? UsePrinterCalibration { get; set; }
        public bool? DebugMode { get; set; }
        public Dictionary<string, string>? Variables { get; set; }
    }

    public class RecommendDpiRequest
    {
        public float LabelWidthMm { get; set; }
        public float LabelHeightMm { get; set; }
    }

    public class OptimalModuleRequest
    {
        public string? BarcodeSpec { get; set; }
        public float AvailableWidthMm { get; set; }
        public int? TargetDpi { get; set; }
    }

    public class ResetCalibrationRequest
    {
        public string PrinterAddress { get; set; } = string.Empty;
    }

    public class ValidateDimensionsRequest
    {
        public AtomLayoutModel Layout { get; set; } = new();
        public int? Dpi { get; set; }
    }

    #endregion
}
