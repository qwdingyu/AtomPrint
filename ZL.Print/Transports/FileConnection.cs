using System;
using System.IO;
using System.Runtime.InteropServices;
using ZL.Print.Contracts;

namespace ZL.Print.Transports
{
    /// <summary>
    /// File-based connection, primarily for Linux USB printers (e.g., /dev/usb/lp0).
    /// </summary>
    public class FileConnection : IConnection
    {
        private FileStream? _stream;
        private readonly string _filePath;

        public string ConnectionString => $"file://{_filePath}";

        public bool IsOpen => _stream != null;

        /// <summary>
        /// Creates a connection to a file device.
        /// On Linux, USB printers typically map to /dev/usb/lp0, /dev/usb/lp1, etc.
        /// </summary>
        /// <param name="filePath">Path to the device file (e.g., "/dev/usb/lp0")</param>
        public FileConnection(string filePath)
        {
            _filePath = filePath;
        }

        public void Open()
        {
            if (IsOpen) return;
            
            // 核心修复：严格验证文件/设备是否存在
            // 对于设备文件（/dev/usb/lp0），必须预先存在
            // 对于普通文件路径，如果用于测试输出可以创建，但需明确区分
            bool isDevicePath = _filePath.StartsWith("/dev/") || _filePath.StartsWith("USB");
            
            if (!File.Exists(_filePath))
            {
                // 如果是设备路径且不存在，立即失败
                if (isDevicePath)
                {
                    throw new FileNotFoundException($"Device file '{_filePath}' not found. Make sure the printer is connected and you have permissions.");
                }
                
                // 如果是普通文件路径（测试用），检查父目录是否存在
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    throw new DirectoryNotFoundException($"Output directory '{dir}' does not exist for test file '{_filePath}'.");
                }
                
                // 对于测试文件，尝试创建并立即关闭以验证权限
                try
                {
                    using var test = File.Create(_filePath);
                    // 验证可写性
                }
                catch (Exception ex)
                {
                    throw new IOException($"Cannot create test output file '{_filePath}'. Check permissions.", ex);
                }
            }

            // 打开文件流用于读写
            try 
            {
                var mode = isDevicePath ? FileMode.Open : FileMode.OpenOrCreate;
                _stream = new FileStream(_filePath, mode, FileAccess.ReadWrite, FileShare.ReadWrite);
            }
            catch (IOException ex)
            {
                throw new IOException($"Failed to open device '{_filePath}'. Check permissions (e.g., 'sudo usermod -a -G lp $USER').", ex);
            }
        }
        
        private bool IsDeviceFile(string path)
        {
             // On Linux everything is a file, so File.Exists usually returns true for /dev/usb/lp0 if it exists.
             // But sometimes strictly it's a character device.
             // We'll trust the try-catch block for now.
             // Simple existence check via Interop is overkill for this stage unless File.Exists fails.
             // On some .NET Core versions, File.Exists returns false for device files.
             return File.Exists(path) || Directory.Exists(Path.GetDirectoryName(path));
        }

        public void Close()
        {
            _stream?.Dispose();
            _stream = null;
        }

        public void Write(byte[] data)
        {
            if (!IsOpen) throw new InvalidOperationException("Connection is not open.");
            var stream = _stream ?? throw new InvalidOperationException("Connection is not open.");
            stream.Write(data, 0, data.Length);
            stream.Flush();
        }

        public byte[] Read()
        {
            return Read(2000);
        }

        public byte[] Read(int timeoutMs)
        {
            if (!IsOpen) throw new InvalidOperationException("Connection is not open.");
            var stream = _stream ?? throw new InvalidOperationException("Connection is not open.");
            
            // Reading from /dev/usb/lp0 can be blocking.
            // We need to be careful.
            
            if (stream.CanRead)
            {
                 // Check partial available? FileStream doesn't expose DataAvailable like NetworkStream.
                 // We might need to just try read with a short timeout?
                 // Since FileStream.Read blocks, implementing a timeout is tricky without async or specialized IO.
                 // For "Fire and Forget" this is fine. For status reading, it might block forever if no data sends back.
                 
                 // Strategy: Use a Task with timeout for reading?
                 // Or simple check: typically USB printers only send data when queried found.
                 
                 byte[] buffer = new byte[1024];
                 // Warning: This IS blocking if nothing is there.
                 // To support status read properly on Linux files, we might need 'poll' syscall or non-blocking IO.
                 // For MVP, we simply try ReadAsync with timeout logic.
                 
                 var task = stream.ReadAsync(buffer, 0, buffer.Length);
                 if (task.Wait(timeoutMs))
                 {
                     int bytesRead = task.Result;
                     if (bytesRead > 0)
                     {
                         byte[] result = new byte[bytesRead];
                         Array.Copy(buffer, result, bytesRead);
                         return result;
                     }
                 }
            }
            
            return new byte[0];
        }

        public ConnectionType GetConnectionType() => ConnectionType.UsbDirect;

        public void Dispose()
        {
            Close();
        }
    }
}
