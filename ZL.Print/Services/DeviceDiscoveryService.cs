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
        private const string DiscoveryTargetsEnv = "ATOMPRINT_DISCOVERY_TARGETS";

        public DeviceDiscoveryService(ILogger<DeviceDiscoveryService> logger)
        {
            _logger = logger;
        }

        public async Task<List<DeviceInfo>> DiscoverNetworkPrintersAsync()
        {
            var list = new List<DeviceInfo>();
            _logger?.LogInformation("Starting Network Printer Discovery (TCP-9100 Scan)...");

            var overrideTargets = ParseDiscoveryTargetsFromEnvironment();
            if (overrideTargets.Count > 0)
            {
                var overrideResults = await ProbeDiscoveryTargetsAsync(overrideTargets);
                if (overrideResults.Count > 0)
                {
                    return overrideResults;
                }
            }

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

        private async Task<List<DeviceInfo>> ProbeDiscoveryTargetsAsync(List<DeviceInfo> targets)
        {
            var tasks = targets.Select(async target =>
            {
                var parsed = ParseEndpoint(target.Address);
                if (parsed == null)
                {
                    return null;
                }

                var probed = await TryConnectAsync(parsed.Value.host, parsed.Value.port);
                if (probed == null)
                {
                    return null;
                }

                return new DeviceInfo
                {
                    Name = string.IsNullOrWhiteSpace(target.Name) ? probed.Name : target.Name,
                    Address = probed.Address,
                    Type = string.IsNullOrWhiteSpace(target.Type) ? probed.Type : target.Type,
                    Protocol = string.IsNullOrWhiteSpace(target.Protocol) ? probed.Protocol : target.Protocol
                };
            });

            var results = await Task.WhenAll(tasks);
            return results.Where(item => item != null).Cast<DeviceInfo>().ToList();
        }

        private static (string host, int port)? ParseEndpoint(string address)
        {
            var raw = (address ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var idx = raw.LastIndexOf(':');
            if (idx <= 0 || idx == raw.Length - 1)
            {
                return null;
            }

            var portText = raw.Substring(idx + 1);
            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                return null;
            }

            var host = raw.Substring(0, idx);
            return (host, port);
        }

        private static List<DeviceInfo> ParseDiscoveryTargetsFromEnvironment()
        {
            var raw = Environment.GetEnvironmentVariable(DiscoveryTargetsEnv);
            var result = new List<DeviceInfo>();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return result;
            }

            foreach (var rawToken in raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var token = rawToken.Trim();
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                var parts = token.Split(new[] { '|' }, StringSplitOptions.None)
                    .Select(part => part.Trim())
                    .ToArray();
                if (parts.Length == 1)
                {
                    result.Add(new DeviceInfo
                    {
                        Name = $"Discovered Printer ({parts[0]})",
                        Address = parts[0],
                        Type = "tcp",
                        Protocol = "ZPL"
                    });
                    continue;
                }

                if (parts.Length >= 2)
                {
                    result.Add(new DeviceInfo
                    {
                        Name = parts[0],
                        Address = parts[1],
                        Type = parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2] : "tcp",
                        Protocol = parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3]) ? parts[3] : "ZPL"
                    });
                }
            }

            return result;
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
                    return new DeviceInfo
                    {
                        Name = $"Detected Printer ({ip})",
                        Address = $"{ip}:{port}",
                        Type = "tcp",
                        Protocol = "ZPL"
                    };
                }
                return null;
            }
            catch { return null; }
        }

        private static string GuessProtocol(string name, string type)
        {
            var normalizedName = (name ?? string.Empty).ToLowerInvariant();
            var normalizedType = (type ?? string.Empty).ToLowerInvariant();

            if (normalizedName.Contains("tsc") || normalizedName.Contains("tspl"))
            {
                return "TSPL";
            }

            if (normalizedName.Contains("epson") || normalizedName.Contains("pos"))
            {
                return "ESC/POS";
            }

            if (normalizedType == "serial" && normalizedName.Contains("usb-serial"))
            {
                return "TSPL";
            }

            return "ZPL";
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
                        list.Add(new DeviceInfo
                        {
                            Name = printer,
                            Address = printer,
                            Type = "usb",
                            Protocol = GuessProtocol(printer, "usb")
                        });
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
                    var deviceName = $"Serial Port ({p})";
                    list.Add(new DeviceInfo
                    {
                        Name = deviceName,
                        Address = p,
                        Type = "serial",
                        Protocol = GuessProtocol(deviceName, "serial")
                    });
                }
            } catch {}
            return list;
        }
    }
}
