using System;

namespace ZL.Print.Contracts
{
    public interface IPrinter : IDisposable
    {
        IConnection Connection { get; }

        void Connect();
        
        void Disconnect();

        /// <summary>
        /// Sends raw command bytes to the printer.
        /// </summary>
        void Send(byte[] command);

        /// <summary>
        /// Sends a raw string command (automatically encoded).
        /// </summary>
        void Send(string command);
        
        System.Threading.Tasks.Task SendAsync(byte[] command);
        
        System.Threading.Tasks.Task SendAsync(string command);

        /// <summary>
        /// Checking current printer status (Paper Out, Head Open, etc.)
        /// </summary>
        PrinterStatus GetStatus();
    }
}
