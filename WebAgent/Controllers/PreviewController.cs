using Microsoft.AspNetCore.Mvc;
using ZL.Print.WebAgent.Services;
using System.Collections.Generic;
using System.Threading.Tasks;
using ZL.Print.WebAgent.Attributes;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Operator", "Admin")]
    public class PreviewController : ControllerBase
    {
        private readonly LabelPreviewService _previewService;
        private readonly SmartPrintService _smartPrint;

        public PreviewController(LabelPreviewService previewService, SmartPrintService smartPrint)
        {
            _previewService = previewService;
            _smartPrint = smartPrint;
        }

        [HttpPost]
        public async Task<IActionResult> Preview([FromBody] PreviewRequest req)
        {
            if (string.IsNullOrEmpty(req.Zpl)) return BadRequest("ZPL content is required.");

            // 1. Perform Industrial Logic Simulation (SN, Shift, etc.)
            string mergedZpl = await _smartPrint.PreviewMergeAsync(req.Zpl, req.Variables ?? new Dictionary<string, string>());

            // 2. Render to Image
            string dpmm = req.Dpi >= 300 ? "12" : "8";
            byte[]? imageBytes = await _previewService.RenderZplAsync(mergedZpl, dpmm, req.Width.ToString(), req.Height.ToString());
            
            if (imageBytes == null) return StatusCode(502, "Failed to render preview.");

            return File(imageBytes, "image/png");
        }
    }

    public class PreviewRequest
    {
        public string Zpl { get; set; } = string.Empty;
        public Dictionary<string, string>? Variables { get; set; } = new();
        public int Width { get; set; } = 4;
        public int Height { get; set; } = 6;
        public int Dpi { get; set; } = 203;
    }
}
