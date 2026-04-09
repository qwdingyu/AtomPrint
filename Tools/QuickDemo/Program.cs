using System;
using System.Threading.Tasks;
using ZL.Print.Core;
using ZL.Print.Protocols.Zpl;
using ZL.Print.Transports;

namespace AtomPrint.Demo
{
    class Program
    {
        static async Task Main(string[] args)
        {
            Console.WriteLine("=== AtomPrint 快速上手演示 ===");
            
            // 1. 连接设置 (请替换为实际的打印机 IP)
            string printerIp = "127.0.0.1";
            int port = 9100;

            Console.WriteLine($"正在连接到 {printerIp}:{port}...");

            try
            {
                // 2. 初始化连接 (TCP 是工业打印机最常用的连接方式)
                using (var connection = new TcpConnection(printerIp, port))
                {
                    // 3. 创建打印机实例（需要指定协议，ZPL 是最常用的工业打印协议）
                    var printer = new Printer(connection, new ZplProtocol());
                    
                    // 4. 打开连接
                    printer.Connect();
                    Console.WriteLine("打印机连接成功！");

                    // 5. 发送原始 ZPL 指令 (例如：打印一个测试框)
                    string zpl = "^XA^FO50,50^GB100,100,3^FS^XZ";
                    await printer.SendAsync(zpl);
                    Console.WriteLine("原始 ZPL 已发送。");

                    // 6. 打印富文本 (自动转换为图像，实现跨平台中文支持)
                    // EdgeRenderer 会自动处理字体回退逻辑。
                    Console.WriteLine("正在渲染文本 '你好 AtomPrint'...");
                    printer.SendAsImage("你好 AtomPrint!", "微软雅黑", 36, 50, 200);

                    Console.WriteLine("打印作业已完成。");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }

            Console.WriteLine("\nPress any key to exit.");
            Console.ReadKey();
        }
    }
}
