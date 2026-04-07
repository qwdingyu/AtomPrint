using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Threading;
using SkiaSharp;
using ZL.Print.Protocols.Zpl;
using System.IO;

namespace PrinterSimulator
{
    class Program
    {
        // 全局模拟状态
        static volatile bool _isPaperOut = false;
        static volatile bool _isPaused = false;
        static volatile bool _isHeadOpen = false;
        static int _currentDpi = 203; // Default industrial DPI
        static int _listenPort = 9100;

        static async Task Main(string[] args)
        {
            int port = 9100;
            if (args.Length > 0 && int.TryParse(args[0], out int customPort))
                port = customPort;
            _listenPort = port;

            TcpListener server = new TcpListener(IPAddress.Any, port);
            server.Start();

            Console.OutputEncoding = Encoding.UTF8;
            Console.Clear();
            DrawHeader(port);

            // 创建输出目录
            if (!Directory.Exists("SimulatedOutput")) Directory.CreateDirectory("SimulatedOutput");

            // 启动键盘监听任务 (用于模拟故障)
            _ = Task.Run(() => HandleKeyboardInput());

            while (true)
            {
                try 
                {
                    TcpClient client = await server.AcceptTcpClientAsync();
                    _ = HandleClientAsync(client);
                }
                catch (Exception ex)
                {
                    LogError($"Accept error: {ex.Message}");
                }
            }
        }

        static void HandleKeyboardInput()
        {
            while(true)
            {
                var key = Console.ReadKey(true).Key;
                switch(key)
                {
                    case ConsoleKey.P: _isPaperOut = !_isPaperOut; break;
                    case ConsoleKey.H: _isHeadOpen = !_isHeadOpen; break;
                    case ConsoleKey.S: _isPaused = !_isPaused; break;
                    case ConsoleKey.C: 
                        _isPaperOut = false; _isPaused = false; _isHeadOpen = false; 
                        break;
                    case ConsoleKey.D:
                        if (_currentDpi == 203) _currentDpi = 300;
                        else if (_currentDpi == 300) _currentDpi = 600;
                        else _currentDpi = 203;
                        break;
                }
                DrawHeader(_listenPort);
            }
        }

        static void DrawHeader(int port)
        {
            Console.Clear();
            Console.WriteLine("================================================================");
            Console.WriteLine($"🚀 工业打印机全功能仿真器 (v2.0) | 监听端口: {port}");
            Console.WriteLine("================================================================");
            Console.Write("当前模拟状态: ");
            if (!_isPaperOut && !_isPaused && !_isHeadOpen) PrintColor("✅ 就绪 (Ready)", ConsoleColor.Green);
            else 
            {
                if (_isPaperOut) PrintColor("⚠️ 缺纸 (Paper Out) ", ConsoleColor.Red);
                if (_isHeadOpen) PrintColor("⚠️ 开盖 (Head Open) ", ConsoleColor.Red);
                if (_isPaused) PrintColor("⏸️ 暂停 (Paused) ", ConsoleColor.Yellow);
            }
            Console.WriteLine("\n----------------------------------------------------------------");
            Console.WriteLine($"模拟分辨率: {_currentDpi} DPI");
            Console.WriteLine("交互指令: [P]切换缺纸  [H]切换开盖  [S]切换暂停  [C]重置正常  [D]切换DPI");
            Console.WriteLine("----------------------------------------------------------------\n");
        }

        // 会话缓冲区，解决 TCP 拆包问题
        static ConcurrentDictionary<string, StringBuilder> _sessionBuffers = new ConcurrentDictionary<string, StringBuilder>();

        static async Task HandleClientAsync(TcpClient client)
        {
            string clientId = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
            LogInfo($"[CONNECT] 新连接: {clientId}");
            _sessionBuffers.TryAdd(clientId, new StringBuilder());

            try
            {
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    byte[] buffer = new byte[16384]; // 增大缓冲区到 16KB
                    int bytesRead;

                    while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        byte[] receivedData = new byte[bytesRead];
                        Array.Copy(buffer, receivedData, bytesRead);
                        
                        // 1. 处理即时状态查询 (不进入缓冲区)
                        bool responded = await TryHandleProtocolCommands(stream, receivedData, clientId);
                        if (responded) continue;

                        // 2. 聚合打印指令数据
                        if (_sessionBuffers.TryGetValue(clientId, out var sb))
                        {
                            string fragment = Encoding.ASCII.GetString(receivedData);
                            sb.Append(fragment);

                            // 3. 检测是否包含完整的图像指令块
                            string fullText = sb.ToString();
                            if (fullText.Contains("^GFA") && (fullText.Contains("^FS") || fullText.Contains("^XZ")))
                            {
                                await HandleGfaImageAsync(fullText, clientId);
                                // 解析完后清空，准备接下一张图
                                sb.Clear(); 
                            }
                            else if (sb.Length > 1024 * 512) // 防守性检查：单个指令超过 512KB 自动清空防止内存溢出
                            {
                                sb.Clear();
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogError($"[DISCONNECT] {clientId}: {ex.Message}");
            }
            finally
            {
                _sessionBuffers.TryRemove(clientId, out _);
                LogInfo($"[CLOSED] 连接断开: {clientId}");
            }
        }

        static async Task<bool> TryHandleProtocolCommands(NetworkStream stream, byte[] data, string clientId)
        {
            string text = Encoding.ASCII.GetString(data);
            bool ishandled = false;

            LogResponse($"[text] 发送状态响应 -> {text}");
            // --- ZPL Status Query (~HS) ---
            if (text.Contains("~HS"))
            {
                string flag1 = _isPaperOut ? "1" : "0";
                string flagHead = _isHeadOpen ? "1" : "0";
                string flagPause = _isPaused ? "1" : "0";

                // 物理规范：HeadOpen 应该在 String 2，Paper/Pause 在 String 1
                // String 2 Field 10 (索引 9) 为 0 代表空闲，1 代表正在打印
                string resp = $"\x02030,{flag1},{flagPause},0000,000,0,0,0,000,0,0,0\x03\r\n" +
                              $"\x02000,0,{flagHead},0,0,2,4,0,00000800,0,000\x03\r\n" +
                              $"\x021234,0\x03\r\n";
                
                await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
                await stream.FlushAsync();
                LogResponse($"[ZPL] 发送状态响应 -> {clientId} (Paper:{flag1} Head:{flagHead} Pause:{flagPause})");
                ishandled = true;
            }

            // --- ZPL Host Identification (~HI) ---
            if (text.Contains("~HI"))
            {
                string resp = $"ZTC ZT411-{_currentDpi}dpi ZPL\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
                ishandled = true;
            }

            // --- ZPL Memory Status (~HM) ---
            if (text.Contains("~HM"))
            {
                string resp = "65536, 32768 available\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
                ishandled = true;
            }

            // --- ZPL Extended Status (~HQES) ---
            if (text.Contains("~HQES"))
            {
                string resp = "\x02TEMP:45, VOLT:24, HUMID:30\x03\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
                ishandled = true;
            }

            // --- ZPL Configuration Matrix (^HH) ---
            if (text.Contains("^HH"))
            {
                string resp = "^XA\r\n" +
                              "MODEL: ZT411 (SIMULATOR)\r\n" +
                              "SERIAL: ATOM-2026-X86\r\n" +
                              "FIRMWARE: V80.20.18Z\r\n" +
                              $"RESOLUTION: {_currentDpi} DPI\r\n" +
                              "^XZ\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
                ishandled = true;
            }

            // --- TSPL Status Query (!?) ---
            if (text.Contains("!?") || (data.Length >= 3 && data[0]==0x1B && data[1]==0x21 && data[2]==0x3F))
            {
                byte status = 0x00; 
                if (_isHeadOpen) status |= 0x01;
                if (_isPaperOut) status |= 0x04;
                if (_isPaused)   status |= 0x20;

                await stream.WriteAsync(new byte[] { status }, 0, 1);
                LogResponse($"[TSPL] 发送状态字节: 0x{status:X2} -> {clientId}");
                ishandled = true;
            }

            return ishandled;
        }

        static async Task HandleGfaImageAsync(string rawData, string clientId)
        {
            try
            {
                // 简单的正则匹配提取 ^GFA 块
                int start = rawData.IndexOf("^GFA");
                if (start < 0) return;

                int end = rawData.IndexOf("^FS", start);
                if (end < 0) end = rawData.IndexOf("^XZ", start);
                if (end < 0) return;

                string gfaCmd = rawData.Substring(start, end - start);
                LogInfo($"[SIMULATOR] 检测到图像指令，正在逆向还原...");

                var bmp = ZplDecompressor.Decompress(gfaCmd);
                if (bmp != null)
                {
                    using var bitmap = bmp;
                    string fileName = $"SimulatedOutput/Print_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
                    using var image = SKImage.FromBitmap(bitmap);
                    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                    using var stream = File.OpenWrite(fileName);
                    data.SaveTo(stream);
                    
                    LogResponse($"[SIMULATOR] 📸 图像已还原并保存至: {fileName} ({bitmap.Width}x{bitmap.Height})");
                }
            }
            catch (Exception ex)
            {
                LogError($"[SIMULATOR] 图像还原失败: {ex.Message}");
            }
        }

        // --- Helpers ---
        static void PrintColor(string msg, ConsoleColor color)
        {
            var old = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.Write(msg);
            Console.ForegroundColor = old;
        }

        static void LogInfo(string msg) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}");
        
        static void LogData(string msg) 
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}");
            Console.ResetColor();
        }

        static void LogResponse(string msg) 
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}");
            Console.ResetColor();
        }

        static void LogError(string msg) 
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}");
            Console.ResetColor();
        }
    }
}
