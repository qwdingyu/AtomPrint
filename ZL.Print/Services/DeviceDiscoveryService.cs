using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using System.Linq;
using ZL.Print.Contracts;

namespace ZL.Print.Services
{
    /// <summary>
    /// 设备自动发现服务 - 支持网络、USB与串口扫描。
    /// 属于 ZL.Print 核心层。
    /// </summary>
    public class DeviceDiscoveryService
    {
        private readonly ILogger<DeviceDiscoveryService> _logger;

        public DeviceDiscoveryService(ILogger<DeviceDiscoveryService> logger)
        {
            _logger = logger;
        }

        public async Task<List<DeviceInfo>> DiscoverNetworkPrintersAsync()
        {
            var list = new List<DeviceInfo>();
            _logger?.LogInformation("Starting Network Printer Discovery (TCP-9100 Scan)...");

            string localIp = "127.0.0.1";
            try 
            {
                using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    if (socket.LocalEndPoint is IPEndPoint endPoint)
                    {
                        localIp = endPoint.Address.ToString();
                    }
                }
            } catch { }

            if (localIp.StartsWith("198.18.")) 
            {
                 _logger?.LogWarning("Detected proxy-like local IP ({IP}), skipping subnet scan.", localIp);
                 return list;
            }

            string baseIp = localIp.Substring(0, localIp.LastIndexOf('.') + 1);
            if(string.IsNullOrEmpty(baseIp) || localIp == "127.0.0.1") return list;

            var tasks = new List<Task<DeviceInfo?>>();
            for (int i = 1; i < 255; i++)
            {
                string targetIp = baseIp + i;
                if(targetIp == localIp) continue;
                tasks.Add(TryConnectAsync(targetIp, 9100));
            }

            var results = await Task.WhenAll(tasks);
            foreach (var dev in results)
            {
                if (dev != null)
                {
                    list.Add(dev);
                }
            }

            return list;
        }

        private async Task<DeviceInfo?> TryConnectAsync(string ip, int port)
        {
            try
            {
                using var client = new TcpClient();
                var task = client.ConnectAsync(ip, port);
                if (await Task.WhenAny(task, Task.Delay(200)) == task)
                {
                    await task;
                    return new DeviceInfo { Name = $"Detected Printer ({ip})", Address = $"{ip}:{port}", Type = "tcp" };
                }
                return null;
            }
            catch { return null; }
        }

        public List<DeviceInfo> DiscoverUsbPrinters()
        {
            var list = new List<DeviceInfo>();
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                try
                {
                    // 在 Winform 工具中，这能直接获取本地已安装驱动的设备名
                    foreach (string printer in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
                    {
                        if(printer.Contains("PDF") || printer.Contains("Microsoft") || printer.Contains("OneNote")) continue;
                        list.Add(new DeviceInfo { Name = printer, Address = printer, Type = "usb" });
                    }
                } catch { }
            }
            return list;
        }

        public List<DeviceInfo> DiscoverSerialPorts()
        {
            var list = new List<DeviceInfo>();
            try {
                var ports = System.IO.Ports.SerialPort.GetPortNames();
                foreach (var p in ports)
                {
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    {
                        string lp = p.ToLower();
                        if (lp.Contains("bluetooth") || lp.Contains("tty.debug") || lp.Contains("blth") || lp.Contains("wireless-iap")) continue;
                    }
                    list.Add(new DeviceInfo { Name = $"Serial Port ({p})", Address = p, Type = "serial" });
                }
            } catch {}
            return list;
        }
    }
}
