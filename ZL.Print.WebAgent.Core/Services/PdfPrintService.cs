using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using PDFtoImage;
using ZL.Print.Core;
using ZL.Print.Services;
using SkiaSharp;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// PDF 渲染与打印调度服务 (Pure SkiaSharp Edition)。
    /// 彻底移除对 System.Drawing.Bitmap 的依赖，实现 macOS/Linux 上的高性能 PDF 打印。
    /// </summary>
    public class PdfPrintService
    {
        private readonly PrinterManager _printerManager;

        public PdfPrintService(PrinterManager printerManager)
        {
            _printerManager = printerManager;
        }

        /// <summary>
        /// 将 PDF 转换为 SKBitmap 序列
        /// </summary>
        public IEnumerable<SKBitmap> ConvertToImages(byte[] pdfBytes, int dpi = 203)
        {
#pragma warning disable CA1416 // Validate platform compatibility
            using var pageCountStream = new MemoryStream(pdfBytes);
            var pageCount = Conversion.GetPageCount(pageCountStream);
            
            for (int i = 0; i < pageCount; i++)
            {
                // 某些底层实现会在读取后关闭输入流，这里每页使用独立流避免 Closed Stream 异常。
                using var pageStream = new MemoryStream(pdfBytes);
                yield return PDFtoImage.Conversion.ToImage(pageStream, page: i, options: new RenderOptions { Dpi = dpi });
            }
#pragma warning restore CA1416 // Validate platform compatibility
        }

        public async Task PrintPdfAsync(byte[] pdfBytes, string address, string type, string protocol, int dpi = 203)
        {
            await _printerManager.ExecuteAsync(address, type, protocol, async (printer) => 
            {
                foreach (var skiaBitmap in ConvertToImages(pdfBytes, dpi))
                {
                    using (skiaBitmap)
                    {
                        // 直接将 SKBitmap 传递给协议引擎 (ZL.Print 已支持 SKBitmap)
                        byte[] imgCmd = printer.Protocol.GenerateImageCommand(skiaBitmap, 0, 0, dithering: ZL.Print.Contracts.DitheringMode.FloydSteinberg);
                        
                        if (printer.Protocol is ZL.Print.Protocols.Zpl.ZplProtocol)
                        {
                            printer.Send("^XA");
                            printer.Send(imgCmd);
                            printer.Send("^XZ");
                        }
                        else
                        {
                            printer.Send(imgCmd);
                        }
                    }
                }
            });
        }
    }
}
