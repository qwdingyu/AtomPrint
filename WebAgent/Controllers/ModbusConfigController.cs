using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Attributes;
using ZL.Print.WebAgent.Data;
using ZL.Print.Contracts;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Admin")]
    public class ModbusConfigController : ControllerBase
    {
        private readonly PrintDbContext _db;

        public ModbusConfigController(PrintDbContext db)
        {
            _db = db;
        }

        [HttpGet("mappings")]
        public async Task<IActionResult> GetMappings()
        {
            var list = await _db.ModbusPointMappings.OrderBy(m => m.RegisterAddress).ToListAsync();
            return Ok(list);
        }

        [HttpPost("mappings")]
        public async Task<IActionResult> UpdateMapping([FromBody] ModbusPointMapping mapping)
        {
            // 1. 边界与保留区校验
            int start = mapping.RegisterAddress;
            int end = start + mapping.Length - 1;

            if (start < ModbusConstants.DataStart || end > ModbusConstants.MaxRegister)
            {
                return BadRequest(new { success = false, message = $"寄存器范围超出合法区间 ({ModbusConstants.DataStart}-{ModbusConstants.MaxRegister})" });
            }

            // 禁止占用保留位 (动态检测关键位是否被覆盖)
            int[] sysRegs = { ModbusConstants.ControlTrigger, ModbusConstants.ControlStatus, ModbusConstants.ControlTemplate };
            foreach(var sys in sysRegs)
            {
                if (start <= sys && end >= sys)
                {
                    return BadRequest(new { success = false, message = $"地址冲突：{sys} 为系统保留控制位，不可映射变量" });
                }
            }

            // 2. 冲突检测 (Overlap Detection)
            var allMappings = await _db.ModbusPointMappings.ToListAsync();
            foreach (var m in allMappings)
            {
                // 跳过正在更新的同一主键实体
                if (m.TemplateName == mapping.TemplateName && m.VariableName == mapping.VariableName)
                    continue;

                int mStart = m.RegisterAddress;
                int mEnd = mStart + m.Length - 1;

                // 判断区间重叠: (start1 <= end2) && (end1 >= start2)
                if (start <= mEnd && end >= mStart)
                {
                    return BadRequest(new { success = false, message = $"地址范围 [{start}-{end}] 与现有映射 [{m.VariableName}] 的范围 [{mStart}-{mEnd}] 发生重叠冲突" });
                }
            }

            var existing = await _db.ModbusPointMappings.FindAsync(mapping.TemplateName, mapping.VariableName);
            if (existing != null)
            {
                existing.RegisterAddress = mapping.RegisterAddress;
                existing.Length = mapping.Length;
                existing.IsEnabled = mapping.IsEnabled;
                existing.DataType = mapping.DataType;
            }
            else
            {
                _db.ModbusPointMappings.Add(mapping);
            }
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        [HttpDelete("mappings/{templateName}/{variableName}")]
        public async Task<IActionResult> DeleteMapping(string templateName, string variableName)
        {
            var item = await _db.ModbusPointMappings.FindAsync(templateName, variableName);
            if (item != null)
            {
                _db.ModbusPointMappings.Remove(item);
                await _db.SaveChangesAsync();
            }
            return Ok();
        }
    }
}
