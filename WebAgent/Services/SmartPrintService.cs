using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ZL.Print.Templates;
using ZL.Print.WebAgent.Data;
using ZL.Print.Services;

namespace ZL.Print.WebAgent.Services
{
    public class SmartPrintService
    {
        private readonly PrintDbContext _db;
        private readonly PrinterManager _printerManager;
        private readonly CounterService _counterService;
        private readonly WebhookService _webhookService;
        private readonly JobLogService _jobLog;
        private readonly ILogger<SmartPrintService> _logger;

        public SmartPrintService(
            PrintDbContext db, 
            PrinterManager printerManager, 
            CounterService counterService, 
            WebhookService webhookService,
            JobLogService jobLog,
            ILogger<SmartPrintService> logger)
        {
            _db = db;
            _printerManager = printerManager;
            _counterService = counterService;
            _webhookService = webhookService;
            _jobLog = jobLog;
            _logger = logger;
        }

        public async Task<SmartPrintResult> SmartPrintAsync(string templateName, Dictionary<string, string> data, string? printerId = null)
        {
            string logId = await _jobLog.CreateLogAsync("smart", "Pending", "SMART_PRINT", JsonSerializer.Serialize(data), templateName);

            try 
            {
                var template = await _db.LabelTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Name == templateName);
                if (template == null) throw new Exception($"模板 [{templateName}] 未找到。");

                var candidates = await GetPrinterCandidates(printerId, template);
                if (candidates.Count == 0) throw new Exception("无可用打印机队列。");

                await ProcessExtremeData(data);

                string mergedContent = TemplateEngine.Merge(template.Content, data);
                await _jobLog.UpdateStatusAsync(logId, "Calculated", protocol: mergedContent);

                Exception? lastEx = null;
                foreach (var prn in candidates)
                {
                    try
                    {
                        await _jobLog.UpdateStatusAsync(logId, "Processing", message: $"Trying printer: {prn.Name}", printerName: prn.Name, printerAddress: prn.Address);
                        
                        await _printerManager.ExecuteAsync(prn.Address, prn.Type, prn.Protocol, async (printer) => 
                        {
                            string finalCmd = mergedContent;
                            if (printer.Protocol is ZL.Print.Protocols.Zpl.ZplProtocol && !finalCmd.Contains("^XA"))
                            {
                                finalCmd = $"^XA^CI28{finalCmd}^XZ";
                            }
                            printer.Send(finalCmd);
                        });
                        
                        await _jobLog.UpdateStatusAsync(logId, "Success", message: $"Delivered to {prn.Name}");

                        _ = _webhookService.NotifyAsync("JobSuccess", new { 
                            JobId = logId,
                            Template = templateName, 
                            Printer = prn.Name, 
                            Address = prn.Address,
                            Timestamp = DateTime.UtcNow,
                            Data = data
                        });

                        return new SmartPrintResult { JobId = logId, Status = "Success", PrinterUsed = prn.Name };
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogWarning("Job:{Id} -> 终端 [{Name}] 故障，尝试下一节点: {Msg}", logId, prn.Name, ex.Message);
                    }
                }

                throw new Exception($"集群投递耗尽。最后错误: {lastEx?.Message}");
            }
            catch (Exception ex)
            {
                await _jobLog.UpdateStatusAsync(logId, "Error", message: ex.Message);

                _ = _webhookService.NotifyAsync("JobError", new { 
                    JobId = logId,
                    Template = templateName, 
                    Error = ex.Message,
                    Timestamp = DateTime.UtcNow,
                    OriginalData = data
                });

                throw;
            }
        }

        public async Task<string> PreviewMergeAsync(string templateContent, Dictionary<string, string> data)
        {
            await ProcessExtremeData(data, isSimulation: true);
            return TemplateEngine.Merge(templateContent, data);
        }

        private async Task<List<PrinterConfig>> GetPrinterCandidates(string? printerId, LabelTemplate template)
        {
            var target = printerId ?? template.DefaultPrinterId;
            if (string.IsNullOrEmpty(target)) return new List<PrinterConfig>();

            var groupPrinters = await _db.PrinterConfigs
                .Where(p => p.GroupName == target)
                .OrderByDescending(p => p.Priority)
                .ToListAsync();

            if (groupPrinters.Count > 0) return groupPrinters;

            var single = await _db.PrinterConfigs.FirstOrDefaultAsync(p => p.Id == target || p.Name == target);
            return single != null ? new List<PrinterConfig> { single } : new List<PrinterConfig>();
        }

        private async Task ProcessExtremeData(Dictionary<string, string> data, bool isSimulation = false)
        {
            data["PrintTime"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            data["Shift"] = GetCurrentShift();

            foreach (var key in new List<string>(data.Keys))
            {
                if (key.StartsWith("AUTO_SN:"))
                {
                    var snKey = key.Substring(8);
                    long val;
                    if (isSimulation)
                    {
                        val = await _counterService.PeekValueAsync(snKey);
                    }
                    else
                    {
                        val = await _counterService.GetNextValueAsync(snKey);
                    }
                    data[key] = val.ToString().PadLeft(6, '0');
                }
            }

            var now = DateTime.Now;
            data["Date_Today"] = now.ToString("yyyyMMdd");
            data["Date_Tomorrow"] = now.AddDays(1).ToString("yyyyMMdd");
        }

        private string GetCurrentShift()
        {
            var hour = DateTime.Now.Hour;
            if (hour >= 8 && hour < 20) return "Day";
            return "Night";
        }
    }

    public class SmartPrintResult
    {
        public string JobId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string PrinterUsed { get; set; } = string.Empty;
    }
}
