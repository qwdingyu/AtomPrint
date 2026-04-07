using System;
using SkiaSharp;
using System.Text;
using ZL.Print.Contracts;

namespace ZL.Print.Protocols.EscPos
{
    public class EscPosProtocol : IPrinterProtocol
    {
        public string ProtocolName => "ESC/POS";

        public byte[] GetStatusCommand()
        {
            return new byte[] { 0x10, 0x04, 0x04 }; 
        }

        public PrinterStatus ParseStatus(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0)
                return PrinterStatus.Unknown;

            byte statusByte = receivedData[0];
            var status = PrinterStatus.Ready;

            if ((statusByte & 0x60) != 0)
            {
                status |= PrinterStatus.PaperOut;
            }
            
            if ((status & PrinterStatus.PaperOut) != 0)
            {
                status &= ~PrinterStatus.Ready;
            }

            return status;
        }

        public byte[] GenerateImageCommand(SKBitmap image, int x, int y, DitheringMode dithering = DitheringMode.None)
        {
            int width = image.Width;
            int height = image.Height;
            int bytesPerRow = (width + 7) / 8;
            byte[] bmpData = ZL.Print.Core.ImageToolkit.ToMonochromeBytes(image, dithering);

            return BuildEscPosCommand(bmpData, width, height, bytesPerRow, x, y);
        }

        public byte[] GenerateImageCommand(byte[] bgraPixels, int width, int height, int x, int y, DitheringMode dithering = DitheringMode.None)
        {
            int bytesPerRow = (width + 7) / 8;
            byte[] bmpData = ZL.Print.Core.ImageToolkit.ToMonochromeBytes(bgraPixels, width, height, dithering);
            
            return BuildEscPosCommand(bmpData, width, height, bytesPerRow, x, y);
        }

        private byte[] BuildEscPosCommand(byte[] bmpData, int width, int height, int bytesPerRow, int x, int y)
        {
            byte[] init = new byte[] { 0x1B, 0x40 }; // ESC @ (Initialize)
            byte[] header = new byte[] { 0x1D, 0x76, 0x30, 0x00 };
            
            byte xL = (byte)(bytesPerRow & 0xFF);
            byte xH = (byte)((bytesPerRow >> 8) & 0xFF);
            byte yL = (byte)(height & 0xFF);
            byte yH = (byte)((height >> 8) & 0xFF);
            
            byte[] size = new byte[] { xL, xH, yL, yH };

            byte[] posCmd = new byte[0];
            if (x > 0 || y > 0)
            {
                byte posL = (byte)(x & 0xFF);
                byte posH = (byte)((x >> 8) & 0xFF);
                posCmd = new byte[] { 0x1B, 0x24, posL, posH }; 
            }
            
            byte[] packet = new byte[init.Length + posCmd.Length + header.Length + size.Length + bmpData.Length];
            int offset = 0;
            
            Array.Copy(init, 0, packet, offset, init.Length);
            offset += init.Length;

            if (posCmd.Length > 0)
            {
                Array.Copy(posCmd, 0, packet, offset, posCmd.Length);
                offset += posCmd.Length;
            }
            
            Array.Copy(header, 0, packet, offset, header.Length);
            offset += header.Length;
            
            Array.Copy(size, 0, packet, offset, size.Length);
            offset += size.Length;
            
            Array.Copy(bmpData, 0, packet, offset, bmpData.Length);
            
            return packet;
        }

        public byte[] GetOdometerCommand()
        {
            return new byte[0];
        }

        public long ParseOdometer(byte[] receivedData)
        {
            return 0;
        }

        public void Dispose() { }
    }
}
