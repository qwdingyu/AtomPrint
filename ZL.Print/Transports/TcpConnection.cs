using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using ZL.Print.Contracts;

namespace ZL.Print.Transports
{
    public class TcpConnection : IConnection
    {
        private TcpClient? _client;
        private NetworkStream? _stream;
        private volatile bool _isOpen;
        private readonly string _ip;
        private readonly int _port;

        public string ConnectionString => $"tcp://{_ip}:{_port}";

        public bool IsOpen
        {
            get
            {
                if (!_isOpen)
                {
                    return false;
                }

                if (!IsSocketAlive())
                {
                    MarkDisconnected();
                    return false;
                }

                return true;
            }
        }

        public TcpConnection(string ip, int port = 9100)
        {
            _ip = ip;
            _port = port;
        }

        public void Open()
        {
            if (IsOpen) return;
            Close();

            var client = new TcpClient
            {
                NoDelay = true
            };

            var connectTask = client.ConnectAsync(_ip, _port);

            // 工业网桥严禁长时间同步等待，设置 3 秒连接超时
            if (!connectTask.Wait(3000))
            {
                try { client.Close(); } catch { }
                throw new TimeoutException($"Failed to connect to printer at {_ip}:{_port} within 3000ms");
            }

            if (connectTask.IsFaulted)
            {
                try { client.Close(); } catch { }
                throw new IOException($"Failed to connect to printer at {_ip}:{_port}.", connectTask.Exception?.GetBaseException());
            }

            // 核心防护：设置底层 Socket 的读写超时，防止因缓冲区满导致的 Write 永久挂死
            client.ReceiveTimeout = 2000;
            client.SendTimeout = 5000;
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

            var stream = client.GetStream();
            stream.ReadTimeout = 2000;
            stream.WriteTimeout = 5000;

            _client = client;
            _stream = stream;
            _isOpen = true;
        }

        public void Close()
        {
            try { _stream?.Dispose(); } catch { }
            try { _client?.Close(); } catch { }
            _client = null;
            _stream = null;
            _isOpen = false;
        }

        public void Write(byte[] data)
        {
            if (data == null || data.Length == 0) return;

            var stream = GetWritableStream();
            try
            {
                stream.Write(data, 0, data.Length);
                stream.Flush();
            }
            catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException)
            {
                MarkDisconnected();
                throw new IOException($"Failed to write to printer {_ip}:{_port}.", ex);
            }
        }

        public byte[] Read()
        {
            return Read(2000); // Default timeout
        }

        public byte[] Read(int timeoutMs)
        {
            var stream = GetReadableStream();

            if (timeoutMs <= 0 || !stream.CanRead)
            {
                return new byte[0];
            }

            // Wait for data
            var start = DateTime.UtcNow;
            while (!stream.DataAvailable)
            {
                if (!IsOpen)
                {
                    throw new IOException($"TCP connection {_ip}:{_port} has been closed.");
                }

                if ((DateTime.UtcNow - start).TotalMilliseconds > timeoutMs)
                {
                    return new byte[0]; // Timeout
                }
                Thread.Sleep(10);
            }

            // Read available
            using (var memoryStream = new System.IO.MemoryStream())
            {
                byte[] buffer = new byte[1024];
                do
                {
                    int read;
                    try
                    {
                        read = stream.Read(buffer, 0, buffer.Length);
                    }
                    catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException)
                    {
                        MarkDisconnected();
                        throw new IOException($"Failed to read from printer {_ip}:{_port}.", ex);
                    }

                    if (read == 0) break;
                    memoryStream.Write(buffer, 0, read);
                    // Short sleep to allow more data to arrive buffer
                    Thread.Sleep(10); 
                } while (stream.DataAvailable);
                
                return memoryStream.ToArray();
            }
        }

        private NetworkStream GetWritableStream()
        {
            if (!IsOpen || _stream == null)
            {
                throw new InvalidOperationException("Connection is not open.");
            }

            return _stream;
        }

        private NetworkStream GetReadableStream()
        {
            if (!IsOpen || _stream == null)
            {
                throw new InvalidOperationException("Connection is not open.");
            }

            return _stream;
        }

        private bool IsSocketAlive()
        {
            var client = _client;
            if (client == null || !client.Connected)
            {
                return false;
            }

            try
            {
                var socket = client.Client;
                return !(socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0);
            }
            catch
            {
                return false;
            }
        }

        private void MarkDisconnected()
        {
            Close();
        }

        public ConnectionType GetConnectionType() => ConnectionType.Network;

        public void Dispose()
        {
            Close();
        }
    }
}
