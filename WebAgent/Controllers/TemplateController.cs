using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Services;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Attributes;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Operator", "Admin")]
    public class TemplateController : ControllerBase
    {
        private readonly PrintDbContext _db;
        private readonly SmartPrintService _smartPrint;
        private readonly ILogger<TemplateController> _logger;

        public TemplateController(PrintDbContext db, SmartPrintService smartPrint, ILogger<TemplateController> logger)
        {
            _db = db;
            _smartPrint = smartPrint;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> List() 
        {
            var data = await _db.LabelTemplates.ToListAsync();
            return Ok(ApiResult<List<LabelTemplate>>.Ok(data));
        }

        [AuthorizeRole("Admin")]
        [HttpPost]
        public async Task<IActionResult> Save([FromBody] LabelTemplate template)
        {
            var existing = await _db.LabelTemplates.FirstOrDefaultAsync(t => t.Name == template.Name);
            if (existing != null)
            {
                existing.Content = template.Content;
                existing.Description = template.Description;
                existing.DefaultPrinterId = template.DefaultPrinterId;
                existing.Protocol = template.Protocol;
                _db.LabelTemplates.Update(existing);
            }
            else
            {
                _db.LabelTemplates.Add(template);
            }
            await _db.SaveChangesAsync();
            return Ok(ApiResult<object>.Ok(null!));
        }

        [AuthorizeRole("Admin")]
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(string id)
        {
            var item = await _db.LabelTemplates.FindAsync(id);
            if (item != null)
            {
                _db.LabelTemplates.Remove(item);
                await _db.SaveChangesAsync();
            }
            return Ok(ApiResult<object>.Ok(null!));
        }

        /// <summary>
        /// 提供给业务系统的“语义化”接口
        /// </summary>
        [AuthorizeRole("Admin", "Operator")]
        [HttpPost("print")]
        public async Task<IActionResult> SmartPrint([FromBody] SmartPrintRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.TemplateName))
            {
                return BadRequest(new ApiResult<object>
                {
                    Success = false,
                    Message = "TemplateName is required.",
                    ErrorCode = "TEMPLATE_NAME_REQUIRED",
                    Data = new
                    {
                        request.TemplateName,
                        request.PrinterId
                    }
                });
            }

            try
            {
                var result = await _smartPrint.SmartPrintAsync(request.TemplateName, request.Data, request.PrinterId);
                return Ok(ApiResult<SmartPrintResult>.Ok(result));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Smart print rejected for template {TemplateName}", request.TemplateName);
                return BadRequest(new ApiResult<object>
                {
                    Success = false,
                    Message = ex.Message,
                    ErrorCode = "SMART_PRINT_INVALID_ARGUMENT",
                    Data = new
                    {
                        request.TemplateName,
                        request.PrinterId
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Smart print failed for template {TemplateName}", request.TemplateName);
                var errorCode = ex.Message.Contains("未找到", StringComparison.OrdinalIgnoreCase)
                    ? "SMART_PRINT_TEMPLATE_NOT_FOUND"
                    : ex.Message.Contains("无可用打印机", StringComparison.OrdinalIgnoreCase)
                        ? "SMART_PRINT_PRINTER_UNAVAILABLE"
                        : ex.Message.Contains("集群投递耗尽", StringComparison.OrdinalIgnoreCase)
                            ? "SMART_PRINT_DELIVERY_EXHAUSTED"
                            : "SMART_PRINT_FAILED";

                return BadRequest(new ApiResult<object>
                {
                    Success = false,
                    Message = ex.Message,
                    ErrorCode = errorCode,
                    Data = new
                    {
                        request.TemplateName,
                        request.PrinterId
                    }
                });
            }
        }
    }

    public class SmartPrintRequest
    {
        public string TemplateName { get; set; } = string.Empty;
        public string? PrinterId { get; set; } // Optional, names or ID
        public Dictionary<string, string> Data { get; set; } = new();
    }
}
