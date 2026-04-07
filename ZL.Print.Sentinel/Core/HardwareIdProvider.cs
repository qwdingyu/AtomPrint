using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ZL.Print.Sentinel.Core
{
    /// <summary>
    /// 硬件指纹提取器 - 零依赖实现
    /// 用于唯一标识物理运行环境
    /// </summary>
    public static class HardwareIdProvider
    {
        private static string? _cachedHwid;

        /// <summary>
        /// 获取当前系统的硬件指纹 (HWID)
        /// </summary>
        public static string GetHardwareId()
        {
            if (!string.IsNullOrEmpty(_cachedHwid)) return _cachedHwid!;

            try
            {
                var sb = new StringBuilder();

                // 1. 获取机器名称
                sb.Append(Environment.MachineName);

                // 2. 获取操作系统类型与版本
                sb.Append(RuntimeInformation.OSDescription);

                // 3. 获取第一个非回环网卡的 MAC 地址 (跨平台相对可靠)
                var mac = GetMacAddress();
                if (!string.IsNullOrEmpty(mac)) sb.Append(mac);

                // 4. 获取 CPU 核心数 (辅助差异化)
                sb.Append(Environment.ProcessorCount);

                // 计算 SHA256 哈希作为最终短 ID
                _cachedHwid = ComputeHash(sb.ToString());
                return _cachedHwid ?? string.Empty;
            }
            catch
            {
                return "FALLBACK-HWID-" + Environment.MachineName;
            }
        }

        private static string? GetMacAddress()
        {
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces();
                var firstNic = nics.FirstOrDefault(n => 
                    n.OperationalStatus == OperationalStatus.Up && 
                    n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    !n.Description.Contains("Virtual") &&
                    !n.Description.Contains("Pseudo"));

                return firstNic?.GetPhysicalAddress()?.ToString();
            }
            catch { return null; }
        }

        private static string ComputeHash(string input)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(input);
                var hash = sha.ComputeHash(bytes);
                
                // 取前 16 字节转为大写 Hex 字符串，作为易读的 HWID
                var sb = new StringBuilder();
                for (int i = 0; i < 16; i++)
                {
                    sb.Append(hash[i].ToString("X2"));
                    if (i % 4 == 3 && i < 15) sb.Append("-");
                }
                return sb.ToString();
            }
        }
    }
}
