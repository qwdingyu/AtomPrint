using System;
using System.Collections.Generic;

using ZL.Print.Contracts;
using ZL.Print.Sentinel.Contracts;

namespace ZL.Print.Sentinel.Core
{
    /// <summary>
    /// 诊断指令能力等级
    /// 根据行业实际情况,将指令分为三个等级
    /// </summary>
    public enum DiagnosticCapabilityLevel
    {
        /// <summary>
        /// Level 1: 基础打印 - 所有打印机都支持
        /// </summary>
        Basic = 1,

        /// <summary>
        /// Level 2: 实时状态 - 约70%的打印机支持
        /// 包括: ~HS, DLE EOT, <ESC>!? 等状态查询
        /// </summary>
        RealtimeStatus = 2,

        /// <summary>
        /// Level 3: 高级诊断 - 约40%的打印机支持(仅限中高端机型)
        /// 包括: 里程表、序列号、SGD指令、配置备份等
        /// </summary>
        AdvancedDiagnostic = 3
    }

    /// <summary>
    /// 诊断指令定义
    /// </summary>
    public class DiagnosticCommand
    {
        /// <summary>指令名称</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>指令描述</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>原始指令字节或文本</summary>
        public string RawCommand { get; set; } = string.Empty;

        /// <summary>能力等级</summary>
        public DiagnosticCapabilityLevel Level { get; set; }

        /// <summary>预期响应超时(毫秒)</summary>
        public int TimeoutMs { get; set; } = 1000;

        /// <summary>是否需要换行符</summary>
        public bool RequiresCRLF { get; set; } = true;

        /// <summary>厂家特定标识(可选)</summary>
        public List<string> VendorTags { get; set; } = new List<string>();
    }

    /// <summary>
    /// 连接方式枚举
    /// </summary>


    /// <summary>
    /// 诊断上下文 - 包含连接方式、设备特征等信息
    /// </summary>
    public class DiagnosticContext
    {
        /// <summary>连接方式</summary>
        public ConnectionType ConnectionType { get; set; }

        /// <summary>是否支持双向通讯</summary>
        public bool SupportsBidirectional { get; set; } = true;

        /// <summary>检测到的厂家标识</summary>
        public string DetectedVendor { get; set; } = string.Empty;

        /// <summary>设备型号</summary>
        public string DeviceModel { get; set; } = string.Empty;

        /// <summary>已探测的能力等级</summary>
        public DiagnosticCapabilityLevel ProbeLevel { get; set; } = DiagnosticCapabilityLevel.Basic;

        /// <summary>探测失败的指令列表</summary>
        public List<string> FailedCommands { get; set; } = new List<string>();
    }

    /// <summary>
    /// 增强的诊断能力声明
    /// </summary>
    public class EnhancedDiagnosticCapability : DiagnosticCapability
    {
        /// <summary>支持的指令列表(带等级)</summary>
        public List<DiagnosticCommand> Commands { get; set; } = new List<DiagnosticCommand>();

        /// <summary>推荐的连接方式</summary>
        public List<ConnectionType> RecommendedConnections { get; set; } = new List<ConnectionType>();

        /// <summary>已知的厂家兼容性问题</summary>
        public Dictionary<string, string> KnownIssues { get; set; } = new Dictionary<string, string>();

        /// <summary>是否需要能力探测</summary>
        public bool RequiresProbing { get; set; } = true;
    }

    /// <summary>
    /// 诊断策略 - 根据连接方式和设备特征选择合适的诊断方法
    /// </summary>
    public class DiagnosticStrategy
    {
        /// <summary>是否启用能力探测</summary>
        public bool EnableProbing { get; set; } = true;

        /// <summary>是否启用降级策略</summary>
        public bool EnableFallback { get; set; } = true;

        /// <summary>超时重试次数</summary>
        public int RetryCount { get; set; } = 2;

        /// <summary>全局指令超时时间 (毫秒)</summary>
        public int GlobalTimeoutMs { get; set; } = 2000;

        /// <summary>是否启用心跳监测</summary>
        public bool EnableHeartbeat { get; set; } = false;

        /// <summary>心跳间隔(秒)</summary>
        public int HeartbeatIntervalSeconds { get; set; } = 2;

        /// <summary>是否启用响应归一化</summary>
        public bool EnableResponseNormalization { get; set; } = true;
    }
}
