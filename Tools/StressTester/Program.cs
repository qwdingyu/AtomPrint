using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ZL.Print.Services;
using ZL.Print.WebAgent.Services.Layout;
using ZL.Print.WebAgent.Services.Layout.Calibration;
using AtomPrint.Samples;

namespace ZL.Print.Tools.StressTester
{
    class Program
    {
        static async Task Main(string[] args)
        {
            Console.WriteLine("================================================================");
            Console.WriteLine("🔥 AtomPrint Industry X 压力负载与视觉自检工具 (Stress Tester)");
            Console.WriteLine("================================================================");
            Console.WriteLine("目标地址: 127.0.0.1:9100 (请确保仿真器已启动)");
            Console.WriteLine("测试模式: 循环随机生成标签并执行全链路渲染下发");
            Console.WriteLine("----------------------------------------------------------------\n");

            // 1. 初始化核心底层服务
            using var loggerFactory = LoggerFactory.Create(builder => 
                builder.AddConsole()
                       .SetMinimumLevel(LogLevel.Debug));
            var logger = loggerFactory.CreateLogger<PrinterManager>();
            var renderLogger = loggerFactory.CreateLogger<LayoutRenderService>();
            var calibrationLogger = loggerFactory.CreateLogger<PrinterCalibrationService>();

            var printerManager = new PrinterManager(logger);
            var calibrationService = new PrinterCalibrationService(calibrationLogger);
            var layoutService = new LayoutRenderService(renderLogger, calibrationService);
            var demo = new ZplStylesDemo(printerManager, layoutService)
            {
                ResultDirectory = "TestOutput/Design" // 开启发送端预览保存
            };

            // 检查是否运行跨 DPI 测试
            if (args.Length > 0 && args[0] == "--cross-dpi-test")
            {
                Console.WriteLine("🧪 运行跨 DPI 一致性测试...\n");
                var crossDpiTest = new CrossDpiConsistencyTest(loggerFactory);
                await crossDpiTest.RunAllTestsAsync();
                return;
            }

            string address = "127.0.0.1:9100";
            int iterations = 10; // 默认测试10次，可根据需要调整
            Random rnd = new Random();

            for (int i = 1; i <= iterations; i++)
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine($"[Iter {i}/{iterations}] 正在生成随机任务...");
                Console.ResetColor();

                try
                {
                    int type = rnd.Next(1, 7); // 增加随机范围 (1-6)
                    switch (type)
                    {
                        case 1:
                            await demo.PrintLogisticsLabelAsync(address, 
                                $"SF{rnd.Next(1000, 9999)}{rnd.Next(1000, 9999)}", 
                                "测试客户_" + rnd.Next(100, 999));
                            break;
                        case 2:
                            await demo.PrintTraceabilityLabelAsync(address, 
                                $"LOT-{DateTime.Now:yyyyMMdd}-{rnd.Next(10, 99)}", 
                                "SKU-MODEL-" + (char)rnd.Next('A', 'Z'));
                            break;
                        case 3:
                            await demo.PrintRetailLabelAsync(address, 
                                "高档工业润滑油 " + rnd.Next(1, 5) + "L", 
                                rnd.Next(199, 999).ToString(), 
                                "https://atom.ink/verify/" + Guid.NewGuid().ToString().Substring(0,8));
                            break;
                        case 4:
                            await demo.PrintInternationalLabelAsync(address);
                            break;
                        case 5:
                            await demo.PrintIndustrialComplexLabelAsync(address, i + 1000);
                            break;
                        case 6:
                            // 新增：Metron 真实标签复刻
                            await demo.PrintMetronLabelAsync(address);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[ERROR] 任务执行失败: {ex.Message}");
                    Console.ResetColor();
                }

                await Task.Delay(500); // 模拟生产线间隔
            }

            Console.WriteLine("\n================================================================");
            Console.WriteLine("✅ 压力测试任务下发完毕。");
            Console.WriteLine("请在 Tools/PrinterSimulator/SimulatedOutput 目录下查看还原生成的图片。");
            Console.WriteLine("================================================================");
            
            // 等待连接池清理后退出
            printerManager.Dispose();
        }
    }
}
