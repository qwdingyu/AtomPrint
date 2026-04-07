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
using SkiaSharp;
using Microsoft.Extensions.Caching.Memory;
using ZL.Print.Contracts;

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

                using var skBitmap = _renderService.RenderToBitmap(layout, targetDpi: layout.Dpi);
                using var image = SKImage.FromBitmap(skBitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                
                byte[] pngBytes = data.ToArray();
                _cache.Set(cacheKey, pngBytes, TimeSpan.FromMinutes(10)); // 布局通常在编辑中，缓存时间不需要太长

                return File(pngBytes, "image/png");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Layout preview failed");
                return StatusCode(500, ApiResult<object>.Fail("Layout preview failed."));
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

                // 1. Render Layout to SKBitmap (Cross-platform SkiaSharp)
                using var skBitmap = _renderService.RenderToBitmap(request.Layout, targetDpi: targetDpi, variables: request.Variables);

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
            catch (Exception ex)
            {
                _logger.LogError(ex, "Layout printing failed");
                return StatusCode(500, ApiResult<object>.Fail("Layout print failed."));
            }
        }
    }
}
