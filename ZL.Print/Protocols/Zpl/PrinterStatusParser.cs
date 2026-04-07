using System;
using System.Linq;
using ZL.Print.Contracts;

namespace ZL.Print.Protocols.Zpl
{
    /// <summary>
    /// ZPL 打印机状态解析器
    /// 基于 Zebra ~HS (Host Status) 指令反馈进行深度解析。
    /// </summary>
    public static class PrinterStatusParser
    {
        public static PrinterStatus Parse(string response)
        {
            // Zebra ~HS 响应通常包含 3 行数据，以 <STX> 开头，<ETX> 结尾 (ASCII 0x02 / 0x03)
            // 第一行示例: <STX>030,0,0,0946,000,0,0,0,000,0,0,0<ETX>
            // 第二行示例: <STX>000,0,0,0,0,2,4,0,00000000,1,000<ETX>
            // 第三行示例: <STX>1234,0<ETX>
            
            var status = PrinterStatus.Ready;
            if (string.IsNullOrEmpty(response)) return PrinterStatus.Unknown;

            // 分隔响应行，过滤控制字符
            var lines = response.Split(new[] { '\r', '\n', '\x02', '\x03' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return PrinterStatus.Unknown;

            // --- 第一行解析 (通信与核心错误状态) ---
            var line1Parts = lines[0].Split(',');
            if (line1Parts.Length >= 3)
            {
                // Field 2: Paper Out Flag (0=正常, 1=缺纸)
                if (line1Parts[1] == "1") status |= PrinterStatus.PaperOut;

                // Field 3: Pause Flag (0=正常, 1=处于暂停状态)
                if (line1Parts[2] == "1") status |= PrinterStatus.Paused;

                // Field 5: Buffer Full (0=正常, 1=接收缓冲区已满)
                if (line1Parts.Length > 4 && line1Parts[4] == "1") status |= PrinterStatus.BufferFull;
            }

            // --- 第二行解析 (硬件与耗材状态) ---
            if (lines.Length > 1)
            {
                var line2Parts = lines[1].Split(',');
                if (line2Parts.Length >= 4)
                {
                    // Field 2: Head Up Flag (0=正常, 1=打印头开启/未锁紧)
                    if (line2Parts[1] == "1") status |= PrinterStatus.HeadOpen;

                    // Field 3: Ribbon Out Flag (0=正常, 1=色带用尽)
                    if (line2Parts[2] == "1") status |= PrinterStatus.RibbonOut;

                    // 关键修正：繁忙逻辑判定。
                    // ZPL 标准响应中，如果是 000 (或 0) 代表没有剩余待打标签，即不忙。
                    // 之前的条件判定了 "!=" ，由于模拟器返回可能是 "0"，导致被误判为忙。
                    if (line2Parts.Length > 9)
                    {
                        string labelsRemaining = line2Parts[9].Trim();
                        if (labelsRemaining != "0" && labelsRemaining != "000")
                        {
                            status |= PrinterStatus.Busy;
                        }
                    }
                }
            }
            
            // 逻辑处理：如果有任何严重错误（缺纸、头开、暂停），则移除 Ready 状态
            if ((status & (PrinterStatus.PaperOut | PrinterStatus.Paused | PrinterStatus.HeadOpen | PrinterStatus.RibbonOut)) != 0)
            {
                status &= ~PrinterStatus.Ready; 
            }

            return status;
        }
    }
}
