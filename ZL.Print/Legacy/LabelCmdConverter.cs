using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ZL.Print
{
    /// <summary>
    /// 标签命令转换
    /// </summary>
    public static class LabelCmdConverter
    {
        #region # 根据标签数据将打印模板转换打印命令——string LabelDataConvert(this string labelCommandTemplate, LabelData labelData)

        /// <summary>
        /// 根据标签数据将打印模板转换打印命令
        /// </summary>
        /// <param name="labelCommandTemplate">打印模板</param>
        /// <param name="labelData">标签数据</param>
        /// <returns>返回转换结果。Key 是否转换成功  value转换结果</returns>
        public static KeyValuePair<bool, string> LabelDataConvert(string labelCommandTemplate, LabelData labelData)
        {
            string labelCommand = labelCommandTemplate;
            if (labelData == null)
            {
                return new KeyValuePair<bool, string>(false, labelCommand);
            }
            PropertyInfo[] properties = labelData.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public);

            if (properties.Length <= 0)
            {
                return new KeyValuePair<bool, string>(false, labelCommand);
            }

            foreach (PropertyInfo item in properties)
            {
                string name = item.Name;
                object value = item.GetValue(labelData, null);
                if (value == null) continue;
                labelCommand = labelCommand.Replace("{{" + name + "}}", value.ToString());
            }
            return new KeyValuePair<bool, string>(true, labelCommand);
        }

        #endregion # 根据标签数据将打印模板转换打印命令——string LabelDataConvert(this string labelCommandTemplate, LabelData labelData)

        #region # 根据标签数据将打印模板转换打印命令——string LabelDataDicConvert(this string labelCommandTemplate, Dictionary<string,string> labelDataDic)

        /// <summary>
        /// 根据标签数据字典将打印模板转换打印命令
        /// </summary>
        /// <param name="labelCommandTemplate">打印模板</param>
        /// <param name="labelDataDic">标签数据</param>
        /// <returns>返回转换结果。Key 是否转换成功  value转换结果</returns>
        //public static KeyValuePair<bool, string> LabelDataDicConvert(string labelCommandTemplate, Dictionary<string, string> labelDataDic)
        //{
        //    string labelCommand = labelCommandTemplate;
        //    //if (labelDataDic == null||!labelDataDic.Any())
        //    if (labelDataDic == null || labelDataDic.Count == 0)
        //    {
        //        return new KeyValuePair<bool, string>(false, labelCommand);
        //    }

        //    foreach (var labelData in labelDataDic)
        //    {
        //        labelCommand = labelCommand.Replace("{{" + labelData.Key + "}}", labelData.Value);
        //    }
        //    return new KeyValuePair<bool, string>(true, labelCommand);
        //}
        public static KeyValuePair<bool, string> LabelDataDicConvert(string labelCommandTemplate, Dictionary<string, string> labelDataDic)
        {
            string labelCommand = labelCommandTemplate;
            //if (labelDataDic == null||!labelDataDic.Any())
            if (labelDataDic == null || labelDataDic.Count == 0)
            {
                return new KeyValuePair<bool, string>(false, labelCommand);
            }

            List<string> RomValList = new List<string>();
            foreach (var labelData in labelDataDic)
            {
                string key = labelData.Key;
                string val = labelData.Value;
                ////^FH\^FDLA,{{SN}}^FS -- 为二维码的定义，如果二维码的SN中含有中文，在转换的时候就转换成文字了，而不是二维码了。
                //if (labelCommand.Contains("^FDLA,{{" + key + "}}") || labelCommand.Contains("^FDLA{{" + key + "}}") || labelCommand.Contains("A{{" + key + "}}"))
                //{
                //    labelCommand = labelCommand.Replace("{{" + key + "}}", val);
                //}
                //else
                //{
                //    if (Regex.IsMatch(labelData.Value, @"[\u4e00-\u9fa5]"))
                //    {
                //        //byte[] bytes = Encoding.UTF8.GetBytes(labelData.Value);
                //        //labelCommand = labelCommand.Replace("{{" + labelData.Key + "}}", Convert.ToBase64String(bytes));
                //        //针对中文的实现原理：先将中文转换为图像，然后在原有位置建立同图像的引用关系
                //        string romVal = "";
                //        string tmp = ZPL_DrawCH(val, key, ref romVal);
                //        RomValList.Add(romVal);
                //        labelCommand = labelCommand.Replace("{{" + key + "}}", tmp);
                //    }
                //    else
                //    {
                //        labelCommand = labelCommand.Replace("{{" + key + "}}", val);
                //    }
                //}
                labelCommand = labelCommand.Replace("{{" + key + "}}", val);
            }
            string RomValStr = string.Empty;
            //如果有中文图像定义，则将全部拼接起来放到 ZPL打印命令的最前面（放到最后面应该也可以，没有测试）
            foreach (var RomVal in RomValList)
            {
                RomValStr += RomVal;
            }
            string LabelCommand = RomValStr + labelCommand;
            return new KeyValuePair<bool, string>(true, LabelCommand);
        }

        /// <summary>
        /// 打印中文
        /// </summary>
        /// <param name="px">起点X坐标</param>
        /// <param name="py">起点Y坐标</param>
        /// <param name="FileName">文本</param>
        /// <param name="RomName">为unicode时模板变量</param>
        /// <param name="hexBuf">返回调用参数，一般插入^XA前面</param>
        /// <param name="FontName">字体名称，如：宋体</param>
        /// <param name="Height">字体高度</param>
        /// <param name="Width">字体宽度--可不设置</param>
        /// <param name="IsBold">是否粗体</param>
        /// <param name="IsItalic">是否斜体</param>
        /// <returns>返回ZPL命令</returns>
        public static string ZPL_DrawCH(string FileName, string RomName, ref string hexBuf, string FontName = "宋体", int Height = 20, int Width = 0, int IsBold = 0, int IsItalic = 0)
        {
            StringBuilder hexbuf = new StringBuilder(10240);

            //ZPL打印中文命令：^FO60,90^XGtemp1,1,1^FS
            if (string.IsNullOrEmpty(FontName)) FontName = "宋体";
            int count = ConvertUnicodeKit.GETFONTHEX(FileName, FontName, RomName, 0, Height, Width, IsBold, IsItalic, hexbuf);
            if (count > 0)
            {
                //hexBuf为通过GETFONTHEX转换后的图像信息，通过 ^XG拼装的变量 和 hexBuf建立起对应关系；示例如下：
                //通过^XGprocurement_type映射到~DGprocurement_type对应的图像
                //^FT129,184 ^ A0N,21,21 ^ FH\^FD ^XGprocurement_type ^ FS
                // hexBuf内容为：
                // ~DGprocurement_type,00400,020,hW04L01H04I0H2gJ08L02104I041gJ08L021IFC0410CK01E07
                //83C0F81E078010783CH04304080BEF0E78H02108H42104210840108H42H0420430182H042I040H8H
                //4H10H2H1020308H41H0C0IF01IF8H4I0409024H102409020210241H0801BH0282H0H4I0409020210
                //2409020610202018020C04821848I02H1020EH0H40H84041020E0101C04C0HFE058I01E10201H084
                //08780C1020103023FBH0820468I02H102H081040H8408102H082J02H0FDF8H4I040902H082040902
                //18102H086H0FE2H08010H4I0409024084040902101024084H08H2H07HF042I040H8H40H8H2H1021H
                //08H4084H08H2H0401042I02108H4H10H210842H08H4108H0FE2H0401041I01E0783E1FE1E0782H07
                //83E08H0802H04010E38W04L01K0EH07HFgT04H0401hL0
                hexBuf = hexbuf.ToString();
                //返回 ^XG拼装的变量
                return $"^XG{RomName}";
            }
            else
            {
                return "";
            }
        }

        #endregion # 根据标签数据将打印模板转换打印命令——string LabelDataDicConvert(this string labelCommandTemplate, Dictionary<string,string> labelDataDic)

        #region # 转换命令—— ConvertCommand()

        /// <summary>
        /// 转换命令
        /// </summary>
        public static string ConvertCommand(string labelCommandTemplate, Dictionary<string, string> labelDataDic)
        {
            string LabelCommand = string.Empty;
            var convertResult = LabelDataDicConvert(labelCommandTemplate, labelDataDic);
            LabelCommand = convertResult.Value;
            return LabelCommand;
        }

        #endregion # 转换命令—— ConvertCommand()
    }
}