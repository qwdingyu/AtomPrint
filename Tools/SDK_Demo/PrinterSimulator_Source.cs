// Legacy snapshot only. Active simulator source is:
// Tools/PrinterSimulator/Program.cs

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Threading;

namespace PrinterSimulator
{
    class Program
    {
        // 全局模拟状态
        static volatile bool _isPaperOut = false;
        static volatile bool _isPaused = false;
        static volatile bool _isHeadOpen = false;

        static async Task Main(string[] args)
        {
            int port = 9100;
            if (args.Length > 0 && int.TryParse(args[0], out int customPort))
                port = customPort;

            TcpListener server = new TcpListener(IPAddress.Any, port);
            server.Start();

            Console.OutputEncoding = Encoding.UTF8;
            Console.Clear();
            DrawHeader(port);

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
                }
                DrawHeader(9100);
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
            Console.WriteLine("交互指令: [P]切换缺纸  [H]切换开盖  [S]切换暂停  [C]重置正常");
            Console.WriteLine("----------------------------------------------------------------\n");
        }

        static async Task HandleClientAsync(TcpClient client)
        {
            string clientId = client.Client.RemoteEndPoint?.ToString();
            LogInfo($"[CONNECT] 新连接: {clientId}");

            try
            {
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    byte[] buffer = new byte[8192]; // 8KB buffer
                    int bytesRead;

                    // 持续监听流，只要不满，立即读出处理 (Real-time processing)
                    while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        byte[] receivedData = new byte[bytesRead];
                        Array.Copy(buffer, receivedData, bytesRead);
                        
                        // 1. 尝试解析并响应状态查询指令
                        bool responded = await TryHandleProtocolCommands(stream, receivedData, clientId);
                        
                        // 2. 打印接收日志 (如果是打印内容)
                        if (!responded) // 如果不是纯查询指令，通常就是打印数据
                        {
                            string hex = BitConverter.ToString(receivedData).Replace("-", " ");
                            string ascii = Encoding.ASCII.GetString(receivedData).Replace("\n", "\\n").Replace("\r", "\\r");
                            if (ascii.Length > 50) ascii = ascii.Substring(0, 50) + "...";
                            
                            LogData($"[DATA] {clientId} >> ({bytesRead} bytes): {ascii}");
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
                LogInfo($"[CLOSED] 连接断开: {clientId}");
            }
        }

        static async Task<bool> TryHandleProtocolCommands(NetworkStream stream, byte[] data, string clientId)
        {
            string text = Encoding.ASCII.GetString(data);
            bool ishandled = false;

            // --- ZPL Status Query (~HS) ---
            if (text.Contains("~HS"))
            {
                // ZPL 状态格式 (参考 Zebra 文档)
                // String 1: <STX>aaa,b,c,dddd,eee,f,g,h,iii,j,k,l<ETX><CR><LF>
                // 模拟简单状态: ready=020,0,0  paper_out=020,1,0
                
                string flag1 = _isPaperOut ? "1" : "0";
                string flagHead = _isHeadOpen ? "1" : "0";
                string flagPause = _isPaused ? "1" : "0";

                // 构造一个合法的 ZPL 响应报文
                // 格式：02,0,0,01,000,0,0,0,000,0,0
                string resp = $"\x02030,{flag1},{flagPause},{flagHead},000,0,0,0,000,0,0\x03\r\n" +
                              $"\x02000,0,0,0,0,0,0,0,000,0,0\x03\r\n" +
                              $"\x02000,0,0,0,0,0,0,0,000,0,0\x03\r\n";
                
                byte[] respBytes = Encoding.ASCII.GetBytes(resp);
                await stream.WriteAsync(respBytes, 0, respBytes.Length);
                await stream.FlushAsync();
                
                LogResponse($"[ZPL] 发送状态响应 -> {clientId} (Paper:{flag1} Pause:{flagPause})");
                ishandled = true;
            }

            // --- TSPL Status Query (!?) ---
            // TSPL 使用 !? 查询状态，返回单字节。
            // Bit 0: Head open, Bit 1: Paper jam, Bit 2: Out of paper, Bit 3: Out of ribbon, Bit 4: Pause...
            if (text.Contains("!?") || (data.Length == 3 && data[0]==0x1B && data[1]==0x21 && data[2]==0x3F))
            {
                byte status = 0x00; // Normal
                if (_isHeadOpen) status |= 0x01;
                if (_isPaperOut) status |= 0x04;
                if (_isPaused)   status |= 0x20;

                await stream.WriteAsync(new byte[] { status }, 0, 1);
                await stream.FlushAsync();

                LogResponse($"[TSPL] 发送状态字节: 0x{status:X2} -> {clientId}");
                ishandled = true;
            }

            return ishandled;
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
