using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace ZL.Print.WebAgent.Hubs
{
    /// <summary>
    /// 实时监控通讯中心 (SignalR Hub)。
    /// 替代传统的 HTTP 轮询模式，实现服务器到前端的零延迟数据推送。
    /// 工业级准则：仅在页面打开且建立 WebSocket 连接后，后端才进行增量推送。
    /// </summary>
    public class MonitoringHub : Hub
    {
        public override async Task OnConnectedAsync()
        {
            // 客户端连接时，可以立即推送一次当前的全量快照
            await base.OnConnectedAsync();
        }

        /// <summary>
        /// 客户端订阅特定打印机的日志流
        /// </summary>
        public async Task SubscribeToPrinter(string address)
        {
            if (!string.IsNullOrEmpty(address))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"Printer_{address}");
            }
        }

        public async Task UnsubscribeFromPrinter(string address)
        {
            if (!string.IsNullOrEmpty(address))
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Printer_{address}");
            }
        }
    }
}
