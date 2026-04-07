using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ZL.Print.WebAgent.Models.Layout;

namespace ZL.Print.WebAgent.Services.Layout.Calibration
{
    /// <summary>
    /// 打印机校准服务
    /// 负责管理打印机校准配置、生成校准图案、执行校准流程
    /// </summary>
    public class PrinterCalibrationService
    {
        private readonly ILogger<PrinterCalibrationService> _logger;
        private readonly ConcurrentDictionary<string, PrinterCalibrationProfile> _calibrationCache;
        private readonly string _calibrationStoragePath;
        private readonly JsonSerializerOptions _jsonOptions;

        private const int CURRENT_STORAGE_VERSION = 1;
        private static readonly string[] _standardDpiValues = { "203", "300", "600" };

        public PrinterCalibrationService(ILogger<PrinterCalibrationService> logger)
        {
            _logger = logger;
            _calibrationCache = new ConcurrentDictionary<string, PrinterCalibrationProfile>();
            _calibrationStoragePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "calibrations");
            
            _jsonOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

            EnsureStorageDirectory();
            LoadAllCalibrations();
        }

        /// <summary>
        /// 确保存储目录存在
        /// </summary>
        private void EnsureStorageDirectory()
        {
            try
            {
                if (!Directory.Exists(_calibrationStoragePath))
                {
                    Directory.CreateDirectory(_calibrationStoragePath);
                    _logger.LogInformation("Created calibration storage directory: {Path}", _calibrationStoragePath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create calibration storage directory");
            }
        }

        /// <summary>
        /// 从磁盘加载所有校准配置
        /// </summary>
        private void LoadAllCalibrations()
        {
            try
            {
                if (!Directory.Exists(_calibrationStoragePath))
                    return;

                foreach (var file in Directory.GetFiles(_calibrationStoragePath, "*.json"))
                {
                    var profile = LoadCalibration(file);
                    if (profile != null)
                    {
                        var key = string.IsNullOrWhiteSpace(profile.PrinterAddress)
                            ? Path.GetFileNameWithoutExtension(file)
                            : profile.PrinterAddress;
                        _calibrationCache[key] = profile;
                    }
                }
                _logger.LogInformation("Loaded {Count} printer calibration profiles", _calibrationCache.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load calibration profiles");
            }
        }

        /// <summary>
        /// 从文件加载单个校准配置
        /// </summary>
        private PrinterCalibrationProfile? LoadCalibration(string filePath)
        {
            try
            {
                var json = File.ReadAllText(filePath);
                return JsonSerializer.Deserialize<PrinterCalibrationProfile>(json, _jsonOptions);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Failed to load calibration from {File}: {Error}", filePath, ex.Message);
                return null;
            }
        }

        /// <summary>
        /// 保存校准配置到磁盘
        /// </summary>
        private bool SaveCalibration(PrinterCalibrationProfile profile)
        {
            try
            {
                var filePath = BuildCalibrationFilePath(profile.PrinterAddress);
                var json = JsonSerializer.Serialize(profile, _jsonOptions);
                File.WriteAllText(filePath, json);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError("Failed to save calibration for {Address}: {Error}", profile.PrinterAddress, ex.Message);
                return false;
            }
        }

        private string BuildCalibrationFilePath(string printerAddress)
        {
            var normalized = printerAddress?.Trim() ?? string.Empty;
            var hash = ComputeAddressHash(normalized);
            return Path.Combine(_calibrationStoragePath, $"{hash}.json");
        }

        private static string ComputeAddressHash(string input)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        /// <summary>
        /// 获取或创建打印机校准配置
        /// </summary>
        public PrinterCalibrationProfile GetOrCreateProfile(string printerAddress, int defaultDpi = 203)
        {
            return _calibrationCache.GetOrAdd(printerAddress, address =>
            {
                _logger.LogInformation("Creating new calibration profile for {Address}", address);
                var profile = new PrinterCalibrationProfile
                {
                    PrinterAddress = address,
                    NominalDpi = defaultDpi,
                    MeasuredDpiX = defaultDpi,
                    MeasuredDpiY = defaultDpi,
                    CalibrationVersion = CURRENT_STORAGE_VERSION
                };
                SaveCalibration(profile);
                return profile;
            });
        }

        /// <summary>
        /// 获取打印机的有效 DPI（考虑校准配置）
        /// </summary>
        public (int x, int y) GetEffectiveDpi(string printerAddress, int defaultDpi = 203)
        {
            if (_calibrationCache.TryGetValue(printerAddress, out var profile))
            {
                return profile.GetEffectiveDpi();
            }
            return (defaultDpi, defaultDpi);
        }

        /// <summary>
        /// 获取打印机的补偿后 DPI
        /// </summary>
        public (float x, float y) GetCompensatedDpi(string printerAddress, int defaultDpi = 203)
        {
            if (_calibrationCache.TryGetValue(printerAddress, out var profile))
            {
                return profile.GetCompensatedDpi();
            }
            return (defaultDpi, defaultDpi);
        }

        /// <summary>
        /// 应用校准配置到渲染选项
        /// </summary>
        public RenderOptions ApplyToRenderOptions(string printerAddress, RenderOptions options)
        {
            if (!options.UsePrinterCalibration)
                return options;

            if (_calibrationCache.TryGetValue(printerAddress, out var profile))
            {
                if (profile.IsCalibrated)
                {
                    var compensatedDpi = profile.GetCompensatedDpi();
                    options.TargetDpi = (int)Math.Round(compensatedDpi.x);
                    
                    if (profile.HorizontalOffsetMm != 0)
                    {
                        _logger.LogDebug("Applied horizontal offset {Offset}mm for {Address}", 
                            profile.HorizontalOffsetMm, printerAddress);
                    }
                    
                    if (profile.BarcodeModuleOffset != 0)
                    {
                        _logger.LogDebug("Applied barcode module offset {Offset}px for {Address}", 
                            profile.BarcodeModuleOffset, printerAddress);
                    }
                }
            }
            return options;
        }

        /// <summary>
        /// 更新打印机 DPI 校准值
        /// </summary>
        public CalibrationResult UpdateDpiCalibration(string printerAddress, float measuredDpiX, float measuredDpiY)
        {
            var profile = GetOrCreateProfile(printerAddress);
            var result = new CalibrationResult
            {
                MeasuredDpiX = measuredDpiX,
                MeasuredDpiY = measuredDpiY
            };

            try
            {
                float nominalDpi = profile.NominalDpi;
                result.XErrorPercent = Math.Abs((measuredDpiX - nominalDpi) / nominalDpi) * 100;
                result.YErrorPercent = Math.Abs((measuredDpiY - nominalDpi) / nominalDpi) * 100;

                // 计算补偿系数
                result.XCompensation = measuredDpiX > 0 ? nominalDpi / measuredDpiX : 1.0f;
                result.YCompensation = measuredDpiY > 0 ? nominalDpi / measuredDpiY : 1.0f;

                profile.MeasuredDpiX = measuredDpiX;
                profile.MeasuredDpiY = measuredDpiY;
                profile.XCompensation = result.XCompensation;
                profile.YCompensation = result.YCompensation;
                profile.IsCalibrated = true;
                profile.LastCalibrationTime = DateTime.UtcNow;
                profile.CalibrationVersion++;

                if (SaveCalibration(profile))
                {
                    result.Success = true;
                    result.Message = $"DPI 校准完成。测量值: X={measuredDpiX:F1}, Y={measuredDpiY:F1}";
                    result.Timestamp = DateTime.UtcNow;
                    
                    _logger.LogInformation(
                        "Updated DPI calibration for {Address}: X={X}({XCompensation:P1}), Y={Y}({YCompensation:P1})",
                        printerAddress, measuredDpiX, result.XCompensation, measuredDpiY, result.YCompensation);
                }
                else
                {
                    result.Success = false;
                    result.Message = "保存校准配置失败";
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"校准失败: {ex.Message}";
                result.ErrorDetails = ex.ToString();
                _logger.LogError(ex, "Failed to update DPI calibration for {Address}", printerAddress);
            }

            return result;
        }

        /// <summary>
        /// 更新偏移校准
        /// </summary>
        public bool UpdateOffsetCalibration(string printerAddress, float horizontalOffsetMm, float verticalOffsetMm)
        {
            var profile = GetOrCreateProfile(printerAddress);
            
            profile.HorizontalOffsetMm = horizontalOffsetMm;
            profile.VerticalOffsetMm = verticalOffsetMm;
            profile.LastCalibrationTime = DateTime.UtcNow;
            profile.CalibrationVersion++;

            var success = SaveCalibration(profile);
            
            if (success)
            {
                _logger.LogInformation(
                    "Updated offset calibration for {Address}: H={H}mm, V={V}mm",
                    printerAddress, horizontalOffsetMm, verticalOffsetMm);
            }

            return success;
        }

        /// <summary>
        /// 更新条码模块宽度微调
        /// </summary>
        public bool UpdateBarcodeModuleOffset(string printerAddress, int moduleOffset)
        {
            var profile = GetOrCreateProfile(printerAddress);
            
            profile.BarcodeModuleOffset = moduleOffset;
            profile.LastCalibrationTime = DateTime.UtcNow;

            var success = SaveCalibration(profile);
            
            if (success)
            {
                _logger.LogInformation(
                    "Updated barcode module offset for {Address}: {Offset}px",
                    printerAddress, moduleOffset);
            }

            return success;
        }

        /// <summary>
        /// 重置打印机校准
        /// </summary>
        public bool ResetCalibration(string printerAddress)
        {
            var profile = GetOrCreateProfile(printerAddress);
            
            profile.MeasuredDpiX = profile.NominalDpi;
            profile.MeasuredDpiY = profile.NominalDpi;
            profile.XCompensation = 1.0f;
            profile.YCompensation = 1.0f;
            profile.PaperFeedCompensation = 1.0f;
            profile.BarcodeModuleOffset = 0;
            profile.HorizontalOffsetMm = 0;
            profile.VerticalOffsetMm = 0;
            profile.IsCalibrated = false;
            profile.LastCalibrationTime = null;
            profile.CalibrationVersion++;
            profile.Notes = $"Reset at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC";

            var success = SaveCalibration(profile);
            
            if (success)
            {
                _logger.LogInformation("Reset calibration for {Address}", printerAddress);
            }

            return success;
        }

        /// <summary>
        /// 生成校准图案的布局模型
        /// </summary>
        public AtomLayoutModel GenerateCalibrationPattern(string printerAddress, CalibrationPatternConfig? config = null)
        {
            config ??= CalibrationPatternConfig.Default;
            var profile = GetOrCreateProfile(printerAddress);
            
            var layout = new AtomLayoutModel
            {
                Width = config.WidthMm,
                Height = config.HeightMm,
                Unit = "mm",
                Elements = new System.Collections.Generic.List<LayoutElement>()
            };

            // 1. 添加标题
            layout.Elements.Add(new LayoutElement
            {
                Type = "text",
                X = 2,
                Y = 2,
                Content = $"校准图案 DPI={profile.NominalDpi} {DateTime.Now:HH:mm:ss}",
                FontSize = 12
            });

            // 2. 添加水平标尺
            for (float x = 0; x <= config.WidthMm; x += config.RulerIntervalMm)
            {
                float tickHeight = x % (config.RulerIntervalMm * 2) == 0 ? 3 : 1.5f;
                layout.Elements.Add(new LayoutElement
                {
                    Type = "rect",
                    X = x,
                    Y = 0,
                    Width = 0.1f,
                    Height = tickHeight
                });
            }

            // 3. 添加垂直标尺
            for (float y = 0; y <= config.HeightMm; y += config.RulerIntervalMm)
            {
                float tickWidth = y % (config.RulerIntervalMm * 2) == 0 ? 3 : 1.5f;
                layout.Elements.Add(new LayoutElement
                {
                    Type = "rect",
                    X = 0,
                    Y = y,
                    Width = tickWidth,
                    Height = 0.1f
                });
            }

            // 4. 添加条码测试区域
            layout.Elements.Add(new LayoutElement
            {
                Type = "text",
                X = 2,
                Y = config.HeightMm - 8,
                Content = "条码测试区域 (Code 128)",
                FontSize = 10
            });

            layout.Elements.Add(new LayoutElement
            {
                Type = "barcode",
                X = 2,
                Y = config.HeightMm - 7,
                Width = config.BarcodeAreaWidthMm,
                Height = config.BarcodeAreaHeightMm,
                Content = "DPI-TEST-12345"
            });

            // 5. 添加 DataMatrix 测试区域
            layout.Elements.Add(new LayoutElement
            {
                Type = "datamatrix",
                X = config.WidthMm - 12,
                Y = config.HeightMm - 7,
                Width = 8,
                Height = 8,
                Content = "DM-TEST"
            });

            // 6. 添加角标（如果启用）
            if (config.IncludeCornerMarks)
            {
                float cornerSize = 2f;
                // 左上角
                layout.Elements.Add(new LayoutElement
                {
                    Type = "rect",
                    X = 0,
                    Y = 0,
                    Width = cornerSize,
                    Height = cornerSize,
                    LineWeight = 0.5f
                });
                // 右上角
                layout.Elements.Add(new LayoutElement
                {
                    Type = "rect",
                    X = config.WidthMm - cornerSize,
                    Y = 0,
                    Width = cornerSize,
                    Height = cornerSize,
                    LineWeight = 0.5f
                });
                // 左下角
                layout.Elements.Add(new LayoutElement
                {
                    Type = "rect",
                    X = 0,
                    Y = config.HeightMm - cornerSize,
                    Width = cornerSize,
                    Height = cornerSize,
                    LineWeight = 0.5f
                });
                // 右下角
                layout.Elements.Add(new LayoutElement
                {
                    Type = "rect",
                    X = config.WidthMm - cornerSize,
                    Y = config.HeightMm - cornerSize,
                    Width = cornerSize,
                    Height = cornerSize,
                    LineWeight = 0.5f
                });
            }

            // 7. 添加尺寸信息
            layout.Elements.Add(new LayoutElement
            {
                Type = "text",
                X = config.WidthMm - 25,
                Y = config.HeightMm - 2,
                Content = $"理论: {config.WidthMm}x{config.HeightMm}mm",
                FontSize = 8
            });

            return layout;
        }

        /// <summary>
        /// 获取所有已校准的打印机列表
        /// </summary>
        public System.Collections.Generic.List<PrinterCalibrationProfile> GetAllCalibratedPrinters()
        {
            var calibrated = new System.Collections.Generic.List<PrinterCalibrationProfile>();
            foreach (var profile in _calibrationCache.Values)
            {
                if (profile.IsCalibrated)
                {
                    calibrated.Add(profile);
                }
            }
            return calibrated;
        }

        /// <summary>
        /// 验证 DPI 是否为标准值
        /// </summary>
        public static bool IsStandardDpi(int dpi)
        {
            foreach (var standardDpi in _standardDpiValues)
            {
                if (int.TryParse(standardDpi, out int value) && value == dpi)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 获取标准 DPI 列表
        /// </summary>
        public static int[] GetStandardDpiValues() => Array.ConvertAll(_standardDpiValues, int.Parse);

        /// <summary>
        /// 清理过期的校准配置（可选：删除 N 天未使用的配置）
        /// </summary>
        public int CleanupStaleCalibrations(int daysOld = 90)
        {
            var cutoff = DateTime.UtcNow.AddDays(-daysOld);
            int removed = 0;

            foreach (var kvp in _calibrationCache.ToArray())
            {
                if (kvp.Value.LastCalibrationTime.HasValue && 
                    kvp.Value.LastCalibrationTime.Value < cutoff)
                {
                    if (_calibrationCache.TryRemove(kvp.Key, out _))
                    {
                        var filePath = Path.Combine(_calibrationStoragePath, $"{kvp.Key}.json");
                        if (File.Exists(filePath))
                        {
                            File.Delete(filePath);
                        }
                        removed++;
                    }
                }
            }

            if (removed > 0)
            {
                _logger.LogInformation("Cleaned up {Count} stale calibration profiles", removed);
            }

            return removed;
        }
    }
}
