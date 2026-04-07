using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;
using ZL.Print.WebAgent.Services;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Attributes;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Operator", "Admin")]
    public class AnalysisController : ControllerBase
    {
        private readonly LogAnalysisService _analysis;

        public AnalysisController(LogAnalysisService analysis)
        {
            _analysis = analysis;
        }

        [HttpGet("daily")]
        public async Task<IActionResult> GetDaily([FromQuery] int days = 7)
        {
            var data = await _analysis.GetDailyStatisticsAsync(days);
            return Ok(ApiResult<object>.Ok(data));
        }

        [HttpGet("errors")]
        public async Task<IActionResult> GetErrors()
        {
            var data = await _analysis.GetErrorAnalysisAsync();
            return Ok(ApiResult<object>.Ok(data));
        }

        [HttpGet("performance")]
        public async Task<IActionResult> GetPerformance()
        {
            var data = await _analysis.GetPerformanceMetricsAsync();
            return Ok(ApiResult<object>.Ok(data));
        }
    }
}
