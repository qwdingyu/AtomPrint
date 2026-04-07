using System;
using System.Collections.Generic;
using System.Text;
using ZL.Print.Contracts;
using SkiaSharp;
using ZL.Print.Core;

namespace ZL.Print.Protocols.Zpl
{
    /// <summary>
    /// ZPL 图像转换与压缩优化工具类 (SkiaSharp 版)
    /// 提供高度优化的 ZPL ~GF / ^GF 图像下发指令，包含 RLE 压缩和行重复检测。
    /// </summary>
    public static class ZplImageConverter
    {
        // RLE 压缩重复次数映射表 (ZPL 标准)
        // G-Y 代表 1-19
        // g-z 代表 20-400 (以 20 为步进)
        private static readonly Dictionary<int, char> RepeatCountMap = new Dictionary<int, char>
        {
            {1, 'G'}, {2, 'H'}, {3, 'I'}, {4, 'J'}, {5, 'K'}, {6, 'L'}, {7, 'M'}, {8, 'N'}, {9, 'O'}, {10, 'P'},
            {11, 'Q'}, {12, 'R'}, {13, 'S'}, {14, 'T'}, {15, 'U'}, {16, 'V'}, {17, 'W'}, {18, 'X'}, {19, 'Y'},
            {20, 'g'}, {40, 'h'}, {60, 'i'}, {80, 'j'}, {100, 'k'}, {120, 'l'}, {140, 'm'}, {160, 'n'}, {180, 'o'}, {200, 'p'},
            {220, 'q'}, {240, 'r'}, {260, 's'}, {280, 't'}, {300, 'u'}, {320, 'v'}, {340, 'w'}, {360, 'x'}, {380, 'y'}, {400, 'z'}
        };

        /// <summary>
        /// 将 SKBitmap 转换为优化的 ZPL ^GF 渲染指令
        /// </summary>
        public static string ConvertBitmapToZpl(SKBitmap bitmap, int x, int y, int orientation = 0, DitheringMode dithering = DitheringMode.None)
        {
            var processedBmp = bitmap;
            // 处理旋转
            if (orientation != 0)
            {
                processedBmp = EdgeRenderer.Rotate(bitmap, orientation);
            }

            try
            {
                // 1. 转换为单色位图字节流 (1 bit per pixel)
                byte[] rawMono = ImageToolkit.ToMonochromeBytes(processedBmp, dithering);
                int bytesPerRow = (processedBmp.Width + 7) / 8;
                int totalBytes = bytesPerRow * processedBmp.Height;

                // 2. 执行深度压缩优化 (RLE + Repeat Line)
                string compressedData = CompressZplImage(rawMono, bytesPerRow);

                // 3. 构建 ZPL 指令: ^GF (Graphics Field)
                // a=A (ASCII Hex), b=binaryCount, c=graphicCount, d=bytesPerRow
                return $"^FO{x},{y}^GFA,{totalBytes},{totalBytes},{bytesPerRow},{compressedData}^FS";
            }
            finally
            {
                if (processedBmp != bitmap) processedBmp.Dispose();
            }
        }

        /// <summary>
        /// 将原始 BGRA 像素数据转换为优化的 ZPL 指令
        /// </summary>
        public static string ConvertRawPixelsToZpl(byte[] bgraPixels, int width, int height, int x, int y, int orientation = 0, DitheringMode dithering = DitheringMode.None)
        {
            byte[] rawMono = ImageToolkit.ToMonochromeBytes(bgraPixels, width, height, dithering);
            int bytesPerRow = (width + 7) / 8;
            int totalBytes = bytesPerRow * height;

            string compressedData = CompressZplImage(rawMono, bytesPerRow);

            return $"^FO{x},{y}^GFA,{totalBytes},{totalBytes},{bytesPerRow},{compressedData}^FS";
        }

        /// <summary>
        /// ZPL 深度压缩核心算法：实现 RLE 编码、行末 0 优化 (,) 和 重复行优化 (:)
        /// </summary>
        private static string CompressZplImage(byte[] monoData, int bytesPerRow)
        {
            StringBuilder sb = new StringBuilder();
            int rowCount = monoData.Length / bytesPerRow;
            string? previousLineData = null;

            for (int r = 0; r < rowCount; r++)
            {
                // 1. 获取当前行原始十六进制字符串
                StringBuilder rowHex = new StringBuilder();
                for (int i = 0; i < bytesPerRow; i++)
                {
                    rowHex.Append(monoData[r * bytesPerRow + i].ToString("X2"));
                }
                string currentLineHex = rowHex.ToString();

                // 2. 优化亮点：重复行检测 (":" 符号)
                // 如果当前行与上一行完全一致，只需发送 ":"，极大地压缩了大面积相同色块的标签
                if (currentLineHex == previousLineData)
                {
                    sb.Append(":");
                    continue;
                }

                // 3. 优化亮点：行末 0 缩减 ("," 符号)
                // 如果行末有一连串的 0，ZPL 允许用 "," 代替该行剩下的所有 0
                string lineToCompress = currentLineHex;
                bool hasTrailingZeros = false;
                int lastNonZero = -1;
                for (int i = currentLineHex.Length - 1; i >= 0; i--)
                {
                    if (currentLineHex[i] != '0')
                    {
                        lastNonZero = i;
                        break;
                    }
                }

                if (lastNonZero == -1) // 全行都是 0
                {
                    sb.Append(",");
                }
                else
                {
                    if (lastNonZero < currentLineHex.Length - 1)
                    {
                        lineToCompress = currentLineHex.Substring(0, lastNonZero + 1);
                        hasTrailingZeros = true;
                    }

                    // 4. 执行行内 RLE 压缩
                    sb.Append(EncodeRle(lineToCompress));
                    if (hasTrailingZeros) sb.Append(",");
                }

                previousLineData = currentLineHex;
            }

            return sb.ToString();
        }

        /// <summary>
        /// 标准 ZPL Run-Length Encoding (RLE) 实现
        /// 使用特定的字符前缀表示 Hex 字符的重复次数
        /// </summary>
        private static string EncodeRle(string line)
        {
            if (string.IsNullOrEmpty(line)) return "";
            
            StringBuilder res = new StringBuilder();
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                int runLength = 1;
                while (i + runLength < line.Length && line[i + runLength] == c)
                {
                    runLength++;
                }

                if (runLength > 1)
                {
                    res.Append(GetRlePrefix(runLength));
                    res.Append(c);
                    i += runLength;
                }
                else
                {
                    res.Append(c);
                    i++;
                }
            }
            return res.ToString();
        }

        /// <summary>
        /// 根据 ZPL 标准获取重复次数的字符编码
        /// </summary>
        private static string GetRlePrefix(int count)
        {
            StringBuilder sb = new StringBuilder();
            
            // 处理 400 倍数 (z)
            while (count >= 400)
            {
                sb.Append('z');
                count -= 400;
            }

            // 处理 20 的倍数 (g-y)
            if (count >= 20)
            {
                int multipleOf20 = (count / 20) * 20;
                if (RepeatCountMap.TryGetValue(multipleOf20, out char prefix))
                {
                    sb.Append(prefix);
                }
                count %= 20;
            }

            // 处理 1-19 的余数 (G-Y)
            if (count > 0)
            {
                if (RepeatCountMap.TryGetValue(count, out char prefix))
                {
                    sb.Append(prefix);
                }
            }

            return sb.ToString();
        }
    }
}
