using System;
using System.Collections.Generic;

using ZL.Print.Contracts;

namespace ZL.Print.Sentinel.Contracts
{
    /// <summary>
    /// 状态严重程度
    /// </summary>
    public enum StatusSeverity
    {
        /// <summary>健康/就绪</summary>
        Healthy = 0,
        /// <summary>警告 (不影响打印但需注意，如低碳带)</summary>
        Warning = 1,
        /// <summary>严重错误 (无法打印，如缺纸、打印头打开)</summary>
        Critical = 2,
        /// <summary>未知</summary>
        Unknown = 3
    }

    /// <summary>
    /// 诊断数据可用性
    /// 用于区分“有值”“不支持”“暂不可用”“超时”。
    /// </summary>
    public enum DataAvailability
    {
        /// <summary>数据可用且有效</summary>
        Available = 0,
        /// <summary>协议或设备明确不支持</summary>
        Unsupported = 1,
        /// <summary>当前不可用（链路抖动/解析失败/无响应）</summary>
        Unavailable = 2,
        /// <summary>查询超时</summary>
        Timeout = 3
    }

    /// <summary>
    /// 诊断结果的统一数据模型
    /// </summary>
    public class DiagnosticResult
    {
        public string Protocol { get; set; } = string.Empty;
        public DeviceFingerprint Fingerprint { get; set; } = new DeviceFingerprint();
        public SensorStatus Sensors { get; set; } = new SensorStatus();
        public OdometerData Odometer { get; set; } = new OdometerData();
        public DiagnosticCapability Capabilities { get; set; } = new DiagnosticCapability();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public Dictionary<string, string> RawData { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// 设备指纹信息 - 设备的"数字身份证"
    /// </summary>
    public class DeviceFingerprint
    {
        /// <summary>序列号/主板ID</summary>
        public string SerialNumber { get; set; } = string.Empty;
        
        /// <summary>固件版本</summary>
        public string FirmwareVersion { get; set; } = string.Empty;
        
        /// <summary>固件编译日期</summary>
        public string FirmwareBuildDate { get; set; } = string.Empty;
        
        /// <summary>设备型号</summary>
        public string ModelName { get; set; } = string.Empty;
        
        /// <summary>内存信息</summary>
        public MemoryInfo Memory { get; set; } = new MemoryInfo();
        
        /// <summary>打印分辨率 (DPI)</summary>
        public int Resolution { get; set; }
        
        /// <summary>打印宽度 (点数)</summary>
        public int PrintWidth { get; set; }
    }

    /// <summary>
    /// 内存状态信息
    /// </summary>
    public class MemoryInfo
    {
        /// <summary>总内存 (KB)</summary>
        public long TotalMemory { get; set; }
        
        /// <summary>可用内存 (KB)</summary>
        public long AvailableMemory { get; set; }
        
        /// <summary>Flash总容量 (KB)</summary>
        public long TotalFlash { get; set; }
        
        /// <summary>Flash可用空间 (KB)</summary>
        public long AvailableFlash { get; set; }
    }

    /// <summary>
    /// 传感器实时状态
    /// </summary>
    public class SensorStatus
    {
        /// <summary>介质传感器 (纸张/标签)</summary>
        public SensorReading MediaSensor { get; set; } = new SensorReading();
        
        /// <summary>碳带传感器</summary>
        public SensorReading RibbonSensor { get; set; } = new SensorReading();
        
        /// <summary>打印头温度</summary>
        public TemperatureReading HeadTemperature { get; set; } = new TemperatureReading();
        
        /// <summary>打印头是否打开</summary>
        public bool IsHeadOpen { get; set; }
        
        /// <summary>是否缺纸</summary>
        public bool IsPaperOut { get; set; }
        
        /// <summary>是否缺碳带</summary>
        public bool IsRibbonOut { get; set; }
        
        /// <summary>是否暂停</summary>
        public bool IsPaused { get; set; }

        /// <summary>归一化后的总体状态描述 (中文)</summary>
        public string Summary { get; set; } = "未知";

        /// <summary>总体的严重程度</summary>
        public StatusSeverity Severity { get; set; } = StatusSeverity.Unknown;

        /// <summary>原始错误码 (协议特定)</summary>
        public string ErrorCode { get; set; } = string.Empty;

        /// <summary>当前状态数据可用性</summary>
        public DataAvailability Availability { get; set; } = DataAvailability.Unavailable;
    }

    /// <summary>
    /// 传感器读数
    /// </summary>
    public class SensorReading
    {
        /// <summary>传感器名称</summary>
        public string Name { get; set; } = string.Empty;
        
        /// <summary>原始数值</summary>
        public int RawValue { get; set; }
        
        /// <summary>状态描述</summary>
        public string Status { get; set; } = "Unknown";
        
        /// <summary>是否正常</summary>
        public bool IsNormal { get; set; } = true;
    }

    /// <summary>
    /// 温度读数
    /// </summary>
    public class TemperatureReading
    {
        /// <summary>当前温度 (摄氏度)</summary>
        public int CurrentTemperature { get; set; }
        
        /// <summary>最高温度阈值</summary>
        public int MaxThreshold { get; set; }
        
        /// <summary>是否过热</summary>
        public bool IsOverheated { get; set; }
        
        /// <summary>温度状态 (Normal/Warning/Critical)</summary>
        public string Status { get; set; } = "Normal";
    }

    /// <summary>
    /// 里程表数据 - 设备使用统计
    /// </summary>
    public class OdometerData
    {
        /// <summary>累计打印长度 (英寸)</summary>
        public long TotalPrintedLength { get; set; }
        
        /// <summary>累计打印标签数</summary>
        public long TotalLabelCount { get; set; }
        
        /// <summary>切刀累计次数</summary>
        public long CutterCount { get; set; }
        
        /// <summary>打印头使用时长 (小时)</summary>
        public double HeadUsageHours { get; set; }
        
        /// <summary>上次重置时间</summary>
        public DateTime? LastResetTime { get; set; }
        
        /// <summary>是否接近维护周期</summary>
        public bool IsMaintenanceDue { get; set; }

        /// <summary>里程数据可用性</summary>
        public DataAvailability Availability { get; set; } = DataAvailability.Unavailable;
    }

    /// <summary>
    /// 诊断能力声明 - 标识该协议支持哪些诊断功能
    /// </summary>
    public class DiagnosticCapability
    {
        /// <summary>协议名称</summary>
        public string ProtocolName { get; set; } = string.Empty;
        
        /// <summary>是否支持设备指纹提取</summary>
        public bool SupportsFingerprint { get; set; }
        
        /// <summary>是否支持传感器监测</summary>
        public bool SupportsSensorMonitor { get; set; }
        
        /// <summary>是否支持里程表读取</summary>
        public bool SupportsOdometer { get; set; }
        
        /// <summary>是否支持传感器校准</summary>
        public bool SupportsCalibration { get; set; }
        
        /// <summary>是否支持自检打印</summary>
        public bool SupportsSelfTest { get; set; }
        
        /// <summary>是否支持配置备份/还原</summary>
        public bool SupportsConfigBackup { get; set; }
        
        /// <summary>是否支持固件升级</summary>
        public bool SupportsFirmwareUpgrade { get; set; }
        
        /// <summary>支持的原始指令列表</summary>
        public List<string> SupportedCommands { get; set; } = new List<string>();
    }

    /// <summary>
    /// 原始指令执行结果
    /// </summary>
    public class RawCommandResult
    {
        /// <summary>发送的指令</summary>
        public string Command { get; set; } = string.Empty;
        
        /// <summary>是否为十六进制模式</summary>
        public bool IsHexMode { get; set; }
        
        /// <summary>打印机响应 (ASCII或HEX字符串)</summary>
        public string Response { get; set; } = string.Empty;
        
        /// <summary>原始字节数据</summary>
        public byte[] RawBytes { get; set; } = Array.Empty<byte>();
        
        /// <summary>执行是否成功</summary>
        public bool Success { get; set; }
        
        /// <summary>错误信息</summary>
        public string ErrorMessage { get; set; } = string.Empty;
        
        /// <summary>执行耗时 (毫秒)</summary>
        public long ElapsedMilliseconds { get; set; }
    }
}
