using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;

namespace ZL.Print
{
    /// <summary>
    /// LabelaryApi接口调用
    /// </summary>
    public static class LabelaryApiService
    {
        #region # 生成标签图片——BitmapImage GenerateLabelImage(string zplLabelCommand, int dpmm, double width, double height)
        /// <summary>
        /// 生成标签图片
        /// </summary>
        /// <param name="zplLabelCommand">ZPL命令</param>
        /// <param name="dpmm"></param>
        /// <param name="width"></param>
        /// <param name="height"></param>
        public static Image GenerateLabelImage(string zplLabelCommand, int dpmm, double width, double height)
        {
            int index = 0;
            string uri = $"http://api.labelary.com/v1/printers/{dpmm}dpmm/labels/{width}x{height}/{index}/";
            byte[] zplBuffer = Encoding.UTF8.GetBytes(zplLabelCommand);

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = "POST";
            request.Accept = "image/png"; //application/pdf, omit this line to get PNG images back,
            request.ContentType = "application/x-www-form-urlencoded";
            request.ContentLength = zplBuffer.Length;

            Stream requestStream = request.GetRequestStream();
            requestStream.Write(zplBuffer, 0, zplBuffer.Length);
            requestStream.Close();

            Image img = null;
            try
            {
                HttpWebResponse response = (HttpWebResponse)request.GetResponse();
                Stream responseStream = response.GetResponseStream();
                MemoryStream outstream = new MemoryStream();
                const int bufferLen = 4096;
                byte[] buffer = new byte[bufferLen];
                int count = 0;
                while ((count = responseStream.Read(buffer, 0, bufferLen)) > 0)
                {
                    outstream.Write(buffer, 0, count);
                }
                img = Image.FromStream(outstream);
                outstream.Dispose();
            }
            catch (WebException e)
            {
                Console.WriteLine($"LabelaryApi接口调用生成图片失败: {e.Message}");
            }

            return img;
        }
        #endregion

        ///图片转二进制
        public static byte[] convertByte(Image img)
        {
            MemoryStream ms = new MemoryStream();
            img.Save(ms, img.RawFormat);
            //byte[] bytes = new byte[ms.Length];
            //ms.Read(bytes, 0, Convert.ToInt32(ms.Length));
            //以上两句改成下面两句
            byte[] bytes = ms.ToArray();
            ms.Close();
            return bytes;
        }
        ///二进制生成图片
        public static Image convertImg(byte[] datas)
        {
            MemoryStream ms = new MemoryStream(datas);
            Image img = Image.FromStream(ms, true);
            ms.Close();
            return img;
        }
    }
}
