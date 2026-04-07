using System;
using System.IO;
using System.Runtime.InteropServices;
using ZL.Print.Contracts;

namespace ZL.Print.Transports
{
    public class WinSpoolConnection : IConnection
    {
        private readonly string _printerName;
        private IntPtr _hPrinter = IntPtr.Zero;

        public string ConnectionString => $"winspool://{_printerName}";
        public bool IsOpen => _hPrinter != IntPtr.Zero;

        public WinSpoolConnection(string printerName)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                throw new PlatformNotSupportedException("WinSpoolConnection is only supported on Windows.");
            }
            _printerName = printerName;
        }

        public void Open()
        {
            if (IsOpen) return;
            if (!OpenPrinter(_printerName.Normalize(), out _hPrinter, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException($"Failed to open printer '{_printerName}'. Error code: {error}");
            }
        }

        public void Close()
        {
            if (_hPrinter != IntPtr.Zero)
            {
                ClosePrinter(_hPrinter);
                _hPrinter = IntPtr.Zero;
            }
        }

        public void Write(byte[] data)
        {
            if (!IsOpen) throw new InvalidOperationException("Connection is not open.");
            if (data == null || data.Length == 0) return;

            int dwCount = data.Length;
            int dwWritten = 0;

            var di = new DOCINFOA
            {
                pDocName = "ZL.Print Direct Job",
                pDataType = "RAW"
            };

            var docStarted = false;
            var pageStarted = false;
            try
            {
                if (!StartDocPrinter(_hPrinter, 1, di))
                {
                    throw new IOException($"Failed to start print job via WinSpool. Error code: {Marshal.GetLastWin32Error()}");
                }
                docStarted = true;

                if (!StartPagePrinter(_hPrinter))
                {
                    throw new IOException($"Failed to start print page via WinSpool. Error code: {Marshal.GetLastWin32Error()}");
                }
                pageStarted = true;

                IntPtr pBytes = IntPtr.Zero;
                try
                {
                    pBytes = Marshal.AllocCoTaskMem(dwCount);
                    Marshal.Copy(data, 0, pBytes, dwCount);

                    bool success = WritePrinter(_hPrinter, pBytes, dwCount, out dwWritten);
                    if (!success)
                    {
                        throw new IOException($"Failed to write data via WinSpool. Error code: {Marshal.GetLastWin32Error()}");
                    }

                    if (dwWritten != dwCount)
                    {
                        throw new IOException($"Partial WinSpool write detected. Expected={dwCount}, Written={dwWritten}.");
                    }
                }
                finally
                {
                    if (pBytes != IntPtr.Zero)
                    {
                        Marshal.FreeCoTaskMem(pBytes);
                    }
                }
            }
            finally
            {
                if (pageStarted)
                {
                    EndPagePrinter(_hPrinter);
                }

                if (docStarted)
                {
                    EndDocPrinter(_hPrinter);
                }
            }
        }

        public byte[] Read()
        {
            // WinSpool is typically write-only for RAW jobs unless using Bidirectional pipes which is complex.
            // For simple implementation, we return empty or throw.
            // TODO: Implement ReadPrinter for status if supported by driver.
            return new byte[0];
        }

        public byte[] Read(int timeoutMs)
        {
            return new byte[0];
        }

        public ConnectionType GetConnectionType() => ConnectionType.UsbDriver;

        public void Dispose()
        {
            Close();
        }

        #region P/Invoke
        [StructLayout(LayoutKind.Sequential)]
        public class DOCINFOA
        {
            [MarshalAs(UnmanagedType.LPStr)] public string? pDocName;
            [MarshalAs(UnmanagedType.LPStr)] public string? pOutputFile;
            [MarshalAs(UnmanagedType.LPStr)] public string? pDataType;
        }

        [DllImport("winspool.Drv", EntryPoint = "OpenPrinterA", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool OpenPrinter([MarshalAs(UnmanagedType.LPStr)] string szPrinter, out IntPtr hPrinter, IntPtr pd);

        [DllImport("winspool.Drv", EntryPoint = "ClosePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", EntryPoint = "StartDocPrinterA", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool StartDocPrinter(IntPtr hPrinter, int level, [In, MarshalAs(UnmanagedType.LPStruct)] DOCINFOA di);

        [DllImport("winspool.Drv", EntryPoint = "EndDocPrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool EndDocPrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", EntryPoint = "StartPagePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool StartPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", EntryPoint = "EndPagePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool EndPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.Drv", EntryPoint = "WritePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        public static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);
        #endregion
    }
}
