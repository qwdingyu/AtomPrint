using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZL.Print.Services;
using ZL.Print.Core.Tracing;

namespace ZL.Print.WebAgent.Services
{
    public class PhysicalTracingService : BackgroundService
    {
        private readonly ILogger<PhysicalTracingService> _logger;
        private readonly PrinterManager _printerManager;
        private readonly WebhookService _webhook;
        private readonly JobLogService _jobLog;
        private readonly LiveLogService _liveLog;

        public PhysicalTracingService(
            ILogger<PhysicalTracingService> logger,
            PrinterManager printerManager,
            WebhookService webhook,
            JobLogService jobLog,
            LiveLogService liveLog)
        {
            _logger = logger;
            _printerManager = printerManager;
            _webhook = webhook;
            _jobLog = jobLog;
            _liveLog = liveLog;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("物理追踪服务已启动，正在监控打印资产状态...");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (_printerManager.ActiveTasks.TryDequeue(out var task))
                    {
                        _ = ProcessTaskTrackingAsync(task, stoppingToken);
                    }
                    else
                    {
                        await Task.Delay(1000, stoppingToken);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "物理追踪主循环异常");
                    try { await Task.Delay(2000, stoppingToken); } catch { break; }
                }
            }
        }

        private async Task ProcessTaskTrackingAsync((string taskId, string address, string type, string protocol) task, CancellationToken ct)
        {
            _liveLog.Log(task.address, "INFO", $"Physical tracing started (Waiting for printer confirmed).", task.taskId);
            _logger.LogInformation("🔍 开启物理闭环追踪: {TaskId} @ {Address}", task.taskId, task.address);

            long initialOdometer = 0;
            int retryCount = 0;
            const int maxRetries = 15; // 轮询约 30 秒

            try
            {
                // 1. 采样初始里程
                initialOdometer = await GetOdometerSafeAsync(task.address, task.type, task.protocol);
                _logger.LogDebug("任务 {TaskId} 初始里程: {Odo}mm", task.taskId, initialOdometer);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("无法获取初始里程: {Msg}", ex.Message);
            }

            while (retryCount < maxRetries && !ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(2000, ct); // 给予物理消费时间

                    var status = await _printerManager.QueryStatusAsync(task.address, task.type, task.protocol);
                    
                    if (status == ZL.Print.Contracts.PrinterStatus.Ready)
                    {
                        // 准备进行最终里程校验
                        long finalOdometer = await GetOdometerSafeAsync(task.address, task.type, task.protocol);
                        long diff = finalOdometer - initialOdometer;

                        // 闭环判断逻辑：
                        // 如果里程增加了，或者协议不支持里程但状态已恢复 Ready
                        if (diff > 0 || (finalOdometer == 0 && initialOdometer == 0))
                        {
                            _printerManager.JobTracker.UpdateState(task.taskId, PhysicalState.Success, r => {
                                r.InitialOdometer = initialOdometer;
                                r.FinalOdometer = finalOdometer;
                                r.PaperConsumed = (int)Math.Max(0, diff);
                            });

                            await _jobLog.UpdateStatusAsync(task.taskId, "Success", $"Physical confirm OK. Consumption: {diff}mm");
                            _liveLog.Log(task.address, "SUCCESS", $"Physical confirmation OK (Consumables: {diff}mm).", task.taskId);
                            _logger.LogInformation("✅ 物理确认成功: {TaskId}, 实际消耗: {Diff}mm", task.taskId, diff);
                            var receiptPayload = (object?)_printerManager.JobTracker.GetReceipt(task.taskId) ?? new { TaskId = task.taskId };
                            await _webhook.NotifyAsync("PhysicalJobSuccess", receiptPayload);
                            return;
                        }
                    }
                    else if ((status & (ZL.Print.Contracts.PrinterStatus.PaperOut | ZL.Print.Contracts.PrinterStatus.RibbonOut)) != 0)
                    {
                        _printerManager.JobTracker.UpdateState(task.taskId, PhysicalState.Failed, r => r.ErrorDetail = $"物理耗材异常: {status}");
                        await _jobLog.UpdateStatusAsync(task.taskId, "Error", $"Physical failure: {status}");
                        _logger.LogError("❌ 物理异常中断: {TaskId}, 状态: {Status}", task.taskId, status);
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("追踪任务 {TaskId} 异常: {Msg}", task.taskId, ex.Message);
                }

                retryCount++;
            }

            if (!ct.IsCancellationRequested)
            {
                _logger.LogWarning("⚠️ 任务 {TaskId} 物理追踪超时。", task.taskId);
            }
        }

        private async Task<long> GetOdometerSafeAsync(string address, string type, string protocolType)
        {
            try
            {
                return await _printerManager.QueryOdometerAsync(address, type, protocolType);
            }
            catch { return 0; }
        }
    }
}
