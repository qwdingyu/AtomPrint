using System;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using ZL.Print.Services;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 统一封装打印执行逻辑，供 API 同步路径与后台队列复用。
    /// </summary>
    public class PrintExecutionService
    {
        private static readonly JsonSerializerOptions PayloadSerializerOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly PrinterManager _printerManager;
        private readonly PdfPrintService _pdfService;
        private readonly PrintProtocolGuardService _protocolGuard;

        public PrintExecutionService(
            PrinterManager printerManager,
            PdfPrintService pdfService,
            PrintProtocolGuardService protocolGuard)
        {
            _printerManager = printerManager;
            _pdfService = pdfService;
            _protocolGuard = protocolGuard;
        }

        public string SerializePayload<T>(T request)
        {
            return JsonSerializer.Serialize(request);
        }

        public async Task ExecuteDispatchJobAsync(PrintDispatchJob job, string transportTaskId)
        {
            // 队列任务统一入口：根据 JobType 反序列化到强类型请求，避免分支散落。
            var normalizedJobType = (job.JobType ?? string.Empty).Trim().ToLowerInvariant();
            switch (normalizedJobType)
            {
                case PrintJobType.Text:
                    {
                        var request = JsonSerializer.Deserialize<PrintRequest>(job.PayloadJson, PayloadSerializerOptions)
                            ?? throw new PrintRequestRejectedException("Invalid text job payload.", "INVALID_PAYLOAD");
                        await ExecuteTextAsync(request, transportTaskId);
                        return;
                    }
                case PrintJobType.Pdf:
                    {
                        var request = JsonSerializer.Deserialize<PdfPrintRequest>(job.PayloadJson, PayloadSerializerOptions)
                            ?? throw new PrintRequestRejectedException("Invalid PDF job payload.", "INVALID_PAYLOAD");
                        await ExecutePdfAsync(request, transportTaskId);
                        return;
                    }
                case PrintJobType.Template:
                    {
                        var request = JsonSerializer.Deserialize<TemplatePrintRequest>(job.PayloadJson, PayloadSerializerOptions)
                            ?? throw new PrintRequestRejectedException("Invalid template job payload.", "INVALID_PAYLOAD");
                        await ExecuteTemplateAsync(request, transportTaskId);
                        return;
                    }
                case PrintJobType.Image:
                    {
                        var request = JsonSerializer.Deserialize<ImagePrintRequest>(job.PayloadJson, PayloadSerializerOptions)
                            ?? throw new PrintRequestRejectedException("Invalid image job payload.", "INVALID_PAYLOAD");
                        await ExecuteImageAsync(request, transportTaskId);
                        return;
                    }
                default:
                    throw new PrintRequestRejectedException(
                        $"Unsupported print job type: {job.JobType}",
                        "UNSUPPORTED_JOB_TYPE");
            }
        }

        public async Task ExecuteTextAsync(PrintRequest request, string? transportTaskId = null)
        {
            ValidateBaseRequest(request);
            if (string.IsNullOrWhiteSpace(request.Content))
            {
                throw new PrintRequestRejectedException("Content is required.", "CONTENT_REQUIRED");
            }

            // 文本任务在发送前先做协议与载荷校验，再做指令规范化。
            var payloadBytes = Encoding.UTF8.GetByteCount(request.Content);
            var guard = await _protocolGuard.EnsureCompatibleAsync(
                request.Address,
                request.Type,
                request.Protocol,
                payloadBytes);

            await _printerManager.ExecuteAsync(request.Address, request.Type, guard.NormalizedProtocol, printer =>
            {
                var cmd = _protocolGuard.NormalizeCommand(request.Content, guard.NormalizedProtocol);

                printer.Send(cmd);
                return Task.CompletedTask;
            }, transportTaskId);
        }

        public async Task ExecutePdfAsync(PdfPrintRequest request, string? transportTaskId = null)
        {
            ValidateBaseRequest(request);
            if (string.IsNullOrWhiteSpace(request.Base64Pdf))
            {
                throw new PrintRequestRejectedException("Base64Pdf is required.", "PDF_REQUIRED");
            }

            // PDF 属于大载荷场景，先校验 base64 和大小，再做协议校验。
            byte[] pdfBytes;
            try
            {
                pdfBytes = Convert.FromBase64String(request.Base64Pdf);
            }
            catch (FormatException)
            {
                throw new PrintRequestRejectedException("Base64Pdf is invalid.", "INVALID_BASE64_PDF");
            }

            var guard = await _protocolGuard.EnsureCompatibleAsync(
                request.Address,
                request.Type,
                request.Protocol,
                pdfBytes.Length);

            await _printerManager.ExecuteAsync(request.Address, request.Type, guard.NormalizedProtocol, printer =>
            {
                foreach (var skiaBitmap in _pdfService.ConvertToImages(pdfBytes, request.Dpi))
                {
                    using (skiaBitmap)
                    {
                        var imgCmd = printer.Protocol.GenerateImageCommand(skiaBitmap, 0, 0, dithering: request.DitheringMode);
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
                    }
                }

                return Task.CompletedTask;
            }, transportTaskId);
        }

        public async Task ExecuteTemplateAsync(TemplatePrintRequest request, string? transportTaskId = null)
        {
            ValidateBaseRequest(request);
            if (string.IsNullOrWhiteSpace(request.TemplateContent))
            {
                throw new PrintRequestRejectedException("TemplateContent is required.", "TEMPLATE_REQUIRED");
            }

            // 模板合并后的协议文本才是最终载荷，需按合并结果做协议校验与规范化。
            var mergedZpl = ZL.Print.Templates.TemplateEngine.Merge(request.TemplateContent, request.Variables);
            var mergedContent = mergedZpl ?? string.Empty;
            var payloadBytes = Encoding.UTF8.GetByteCount(mergedContent);
            var guard = await _protocolGuard.EnsureCompatibleAsync(
                request.Address,
                request.Type,
                request.Protocol,
                payloadBytes);
            var normalized = _protocolGuard.NormalizeCommand(mergedContent, guard.NormalizedProtocol);

            await _printerManager.ExecuteAsync(request.Address, request.Type, guard.NormalizedProtocol, printer =>
            {
                printer.Send(normalized);
                return Task.CompletedTask;
            }, transportTaskId);
        }

        public async Task ExecuteImageAsync(ImagePrintRequest request, string? transportTaskId = null)
        {
            ValidateBaseRequest(request);
            if (string.IsNullOrWhiteSpace(request.Base64Image))
            {
                throw new PrintRequestRejectedException("Base64Image is required.", "IMAGE_REQUIRED");
            }

            // 图片路径：先做 base64 和解码校验，再进入协议处理与发送。
            byte[] imageBytes;
            try
            {
                imageBytes = Convert.FromBase64String(request.Base64Image);
            }
            catch (FormatException)
            {
                throw new PrintRequestRejectedException("Base64Image is invalid.", "INVALID_BASE64_IMAGE");
            }

            using var skiaBitmap = SKBitmap.Decode(imageBytes);
            if (skiaBitmap == null)
            {
                throw new PrintRequestRejectedException("Invalid Image Data", "INVALID_IMAGE_DATA");
            }

            var guard = await _protocolGuard.EnsureCompatibleAsync(
                request.Address,
                request.Type,
                request.Protocol,
                imageBytes.Length);

            await _printerManager.ExecuteAsync(request.Address, request.Type, guard.NormalizedProtocol, printer =>
            {
                var imgCmd = printer.Protocol.GenerateImageCommand(
                    skiaBitmap,
                    request.X,
                    request.Y,
                    dithering: request.DitheringMode);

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

                return Task.CompletedTask;
            }, transportTaskId);
        }

        private static void ValidateBaseRequest(BasePrintRequest request)
        {
            if (request == null)
            {
                throw new PrintRequestRejectedException("Request body is required.", "REQUEST_REQUIRED");
            }

            if (string.IsNullOrWhiteSpace(request.Address))
            {
                throw new PrintRequestRejectedException("Address is required.", "ADDRESS_REQUIRED");
            }
        }
    }
}
