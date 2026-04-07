using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Threading;

/// <summary>
/// need unsafe  测试成功可以将中文生成图片嵌入到ZPL指令中
/// </summary>
namespace ZL.Print
{
    /// <summary>
    /// Unicode字符转化成对应的ZPL指令
    /// </summary>
    public class UnicodeToZPL
    {
        /// <summary>
        /// 生成图片回调显示
        /// </summary>
        public static event Action<Image> OnViewImageCallBack
        {
            add
            {
                Action<Image> action = UnicodeToZPL.ImageCallBack;
                Action<Image> action2;
                do
                {
                    action2 = action;
                    Action<Image> value2 = (Action<Image>)Delegate.Combine(action2, value);
                    action = Interlocked.CompareExchange<Action<Image>>(ref UnicodeToZPL.ImageCallBack, value2, action2);
                }
                while (action != action2);
            }
            remove
            {
                Action<Image> action = UnicodeToZPL.ImageCallBack;
                Action<Image> action2;
                do
                {
                    action2 = action;
                    Action<Image> value2 = (Action<Image>)Delegate.Remove(action2, value);
                    action = Interlocked.CompareExchange<Action<Image>>(ref UnicodeToZPL.ImageCallBack, value2, action2);
                }
                while (action != action2);
            }
        }

        /// <summary>
        /// 未压缩算法处理
        /// Unicode字符转化成对应的ZPL指令
        /// </summary>
        /// <param name="content">文本内容</param>
        /// <param name="name">生成的图片名称，名称需要唯一</param>
        /// <param name="font">字体</param>
        /// <param name="textDirection">文字方向（0, 45, 90，180，270）</param>
        /// <returns>
        /// 返回转换完未压缩的ZPL指令
        /// </returns>
        public static string UnCompressZPL(string content, string name, Font font, int textDirection, int startX, int startY)
        {
            Bitmap bitmap;
            string text;
            System.Drawing.Size size;

            bitmap = UnicodeToZPL.CreateImage(content, font);
            SaveBitmapWithRandomFileName(bitmap, Path.Combine(Environment.CurrentDirectory, "TmpImgs"));
            if (textDirection != (int)TextDirection.Zero)
            {
                bitmap = UnicodeToZPL.SetTextDirection(bitmap, textDirection);
            }
            if (UnicodeToZPL.ImageCallBack != null)
            {
                UnicodeToZPL.ImageCallBack(bitmap);
            }
            text = UnicodeToZPL.ToZPL(bitmap);
            size = bitmap.Size;

            string h = ((size.Width / 8 + ((bitmap.Size.Width % 8 == 0) ? 0 : 1)) * bitmap.Size.Height).ToString();
            string w = (bitmap.Size.Width / 8 + ((bitmap.Size.Width % 8 == 0) ? 0 : 1)).ToString();
            string zpl = string.Format($"~DG{name}.GRF,{h},{w},{text}^FO{startX},{startY}^XG{name}^FS");
            return zpl;
        }

        private static void SaveBitmapWithRandomFileName(Bitmap bmp, string directory)
        {
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string timestamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            Random random = new Random();
            string randomPart = random.Next(1000, 9999).ToString();
            string fileName = $"{timestamp}_{randomPart}.png";
            string filePath = Path.Combine(directory, fileName);

            bmp.Save(filePath, System.Drawing.Imaging.ImageFormat.Png);
        }

        /// <summary>
        /// 压缩算法处理
        /// Unicode字符转化成对应的ZPL指令
        /// </summary>
        /// <param name="content">文本内容</param>
        /// <param name="name">生成的图片名称，名称需要唯一</param>
        /// <param name="font">字体</param>
        /// <param name="textDirection">文字方向（0,45,90，180，270）</param>
        /// <returns>
        /// 返回转换完压缩的ZPL指令
        /// </returns>
        public static string CompressZPL(string content, string name, Font font, int textDirection, int startX, int startY)
        {
            Bitmap bitmap;
            string text;

            bitmap = UnicodeToZPL.CreateImage(content, font);
            if (textDirection != (int)TextDirection.Zero)
            {
                bitmap = UnicodeToZPL.SetTextDirection(bitmap, textDirection);
            }
            if (UnicodeToZPL.ImageCallBack != null)
            {
                UnicodeToZPL.ImageCallBack(bitmap);
            }
            text = UnicodeToZPL.ToZPL(bitmap);
            text = CompressCharacter.Compress(text);

            string h = ((bitmap.Size.Width / 8 + ((bitmap.Size.Width % 8 == 0) ? 0 : 1)) * bitmap.Size.Height).ToString();
            string w = (bitmap.Size.Width / 8 + ((bitmap.Size.Width % 8 == 0) ? 0 : 1)).ToString();
            string zpl = string.Format($"~DG{name}.GRF,{h},{w},{text}^FO{startX},{startY}^XG{name}^FS");
            return zpl;
        }

        /// <summary>
        /// 生成文字图片
        /// </summary>
        /// <param name="content"></param>
        /// <param name="font"></param>
        /// <returns></returns>
        private static Bitmap CreateImage(string content, Font font, Color? backgroundColor = null)
        {
            StringFormat stringFormat = new StringFormat(StringFormatFlags.NoClip);
            Bitmap bitmap = new Bitmap(1, 1);
            Graphics graphics = Graphics.FromImage(bitmap);
            SizeF sizeF = graphics.MeasureString(content, font, PointF.Empty, stringFormat);
            int width = (int)(sizeF.Width + 1f);
            int height = (int)(sizeF.Height + 1f);
            Rectangle rectangle = new Rectangle(0, 0, width, height);

            bitmap.Dispose();
            bitmap = new Bitmap(width, height);
            graphics = Graphics.FromImage(bitmap);
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 使用指定的背景颜色，如果未指定则使用透明背景
            Color bgColor = backgroundColor ?? Color.Transparent;
            graphics.FillRectangle(new SolidBrush(bgColor), rectangle);
            graphics.DrawString(content, font, Brushes.Black, rectangle, stringFormat);

            graphics.Dispose(); // 确保释放 Graphics 对象
            return bitmap;
        }

        /// <summary>
        /// 设置图片方向
        /// </summary>
        /// <param name="bmp">图片</param>
        /// <param name="direction">方向（0,45,90，180，270）目前支持负数</param>
        /// <returns></returns>
        private static Bitmap SetTextDirection(Bitmap bmp, int direction)
        {
            direction = (direction % 360 + 360) % 360;  // 将 direction 转换到 0-360 范围内

            int width = bmp.Width;
            int height = bmp.Height;

            Bitmap rotatedBitmap;
            Graphics graphics;

            if (direction == 90 || direction == 270)
            {
                rotatedBitmap = new Bitmap(height, width);
            }
            else if (direction == 180)
            {
                rotatedBitmap = new Bitmap(width, height);
            }
            else
            {
                double angleRad = direction * Math.PI / 180.0;
                double cos = Math.Cos(angleRad);
                double sin = Math.Sin(angleRad);
                int newWidth = (int)Math.Round(Math.Abs(width * cos) + Math.Abs(height * sin));
                int newHeight = (int)Math.Round(Math.Abs(width * sin) + Math.Abs(height * cos));
                rotatedBitmap = new Bitmap(newWidth, newHeight);
            }

            graphics = Graphics.FromImage(rotatedBitmap);

            // 填充背景颜色为白色
            graphics.Clear(Color.White);

            graphics.InterpolationMode = InterpolationMode.Bilinear;
            graphics.SmoothingMode = SmoothingMode.HighQuality;

            graphics.TranslateTransform(rotatedBitmap.Width / 2, rotatedBitmap.Height / 2);
            graphics.RotateTransform(direction);
            graphics.TranslateTransform(-width / 2, -height / 2);

            graphics.DrawImage(bmp, new Point(0, 0));
            graphics.ResetTransform();
            graphics.Save();
            graphics.Dispose();

            return rotatedBitmap;
        }

        /// <summary>
        /// 将图片转换成ZPL编码
        /// 处理每个像素的亮度，并根据亮度值生成对应的 ZPL 字符串。在处理最后一行像素时，代码正确地处理了字节填充，使其符合 ZPL 的格式要求。
        /// </summary>
        /// <param name="bitmap"></param>
        /// <returns></returns>
        public static unsafe string ToZPL(Bitmap bitmap)
        {
            StringBuilder stringBuilder = new StringBuilder();
            BitmapData bitmapData = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            byte* ptr = (byte*)bitmapData.Scan0.ToPointer();

            for (int y = 0; y < bitmapData.Height; y++)
            {
                int currentByte = 0;
                int bitCount = 0;

                for (int x = 0; x < bitmapData.Width; x++)
                {
                    float brightness = 0.11f * ptr[y * bitmapData.Stride + x * 3] + 0.59f * ptr[y * bitmapData.Stride + x * 3 + 1] + 0.3f * ptr[y * bitmapData.Stride + x * 3 + 2];
                    currentByte <<= 1;
                    if (brightness < 187f)
                    {
                        currentByte |= 1;
                    }
                    bitCount++;

                    if (bitCount == 8)
                    {
                        stringBuilder.Append(currentByte.ToString("X2"));
                        currentByte = 0;
                        bitCount = 0;
                    }
                }

                // Padding the last byte if necessary
                if (bitCount > 0)
                {
                    currentByte <<= (8 - bitCount);
                    stringBuilder.Append(currentByte.ToString("X2"));
                }

                // Add new line for each row
                if (y < bitmapData.Height - 1)
                {
                    stringBuilder.Append('\n');
                }
            }

            bitmap.UnlockBits(bitmapData);
            return stringBuilder.ToString();
        }

        private static Action<Image> ImageCallBack;
    }

    /// <summary>
    /// 文字方向
    /// </summary>
    public enum TextDirection
    {
        /// <summary>
        /// 零度
        /// </summary>
        Zero,

        /// <summary>
        /// 四十五度
        /// </summary>
        FortyFive = 45,

        /// <summary>
        /// 九十度
        /// </summary>
        Ninety = 90,

        /// <summary>
        /// 一百八十度
        /// </summary>
        OneHundredEighty = 180,

        /// <summary>
        /// 二百七十度
        /// </summary>
        TwoHundredAndSeventy = 270
    }

    internal class CompressCharacter
    {
        /// <summary>
        /// 压缩zpl字符
        /// </summary>
        /// <param name="text"></param>
        /// <returns></returns>
        public static string Compress(string text)
        {
            // 将字符分组，统计连续相同字符的个数
            List<CompressCodeInfo> compressedInfoList = new List<CompressCodeInfo>();

            // Group characters and their counts
            char currentChar = '.';
            int currentCount = 0;

            for (int i = 0; i < text.Length; i++)
            {
                char nextChar = text[i];
                if (nextChar != currentChar)
                {
                    if (currentCount > 0)
                    {
                        compressedInfoList.Add(new CompressCodeInfo(currentChar.ToString(), currentCount));
                    }
                    currentChar = nextChar;
                    currentCount = 0;
                }
                currentCount++;
                if (i == text.Length - 1 && currentCount > 0)
                {
                    compressedInfoList.Add(new CompressCodeInfo(currentChar.ToString(), currentCount));
                }
            }
            // 生成压缩后的字符串
            StringBuilder compressedText = new StringBuilder();
            foreach (var info in compressedInfoList)
            {
                int count = info.Count;
                string code = info.Code;

                if (count == 0)
                    continue;

                if (count == 1)
                {
                    compressedText.Append(code);
                    continue;
                }

                while (count > 0)
                {
                    if (count < 20)
                    {
                        compressedText.AppendFormat("{0}{1}", ((CompressCode)count).ToString(), code);
                        break;
                    }

                    if (count >= 400)
                    {
                        count -= 400;
                        compressedText.AppendFormat("{0}{1}", CompressCode.z.ToString(), code);
                    }
                    else if (count >= 380)
                    {
                        count -= 380;
                        compressedText.AppendFormat("{0}{1}", CompressCode.y.ToString(), code);
                    }
                    else if (count >= 360)
                    {
                        count -= 360;
                        compressedText.AppendFormat("{0}{1}", CompressCode.x.ToString(), code);
                    }
                    else if (count >= 340)
                    {
                        count -= 340;
                        compressedText.AppendFormat("{0}{1}", CompressCode.w.ToString(), code);
                    }
                    else if (count >= 320)
                    {
                        count -= 320;
                        compressedText.AppendFormat("{0}{1}", CompressCode.v.ToString(), code);
                    }
                    else if (count >= 300)
                    {
                        count -= 300;
                        compressedText.AppendFormat("{0}{1}", CompressCode.u.ToString(), code);
                    }
                    else if (count >= 280)
                    {
                        count -= 280;
                        compressedText.AppendFormat("{0}{1}", CompressCode.t.ToString(), code);
                    }
                    else if (count >= 260)
                    {
                        count -= 260;
                        compressedText.AppendFormat("{0}{1}", CompressCode.s.ToString(), code);
                    }
                    else if (count >= 240)
                    {
                        count -= 240;
                        compressedText.AppendFormat("{0}{1}", CompressCode.r.ToString(), code);
                    }
                    else if (count >= 220)
                    {
                        count -= 220;
                        compressedText.AppendFormat("{0}{1}", CompressCode.q.ToString(), code);
                    }
                    else if (count >= 200)
                    {
                        count -= 200;
                        compressedText.AppendFormat("{0}{1}", CompressCode.p.ToString(), code);
                    }
                    else if (count >= 180)
                    {
                        count -= 180;
                        compressedText.AppendFormat("{0}{1}", CompressCode.o.ToString(), code);
                    }
                    else if (count >= 160)
                    {
                        count -= 160;
                        compressedText.AppendFormat("{0}{1}", CompressCode.n.ToString(), code);
                    }
                    else if (count >= 140)
                    {
                        count -= 140;
                        compressedText.AppendFormat("{0}{1}", CompressCode.m.ToString(), code);
                    }
                    else if (count >= 120)
                    {
                        count -= 120;
                        compressedText.AppendFormat("{0}{1}", CompressCode.l.ToString(), code);
                    }
                    else if (count >= 100)
                    {
                        count -= 100;
                        compressedText.AppendFormat("{0}{1}", CompressCode.k.ToString(), code);
                    }
                    else if (count >= 80)
                    {
                        count -= 80;
                        compressedText.AppendFormat("{0}{1}", CompressCode.j.ToString(), code);
                    }
                    else if (count >= 60)
                    {
                        count -= 60;
                        compressedText.AppendFormat("{0}{1}", CompressCode.i.ToString(), code);
                    }
                    else if (count >= 40)
                    {
                        count -= 40;
                        compressedText.AppendFormat("{0}{1}", CompressCode.h.ToString(), code);
                    }
                    else if (count >= 20)
                    {
                        count -= 20;
                        compressedText.AppendFormat("{0}{1}", CompressCode.g.ToString(), code);
                    }
                }
            }

            return compressedText.ToString();
        }
    }

    public enum CompressCode
    {
        G = 1,
        H,
        I,
        J,
        K,
        L,
        M,
        N,
        O,
        P,
        Q,
        R,
        S,
        T,
        U,
        V,
        W,
        X,
        Y,
        g,
        h = 40,
        i = 60,
        j = 80,
        k = 100,
        l = 120,
        m = 140,
        n = 160,
        o = 180,
        p = 200,
        q = 220,
        r = 240,
        s = 260,
        t = 280,
        u = 300,
        v = 320,
        w = 340,
        x = 360,
        y = 380,
        z = 400
    }

    public class CompressCodeInfo
    {
        /// <summary>
        ///
        /// </summary>
        /// <param name="code">压缩字符</param>
        /// <param name="count">数量</param>
        public CompressCodeInfo(string code, int count)
        {
            this.code = code;
            this.count = count;
        }

        /// <summary>
        /// 压缩的字符
        /// </summary>
        public string Code
        { get { return this.code; } set { this.code = value; } }

        /// <summary>
        /// 数量
        /// </summary>
        public int Count
        {
            get { return this.count; }
            set { this.count = value; }
        }

        private string code;

        private int count;
    }
}