using System;
using SkiaSharp;
using System.Runtime.InteropServices;
using ZL.Print.Contracts;

namespace ZL.Print.Core
{
    /// <summary>
    /// 图像处理工具包 (SkiaSharp Edition)
    /// </summary>
    public static class ImageToolkit
    {
        public static unsafe byte[] ToMonochromeBytes(SKBitmap bmp, DitheringMode dithering = DitheringMode.None)
        {
            SKBitmap workingBmp = bmp;
            bool isNew = false;

            if (bmp.ColorType != SKColorType.Bgra8888)
            {
                workingBmp = new SKBitmap(bmp.Width, bmp.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var canvas = new SKCanvas(workingBmp))
                {
                    canvas.DrawBitmap(bmp, 0, 0);
                }
                isNew = true;
            }

            try
            {
                int width = workingBmp.Width;
                int height = workingBmp.Height;
                byte[] bgraPixels = workingBmp.Bytes;
                return ToMonochromeBytes(bgraPixels, width, height, dithering);
            }
            finally
            {
                if (isNew) workingBmp.Dispose();
            }
        }

        public static unsafe byte[] ToMonochromeBytes(byte[] bgraPixels, int width, int height, DitheringMode dithering = DitheringMode.None)
        {
            int bytesPerRow = (width + 7) / 8;
            byte[] result = new byte[bytesPerRow * height];

            fixed (byte* ptr = bgraPixels)
            {
                if (dithering != DitheringMode.None)
                {
                    ApplyDitheringAdvanced(ptr, result, width, height, bytesPerRow, dithering);
                }
                else
                {
                    FastThresholdAndConvertRaw(ptr, result, width, height, bytesPerRow);
                }
            }
            return result;
        }

        private static unsafe void FastThresholdAndConvertRaw(byte* src, byte[] dest, int w, int h, int bytesPerRow)
        {
            int stride = w * 4; 
            for (int y = 0; y < h; y++)
            {
                byte* row = src + (y * stride);
                int destOffset = y * bytesPerRow;
                for (int x = 0; x < w; x++)
                {
                    int b = row[x * 4];
                    int g = row[x * 4 + 1];
                    int r = row[x * 4 + 2];
                    int lum = (r * 306 + g * 601 + b * 117) >> 10;
                    if (lum < 128) 
                    {
                        dest[destOffset + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                    }
                }
            }
        }

        private static unsafe void ApplyDitheringAdvanced(byte* src, byte[] dest, int w, int h, int bytesPerRow, DitheringMode mode)
        {
            int stride = w * 4;
            // 使用双行缓存减少内存开销 (当前像素行 + 下一行 + 下二行[Atkinson用])
            // Atkinson 需要扩散到下两行
            int bufferHeight = mode == DitheringMode.Atkinson ? 3 : 2;
            float[,] errorBuffer = new float[bufferHeight, w];

            for (int y = 0; y < h; y++)
            {
                byte* row = src + (y * stride);
                int destRowOffset = y * bytesPerRow;
                int currBufIdx = y % bufferHeight;
                int nextBufIdx = (y + 1) % bufferHeight;
                int nextNextBufIdx = (y + 2) % bufferHeight;

                // 清空即将使用的最后一行缓冲区 (循环利用)
                if (mode == DitheringMode.Atkinson)
                    for (int i = 0; i < w; i++) errorBuffer[nextNextBufIdx, i] = 0;
                else
                    for (int i = 0; i < w; i++) errorBuffer[nextBufIdx, i] = 0;

                for (int x = 0; x < w; x++)
                {
                    // 计算当前亮度
                    float oldPixel = ((row[x * 4 + 2] * 0.299f) + (row[x * 4 + 1] * 0.587f) + (row[x * 4] * 0.114f)) + errorBuffer[currBufIdx, x];
                    float newPixel = oldPixel < 128 ? 0 : 255;
                    float error = oldPixel - newPixel;

                    if (newPixel == 0)
                    {
                        dest[destRowOffset + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                    }

                    // 误差扩散
                    if (mode == DitheringMode.FloydSteinberg)
                    {
                        if (x + 1 < w) errorBuffer[currBufIdx, x + 1] += error * 7 / 16f;
                        if (y + 1 < h)
                        {
                            if (x > 0) errorBuffer[nextBufIdx, x - 1] += error * 3 / 16f;
                            errorBuffer[nextBufIdx, x] += error * 5 / 16f;
                            if (x + 1 < w) errorBuffer[nextBufIdx, x + 1] += error * 1 / 16f;
                        }
                    }
                    else if (mode == DitheringMode.Atkinson)
                    {
                        // Atkinson 极其适合热敏打印，它只扩散 1/8 的误差，且不强制误差总和为1，能保持更好的对比度
                        float e = error / 8f;
                        if (x + 1 < w) errorBuffer[currBufIdx, x + 1] += e;
                        if (x + 2 < w) errorBuffer[currBufIdx, x + 2] += e;
                        if (y + 1 < h)
                        {
                            if (x > 0) errorBuffer[nextBufIdx, x - 1] += e;
                            errorBuffer[nextBufIdx, x] += e;
                            if (x + 1 < w) errorBuffer[nextBufIdx, x + 1] += e;
                            if (y + 2 < h) errorBuffer[nextNextBufIdx, x] += e;
                        }
                    }
                }
            }
        }

        public static string ToHexStream(byte[] bgraPixels, int width, int height, DitheringMode dithering = DitheringMode.None)
        {
            byte[] raw = ToMonochromeBytes(bgraPixels, width, height, dithering);
            return BytesToHex(raw);
        }

        public static string ToHexStream(SKBitmap bmp, DitheringMode dithering = DitheringMode.None)
        {
            byte[] raw = ToMonochromeBytes(bmp, dithering);
            return BytesToHex(raw);
        }

        private static string BytesToHex(byte[] raw)
        {
            char[] hex = new char[raw.Length * 2];
            string hexLookup = "0123456789ABCDEF";
            for (int i = 0; i < raw.Length; i++)
            {
                hex[i * 2] = hexLookup[raw[i] >> 4];
                hex[i * 2 + 1] = hexLookup[raw[i] & 0x0F];
            }
            return new string(hex);
        }
    }
}
