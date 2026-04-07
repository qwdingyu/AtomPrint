using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Attributes;
using ZL.Print.WebAgent.Services;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Operator", "Admin")]
    public class ConfigController : ControllerBase
    {
        private readonly PrintDbContext _db;
        private readonly DiagnosticOrchestrator _diagnostics;
        private readonly ILogger<ConfigController> _logger;

        public ConfigController(
            PrintDbContext db,
            DiagnosticOrchestrator diagnostics,
            ILogger<ConfigController> logger)
        {
            _db = db;
            _diagnostics = diagnostics;
            _logger = logger;
        }

        [HttpGet("printers")]
        public async Task<IActionResult> GetSavedPrinters()
        {
            var data = await _db.PrinterConfigs.OrderByDescending(p => p.CreatedAt).ToListAsync();
            return Ok(ApiResult<List<PrinterConfig>>.Ok(data));
        }

        [AuthorizeRole("Admin")]
        [HttpPost("printers")]
        public async Task<IActionResult> SavePrinter([FromBody] PrinterConfig config)
        {
            if (string.IsNullOrEmpty(config.Name) || string.IsNullOrEmpty(config.Address))
                return BadRequest(ApiResult<object>.Fail("名称和地址是必填项。"));

            var existing = await _db.PrinterConfigs.FirstOrDefaultAsync(p => p.Name == config.Name);
            if (existing != null)
            {
                existing.Address = config.Address;
                existing.Type = config.Type;
                existing.Protocol = config.Protocol;
                existing.GroupName = config.GroupName;
                existing.Priority = config.Priority;
                _db.PrinterConfigs.Update(existing);
            }
            else
            {
                _db.PrinterConfigs.Add(config);
            }

            await _db.SaveChangesAsync();
            return Ok(ApiResult<object>.Ok(new { Message = "配置已保存。" }));
        }

        [AuthorizeRole("Admin")]
        [HttpDelete("printers/{id}")]
        public async Task<IActionResult> DeletePrinter(string id)
        {
            var item = await _db.PrinterConfigs.FindAsync(id);
            if (item != null)
            {
                _db.PrinterConfigs.Remove(item);
                await _db.SaveChangesAsync();
            }
            return Ok(ApiResult<object>.Ok(null!));
        }

        [HttpGet("webhooks")]
        public async Task<IActionResult> GetWebhooks()
        {
            var data = await _db.PrintWebhooks.ToListAsync();
            return Ok(ApiResult<List<PrintWebhook>>.Ok(data));
        }

        [AuthorizeRole("Admin")]
        [HttpPost("webhooks")]
        public async Task<IActionResult> SaveWebhook([FromBody] PrintWebhook hook)
        {
            var existing = await _db.PrintWebhooks.FindAsync(hook.Id);
            if (existing != null)
            {
                existing.Url = hook.Url;
                existing.EventType = hook.EventType;
                existing.IsEnabled = hook.IsEnabled;
                _db.PrintWebhooks.Update(existing);
            }
            else
            {
                _db.PrintWebhooks.Add(hook);
            }
            await _db.SaveChangesAsync();
            return Ok(ApiResult<object>.Ok(null!));
        }

        [AuthorizeRole("Admin")]
        [HttpDelete("webhooks/{id}")]
        public async Task<IActionResult> DeleteWebhook(string id)
        {
            var hook = await _db.PrintWebhooks.FindAsync(id);
            if(hook != null)
            {
                _db.PrintWebhooks.Remove(hook);
                await _db.SaveChangesAsync();
            }
            return Ok(ApiResult<object>.Ok(null!));
        }

        // --- System Parameters ---

        [HttpGet("system-params")]
        public async Task<IActionResult> GetSystemParams()
        {
            var data = await _db.SystemParameters.OrderBy(p => p.Category).ThenBy(p => p.Key).ToListAsync();
            return Ok(ApiResult<List<SystemParameter>>.Ok(data));
        }

        [AuthorizeRole("Admin")]
        [HttpPost("system-params")]
        public async Task<IActionResult> SaveSystemParam([FromBody] SystemParameter param)
        {
            if (string.IsNullOrEmpty(param.Key))
                return BadRequest(ApiResult<object>.Fail("参数名 (Key) 不能为空"));

            var existing = await _db.SystemParameters.FindAsync(param.Key);
            if (existing != null)
            {
                existing.Value = param.Value;
                existing.Description = param.Description;
                existing.Category = param.Category;
                existing.UpdatedAt = DateTime.UtcNow;
                _db.SystemParameters.Update(existing);
            }
            else
            {
                param.UpdatedAt = DateTime.UtcNow;
                _db.SystemParameters.Add(param);
            }
            await _db.SaveChangesAsync();
            await SyncDiagnosticsIfNeededAsync(param.Key);
            return Ok(ApiResult<object>.Ok(null!));
        }

        [AuthorizeRole("Admin")]
        [HttpDelete("system-params/{key}")]
        public async Task<IActionResult> DeleteSystemParam(string key)
        {
            // 需要 URL Decoding，因为 key 可能包含点号
            var decodedKey = System.Web.HttpUtility.UrlDecode(key); 
            var item = await _db.SystemParameters.FindAsync(decodedKey);
            
            // Fallback: Check raw key just in case
            if (item == null) item = await _db.SystemParameters.FindAsync(key);

            if (item != null)
            {
                var deletedKey = item.Key;
                _db.SystemParameters.Remove(item);
                await _db.SaveChangesAsync();
                await SyncDiagnosticsIfNeededAsync(deletedKey);
            }
            return Ok(ApiResult<object>.Ok(null!));
        }

        private async Task SyncDiagnosticsIfNeededAsync(string key)
        {
            if (!IsDiagnosticKey(key))
            {
                return;
            }

            try
            {
                await _diagnostics.SyncSettingsAsync(_db);
            }
            catch (Exception ex)
            {
                // 配置保存成功不应因热同步失败而回滚；失败通过日志暴露。
                _logger.LogWarning(ex, "Diagnostic settings hot-sync failed after key update: {Key}", key);
            }
        }

        private static bool IsDiagnosticKey(string key)
        {
            return !string.IsNullOrWhiteSpace(key)
                && key.StartsWith("Diagnostic.", StringComparison.OrdinalIgnoreCase);
        }
    }
}
