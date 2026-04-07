using System;
using System.Text;
using System.Threading.Tasks;
using ZL.Print.Contracts;

namespace ZL.Print.Core
{
    public class Printer : IPrinter
    {
        private readonly IConnection _connection;
        private readonly IPrinterProtocol _protocol;
        private readonly Encoding _encoding;
        private readonly Resilience.ResilienceEngine _resilience;

        public IConnection Connection => _connection;
        public IPrinterProtocol Protocol => _protocol;

        public Printer(IConnection connection, IPrinterProtocol protocol) 
            : this(connection, protocol, Encoding.UTF8)
        {
        }

        public Printer(IConnection connection, IPrinterProtocol protocol, Encoding encoding)
        {
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
            _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            _encoding = encoding;
            _resilience = new Resilience.ResilienceEngine(new Resilience.DefaultResiliencePolicy());
        }

        public void Connect()
        {
            if (!_connection.IsOpen)
            {
                _connection.Open();
            }
        }

        public void Disconnect()
        {
            if (_connection.IsOpen)
            {
                _connection.Close();
            }
        }

        public void Send(byte[] command)
        {
            // 通过韧性引擎执行，具备自动重连和自愈能力
            _resilience.ExecuteAsync(() => 
            {
                if (!_connection.IsOpen) Connect();
                _connection.Write(command);
                return Task.CompletedTask;
            }, _connection).GetAwaiter().GetResult();
        }

        public void Send(string command)
        {
            if (string.IsNullOrEmpty(command)) return;
            var bytes = _encoding.GetBytes(command);
            Send(bytes);
        }

        public async Task SendAsync(byte[] command)
        {
            await _resilience.ExecuteAsync(async () => 
            {
                if (!_connection.IsOpen) Connect();
                _connection.Write(command);
                await Task.CompletedTask;
            }, _connection);
        }

        public async Task SendAsync(string command)
        {
            if (string.IsNullOrEmpty(command)) return;
            var bytes = _encoding.GetBytes(command);
            await SendAsync(bytes);
        }

        /// <summary>
        /// (边缘渲染) 将文本作为图像发送。
        /// 这是解决中文字符缺失、打印机内置字库不兼容的终极保底方案。
        /// </summary>
        public void SendAsImage(string text, string fontName, float fontSize, int x, int y, bool isBold = false)
        {
            using (var bmp = EdgeRenderer.RenderText(text, fontName, fontSize, isBold))
            {
                byte[] cmd = _protocol.GenerateImageCommand(bmp, x, y);
                Send(cmd);
            }
        }

        public PrinterStatus GetStatus()
        {
            if (!_connection.IsOpen) return PrinterStatus.Unknown;

            try
            {
                // Clear buffer
                _connection.Read(10); 
                
                // Send Status command
                byte[] cmd = _protocol.GetStatusCommand();
                Send(cmd);
                
                // Read response
                var responseBytes = _connection.Read(500); // 500ms timeout
                
                // Let protocol parse it
                return _protocol.ParseStatus(responseBytes);
            }
            catch
            {
                return PrinterStatus.Unknown;
            }
        }

        public void Dispose()
        {
            _connection?.Dispose();
        }
    }
}
