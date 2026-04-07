using System;
using SkiaSharp;
using System.Text;
using ZL.Print.Contracts;

namespace ZL.Print.Protocols.Zpl
{
    public class ZplProtocol : IPrinterProtocol
    {
        public string ProtocolName => "ZPL";

        public byte[] GetStatusCommand()
        {
            return Encoding.ASCII.GetBytes("~HS"); // Host Status
        }

        public PrinterStatus ParseStatus(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0)
                return PrinterStatus.Unknown;

            string response = Encoding.ASCII.GetString(receivedData);
            return PrinterStatusParser.Parse(response);
        }

        public byte[] GenerateImageCommand(SKBitmap image, int x, int y, DitheringMode dithering = DitheringMode.None)
        {
            string cmd = ZplImageConverter.ConvertBitmapToZpl(image, x, y, 0, dithering);
            return Encoding.ASCII.GetBytes(cmd);
        }

        public byte[] GenerateImageCommand(byte[] bgraPixels, int width, int height, int x, int y, DitheringMode dithering = DitheringMode.None)
        {
            // ZPL Protocol doesn't care about rotation here (0 default)
            string cmd = ZplImageConverter.ConvertRawPixelsToZpl(bgraPixels, width, height, x, y, 0, dithering);
            return Encoding.ASCII.GetBytes(cmd);
        }

        public byte[] GetOdometerCommand()
        {
            return Encoding.ASCII.GetBytes("~RO"); // Recall Odometer
        }

        public long ParseOdometer(byte[] receivedData)
        {
            if (receivedData == null || receivedData.Length == 0) return 0;
            
            try
            {
                string resp = Encoding.ASCII.GetString(receivedData).ToUpper();
                // Expected format: "000000021, INCHES" or "000000053, MILLIMETERS"
                string[] parts = resp.Split(',');
                if (parts.Length < 1) return 0;

                string valStr = parts[0].Trim();
                if (long.TryParse(valStr, out long val))
                {
                    if (resp.Contains("INCHES"))
                    {
                        return (long)(val * 25.4); // Convert to mm
                    }
                    return val;
                }
            }
            catch { }
            return 0;
        }

        public void Dispose()
        {
            // Nothing to dispose
        }
    }
}
