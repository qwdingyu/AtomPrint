using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace ZL.Print.Core
{
    /// <summary>
    /// 边缘渲染引擎 - 提供高性能的文字/内容转位图逻辑。
    /// 改为使用 SkiaSharp 以支持跨平台 (Windows/macOS/Linux)。
    /// </summary>
    public static class EdgeRenderer
    {
        private static readonly object _syncLock = new object();
        private static readonly SKTypeface? _embeddedTypeface;
        
        // 平台字体映射表
        private static readonly Dictionary<OSPlatform, string[]> _platformFontMappings = new()
        {
            { OSPlatform.Windows, new[] { "Microsoft YaHei", "SimSun", "Arial" } },
            { OSPlatform.OSX, new[] { "PingFang SC", "Heiti SC", "Songti SC", "Helvetica" } },
            { OSPlatform.Linux, new[] { "WenQuanYi Micro Hei", "Droid Sans Fallback", "Ubuntu", "DejaVu Sans" } }
        };

        static EdgeRenderer()
        {
            try
            {
                var assembly = typeof(EdgeRenderer).Assembly;
                // 注意：资源名称通常是 [DefaultNamespace].Resources.Fonts.DefaultFont.ttc
                using (var stream = assembly.GetManifestResourceStream("ZL.Print.Resources.Fonts.DefaultFont.ttc"))
                {
                    if (stream != null)
                    {
                        _embeddedTypeface = SKTypeface.FromStream(stream);
                    }
                }
            }
            catch
            {
                // 加载失败则回退到系统默认
                _embeddedTypeface = null;
            }
        }

        private static string[] GetDefaultFontsForCurrentPlatform()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return _platformFontMappings[OSPlatform.Windows];
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return _platformFontMappings[OSPlatform.OSX];
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return _platformFontMappings[OSPlatform.Linux];
            return Array.Empty<string>();
        }

        /// <summary>
        /// 将文本转换为适合打印机的位图 (使用 SkiaSharp)
        /// </summary>
        public static SKBitmap RenderText(string text, string fontName, float fontSize, bool isBold = false)
        {
            if (string.IsNullOrEmpty(text))
                return new SKBitmap(1, 1);

            lock (_syncLock)
            {
                // 1. 设置字体样式
                SKFontStyleWeight weight = isBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
                
                using (var paint = new SKPaint())
                {
                    paint.TextSize = fontSize * 1.33f; // Pt to Px 约值
                    paint.IsAntialias = false; // 工业打印建议关闭抗锯齿，使边缘更锐利
                    paint.Color = SKColors.Black;

                    // 2. 测量文本整体宽度以创建位图
                    float totalWidth = 0;
                    var platformFonts = GetDefaultFontsForCurrentPlatform();
                    
                    // 预扫描以获取整体尺寸
                    for (int i = 0; i < text.Length; i++)
                    {
                        int codepoint;
                        string s;
                        if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                        {
                            codepoint = char.ConvertToUtf32(text[i], text[i + 1]);
                            s = text.Substring(i, 2);
                            i++;
                        }
                        else
                        {
                            codepoint = text[i];
                            s = text[i].ToString();
                        }

                        // 查找顺序：
                        // 1. 指定字体 (fontName)
                        // 2. 平台推荐字体 (platformFonts)
                        // 3. 嵌入式 Fallback 字体 (_embeddedTypeface)
                        // 4. 系统默认 (SKTypeface.Default)
                        
                        SKTypeface? tf = null;
                        
                        // 尝试指定字体
                        if (!string.IsNullOrEmpty(fontName))
                        {
                            tf = SKFontManager.Default.MatchCharacter(fontName, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, codepoint);
                        }

                        // 尝试平台适配
                        if (tf == null)
                        {
                            foreach (var pf in platformFonts)
                            {
                                tf = SKFontManager.Default.MatchCharacter(pf, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, codepoint);
                                if (tf != null) break;
                            }
                        }

                        // 尝试嵌入字体
                        if (tf == null)
                        {
                            tf = _embeddedTypeface;
                        }

                        paint.Typeface = tf ?? SKTypeface.Default;
                        totalWidth += paint.MeasureText(s);
                    }

                    int width = (int)Math.Max(1, Math.Ceiling(totalWidth) + 4);
                    int height = (int)Math.Max(1, Math.Ceiling(paint.TextSize) + 4);

                    // 3. 渲染到位图
                    SKBitmap bitmap = new SKBitmap(width, height);
                    using (var canvas = new SKCanvas(bitmap))
                    {
                        canvas.Clear(SKColors.White);
                        float currentX = 2; // 留一点边距
                        float y = paint.TextSize; // 基线

                        for (int i = 0; i < text.Length; i++)
                        {
                            int codepoint;
                            string s;
                            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                            {
                                codepoint = char.ConvertToUtf32(text[i], text[i + 1]);
                                s = text.Substring(i, 2);
                                i++;
                            }
                            else
                            {
                                codepoint = text[i];
                                s = text[i].ToString();
                            }

                            SKTypeface? tf = null;
                            if (!string.IsNullOrEmpty(fontName))
                            {
                                tf = SKFontManager.Default.MatchCharacter(fontName, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, codepoint);
                            }
                            if (tf == null)
                            {
                                foreach (var pf in platformFonts)
                                {
                                    tf = SKFontManager.Default.MatchCharacter(pf, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, codepoint);
                                    if (tf != null) break;
                                }
                            }
                            if (tf == null)
                            {
                                tf = _embeddedTypeface;
                            }

                            paint.Typeface = tf ?? SKTypeface.Default;

                            canvas.DrawText(s, currentX, y, paint);
                            currentX += paint.MeasureText(s);
                        }
                        canvas.Flush();
                    }
                    return bitmap;
                }
            }
        }

        /// <summary>
        /// 图像旋转 (支持 90, 180, 270)
        /// </summary>
        public static SKBitmap Rotate(SKBitmap bmp, int angle)
        {
            if (angle % 90 != 0 || angle == 0) return bmp;

            int newWidth = (angle == 90 || angle == 270) ? bmp.Height : bmp.Width;
            int newHeight = (angle == 90 || angle == 270) ? bmp.Width : bmp.Height;

            SKBitmap rotated = new SKBitmap(newWidth, newHeight);
            using (var canvas = new SKCanvas(rotated))
            {
                canvas.Translate(newWidth / 2f, newHeight / 2f);
                canvas.RotateDegrees(angle);
                canvas.Translate(-bmp.Width / 2f, -bmp.Height / 2f);
                canvas.DrawBitmap(bmp, 0, 0);
            }
            return rotated;
        }
    }
}
