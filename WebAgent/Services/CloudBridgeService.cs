using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// This service represents the "Moat" (护城河) feature: Cloud Bridge.
    /// It can connect to a remote server (via WebSocket / MQTT / SignalR Client)
    /// and pull print jobs to process them locally.
    /// </summary>
    public class CloudBridgeService : BackgroundService
    {
        private readonly ILogger<CloudBridgeService> _logger;
        private readonly IConfiguration _config;

        public CloudBridgeService(ILogger<CloudBridgeService> logger, IConfiguration config)
        {
            _logger = logger;
            _config = config;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Cloud Bridge Service starting...");

            bool isEnabled = _config.GetValue<bool>("CloudBridge:Enabled", false);
            if (!isEnabled)
            {
                _logger.LogWarning("Cloud Bridge is currently disabled. Enable it in appsettings.json to use the remote printing bridge.");
                return;
            }

            string? serverUrl = _config.GetValue<string>("CloudBridge:ServerUrl");
            if (string.IsNullOrWhiteSpace(serverUrl))
            {
                _logger.LogWarning("CloudBridge:ServerUrl is empty. Cloud bridge will not start.");
                return;
            }
            _logger.LogInformation("Connecting to cloud print server at {Url}...", serverUrl);

            while (!stoppingToken.IsCancellationRequested)
            {
                // TODO: Actual WebSocket / SignalR Client implementation
                // 1. Connect to server
                // 2. Register this agent with a unique ID (e.g. PrinterAgent_001)
                // 3. Listen for "PrintJob" events
                // 4. On event, call the same logic as the Controller
                
                await Task.Delay(10000, stoppingToken); // Mock heartbeat
                _logger.LogDebug("Cloud Bridge Heartbeat sent.");
            }
        }
    }
}
