using System;
using System.Text;
using System.Collections.Generic;
using SkiaSharp;
using System.IO;

namespace ZL.Print.Protocols.Zpl
{
    /// <summary>
    /// ZPL 图像逆向解析器 (用于仿真与验证)
    /// 能够将 ^GFA 指令中的压缩比特流还原为 SKBitmap
    /// </summary>
    public static class ZplDecompressor
    {
        public static SKBitmap? Decompress(string gfaCommand)
        {
            // 格式: ^GFA,totalBytes,dataBytes,rowBytes,data
            try
            {
                // 严谨定位前四个逗号，分离 Header 与 Data
                int c1 = gfaCommand.IndexOf(',');
                int c2 = gfaCommand.IndexOf(',', c1 + 1);
                int c3 = gfaCommand.IndexOf(',', c2 + 1);
                int c4 = gfaCommand.IndexOf(',', c3 + 1);

                if (c1 < 0 || c2 < 0 || c3 < 0 || c4 < 0) return null;

                int rowBytes = int.Parse(gfaCommand.Substring(c3 + 1, c4 - c3 - 1));
                string encodedData = gfaCommand.Substring(c4 + 1).TrimEnd('^', 'F', 'S', 'X', 'Z').Trim();

                // 1. 解码 ASCII 压缩序列 (Zebra Compression)
                string hexData = ExpandZebraCompression(encodedData, rowBytes);

                // 2. 将 Hex 转为 1-bit 原始字节
                byte[] rawBits = HexToBytes(hexData);
                if (rawBits.Length == 0) return null;

                int height = rawBits.Length / rowBytes;
                int width = rowBytes * 8;
                
                if (height <= 0 || width <= 0) return null;

                // 3. 构建 SKBitmap
                var bmp = new SKBitmap(width, height);
                unsafe
                {
                    byte* ptr = (byte*)bmp.GetPixels();
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            int byteIdx = y * rowBytes + (x / 8);
                            int bitIdx = 7 - (x % 8);
                            bool isBlack = ((rawBits[byteIdx ] >> bitIdx) & 0x01) == 1;

                            byte* pixel = ptr + (y * width + x) * 4;
                            pixel[0] = isBlack ? (byte)0 : (byte)255; // B
                            pixel[1] = isBlack ? (byte)0 : (byte)255; // G
                            pixel[2] = isBlack ? (byte)0 : (byte)255; // R
                            pixel[3] = 255; // A
                        }
                    }
                }
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static string ExpandZebraCompression(string data, int rowBytes)
        {
            StringBuilder hex = new StringBuilder();
            int i = 0;
            int len = data.Length;
            int nibblesPerRow = rowBytes * 2;
            string? lastLineHex = null;

            while (i < len)
            {
                char c = data[i];

                // 1. 处理重复行指令 (":")
                if (c == ':')
                {
                    if (lastLineHex != null)
                    {
                        hex.Append(lastLineHex);
                    }
                    i++;
                    continue;
                }

                // 2. 处理行末补零指令 (",")
                if (c == ',')
                {
                    int currentPosInRow = hex.Length % nibblesPerRow;
                    int neededZeros = nibblesPerRow - currentPosInRow;
                    hex.Append('0', neededZeros);
                    
                    // 记录最后完整的一行用于 ":" 指令
                    lastLineHex = hex.ToString().Substring(hex.Length - nibblesPerRow);
                    i++;
                    continue;
                }

                // 3. 处理 RLE 压缩 (G-Y, g-z)
                int repeat = 0;
                bool hasRlePrefix = false;
                while (i < len)
                {
                    char r = data[i];
                    if (r >= 'G' && r <= 'Y') { repeat += (r - 'G' + 1); i++; hasRlePrefix = true; break; }
                    if (r >= 'g' && r <= 'y') { repeat += (r - 'g' + 1) * 20; i++; hasRlePrefix = true; }
                    else if (r == 'z') { repeat += 400; i++; hasRlePrefix = true; }
                    else break;
                }

                if (i < len)
                {
                    char hexDigit = data[i];
                    // 只有在有 RLE 前缀或者当前字符是有效的十六进制字符时才处理
                    if (hasRlePrefix || IsHexDigit(hexDigit))
                    {
                        if (repeat == 0) repeat = 1;
                        hex.Append(hexDigit, repeat);
                        i++;
                    }
                    else
                    {
                        // 忽略非预期的控制字符
                        i++;
                    }
                }

                // 每完成一行，记录下来用于后续的 ":" 指令
                if (hex.Length > 0 && hex.Length % nibblesPerRow == 0)
                {
                    lastLineHex = hex.ToString().Substring(hex.Length - nibblesPerRow);
                }
            }
            return hex.ToString();
        }

        private static bool IsHexDigit(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
        }

        private static byte[] HexToBytes(string hex)
        {
            if (hex.Length % 2 != 0) hex = hex + "0"; // 防御性补位
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                try {
                    bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                } catch { bytes[i] = 0; }
            }
            return bytes;
        }
    }
}
