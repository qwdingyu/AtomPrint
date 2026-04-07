using Mes.Dao;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ZL.Model;
using ZL.PFLite.Common;
using ZL.PFLite.Net;
using ZL.Print;
using ZL.Print.CommuicationModel;

namespace Mes
{
    public class PrintfFuc
    {
        public static BomBarCodeDao bomBarCodeDao = new BomBarCodeDao();

        /// <summary>
        /// 从字符串中提取{{XX}} 当做需要检查的参数
        /// </summary>
        /// <param name="str"></param>
        /// <returns></returns>
        public static List<string> GetParams(string str)
        {
            List<string> paramList = new List<string>();
            //str = "aaaa{{xxx}}aaaaa{{bbbb}}cccc";
            var patern = "(?<=\\{{)[^\\}}]+";
            if (Regex.Matches(str, patern).Count > 0)
            {
                foreach (var regexstr in Regex.Matches(str, patern))
                {
                    paramList.Add(regexstr.ToString());
                }
            }
            return paramList;
        }

        public static bool CheckParms(string str, Dictionary<string, string> labelDataDic)
        {
            List<string> paramList = new List<string>();
            List<string> ValList = new List<string>();
            paramList = GetParams(str);
            //var keys = labelDataDic.Keys;
            foreach (var it in labelDataDic)
            {
                ValList.Add(it.Key);
            }
            return paramList.All(ValList.Contains) && paramList.Count <= ValList.Count;
        }

        public static string DoPrint(int BarDefId, string PrintValJson)
        {
            try
            {
                bom_barcode BarDef = bomBarCodeDao.GetById(BarDefId);
                return DoPrint(BarDef, PrintValJson);
            }
            catch (Exception ex)
            {
                return ex.Message;
                //throw;
            }
        }

        public static string DoPrint(int BarDefId, Dictionary<string, string> labelDataDic)
        {
            try
            {
                bom_barcode BarDef = bomBarCodeDao.GetById(BarDefId);
                return DoPrint(BarDef, labelDataDic);
            }
            catch (Exception ex)
            {
                return ex.Message;
                //throw;
            }
        }

        public static string DoPrint(bom_barcode BarDef, string PrintValJson)
        {
            string msg = "";
            try
            {
                int Id = BarDef.id;
                //打印模式ZPL,BT
                string PrintMode = BarDef.print_mode;
                string PrintContent = BarDef.content;
                byte PrintType = BarDef.print_type;
                if (string.IsNullOrEmpty(PrintContent)) { msg = $"Id={Id}设定的条码模板内容为空！无法打印！"; return msg; }

                if (!JsonSplit.IsJson(PrintValJson))
                {
                    msg = $"PrintValJson={PrintValJson} 不符合JSON规范，请检查！";
                    return msg;
                }
                Dictionary<string, string> labelDataDic = new Dictionary<string, string>();
                labelDataDic = JsonConvert.DeserializeObject<Dictionary<string, string>>(PrintValJson);
                return DoPrint(BarDef, labelDataDic);
            }
            catch (Exception ex)
            {
                msg = $"打印失败！异常：{ex.Message}";
                LogKit.WriteLogs(msg);
            }
            return msg;
        }

        public static string DoPrint(bom_barcode BarDef, Dictionary<string, string> labelDataDic)
        {
            string msg = "";
            try
            {
                if (BarDef == null) { msg = $"打印模板对象为空！无法打印！"; return msg; }
                int Id = BarDef.id;
                //打印模式ZPL,BT
                string PrintMode = BarDef.print_mode;
                string PrintContent = BarDef.content;
                byte PrintType = BarDef.print_type;
                int copy = 1;//打印份数
                if (string.IsNullOrEmpty(PrintContent)) { msg = $"Id={Id}设定的条码模板内容为空！无法打印！"; return msg; }

                if (labelDataDic == null)
                {
                    msg = $"labelDataDic 字典为空，请检查！";
                    return msg;
                }

                if (!labelDataDic.ContainsKey("PrintTime"))
                {
                    labelDataDic.Add("PrintTime", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                }
                if (GlobalV.c.Debug)
                {
                    foreach (var it in labelDataDic)
                    {
                        LogKit.WriteLogs($"{it.Key}= {it.Value}");
                    }
                }
                if (string.IsNullOrEmpty(PrintMode) || PrintMode.ToUpper() == "ZPL")
                {
                    string PrintParams = BarDef.print_params;
                    if (string.IsNullOrEmpty(PrintParams)) { msg = $"Id={Id}设定的打印机参数为空！无法打印！"; return msg; }
                    //if (!PrintContent.Contains("^XA^CI28^XZ"))
                    //{
                    //    PrintContent = "^XA^CI28^XZ" + PrintContent;
                    //}
                    if (!CheckParms(PrintContent, labelDataDic))
                    {
                        if (GlobalV.c.Debug)
                        {
                            msg = $" 需要的参数不一致，请检查！";
                            LogKit.WriteLogs(msg);
                        }
                        //return msg;
                    }
                    string PrintLabelCommand = LabelCmdConverter.ConvertCommand(PrintContent, labelDataDic);
                    if (GlobalV.c.Debug)
                    {
                        LogKit.WriteLogs($"打印指令为：【{PrintLabelCommand}】！");
                    }
                    var ParamsDic = JsonConvert.DeserializeObject<Dictionary<string, string>>(PrintParams);

                    if (!ParamsDic.ContainsKey("Encoding")) { msg = $"打印模式为【{PrintType}】的打印参数未定义【Encoding】参数！"; return msg; }

                    Encoding printerEncoding = Encoding.UTF8;
                    string Encode = ParamsDic["Encoding"];
                    printerEncoding = GetEncoding(Encode);
                    bool PrintRes = false;
                    if (PrintType == 1)
                    {
                        //{"PrinterName":"xxxx", "Encoding":"UTF8"}
                        //默认打印机模式
                        if (!ParamsDic.ContainsKey("PrinterName")) { msg = $"打印模式为【{PrintType}】的打印参数未定义【PrinterName】参数！"; return msg; }
                        string PrinterName = ParamsDic["PrinterName"];
                        UsbModel usbModel = new UsbModel(printerEncoding, PrinterName);
                        for (int i = 0; i < copy; i++)
                        {
                            PrintRes = LabelPrintHelper.PrintLabelByUsb(PrintLabelCommand, usbModel);
                            if (PrintRes) { msg = ""; return msg; }
                            else { msg = $"打印模式为【{PrintType}=默认打印机模式】，第【{i}】次打印失败！"; return msg; }
                        }
                    }
                    else if (PrintType == 2)
                    {
                        //{"PrinterIp":"127.0.0.1", "PrinterPort":"5000", "Encoding":"UTF8"}
                        //网络打印模式
                        if (!ParamsDic.ContainsKey("PrinterIp")) { msg = $"打印模式为【{PrintType}】的打印参数未定义【PrinterIp】参数！"; return msg; }
                        if (!ParamsDic.ContainsKey("PrinterPort")) { msg = $"打印模式为【{PrintType}】的打印参数未定义【PrinterPort】参数！"; return msg; }
                        string PrinterIp = ParamsDic["PrinterIp"];
                        int PrinterPort = int.Parse(ParamsDic["PrinterPort"]);
                        if (!PingKit.PingIP(PrinterIp)) { msg = $"打印机IP【{PrinterIp}】无法连接！"; return msg; }
                        var tcpModel = new TcpModel(printerEncoding, PrinterIp, PrinterPort);
                        for (int i = 0; i < copy; i++)
                        {
                            PrintRes = LabelPrintHelper.PrintLabelByTcp(PrintLabelCommand, tcpModel);
                            //LabelPrintHelper.PrintLabelByTcp(PrintLabelCommand, tcpModel);
                            if (PrintRes)
                            {
                                msg = "";
                                return msg;
                            }
                            else
                            {
                                msg = $"打印模式为【{PrintType}=网络打印模式】，第【{i}】次打印失败！";
                                return msg;
                            }
                        }
                    }
                }
                else if (PrintMode.ToUpper() == "BT")
                {
                    if (GlobalV.c.btPrintHelper == null)
                    {
                        msg = $"打印模式为【{PrintMode}】未进行实例化！";
                        return msg;
                    }
                    var ok = GlobalV.c.btPrintHelper.Print(labelDataDic, copy, PrintContent);
                    var okStr = ok ? "打印成功" : "打印失败";
                    msg = $"打印模式为【{PrintMode}】【{okStr}】！";
                    return msg;
                }
            }
            catch (Exception ex)
            {
                msg = $"打印失败！异常：{ex.Message}";
                LogKit.WriteLogs(msg);
            }
            return msg;
        }

        public static Encoding GetEncoding(string MsgEncoding)
        {
            Encoding _c = Encoding.Default;
            switch (MsgEncoding)
            {
                case "Default":
                    _c = Encoding.Default;
                    break;

                case "UTF8":
                    _c = Encoding.UTF8;
                    break;

                case "ASCII":
                    _c = Encoding.ASCII;
                    break;

                case "Unicode":
                    _c = Encoding.Unicode;
                    break;

                case "GB2312":
                    _c = Encoding.GetEncoding("gb2312");
                    break;

                case "GBK":
                    _c = Encoding.GetEncoding("GBK");
                    break;

                default:
                    _c = Encoding.Default;
                    break;
            }
            return _c;
        }
    }
}