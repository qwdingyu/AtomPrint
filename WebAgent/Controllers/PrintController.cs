using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ZL.Print.Contracts;
using ZL.Print.Services;
using ZL.Print.WebAgent.Attributes;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services;
using Microsoft.Extensions.Options;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PrintController : ControllerBase
    {
        private readonly ILogger<PrintController> _logger;
        private readonly LabelPreviewService _preview;
        private readonly PrinterManager _printerManager;
        private readonly JobLogService _jobLog;
        private readonly PrintDbContext _db;
        private readonly PrintExecutionService _executionService;
        private readonly PrintDispatchService _dispatchService;
        private readonly PrintDispatchOptions _dispatchOptions;

        public PrintController(
            ILogger<PrintController> logger,
            LabelPreviewService preview,
            PrinterManager printerManager,
            JobLogService jobLog,
            PrintDbContext db,
            PrintExecutionService executionService,
            PrintDispatchService dispatchService,
            IOptions<PrintDispatchOptions> dispatchOptions)
        {
            _logger = logger;
            _preview = preview;
            _printerManager = printerManager;
            _jobLog = jobLog;
            _db = db;
            _executionService = executionService;
            _dispatchService = dispatchService;
            _dispatchOptions = dispatchOptions.Value ?? new PrintDispatchOptions();
        }

        [AuthorizeApiKey]
        [HttpPost("text")]
        public async Task<IActionResult> PrintText([FromBody] PrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
            {
                return BadRequest(ApiResult<object>.Fail(validationError));
            }

            if (string.IsNullOrWhiteSpace(request.Content))
            {
                return BadRequest(ApiResult<object>.Fail("Content is required."));
            }

            request.TaskId = EnsureTaskId(request.TaskId);
            _logger.LogInformation("Receiving raw text print request for {Address}", request.Address);
            if (ShouldQueueDispatch(request.DispatchMode))
            {
                return await EnqueueAsync(PrintJobType.Text, request, request);
            }

            string logId = await _jobLog.CreateLogAsync("text", request.Address, "RAW_TEXT", request.Content, logId: request.TaskId);

            try
            {
                await _executionService.ExecuteTextAsync(request, request.TaskId);

                await _jobLog.UpdateStatusAsync(logId, "Success", "Sent to Printer");
                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Text print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (InvalidOperationException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Text print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (Exception ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogError(ex, "Raw text print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("Print failed."));
            }
        }

        [AuthorizeApiKey]
        [HttpPost("pdf")]
        public async Task<IActionResult> PrintPdf([FromBody] PdfPrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
            {
                return BadRequest(ApiResult<object>.Fail(validationError));
            }

            if (string.IsNullOrWhiteSpace(request.Base64Pdf))
            {
                return BadRequest(ApiResult<object>.Fail("Base64Pdf is required."));
            }

            request.TaskId = EnsureTaskId(request.TaskId);
            _logger.LogInformation("Receiving PDF print request for {Address}", request.Address);
            if (!TryValidateBase64(request.Base64Pdf))
            {
                return BadRequest(ApiResult<object>.Fail("Base64Pdf is invalid."));
            }

            if (ShouldQueueDispatch(request.DispatchMode))
            {
                return await EnqueueAsync(PrintJobType.Pdf, request, request);
            }

            try
            {
                await _executionService.ExecutePdfAsync(request, request.TaskId);

                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "PDF print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "PDF print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PDF print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("PDF print failed."));
            }
        }

        [AuthorizeApiKey]
        [HttpPost("template")]
        public async Task<IActionResult> PrintTemplate([FromBody] TemplatePrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
            {
                return BadRequest(ApiResult<object>.Fail(validationError));
            }

            if (string.IsNullOrWhiteSpace(request.TemplateContent))
            {
                return BadRequest(ApiResult<object>.Fail("TemplateContent is required."));
            }

            request.TaskId = EnsureTaskId(request.TaskId);
            if (ShouldQueueDispatch(request.DispatchMode))
            {
                return await EnqueueAsync(PrintJobType.Template, request, request);
            }

            try
            {
                await _executionService.ExecuteTemplateAsync(request, request.TaskId);

                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Template print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Template print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Template print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("Template print failed."));
            }
        }

        [AuthorizeApiKey]
        [HttpPost("image")]
        public async Task<IActionResult> PrintImage([FromBody] ImagePrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
            {
                return BadRequest(ApiResult<object>.Fail(validationError));
            }

            if (string.IsNullOrWhiteSpace(request.Base64Image))
            {
                return BadRequest(ApiResult<object>.Fail("Base64Image is required."));
            }

            request.TaskId = EnsureTaskId(request.TaskId);
            if (!TryValidateBase64(request.Base64Image))
            {
                return BadRequest(ApiResult<object>.Fail("Base64Image is invalid."));
            }

            if (ShouldQueueDispatch(request.DispatchMode))
            {
                return await EnqueueAsync(PrintJobType.Image, request, request);
            }

            try
            {
                await _executionService.ExecuteImageAsync(request, request.TaskId);

                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Image print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Image print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Image print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("Image print failed."));
            }
        }

        private static bool TryValidateBaseRequest(BasePrintRequest request, out string error)
        {
            error = string.Empty;
            if (request == null)
            {
                error = "Request body is required.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(request.Address))
            {
                error = "Address is required.";
                return false;
            }

                return true;
        }

        [AuthorizeApiKey]
        [HttpGet("jobs/{taskId}")]
        public async Task<IActionResult> GetDispatchJob(string taskId)
        {
            if (string.IsNullOrWhiteSpace(taskId))
            {
                return BadRequest(ApiResult<object>.Fail("TaskId is required."));
            }

            var queued = await _dispatchService.GetByTaskIdAsync(taskId);
            if (queued != null)
            {
                return Ok(ApiResult<PrintDispatchEnqueueResult>.Ok(queued));
            }

            var log = await _db.PrintJobLogs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == taskId.Trim());
            if (log == null)
            {
                return NotFound(ApiResult<object>.Fail("TaskId not found."));
            }

            return Ok(ApiResult<object>.Ok(new
            {
                TaskId = log.Id,
                Status = log.Status,
                log.Message,
                Mode = "inline",
                StartedAtUtc = log.StartTime,
                EndedAtUtc = log.EndTime
            }));
        }

        [AuthorizeApiKey]
        [HttpGet("status/{taskId}")]
        public Task<IActionResult> GetStatusByTaskId(string taskId)
        {
            // 兼容 SDK 的 /api/print/status/{taskId} 约定，复用统一任务查询实现。
            return GetDispatchJob(taskId);
        }

        [AuthorizeApiKey]
        [HttpGet("status")]
        public async Task<IActionResult> GetStatus([FromQuery] string? type, [FromQuery] string address, [FromQuery] string? protocolType)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return BadRequest(ApiResult<object>.Fail("Address is required."));
            }

            try 
            {
                var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type;
                var normalizedProtocol = string.IsNullOrWhiteSpace(protocolType) ? "ZPL" : protocolType;
                PrinterStatus status = await _printerManager.QueryStatusAsync(address, normalizedType, normalizedProtocol);
                return Ok(ApiResult<object>.Ok(new { Status = status.ToString(), Details = (int)status }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Status query failed for {Address}", address);
                return StatusCode(500, ApiResult<object>.Fail("Status query failed."));
            }
        }
        private async Task<IActionResult> EnqueueAsync(string jobType, BasePrintRequest request, object payload)
        {
            var queued = await _dispatchService.EnqueueAsync(
                jobType: jobType,
                address: request.Address,
                type: request.Type,
                protocol: request.Protocol,
                payloadJson: _executionService.SerializePayload(payload),
                taskId: request.TaskId,
                priority: request.Priority,
                partitionKey: request.PartitionKey,
                source: "PrintController");

            return Ok(ApiResult<object>.Ok(new
            {
                Status = queued.Status,
                queued.TaskId,
                queued.JobId,
                queued.Priority,
                queued.PartitionKey,
                queued.IsDuplicate,
                queued.AttemptCount,
                queued.MaxAttempts,
                queued.NextAttemptAtUtc
            }));
        }

        private bool ShouldQueueDispatch(string dispatchModeFromRequest)
        {
            if (!string.IsNullOrWhiteSpace(dispatchModeFromRequest))
            {
                return string.Equals(dispatchModeFromRequest.Trim(), "queued", StringComparison.OrdinalIgnoreCase);
            }

            return string.Equals(_dispatchOptions.DispatchMode, "queued", StringComparison.OrdinalIgnoreCase);
        }

        private static string EnsureTaskId(string taskId)
        {
            if (!string.IsNullOrWhiteSpace(taskId))
            {
                return taskId.Trim();
            }

            return Guid.NewGuid().ToString("N");
        }

        private static bool TryValidateBase64(string payload)
        {
            try
            {
                _ = Convert.FromBase64String(payload);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
