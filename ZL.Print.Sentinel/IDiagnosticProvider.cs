using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using ZL.Print.Contracts; // Reference Core Contracts
using ZL.Print.Sentinel.Core;

namespace ZL.Print.Sentinel.Contracts
{
    /// <summary>
    /// 诊断能力提供者接口 - 定义了工业打印机的诊断标准
    /// 每个协议(ZPL/TSPL/CPCL/ESC/POS)都应实现此接口
    /// </summary>
    public interface IDiagnosticProvider
    {
        /// <summary>
        /// 协议名称 (ZPL/TSPL/CPCL/ESCPOS)
        /// </summary>
        string ProtocolName { get; }

        /// <summary>
        /// 获取该协议的诊断能力声明
        /// 用于前端动态显示/隐藏功能模块
        /// </summary>
        DiagnosticCapability GetCapabilities();
        
        /// <summary>
        /// 探测设备能力等级
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>探测到的上下文信息</returns>
        Task<DiagnosticContext> ProbeCapabilitiesAsync(IConnection connection);

        // ==================== 核心诊断功能 ====================

        /// <summary>
        /// 提取设备指纹信息 (序列号、固件版本、内存状态等)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>设备指纹数据</returns>
        Task<DeviceFingerprint> GetFingerprintAsync(IConnection connection);

        /// <summary>
        /// 获取传感器实时状态 (介质、碳带、温度、开盖等)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>传感器状态数据</returns>
        Task<SensorStatus> GetSensorStatusAsync(IConnection connection);

        /// <summary>
        /// 读取打印机里程表 (累计打印长度、标签数、切刀次数等)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>里程表数据</returns>
        Task<OdometerData> GetOdometerAsync(IConnection connection);

        /// <summary>
        /// 执行完整诊断 - 一次性获取所有支持的诊断信息
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>完整的诊断结果</returns>
        Task<DiagnosticResult> RunFullDiagnosticAsync(IConnection connection);

        // ==================== 维护操作 ====================

        /// <summary>
        /// 执行传感器自动校准
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>是否成功</returns>
        Task<bool> CalibrateAsync(IConnection connection);

        /// <summary>
        /// 触发打印机自检 (打印测试页)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>是否成功</returns>
        Task<bool> SelfTestAsync(IConnection connection);

        /// <summary>
        /// 恢复出厂设置
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>是否成功</returns>
        Task<bool> FactoryResetAsync(IConnection connection);

        /// <summary>
        /// 清空打印机缓存/队列
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>是否成功</returns>
        Task<bool> ClearBufferAsync(IConnection connection);

        // ==================== 高级功能 ====================

        /// <summary>
        /// 执行原始协议指令 (用于高级调试)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <param name="command">原始指令字符串</param>
        /// <param name="isHex">是否为十六进制模式</param>
        /// <param name="timeoutMs">超时时间(毫秒)</param>
        /// <returns>指令执行结果</returns>
        Task<RawCommandResult> ExecuteRawCommandAsync(
            IConnection connection, 
            string command, 
            bool isHex = false, 
            int timeoutMs = 2000);

        /// <summary>
        /// 获取打印机配置快照 (用于备份/克隆)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>配置数据的字典</returns>
        Task<Dictionary<string, string>> GetConfigurationSnapshotAsync(IConnection connection);

        /// <summary>
        /// 列出打印机内部存储的资源 (字体、图片、表单等)
        /// </summary>
        /// <param name="connection">已建立的打印机连接</param>
        /// <returns>资源列表</returns>
        Task<List<StoredResource>> ListStoredResourcesAsync(IConnection connection);
    }

    /// <summary>
    /// 打印机内部存储的资源信息
    /// </summary>
    public class StoredResource
    {
        /// <summary>资源名称</summary>
        public string Name { get; set; } = string.Empty;
        
        /// <summary>资源类型 (Font/Image/Form/Template)</summary>
        public string Type { get; set; } = string.Empty;
        
        /// <summary>大小 (字节)</summary>
        public long Size { get; set; }
        
        /// <summary>存储位置 (RAM/Flash/Card)</summary>
        public string Location { get; set; } = string.Empty;
    }
}
