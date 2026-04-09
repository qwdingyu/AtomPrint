using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using ZL.Print.Services;
using ZL.Print.WebAgent.Attributes;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Models.Layout;
using ZL.Print.WebAgent.Services.Layout;
using ZL.Print.WebAgent.Services.Layout.Calibration;
using SkiaSharp;
using Microsoft.Extensions.Caching.Memory;
using ZL.Print.Contracts;
using System.Collections.Generic;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/layout")]
    [AuthorizeRole("Operator", "Admin")]
    public class LayoutController : ControllerBase
    {
        private readonly ILogger<LayoutController> _logger;
        private readonly LayoutRenderService _renderService;
        private readonly PrinterManager _printerManager;

        private readonly Microsoft.Extensions.Caching.Memory.IMemoryCache _cache;

        public LayoutController(
            ILogger<LayoutController> logger, 
            LayoutRenderService renderService,
            PrinterManager printerManager,
            Microsoft.Extensions.Caching.Memory.IMemoryCache cache)
        {
            _logger = logger;
            _renderService = renderService;
            _printerManager = printerManager;
            _cache = cache;
        }

        /// <summary>
        /// Prints a JSON Layout to the target printer (Hybrid/Image Mode)
        /// </summary>
        /// <summary>
        /// Renders a JSON Layout to a PNG image for preview
        /// </summary>
        [HttpPost("preview")]
        public IActionResult PreviewLayout([FromBody] AtomLayoutModel layout)
        {
            if (layout == null) return BadRequest(ApiResult<object>.Fail("Invalid Layout JSON"));
            
            try
            {
                // 优化：计算布局内容的哈希值作为缓存 Key
                string layoutJson = System.Text.Json.JsonSerializer.Serialize(new { layout, variables = "" }); // Placeholder for future enhancement if needed
                // Actually the preview API usually doesn't get variables in this specific endpoint, 
                // but let's ensure it's robust.
                string layoutHash = ComputeHash(layoutJson);
                string cacheKey = $"layout_preview_{layoutHash}";

                if (_cache.TryGetValue<byte[]>(cacheKey, out var cachedPng) && cachedPng != null)
                {
                    return File(cachedPng, "image/png");
                }

                var options = RenderOptions.ForDpi(layout.Dpi > 0 ? layout.Dpi : 203, RenderMode.PhysicalSizeFirst);
                options.FailOnReadabilityRisk = true;
                using var skBitmap = _renderService.RenderToBitmap(layout, targetDpi: options.TargetDpi, options: options);
                using var image = SKImage.FromBitmap(skBitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                
                byte[] pngBytes = data.ToArray();
                _cache.Set(cacheKey, pngBytes, TimeSpan.FromMinutes(10)); // 布局通常在编辑中，缓存时间不需要太长

                return File(pngBytes, "image/png");
            }
            catch (RenderReadabilityException ex)
            {
                _logger.LogWarning(ex, "Layout preview rejected by readability gate");
                return BadRequest(BuildReadabilityFailResult(ex));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Layout preview failed");
                return StatusCode(500, ApiResult<object>.Fail("Layout preview failed."));
            }
        }

        [HttpPost("validate")]
        public IActionResult ValidateLayout([FromBody] AtomLayoutModel layout)
        {
            if (layout == null)
            {
                return BadRequest(ApiResult<object>.Fail("Invalid Layout JSON"));
            }

            try
            {
                int targetDpi = layout.Dpi > 0 ? layout.Dpi : 203;
                var options = RenderOptions.ForDpi(targetDpi, RenderMode.PhysicalSizeFirst);
                options.FailOnReadabilityRisk = true;
                options.EnforceReadabilityGate = true;

                using var bitmap = _renderService.RenderToBitmap(layout, targetDpi: targetDpi, options: options);
                return Ok(ApiResult<object>.Ok(new
                {
                    Status = "Readable",
                    TargetDpi = targetDpi,
                    OutputWidthPx = bitmap.Width,
                    OutputHeightPx = bitmap.Height
                }));
            }
            catch (RenderReadabilityException ex)
            {
                _logger.LogWarning(ex, "Layout validate rejected by readability gate");
                return BadRequest(BuildReadabilityFailResult(ex));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Layout validate failed");
                return StatusCode(500, ApiResult<object>.Fail("Layout validate failed."));
            }
        }

        private string ComputeHash(string input)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(input));
                return Convert.ToBase64String(bytes);
            }
        }

        [AuthorizeApiKey]
        [HttpPost("print")]
        public async Task<IActionResult> PrintLayout([FromBody] LayoutPrintRequest request)
        {
            _logger.LogInformation("Receiving Layout Print Request for {Address}. Elements: {Count}", 
                request.Address, request.Layout?.Elements?.Count ?? 0);

            if (request.Layout == null)
            {
                return BadRequest(ApiResult<object>.Fail("Invalid Layout JSON"));
            }

            try
            {
                // Consistency Key: Use the DPI from the request (or printer config)
                int targetDpi = request.Dpi > 0 ? request.Dpi : 203;
                var options = RenderOptions.ForDpi(targetDpi, RenderMode.PhysicalSizeFirst);
                options.FailOnReadabilityRisk = true;

                // 1. Render Layout to SKBitmap (Cross-platform SkiaSharp)
                using var skBitmap = _renderService.RenderToBitmap(request.Layout, targetDpi: targetDpi, variables: request.Variables, options: options);

                // 2. Extract raw BGRA pixel data from SKBitmap (Pure Skia Path - No GDI+)
                // SKBitmap.Bytes gives us direct access to the pixel buffer
                byte[] bgraPixels = skBitmap.Bytes;
                int width = skBitmap.Width;
                int height = skBitmap.Height;

                // 3. Send to Printer using Data-Oriented API (Right Leg)
                var connectionType = string.IsNullOrWhiteSpace(request.Type) ? "tcp" : request.Type.Trim();
                await _printerManager.ExecuteAsync(request.Address, connectionType, request.Protocol, async (printer) => 
                {
                    // Call the new byte[] overload - completely cross-platform
                    // Designer output should be sharp. Disable dithering for solid black/white design.
                    byte[] imgCmd = printer.Protocol.GenerateImageCommand(bgraPixels, width, height, 0, 0, dithering: ZL.Print.Contracts.DitheringMode.None);

                    if (printer.Protocol is ZL.Print.Protocols.Zpl.ZplProtocol)
                    {
                        printer.Send("^XA");
                        printer.Send(imgCmd);
                        printer.Send("^XZ");
                    }
                    else
                    {
                        printer.Send(imgCmd);
                    }
                }, request.TaskId);

                return Ok(ApiResult<object>.Ok(new { Status = "Success", Details = "Rendered and Sent (Pure Skia)" }));
            }
            catch (RenderReadabilityException ex)
            {
                _logger.LogWarning(ex, "Layout print rejected by readability gate");
                return BadRequest(BuildReadabilityFailResult(ex));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Layout printing failed");
                return StatusCode(500, ApiResult<object>.Fail("Layout print failed."));
            }
        }

        private static ApiResult<object> BuildReadabilityFailResult(RenderReadabilityException ex)
        {
            var advice = ex.Advice;
            var recommendations = new List<string>();
            if (advice != null)
            {
                if (advice.SuggestedMinWidthMm.HasValue && advice.SuggestedMinHeightMm.HasValue)
                {
                    recommendations.Add($"Increase symbol area to at least {advice.SuggestedMinWidthMm.Value:F2}x{advice.SuggestedMinHeightMm.Value:F2} mm.");
                }
                else if (advice.SuggestedMinWidthMm.HasValue)
                {
                    recommendations.Add($"Increase symbol width to at least {advice.SuggestedMinWidthMm.Value:F2} mm.");
                }

                if (advice.TargetDpi <= 203)
                {
                    recommendations.Add("Raise target DPI to 300 or 600 for micro symbols.");
                }

                if (string.Equals(advice.SymbolCategory, "1D", StringComparison.OrdinalIgnoreCase))
                {
                    recommendations.Add("For compact areas, prefer QR/DataMatrix or shorten 1D content.");
                }
            }

            return new ApiResult<object>
            {
                Success = false,
                Message = ex.Message,
                ErrorCode = ex.ErrorCode,
                Data = new
                {
                    Advice = advice,
                    Recommendations = recommendations
                }
            };
        }
    }
}
