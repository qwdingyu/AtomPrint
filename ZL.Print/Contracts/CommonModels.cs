using System;
using System.Collections.Generic;

namespace ZL.Print.Contracts
{
    /// <summary>
    /// 扫描发现出的设备基本信息
    /// </summary>
    public class DeviceInfo
    {
        /// <summary>设备显示名称</summary>
        public string Name { get; set; } = string.Empty;
        
        /// <summary>物理连接地址</summary>
        public string Address { get; set; } = string.Empty;
        
        /// <summary>连接类型 (tcp/usb/serial)</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>建议协议（ZPL/TSPL/ESC/POS）</summary>
        public string Protocol { get; set; } = string.Empty;
    }

    /// <summary>
    /// 打印机连接池状态摘要
    /// </summary>
    public class PrinterPoolInfo
    {
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Protocol { get; set; } = string.Empty;
        public string PoolKey { get; set; } = string.Empty;
        public bool IsOpen { get; set; }
        public DateTime LastUsed { get; set; }
        public PrinterStatus Status { get; set; } = PrinterStatus.Ready;
        public int TotalJobs { get; set; }
        public int ReconnectCount { get; set; }
        public int TransportFailureCount { get; set; }
        public int ConsecutiveTransportFailures { get; set; }
        public DateTime? LastConnectedAtUtc { get; set; }
        public DateTime? LastTransportFailureAtUtc { get; set; }
        public string LastTransportFailureMessage { get; set; } = string.Empty;
        
        /// <summary>
        /// 归一化后的高级健康摘要 (中文)
        /// </summary>
        public string HealthSummary { get; set; } = string.Empty;
    }

    /// <summary>
    /// 设备指令兼容性报告，用于质量反馈与改进
    /// </summary>
    public class CompatibilityReport
    {
        public string Protocol { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Firmware { get; set; } = string.Empty;
        public string ConnectionType { get; set; } = string.Empty;
        public string Vendor { get; set; } = string.Empty;
        public int ProbeLevel { get; set; }
        public List<CommandTestResult> CommandTests { get; set; } = new List<CommandTestResult>();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public string Environment { get; set; } = "Unknown";
    }

    public class CommandTestResult
    {
        public string Command { get; set; } = string.Empty;
        public bool Success { get; set; }
        public string Error { get; set; } = string.Empty;

        public long ResponseTime { get; set; }
    }

    public enum ConnectionType
    {
        Network = 1,
        Serial = 2,
        UsbDirect = 3,
        UsbDriver = UsbDirect, // 兼容旧代码
        Driver = 4,
        File = 5,
        Other = 0
    }
}
