using System;
using SkiaSharp;
using System.Text;
using ZL.Print.Contracts;

namespace ZL.Print.Protocols.Tspl
{
    public class TsplProtocol : IPrinterProtocol
    {
        public string ProtocolName => "TSPL";

        public byte[] GetStatusCommand()
        {
            return new byte[] { 0x1B, 0x21, 0x3F }; // ESC ! ?
        }

        public PrinterStatus ParseStatus(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0)
                return PrinterStatus.Unknown;

            byte statusByte = receivedData[0];
            var status = PrinterStatus.Ready;

            if ((statusByte & 0x01) != 0) status |= PrinterStatus.HeadOpen;
            if ((statusByte & 0x02) != 0) status |= PrinterStatus.PaperOut; 
            if ((statusByte & 0x04) != 0) status |= PrinterStatus.PaperOut;
            if ((statusByte & 0x08) != 0) status |= PrinterStatus.RibbonOut;
            if ((statusByte & 0x10) != 0) status |= PrinterStatus.Paused;

            if ((status & (PrinterStatus.PaperOut | PrinterStatus.HeadOpen | PrinterStatus.Paused | PrinterStatus.RibbonOut)) != 0)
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
            
            string header = $"CLS\r\nBITMAP {x},{y},{bytesPerRow},{height},0,";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            byte[] footerBytes = Encoding.ASCII.GetBytes("\r\nPRINT 1,1\r\n");
            
            byte[] command = new byte[headerBytes.Length + bmpData.Length + footerBytes.Length];
            Array.Copy(headerBytes, 0, command, 0, headerBytes.Length);
            Array.Copy(bmpData, 0, command, headerBytes.Length, bmpData.Length);
            Array.Copy(footerBytes, 0, command, headerBytes.Length + bmpData.Length, footerBytes.Length);
            
            return command; 
        }

        public byte[] GenerateImageCommand(byte[] bgraPixels, int width, int height, int x, int y, DitheringMode dithering = DitheringMode.None)
        {
            int bytesPerRow = (width + 7) / 8;
            byte[] bmpData = ZL.Print.Core.ImageToolkit.ToMonochromeBytes(bgraPixels, width, height, dithering);

            string header = $"CLS\r\nBITMAP {x},{y},{bytesPerRow},{height},0,";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            byte[] footerBytes = Encoding.ASCII.GetBytes("\r\nPRINT 1,1\r\n");
            
            byte[] command = new byte[headerBytes.Length + bmpData.Length + footerBytes.Length];
            Array.Copy(headerBytes, 0, command, 0, headerBytes.Length);
            Array.Copy(bmpData, 0, command, headerBytes.Length, bmpData.Length);
            Array.Copy(footerBytes, 0, command, headerBytes.Length + bmpData.Length, footerBytes.Length);
            
            return command;
        }

        public byte[] GetOdometerCommand()
        {
            return new byte[] { 0x7E, 0x21, 0x4F }; // ~ ! O
        }

        public long ParseOdometer(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0) return 0;
            try
            {
                string resp = Encoding.ASCII.GetString(receivedData);
                if (resp.Contains("Odometer:"))
                {
                    int start = resp.IndexOf("Odometer:") + 9;
                    int end = resp.IndexOf("m", start);
                    if (end > start)
                    {
                        string valStr = resp.Substring(start, end - start).Trim();
                        if (long.TryParse(valStr, out long val))
                        {
                            return val * 1000;
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        public void Dispose() { }
    }
}
