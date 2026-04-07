using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using ZL.Print.Contracts;
using ZL.Print.Core;
using ZL.Print.Protocols.Cpcl;
using ZL.Print.Protocols.EscPos;
using ZL.Print.Protocols.Tspl;
using ZL.Print.Protocols.Zpl;
using ZL.Print.Services;
using ZL.Print.Transports;

namespace ZL.Print.Demo
{
    internal class Program
    {
        private static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            var options = DemoOptions.Parse(args);
            if (options.ShowHelp)
            {
                PrintHelp();
                return 0;
            }

            Console.WriteLine("============================================");
            Console.WriteLine(" ZL.Print 工业 Demo v2 (DLL 快速接入示例)");
            Console.WriteLine("============================================");

            try
            {
                if (string.Equals(options.Mode, "single", StringComparison.OrdinalIgnoreCase))
                {
                    await RunSingleAsync(options);
                }
                else if (string.Equals(options.Mode, "multi", StringComparison.OrdinalIgnoreCase))
                {
                    await RunMultiAsync(options);
                }
                else if (string.Equals(options.Mode, "status", StringComparison.OrdinalIgnoreCase))
                {
                    await RunStatusAsync(options);
                }
                else
                {
                    await RunInteractiveAsync(options);
                }

                return 0;
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"\n❌ Demo 执行失败: {ex.Message}");
                Console.ResetColor();
                return 1;
            }
        }

        private static async Task RunInteractiveAsync(DemoOptions options)
        {
            Console.WriteLine("请选择模式:");
            Console.WriteLine("  1) 单机快速打印 (single)");
            Console.WriteLine("  2) 双机并发压测 (multi)");
            Console.WriteLine("  3) 状态与里程查询 (status)");
            Console.Write("输入 [1/2/3, 默认2]: ");

            var mode = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(mode) || mode == "2")
            {
                await RunMultiAsync(options);
                return;
            }

            if (mode == "1")
            {
                await RunSingleAsync(options);
                return;
            }

            await RunStatusAsync(options);
        }

        private static async Task RunSingleAsync(DemoOptions options)
        {
            Console.WriteLine($"\n[Single] {options.Type1}/{options.Protocol1} -> {options.Address1}");

            using var connection = CreateConnection(options.Type1, options.Address1);
            using var protocol = CreateProtocol(options.Protocol1);
            using var printer = new Printer(connection, protocol);

            printer.Connect();
            var command = string.IsNullOrWhiteSpace(options.Content)
                ? BuildCommand(options.Protocol1, "SINGLE_DEMO")
                : options.Content;

            printer.Send(command);
            var status = printer.GetStatus();

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"✅ Single 打印完成, 状态={status}");
            Console.ResetColor();

            await Task.CompletedTask;
        }

        private static async Task RunMultiAsync(DemoOptions options)
        {
            Console.WriteLine($"\n[Multi] total={options.Count}, concurrency={options.Concurrency}");
            Console.WriteLine($"  A: {options.Type1}/{options.Protocol1} -> {options.Address1}");
            Console.WriteLine($"  B: {options.Type2}/{options.Protocol2} -> {options.Address2}");

            var endpoints = new List<Endpoint>
            {
                new Endpoint(options.Address1, options.Type1, options.Protocol1, "A"),
                new Endpoint(options.Address2, options.Type2, options.Protocol2, "B")
            };

            using var manager = new PrinterManager(NullLogger<PrinterManager>.Instance);
            var throttle = new SemaphoreSlim(Math.Max(1, options.Concurrency));
            var tasks = new List<Task>();

            var success = 0;
            var failed = 0;

            for (var i = 0; i < options.Count; i++)
            {
                var index = i;
                await throttle.WaitAsync();
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        var endpoint = endpoints[index % endpoints.Count];
                        var taskId = $"demo_multi_{index + 1}";
                        var payload = BuildCommand(endpoint.Protocol, $"{endpoint.Name}_{index + 1}");

                        await manager.ExecuteAsync(endpoint.Address, endpoint.Type, endpoint.Protocol, printer =>
                        {
                            printer.Send(payload);
                            return Task.CompletedTask;
                        }, taskId);

                        Interlocked.Increment(ref success);
                    }
                    catch
                    {
                        Interlocked.Increment(ref failed);
                    }
                    finally
                    {
                        throttle.Release();
                    }
                }));
            }

            await Task.WhenAll(tasks);

            var pool = manager.GetPoolInfo();

            Console.ForegroundColor = failed == 0 ? ConsoleColor.Green : ConsoleColor.Yellow;
            Console.WriteLine($"✅ Multi 完成: success={success}, failed={failed}");
            Console.ResetColor();

            Console.WriteLine("连接池统计:");
            foreach (var item in pool.OrderBy(x => x.Address, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine(
                    $"  - {item.PoolKey} | jobs={item.TotalJobs} | reconnect={item.ReconnectCount} | failures={item.TransportFailureCount} | status={item.Status}");
            }
        }

        private static async Task RunStatusAsync(DemoOptions options)
        {
            Console.WriteLine("\n[Status] 查询两个目标设备状态与里程...");

            using var manager = new PrinterManager(NullLogger<PrinterManager>.Instance);

            foreach (var endpoint in new[]
                     {
                         new Endpoint(options.Address1, options.Type1, options.Protocol1, "A"),
                         new Endpoint(options.Address2, options.Type2, options.Protocol2, "B")
                     })
            {
                var status = await manager.QueryStatusAsync(endpoint.Address, endpoint.Type, endpoint.Protocol);
                var odometer = await manager.QueryOdometerAsync(endpoint.Address, endpoint.Type, endpoint.Protocol);
                Console.WriteLine($"  - [{endpoint.Name}] {endpoint.Type}/{endpoint.Protocol} {endpoint.Address} => status={status}, odometer={odometer}");
            }
        }

        private static IConnection CreateConnection(string type, string address)
        {
            var normalizedType = (type ?? "tcp").Trim().ToLowerInvariant();

            if (normalizedType == "tcp")
            {
                var (host, port) = ParseTcpAddress(address);
                return new TcpConnection(host, port);
            }

            if (normalizedType == "serial" || normalizedType == "com")
            {
                var (portName, baudRate) = ParseSerialAddress(address);
                return new SerialConnection(portName, baudRate);
            }

            if (normalizedType == "file" || normalizedType == "usb")
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && normalizedType == "usb")
                {
                    return new WinSpoolConnection(address);
                }

                return new FileConnection(address);
            }

            throw new NotSupportedException($"Unsupported type: {type}");
        }

        private static IPrinterProtocol CreateProtocol(string protocol)
        {
            var normalized = (protocol ?? "ZPL").Trim().ToUpperInvariant();
            return normalized switch
            {
                "TSPL" => new TsplProtocol(),
                "CPCL" => new CpclProtocol(),
                "ESC/POS" or "ESCPOS" => new EscPosProtocol(),
                _ => new ZplProtocol()
            };
        }

        private static (string host, int port) ParseTcpAddress(string address)
        {
            var raw = (address ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ArgumentException("TCP address is required");
            }

            var separator = raw.LastIndexOf(':');
            if (separator <= 0 || separator == raw.Length - 1)
            {
                return (raw, 9100);
            }

            var host = raw.Substring(0, separator);
            var portRaw = raw.Substring(separator + 1);
            if (!int.TryParse(portRaw, out var port))
            {
                port = 9100;
            }

            return (host, port);
        }

        private static (string portName, int baudRate) ParseSerialAddress(string address)
        {
            var raw = (address ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ArgumentException("Serial address is required");
            }

            var separator = raw.LastIndexOf(':');
            if (separator <= 0 || separator == raw.Length - 1)
            {
                return (raw, 9600);
            }

            var portName = raw.Substring(0, separator);
            var baudRaw = raw.Substring(separator + 1);
            if (!int.TryParse(baudRaw, out var baudRate))
            {
                baudRate = 9600;
            }

            return (portName, baudRate);
        }

        private static string BuildCommand(string protocol, string label)
        {
            var normalized = (protocol ?? "ZPL").Trim().ToUpperInvariant();
            return normalized switch
            {
                "TSPL" => $"SIZE 60 mm,40 mm\r\nGAP 2 mm,0 mm\r\nCLS\r\nTEXT 20,20,\"3\",0,1,1,\"{label}\"\r\nPRINT 1,1\r\n",
                "CPCL" => $"! 0 200 200 220 1\r\nTEXT 4 0 20 30 {label}\r\nFORM\r\nPRINT\r\n",
                "ESC/POS" or "ESCPOS" => $"{label}\n",
                _ => $"^XA^FO50,50^A0N,30,30^FD{label}^FS^XZ"
            };
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  dotnet run --project Tools/Demo/ZL.Print.Demo.csproj -- [options]");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --mode=interactive|single|multi|status");
            Console.WriteLine("  --a1=<address> --t1=<type> --p1=<protocol>");
            Console.WriteLine("  --a2=<address> --t2=<type> --p2=<protocol>");
            Console.WriteLine("  --count=<total tasks> --concurrency=<parallelism>");
            Console.WriteLine("  --content=<raw content for single mode>");
            Console.WriteLine("  --quick-multi (shortcut for --mode=multi)");
            Console.WriteLine("  --help");
        }

        private readonly record struct Endpoint(string Address, string Type, string Protocol, string Name);

        private sealed class DemoOptions
        {
            public bool ShowHelp { get; private set; }
            public string Mode { get; private set; } = "interactive";
            public string Address1 { get; private set; } = "127.0.0.1:9100";
            public string Type1 { get; private set; } = "tcp";
            public string Protocol1 { get; private set; } = "ZPL";
            public string Address2 { get; private set; } = "127.0.0.1:9101";
            public string Type2 { get; private set; } = "tcp";
            public string Protocol2 { get; private set; } = "TSPL";
            public int Count { get; private set; } = 40;
            public int Concurrency { get; private set; } = 8;
            public string Content { get; private set; } = string.Empty;

            public static DemoOptions Parse(string[] args)
            {
                var options = new DemoOptions();
                foreach (var arg in args)
                {
                    var trimmed = (arg ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(trimmed)) continue;

                    if (string.Equals(trimmed, "--help", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(trimmed, "-h", StringComparison.OrdinalIgnoreCase))
                    {
                        options.ShowHelp = true;
                        continue;
                    }

                    if (string.Equals(trimmed, "--quick-multi", StringComparison.OrdinalIgnoreCase))
                    {
                        options.Mode = "multi";
                        continue;
                    }

                    if (!trimmed.StartsWith("--", StringComparison.Ordinal)) continue;

                    var separator = trimmed.IndexOf('=');
                    if (separator <= 2) continue;

                    var key = trimmed.Substring(2, separator - 2).Trim().ToLowerInvariant();
                    var value = trimmed.Substring(separator + 1).Trim();

                    switch (key)
                    {
                        case "mode":
                            if (!string.IsNullOrWhiteSpace(value)) options.Mode = value;
                            break;
                        case "a1": options.Address1 = value; break;
                        case "t1": options.Type1 = value; break;
                        case "p1": options.Protocol1 = value; break;
                        case "a2": options.Address2 = value; break;
                        case "t2": options.Type2 = value; break;
                        case "p2": options.Protocol2 = value; break;
                        case "count":
                            if (int.TryParse(value, out var count) && count > 0) options.Count = count;
                            break;
                        case "concurrency":
                            if (int.TryParse(value, out var concurrency) && concurrency > 0) options.Concurrency = concurrency;
                            break;
                        case "content":
                            options.Content = value;
                            break;
                    }
                }

                return options;
            }
        }
    }
}
