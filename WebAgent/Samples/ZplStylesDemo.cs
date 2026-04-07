using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using SkiaSharp;
using ZL.Print.Contracts;
using ZL.Print.Services;
using ZL.Print.Protocols.Zpl;
using ZL.Print.WebAgent.Services.Layout;
using ZL.Print.WebAgent.Models.Layout;

namespace AtomPrint.Samples
{
    /// <summary>
    /// AtomPrint ZPL 打印样式演示 Demo
    /// 本示例展示了如何针对 ZPL 打印机生成不同类型的标签样式。
    /// 核心理念：通过边缘侧渲染引擎（Edge Engine）将所有元素像素化，确保 100% 不乱码、不失真。
    /// </summary>
    public class ZplStylesDemo
    {
        private readonly PrinterManager _printerManager;
        private readonly LayoutRenderService _layoutService;

        /// <summary>
        /// 测试结果输出目录。设置后，将在下发打印前保存渲染出的原始图。
        /// </summary>
        public string? ResultDirectory { get; set; }

        public ZplStylesDemo(PrinterManager printerManager, LayoutRenderService layoutService)
        {
            _printerManager = printerManager;
            _layoutService = layoutService;
        }

        /// <summary>
        /// 1. 标准物流面单样式 (Standard Logistics Label)
        /// 特点：包含收货人信息、大尺寸 Code 128 条码。
        /// 场景：快递面单、入库标签。
        /// </summary>
        public async Task PrintLogisticsLabelAsync(string printerAddress, string trackingNumber, string recipient)
        {
            var layout = new AtomLayoutModel
            {
                Width = 100, // 100mm
                Height = 150, // 150mm
                Elements = new List<LayoutElement>
                {
                    // 标题
                    new LayoutElement { Type = "text", X = 5, Y = 5, Content = "ATOM-EXPRESS 物流单", FontSize = 32, FontWeight = "bold" },
                    // 分割线 (用矩形模拟)
                    new LayoutElement { Type = "rect", X = 5, Y = 15, Width = 90, Height = 1 },
                    // 收货信息
                    new LayoutElement { Type = "text", X = 5, Y = 25, Content = $"收件人: {recipient}", FontSize = 24 },
                    // 物流条码 (ZXing.Net 处理生成像素，ZPL 下发)
                    new LayoutElement { Type = "barcode", X = 10, Y = 50, Width = 80, Height = 40, Content = trackingNumber },
                    // 条码下方数字
                    new LayoutElement { Type = "text", X = 30, Y = 95, Content = trackingNumber, FontSize = 20 }
                }
            };

            await ExecutePrintAsync(printerAddress, layout);
        }

        /// <summary>
        /// 2. 高精工业溯源样式 (High-Precision Traceability)
        /// 特点：包含复杂的 DataMatrix 工业二维码、中文字符、多字体。
        /// 场景：电子元器件标签、汽车零部件溯源。
        /// </summary>
        public async Task PrintTraceabilityLabelAsync(string printerAddress, string batchNo, string model)
        {
            var layout = new AtomLayoutModel
            {
                Width = 60,
                Height = 40,
                Elements = new List<LayoutElement>
                {
                    new LayoutElement { Type = "text", X = 2, Y = 2, Content = "产品合格证 (PASS)", FontSize = 18, FontWeight = "bold" },
                    // 工业 DataMatrix 二元码
                    new LayoutElement { Type = "datamatrix", X = 40, Y = 10, Width = 15, Height = 15, Content = batchNo },
                    new LayoutElement { Type = "text", X = 2, Y = 12, Content = $"型号: {model}", FontSize = 16 },
                    new LayoutElement { Type = "text", X = 2, Y = 20, Content = $"批次: {batchNo}", FontSize = 16 },
                    new LayoutElement { Type = "text", X = 2, Y = 28, Content = "生产中心: 华东一号工厂", FontSize = 12 }
                }
            };

            await ExecutePrintAsync(printerAddress, layout);
        }

        /// <summary>
        /// 3. 精细营销/支付样式 (Marketing & QR Label)
        /// 特点：高密度二维码 (QR Code)、带 Logo 区域（可选）、复杂的换行处理。
        /// 场景：店面价签、聚合收款贴。
        /// </summary>
        public async Task PrintRetailLabelAsync(string printerAddress, string productName, string price, string qrUrl)
        {
            var layout = new AtomLayoutModel
            {
                Width = 80,
                Height = 60,
                Elements = new List<LayoutElement>
                {
                    new LayoutElement { Type = "rect", X = 2, Y = 2, Width = 76, Height = 56 }, // 外边框
                    new LayoutElement { Type = "text", X = 5, Y = 8, Content = productName, FontSize = 28, FontWeight = "bold" },
                    new LayoutElement { Type = "text", X = 5, Y = 25, Content = $"零售价: ￥{price}", FontSize = 22 },
                    // 高效 QR 码
                    new LayoutElement { Type = "qrcode", X = 55, Y = 25, Width = 20, Height = 20, Content = qrUrl },
                    new LayoutElement { Type = "text", X = 55, Y = 46, Content = "扫码下单", FontSize = 12 }
                }
            };

            await ExecutePrintAsync(printerAddress, layout);
        }

        /// <summary>
        /// 5. 跨国 CJK (中日韩) 混合样式
        /// 特点：同时包含简繁中文、日文、韩文。
        /// 验证：测试架构的 Font Fallback 字体解析能力。
        /// </summary>
        public async Task PrintInternationalLabelAsync(string printerAddress)
        {
            var layout = new AtomLayoutModel
            {
                Width = 80,
                Height = 80,
                Elements = new List<LayoutElement>
                {
                    new LayoutElement { Type = "text", X = 5, Y = 5, Content = "跨国物流检测 (CJK Test)", FontSize = 22, FontWeight = "bold" },
                    new LayoutElement { Type = "rect", X = 5, Y = 13, Width = 70, Height = 0.5f },
                    
                    new LayoutElement { Type = "text", X = 5, Y = 18, Content = "简体: 广东东莞华为工厂", FontSize = 18 },
                    new LayoutElement { Type = "text", X = 5, Y = 28, Content = "繁體: 香港國際物流中心", FontSize = 18 },
                    new LayoutElement { Type = "text", X = 5, Y = 38, Content = "日本語: 東京お台場発送", FontSize = 18 },
                    new LayoutElement { Type = "text", X = 5, Y = 48, Content = "한국어: 서울강남물류센터", FontSize = 18 },
                    
                    new LayoutElement { Type = "text", X = 5, Y = 60, Content = "生僻字检测: 𠮷 𡎚 𣸄", FontSize = 20 },
                    new LayoutElement { Type = "qrcode", X = 55, Y = 55, Width = 20, Height = 20, Content = "CJK-OK" }
                }
            };

            await ExecutePrintAsync(printerAddress, layout);
        }

        /// <summary>
        /// 4. 混合原生指令模式 (Raw ZPL Injection)
        /// 如果您已经有现成的 ZPL 条码模版，也可以不经过渲染引擎，直接“透传”给打印机。
        /// 特点：极速、直接。
        /// </summary>
        public async Task PrintRawZplAsync(string printerAddress, string trackingNo)
        {
            // 这是原始的 ZPL 脚本。AtomPrint 允许您混合使用。
            string rawZpl = $"^XA^FO50,50^BY3^BCN,100,Y,N,N^FD{trackingNo}^FS^XZ";
            byte[] command = Encoding.ASCII.GetBytes(rawZpl);

            // 直接通过连接池下发
            await _printerManager.ExecuteAsync(printerAddress, "TCP", "ZPL", async p => {
                await p.SendAsync(command);
            });
            Console.WriteLine($"[✓] Raw ZPL 打印任务已发送至 {printerAddress}");
        }

        /// <summary>
        /// 6. 工业复杂综合样式 (Industrial Complex)
        /// 展示：反色打印、线条粗细、变量数据、自动计数。
        /// </summary>
        public async Task PrintIndustrialComplexLabelAsync(string printerAddress, int counterValue)
        {
            var layout = new AtomLayoutModel
            {
                Width = 80,
                Height = 50,
                Elements = new List<LayoutElement>
                {
                    // 黑色标题栏 (反色)
                    new LayoutElement { Type = "text", X = 2, Y = 2, Content = " 工业核心模组 (CORE-X) ", FontSize = 24, Inverse = true },
                    
                    // 厚重边框 (LineWeight)
                    new LayoutElement { Type = "rect", X = 1, Y = 1, Width = 78, Height = 48, LineWeight = 4.0f },
                    
                    // 变量数据
                    new LayoutElement { Type = "text", X = 5, Y = 12, Content = "生产日期:", FontSize = 16 },
                    new LayoutElement { Type = "text", X = 25, Y = 12, SourceMode = "datetime", DateFormat = "yyyy/MM/dd HH:mm", FontSize = 16 },
                    
                    // 自动计数 (变量传入)
                    new LayoutElement { Type = "text", X = 5, Y = 20, Content = "序列号:", FontSize = 16 },
                    new LayoutElement { Type = "text", X = 25, Y = 20, SourceMode = "counter", VariableName = "SN", CounterPadding = 6, FontSize = 16, FontWeight = "bold" },
                    
                    // 反色二维码
                    new LayoutElement { Type = "qrcode", X = 55, Y = 12, Width = 20, Height = 20, Content = "SN-" + counterValue, Inverse = true }
                }
            };

            var variables = new Dictionary<string, string> { { "SN", counterValue.ToString() } };
            await ExecutePrintAsync(printerAddress, layout, variables);
        }

        /// <summary>
        /// 7. 真实场景复刻 (Real World Metron Label)
        /// 来源于用户提供的真实打印照片，包含复杂的排版、符号(Φ)、中英文混排、二维码与条码共存。
        /// 这是对渲染引擎“所见即所得”能力的终极考验。
        /// </summary>
        public async Task PrintMetronLabelAsync(string printerAddress)
        {
            var layout = new AtomLayoutModel
            {
                Width = 80, 
                Height = 70, // 根据照片比例估算的尺寸 (毫米)
                Elements = new List<LayoutElement>
                {
                    // Logo
                    new LayoutElement { Type = "text", X = 2, Y = 5, Content = "METRON", FontSize = 24, FontFamily = "serif", FontWeight = "bold" },
                    
                    // 右上角条码区域
                    new LayoutElement { Type = "barcode", X = 35, Y = 2, Width = 43, Height = 10, Content = "Z40618L11A0B0" },
                    new LayoutElement { Type = "text", X = 38, Y = 13, Content = "Z40618L11A0B0", FontSize = 12},

                    // 文本行区域
                    // Made in China + 编码
                    new LayoutElement { Type = "text", X = 2, Y = 18, Content = "Made in China", FontSize = 12, FontWeight = "bold" },
                    new LayoutElement { Type = "text", X = 25, Y = 18, Content = "编码: MC16H3030671F", FontSize = 14, FontWeight = "bold" },
                    
                    // 日期 + 破断力
                    new LayoutElement { Type = "text", X = 2, Y = 24, Content = "日期: 2024-06-18", FontSize = 14 },
                    new LayoutElement { Type = "text", X = 45, Y = 24, Content = "破断力:", FontSize = 14 },
                    new LayoutElement { Type = "text", X = 65, Y = 24, Content = "7.43N", FontSize = 14 },

                    // 线径 + 张力 (包含 Φ 符号)
                    new LayoutElement { Type = "text", X = 2, Y = 30, Content = "线径: Φ35/52.7UM", FontSize = 14 },
                    new LayoutElement { Type = "text", X = 55, Y = 30, Content = "张力: 3N", FontSize = 14 },

                    // 长度 + 间距
                    new LayoutElement { Type = "text", X = 2, Y = 36, Content = "长度: 120KM", FontSize = 14 },
                    new LayoutElement { Type = "text", X = 45, Y = 36, Content = "间距: 0.3MM", FontSize = 14 },
                    
                    // 轮型
                    new LayoutElement { Type = "text", X = 2, Y = 42, Content = "轮型: NTCPV600往复轮", FontSize = 14 },

                    // 左下角二维码
                    new LayoutElement { Type = "qrcode", X = 5, Y = 48, Width = 18, Height = 18, Content = "https://metron.example.com/check/MC35MZ240618L11A1201" },

                    // 右下角大数字
                    new LayoutElement { Type = "text", X = 65, Y = 50, Content = "35", FontSize = 48, FontWeight = "bold" },

                    // 最底部文字
                    new LayoutElement { Type = "text", X = 2, Y = 67, Content = "MC35MZ240618L11A1201", FontSize = 12, FontWeight = "bold" }
                }
            };

            await ExecutePrintAsync(printerAddress, layout);

        }

        /// <summary>
        /// 辅助方法：执行渲染并下发
        /// </summary>
        private async Task ExecutePrintAsync(string address, AtomLayoutModel layout, Dictionary<string, string>? variables = null)
        {
            // 1. 调用渲染引擎将布局变为像素图 (使用变量解析)
            using var bitmap = _layoutService.RenderToBitmap(layout, 203, variables);

            // [新增] 保存设计蓝图（离线验证）
            if (!string.IsNullOrEmpty(ResultDirectory))
            {
                if (!System.IO.Directory.Exists(ResultDirectory)) System.IO.Directory.CreateDirectory(ResultDirectory);
                string fileName = System.IO.Path.Combine(ResultDirectory, $"Design_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = System.IO.File.OpenWrite(fileName);
                data.SaveTo(stream);
                Console.WriteLine($"[保存] 渲染图已保存至 {fileName}");
            }
            
            // 2. 转换 ZPL 协议指令 (包含 Atkinson 抖动优化)
            var protocol = new ZplProtocol();
            byte[] cmd = protocol.GenerateImageCommand(bitmap, 0, 0, DitheringMode.Atkinson);
            
            // 3. 提交到打印机管理器
            await _printerManager.ExecuteAsync(address, "TCP", "ZPL", async p => {
                await p.SendAsync(cmd);
            });
            
            Console.WriteLine($"[✓] 打印任务已发送至 {address}");
        }
    }
}
