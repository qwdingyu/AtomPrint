using System;

namespace ZL.Print.Contracts
{
    /// <summary>
    /// Base interface for raw printer connections (Transport Layer).
    /// </summary>
    public interface IConnection : IDisposable
    {
        string ConnectionString { get; }
        
        bool IsOpen { get; }

        void Open();
        
        void Close();

        void Write(byte[] data);
        
        byte[] Read();

        /// <summary>
        /// Reads data with a timeout.
        /// </summary>
        byte[] Read(int timeoutMs);

        /// <summary>
        /// Gets the classification of this connection.
        /// </summary>
        ConnectionType GetConnectionType();
    }
}
