using System;
using SkiaSharp;
using System.Text;
using ZL.Print.Contracts;

namespace ZL.Print.Protocols.Cpcl
{
    public class CpclProtocol : IPrinterProtocol
    {
        public string ProtocolName => "CPCL";

        public byte[] GetStatusCommand()
        {
            return Encoding.ASCII.GetBytes("! U1 getvar \"media.status\"\r\n");
        }

        public PrinterStatus ParseStatus(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0)
                return PrinterStatus.Unknown;

            string response = Encoding.ASCII.GetString(receivedData).ToLower();
            var status = PrinterStatus.Ready;

            if (response.Contains("paper out") || response.Contains("gap"))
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
            
            StringBuilder sb = new StringBuilder();
            // Standard CPCL Header: Offset, Horizontal DPI, Vertical DPI, Height, Quantity
            sb.Append($"! 0 200 200 {height} 1\r\n");
            sb.Append($"EG {bytesPerRow} {height} {x} {y} ");

            string hexData = ZL.Print.Core.ImageToolkit.ToHexStream(image, dithering);
            sb.Append(hexData);
            sb.Append("\r\nFORM\r\nPRINT\r\n");
            
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        public byte[] GenerateImageCommand(byte[] bgraPixels, int width, int height, int x, int y, DitheringMode dithering = DitheringMode.None)
        {
            int bytesPerRow = (width + 7) / 8;
            
            StringBuilder sb = new StringBuilder();
            sb.Append($"! 0 200 200 {height} 1\r\n");
            sb.Append($"EG {bytesPerRow} {height} {x} {y} ");

            string hexData = ZL.Print.Core.ImageToolkit.ToHexStream(bgraPixels, width, height, dithering);
            sb.Append(hexData);
            sb.Append("\r\nFORM\r\nPRINT\r\n");
            
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        public byte[] GetOdometerCommand()
        {
            return Encoding.ASCII.GetBytes("! U1 getvar \"device.odometer\"\r\n");
        }

        public long ParseOdometer(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0) return 0;
            try
            {
                string resp = Encoding.ASCII.GetString(receivedData).ToLower();
                int start = resp.IndexOf(":");
                if (start > 0)
                {
                    string valPart = resp.Substring(start + 1).Replace("\"", "").Trim();
                    if (long.TryParse(valPart, out long val))
                    {
                        return (long)(val * 0.125);
                    }
                }
            }
            catch { }
            return 0;
        }

        public void Dispose() { }
    }
}
