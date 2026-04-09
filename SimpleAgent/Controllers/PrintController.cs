using System;
using System.IO;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ZL.Print.Contracts;
using ZL.Print.Services;
using ZL.Print.WebAgent.Attributes;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services;
using Microsoft.EntityFrameworkCore;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PrintController : ControllerBase
    {
        private readonly ILogger<PrintController> _logger;
        private readonly PrinterManager _printerManager;
        private readonly JobLogService _jobLog;
        private readonly PrintDbContext _db;
        private readonly PrintExecutionService _executionService;
        private readonly bool _rejectDuplicateTaskId;

        public PrintController(
            ILogger<PrintController> logger,
            PrinterManager printerManager,
            JobLogService jobLog,
            PrintDbContext db,
            PrintExecutionService executionService,
            IConfiguration configuration)
        {
            _logger = logger;
            _printerManager = printerManager;
            _jobLog = jobLog;
            _db = db;
            _executionService = executionService;
            _rejectDuplicateTaskId = string.Equals(
                string.IsNullOrWhiteSpace(configuration["Print:DuplicateTaskIdPolicy"])
                    ? "Reject"
                    : configuration["Print:DuplicateTaskIdPolicy"],
                "Reject",
                StringComparison.OrdinalIgnoreCase);
        }

        [AuthorizeApiKey]
        [HttpPost("text")]
        public async Task<IActionResult> PrintText([FromBody] PrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
                return BadRequest(ApiResult<object>.Fail(validationError.Message, validationError.ErrorCode));

            if (string.IsNullOrWhiteSpace(request.Content))
                return BadRequest(ApiResult<object>.Fail("Content is required.", "CONTENT_REQUIRED"));

            request.TaskId = EnsureTaskId(request.TaskId);
            _logger.LogInformation("Receiving raw text print request for {Address}", request.Address);

            var logResult = await _jobLog.CreateLogEntryAsync("text", request.Address, "RAW_TEXT", request.Content, logId: request.TaskId);
            if (_rejectDuplicateTaskId && !logResult.Created)
            {
                return Conflict(ApiResult<object>.Fail("taskId already exists. Please regenerate a new taskId.", "TASK_ID_DUPLICATE"));
            }
            var logId = logResult.LogId;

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
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_ARGUMENT"));
            }
            catch (PrintRequestRejectedException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Text print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, ex.ErrorCode));
            }
            catch (InvalidOperationException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Text print request rejected by runtime guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_OPERATION"));
            }
            catch (Exception ex) when (IsPrinterConnectionFailure(ex))
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Raw text printer unreachable for {Address}", request.Address);
                return StatusCode(503, ApiResult<object>.Fail("Printer is unreachable.", "PRINTER_UNREACHABLE"));
            }
            catch (Exception ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogError(ex, "Raw text print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("Print failed.", "PRINT_EXECUTION_FAILED"));
            }
        }

        [AuthorizeApiKey]
        [HttpPost("pdf")]
        public async Task<IActionResult> PrintPdf([FromBody] PdfPrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
                return BadRequest(ApiResult<object>.Fail(validationError.Message, validationError.ErrorCode));

            if (string.IsNullOrWhiteSpace(request.Base64Pdf))
                return BadRequest(ApiResult<object>.Fail("Base64Pdf is required.", "PDF_REQUIRED"));

            request.TaskId = EnsureTaskId(request.TaskId);
            _logger.LogInformation("Receiving PDF print request for {Address}", request.Address);
            if (!TryValidateBase64(request.Base64Pdf))
                return BadRequest(ApiResult<object>.Fail("Base64Pdf is invalid.", "INVALID_BASE64_PDF"));

            var logResult = await _jobLog.CreateLogEntryAsync(
                "pdf",
                request.Address,
                "PDF",
                $"PDF_BASE64_LENGTH={request.Base64Pdf.Length}",
                logId: request.TaskId);
            if (_rejectDuplicateTaskId && !logResult.Created)
            {
                return Conflict(ApiResult<object>.Fail("taskId already exists. Please regenerate a new taskId.", "TASK_ID_DUPLICATE"));
            }
            var logId = logResult.LogId;

            try
            {
                await _executionService.ExecutePdfAsync(request, request.TaskId);
                await _jobLog.UpdateStatusAsync(logId, "Success", "Sent to Printer");
                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "PDF print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_ARGUMENT"));
            }
            catch (PrintRequestRejectedException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "PDF print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, ex.ErrorCode));
            }
            catch (InvalidOperationException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "PDF print request rejected by runtime guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_OPERATION"));
            }
            catch (Exception ex) when (IsPrinterConnectionFailure(ex))
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "PDF printer unreachable for {Address}", request.Address);
                return StatusCode(503, ApiResult<object>.Fail("Printer is unreachable.", "PRINTER_UNREACHABLE"));
            }
            catch (Exception ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogError(ex, "PDF print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("PDF print failed.", "PDF_PRINT_FAILED"));
            }
        }

        [AuthorizeApiKey]
        [HttpPost("template")]
        public async Task<IActionResult> PrintTemplate([FromBody] TemplatePrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
                return BadRequest(ApiResult<object>.Fail(validationError.Message, validationError.ErrorCode));

            if (string.IsNullOrWhiteSpace(request.TemplateContent))
                return BadRequest(ApiResult<object>.Fail("TemplateContent is required.", "TEMPLATE_REQUIRED"));

            request.TaskId = EnsureTaskId(request.TaskId);
            var logResult = await _jobLog.CreateLogEntryAsync(
                "template",
                request.Address,
                "TEMPLATE",
                request.TemplateContent,
                logId: request.TaskId);
            if (_rejectDuplicateTaskId && !logResult.Created)
            {
                return Conflict(ApiResult<object>.Fail("taskId already exists. Please regenerate a new taskId.", "TASK_ID_DUPLICATE"));
            }
            var logId = logResult.LogId;

            try
            {
                await _executionService.ExecuteTemplateAsync(request, request.TaskId);
                await _jobLog.UpdateStatusAsync(logId, "Success", "Sent to Printer");
                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Template print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_ARGUMENT"));
            }
            catch (PrintRequestRejectedException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Template print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, ex.ErrorCode));
            }
            catch (InvalidOperationException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Template print request rejected by runtime guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_OPERATION"));
            }
            catch (Exception ex) when (IsPrinterConnectionFailure(ex))
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Template printer unreachable for {Address}", request.Address);
                return StatusCode(503, ApiResult<object>.Fail("Printer is unreachable.", "PRINTER_UNREACHABLE"));
            }
            catch (Exception ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogError(ex, "Template print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("Template print failed.", "TEMPLATE_PRINT_FAILED"));
            }
        }

        [AuthorizeApiKey]
        [HttpPost("image")]
        public async Task<IActionResult> PrintImage([FromBody] ImagePrintRequest request)
        {
            if (!TryValidateBaseRequest(request, out var validationError))
                return BadRequest(ApiResult<object>.Fail(validationError.Message, validationError.ErrorCode));

            if (string.IsNullOrWhiteSpace(request.Base64Image))
                return BadRequest(ApiResult<object>.Fail("Base64Image is required.", "IMAGE_REQUIRED"));

            if (!TryValidateBase64(request.Base64Image))
                return BadRequest(ApiResult<object>.Fail("Base64Image is invalid.", "INVALID_BASE64_IMAGE"));

            request.TaskId = EnsureTaskId(request.TaskId);
            var logResult = await _jobLog.CreateLogEntryAsync(
                "image",
                request.Address,
                "IMAGE",
                $"IMAGE_BASE64_LENGTH={request.Base64Image.Length}",
                logId: request.TaskId);
            if (_rejectDuplicateTaskId && !logResult.Created)
            {
                return Conflict(ApiResult<object>.Fail("taskId already exists. Please regenerate a new taskId.", "TASK_ID_DUPLICATE"));
            }
            var logId = logResult.LogId;

            try
            {
                await _executionService.ExecuteImageAsync(request, request.TaskId);
                await _jobLog.UpdateStatusAsync(logId, "Success", "Sent to Printer");
                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (ArgumentException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Image print request rejected for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_ARGUMENT"));
            }
            catch (PrintRequestRejectedException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Image print request rejected by protocol guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, ex.ErrorCode));
            }
            catch (InvalidOperationException ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Image print request rejected by runtime guard for {Address}", request.Address);
                return BadRequest(ApiResult<object>.Fail(ex.Message, "INVALID_OPERATION"));
            }
            catch (Exception ex) when (IsPrinterConnectionFailure(ex))
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogWarning(ex, "Image printer unreachable for {Address}", request.Address);
                return StatusCode(503, ApiResult<object>.Fail("Printer is unreachable.", "PRINTER_UNREACHABLE"));
            }
            catch (Exception ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", ex.Message);
                _logger.LogError(ex, "Image print failed for {Address}", request.Address);
                return StatusCode(500, ApiResult<object>.Fail("Image print failed.", "IMAGE_PRINT_FAILED"));
            }
        }

        [AuthorizeApiKey]
        [HttpGet("status/{taskId}")]
        public async Task<IActionResult> GetStatus(string taskId)
        {
            if (string.IsNullOrWhiteSpace(taskId))
            {
                return BadRequest(ApiResult<object>.Fail("taskId is required", "TASK_ID_REQUIRED"));
            }

            var log = await _db.PrintJobLogs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == taskId.Trim());
            if (log == null)
            {
                return NotFound(ApiResult<object>.Fail("Not found", "TASK_NOT_FOUND"));
            }

            return Ok(ApiResult<object>.Ok(log));
        }

        [AuthorizeApiKey]
        [HttpGet("status")]
        public async Task<IActionResult> QueryPrinterStatus([FromQuery] string? type, [FromQuery] string? address, [FromQuery] string? protocolType)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                return BadRequest(ApiResult<object>.Fail("Address is required.", "ADDRESS_REQUIRED"));
            }

            try
            {
                var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type;
                var normalizedProtocol = string.IsNullOrWhiteSpace(protocolType) ? "ZPL" : protocolType;
                var status = await _printerManager.QueryStatusAsync(address, normalizedType, normalizedProtocol);
                return Ok(ApiResult<object>.Ok(new { Status = status.ToString(), Details = (int)status }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Status query failed for {Address}", address);
                return StatusCode(500, ApiResult<object>.Fail("Status query failed.", "STATUS_QUERY_FAILED"));
            }
        }

        private static bool IsPrinterConnectionFailure(Exception ex)
        {
            if (ex is SocketException || ex is TimeoutException || ex is IOException)
            {
                return true;
            }

            if (ex is AggregateException aggregate)
            {
                foreach (var inner in aggregate.Flatten().InnerExceptions)
                {
                    if (IsPrinterConnectionFailure(inner))
                    {
                        return true;
                    }
                }
            }

            return ex.InnerException != null && IsPrinterConnectionFailure(ex.InnerException);
        }

        private static bool TryValidateBaseRequest(BasePrintRequest? request, out ValidationError error)
        {
            error = ValidationError.None;
            if (request == null)
            {
                error = new ValidationError("request body is required.", "REQUEST_REQUIRED");
                return false;
            }

            if (string.IsNullOrWhiteSpace(request.Address))
            {
                error = new ValidationError("Address is required.", "ADDRESS_REQUIRED");
                return false;
            }

            return true;
        }

        private static bool TryValidateBase64(string value)
        {
            try
            {
                Convert.FromBase64String(value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string EnsureTaskId(string? id)
        {
            return string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim();
        }

        private readonly record struct ValidationError(string Message, string ErrorCode)
        {
            public static ValidationError None { get; } = new(string.Empty, string.Empty);
        }
    }
}
