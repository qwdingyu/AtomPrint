using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Attributes;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/iotrigger")] // 显式路由，防止 [controller] 匹配失败
    [AuthorizeRole("Admin")]
    public class IoTriggerController : ControllerBase
    {
        private readonly PrintDbContext _db;

        public IoTriggerController(PrintDbContext db)
        {
            _db = db;
        }

        [HttpGet]
        public async Task<IActionResult> GetConfigs()
        {
            var list = await _db.IoTriggerConfigs.ToListAsync();
            return Ok(new { success = true, data = list });
        }

        [HttpPost]
        public async Task<IActionResult> SaveConfig([FromBody] IoTriggerConfig config)
        {
            if (config == null) return BadRequest();

            // 查找是否已存在 (如果前端传了 ID)
            IoTriggerConfig? existing = null;
            if (!string.IsNullOrEmpty(config.Id))
            {
                existing = await _db.IoTriggerConfigs.FindAsync(config.Id);
            }

            if (existing == null)
            {
                // 新增模式：确保 ID 唯一且不为空
                if (string.IsNullOrEmpty(config.Id)) config.Id = Guid.NewGuid().ToString();
                _db.IoTriggerConfigs.Add(config);
            }
            else
            {
                // 更新模式
                existing.Name = config.Name;
                existing.IsEnabled = config.IsEnabled;
                existing.RemoteIp = config.RemoteIp;
                existing.RemotePort = config.RemotePort;
                existing.SlaveId = config.SlaveId;
                existing.IoType = config.IoType;
                existing.Address = config.Address;
                existing.TriggerValue = config.TriggerValue;
                existing.TemplateName = config.TemplateName;
                existing.TargetPrinterId = config.TargetPrinterId;
            }

            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(string id)
        {
            var item = await _db.IoTriggerConfigs.FindAsync(id);
            if (item != null)
            {
                _db.IoTriggerConfigs.Remove(item);
                await _db.SaveChangesAsync();
            }
            return Ok(new { success = true });
        }
    }
}
