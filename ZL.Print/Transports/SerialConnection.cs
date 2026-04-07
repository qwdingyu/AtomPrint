using System;
using System.IO;
using System.IO.Ports;
using System.Threading;
using ZL.Print.Contracts;
using System.Threading.Tasks;

namespace ZL.Print.Transports
{
    public class SerialConnection : IConnection
    {
        private SerialPort? _port;
        private readonly string _portName;
        private readonly int _baudRate;

        public string ConnectionString => $"serial://{_portName}:{_baudRate}";

        public bool IsOpen => _port?.IsOpen == true;

        public SerialConnection(string portName, int baudRate = 9600)
        {
            _portName = portName;
            _baudRate = baudRate;
        }

        public void Open()
        {
            if (IsOpen) return;

            var port = new SerialPort(_portName, _baudRate, Parity.None, 8, StopBits.One);

            // 工业核心指标：严禁同步死等。设置读写超时。
            port.ReadTimeout = 2000;
            port.WriteTimeout = 5000;
            port.Handshake = Handshake.None; // 默认不使用硬件流控，防止因线缆缺失 DTR/RTS 信号导致 Write 永久阻塞

            // 针对串口开启的超时保护 (某些损坏的驱动/映射会导致 Open() 永久挂死)
            var openTask = Task.Run(() => port.Open());
            if (!openTask.Wait(3000))
            {
                try { port.Dispose(); } catch { }
                throw new TimeoutException($"Serial port {_portName} open timeout (3000ms). Resource might be locked or damaged.");
            }

            if (openTask.IsFaulted)
            {
                try { port.Dispose(); } catch { }
                throw new IOException($"Failed to open serial port {_portName}.", openTask.Exception?.GetBaseException());
            }

            _port = port;
        }

        public void Close()
        {
            if (_port != null)
            {
                try
                {
                    if (_port.IsOpen)
                    {
                        _port.Close();
                    }
                }
                finally
                {
                    _port.Dispose();
                }
            }
            _port = null;
        }

        public void Write(byte[] data)
        {
            if (!IsOpen) throw new InvalidOperationException("Connection is not open.");
            var port = _port ?? throw new InvalidOperationException("Connection is not open.");
            try
            {
                port.Write(data, 0, data.Length);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is TimeoutException)
            {
                Close();
                throw new IOException($"Failed to write to serial port {_portName}.", ex);
            }
        }

        public byte[] Read()
        {
            return Read(2000);
        }

        public byte[] Read(int timeoutMs)
        {
            if (!IsOpen) throw new InvalidOperationException("Connection is not open.");
            var port = _port ?? throw new InvalidOperationException("Connection is not open.");

            try
            {
                // Simple spin wait for data availability
                // Note: SerialPort.ReadTimeout can also be used, but this aligns with the manual buffer approach.
                var start = DateTime.Now;
                while (port.BytesToRead == 0)
                {
                    if ((DateTime.Now - start).TotalMilliseconds > timeoutMs)
                        return new byte[0];
                    Thread.Sleep(50);
                }

                int bytes = port.BytesToRead;
                byte[] buffer = new byte[bytes];
                port.Read(buffer, 0, bytes);
                return buffer;
            }
            catch (TimeoutException)
            {
                return new byte[0];
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException)
            {
                Close();
                throw new IOException($"Failed to read from serial port {_portName}.", ex);
            }
        }

        public ConnectionType GetConnectionType() => ConnectionType.Serial;

        public void Dispose()
        {
            Close();
        }
    }
}
