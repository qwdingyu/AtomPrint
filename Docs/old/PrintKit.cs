using Mes.Dao;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ZL.Model;

namespace Mes
{
    public class PrintKit
    {
        private static PmsPrintInfoDao pmsPrintInfoDao = new PmsPrintInfoDao();
        private static PrintLogDao printLogDao = new PrintLogDao();
        public static BomBarCodeDao bomBarCodeDao = new BomBarCodeDao();

        /// <summary>
        /// 针对ZPL打印模做特殊替换
        /// </summary>
        /// <param name="dict"></param>
        /// <returns></returns>
        public static Dictionary<string, string> DictValChg(Dictionary<string, string> dict)
        {
            if (GlobalV.c.IsBtMode) return dict;
            else
            {
                Dictionary<string, string> _d = new Dictionary<string, string>();
                foreach (var it in dict)
                {
                    //去除所有的Unicode
                    //_d.Add(it.Key, it.Value.RemoveUnicode());
                    _d.Add(it.Key, it.Value);
                }
                if (dict.ContainsKey("规范"))
                {
                    string specText = dict["规范"];
                    string spec = specText;
                    string materialQuality = "";
                    if (!string.IsNullOrEmpty(specText) && specText.ContainsUnicode())
                    {
                        spec = specText.RemoveUnicode();
                        materialQuality = specText.GetUnicode();
                    }
                    _d["规范"] = spec;
                    if (dict.ContainsKey("材质"))
                    {
                        _d["材质"] = materialQuality;
                    }
                    else
                    {
                        _d.Add("材质", materialQuality);
                    }
                }
                return _d;
            }
        }

        public static bom_barcode getBomBarCodeId(Dictionary<string, string> dict, string station_no)
        {
            bom_barcode BarDef = new bom_barcode();
            int code_type = 0;
            try
            {
                if (dict == null || dict.Count == 0) return null;
                if (dict.ContainsKey("二维码") && !string.IsNullOrEmpty(dict["二维码"].ToString()))
                {
                    // 有二维码字段，且字段值不为空 使用二维码模板
                    code_type = 1;
                }
                BarDef = bomBarCodeDao.GetByCodeType(station_no, code_type);
            }
            catch (Exception ex)
            {
                string err = ex.Message;
                throw;
            }

            return BarDef;
        }
        public static async Task<(bool ok, string err)> sendZplToPrinterAsync(string barcode, string station_no)
        {
            bool ok = false;
            try
            {
                if (string.IsNullOrEmpty(barcode))
                {
                    return (false, $"未扫描条码，【{station_no}】工位不能进行打印！");
                }

                // 在后台线程中获取参数字典
                var dict = await Task.Run(() => pmsPrintInfoDao.getPrintParamListByCode(barcode, GlobalV.runMode));
                if (dict == null || dict.Count == 0)
                {
                    return (false, $"获取【{barcode}】参数字典为空，【{station_no}】工位不能进行打印！");
                }

                dict = DictValChg(dict);
                bom_barcode BarDef = getBomBarCodeId(dict, station_no);
                if (BarDef == null)
                {
                    return (false, $"打印模板对象为空！无法打印！");
                }

                int bomBarCodeId = BarDef.id;
                UIEvent.OnPrintTplChanged?.Invoke(station_no, bomBarCodeId);

                if (bomBarCodeId == 0)
                {
                    return (false, $"无打印模板，【{station_no}】工位不能进行打印！");
                }

                // 在后台线程中执行打印
                string err = await Task.Run(() => PrintfFuc.DoPrint(bomBarCodeId, dict));
                if (string.IsNullOrEmpty(err))
                {
                    ok = true;
                    printLogDao.Add(new Dao.Model.print_log()
                    {
                        company_id = GlobalV.c.CompanyId,
                        plant_id = GlobalV.c.PlantId,
                        line = GlobalV.c.Line,
                        station_no = station_no,
                        print_mode = GlobalV.runMode ? "自动" : "手动",
                        barcode = barcode,
                        bom_barcode_id = bomBarCodeId,
                        bom_barcode_desc = BarDef.description,
                        print_date = DateTime.Now.Date,
                        print_params = JsonConvert.SerializeObject(dict),
                        created_at = DateTime.Now,
                    });
                }
                return (ok, err);
            }
            catch (Exception ex)
            {
                string err = ex.Message;
                return (false, $"【{barcode}】【{station_no}】工位打印异常！{err}");
            }
        }

        public static async Task<(bool ok, string err)> sendZplToPrinterAsync(string barcode, string station_no, int bomBarCodeId)
        {
            bool ok = false;
            try
            {
                if (string.IsNullOrEmpty(barcode))
                {
                    return (false, $"未扫描条码，【{station_no}】工位不能进行打印！");
                }
                if (bomBarCodeId == 0)
                {
                    return (false, $"无打印模板，【{station_no}】工位不能进行打印！");
                }

                bom_barcode BarDef = await Task.Run(() => bomBarCodeDao.GetById(bomBarCodeId));
                if (BarDef == null) { return (false, $"打印模板对象为空！无法打印！"); }

                var dict = await Task.Run(() => pmsPrintInfoDao.getPrintParamListByCode(barcode, GlobalV.runMode));
                if (dict == null || dict.Count == 0)
                {
                    return (false, $"获取【{barcode}】参数字典为空，【{station_no}】工位不能进行打印！");
                }
                dict = DictValChg(dict);
                string err = await Task.Run(() => PrintfFuc.DoPrint(bomBarCodeId, dict));
                if (string.IsNullOrEmpty(err))
                {
                    ok = true;
                    printLogDao.Add(new Dao.Model.print_log()
                    {
                        company_id = GlobalV.c.CompanyId,
                        plant_id = GlobalV.c.PlantId,
                        line = GlobalV.c.Line,
                        station_no = station_no,
                        print_mode = GlobalV.runMode ? "自动" : "手动",
                        barcode = barcode,
                        bom_barcode_id = bomBarCodeId,
                        bom_barcode_desc = BarDef.description,
                        print_date = DateTime.Now.Date,
                        print_params = JsonConvert.SerializeObject(dict),
                        created_at = DateTime.Now,
                    });
                }
                return (ok, err);
            }
            catch (Exception ex)
            {
                string err = ex.Message;
                return (false, $"【{barcode}】【{station_no}】工位打印异常！{err}");
            }
        }

        public static (bool ok, string err) sendZplToPrinter(string barcode, string station_no)
        {
            bool ok = false;
            try
            {
                if (string.IsNullOrEmpty(barcode))
                {
                    return (false, $"未扫描条码，【{station_no}】工位不能进行打印！");
                }

                var dict = pmsPrintInfoDao.getPrintParamListByCode(barcode, GlobalV.runMode);
                if (dict == null || dict.Count == 0)
                {
                    return (false, $"获取【{barcode}】参数字典为空，【{station_no}】工位不能进行打印！");
                }
                dict = DictValChg(dict);
                bom_barcode BarDef = getBomBarCodeId(dict, station_no);
                if (BarDef == null) { return (false, $"打印模板对象为空！无法打印！"); }
                int bomBarCodeId = BarDef.id;
                UIEvent.OnPrintTplChanged?.Invoke(station_no, bomBarCodeId);
                if (bomBarCodeId == 0)
                {
                    return (false, $"无打印模板，【{station_no}】工位不能进行打印！");
                }

                string err = PrintfFuc.DoPrint(bomBarCodeId, dict);
                if (string.IsNullOrEmpty(err))
                {
                    ok = true;
                    printLogDao.Add(new Dao.Model.print_log()
                    {
                        company_id = GlobalV.c.CompanyId,
                        plant_id = GlobalV.c.PlantId,
                        line = GlobalV.c.Line,
                        station_no = station_no,
                        print_mode = GlobalV.runMode ? "自动" : "手动",
                        barcode = barcode,
                        bom_barcode_id = bomBarCodeId,
                        bom_barcode_desc = BarDef.description,
                        print_date = DateTime.Now.Date,
                        print_params = JsonConvert.SerializeObject(dict),
                        created_at = DateTime.Now,
                    });
                }
                return (ok, err);
            }
            catch (Exception ex)
            {
                string err = ex.Message;
                return (false, $"【{barcode}】【{station_no}】工位打印异常！{err}");
            }
        }

        public static (bool ok, string err) sendZplToPrinter(string barcode, string station_no, int bomBarCodeId)
        {
            bool ok = false;
            try
            {
                if (string.IsNullOrEmpty(barcode))
                {
                    return (false, $"未扫描条码，【{station_no}】工位不能进行打印！");
                }
                if (bomBarCodeId == 0)
                {
                    return (false, $"无打印模板，【{station_no}】工位不能进行打印！");
                }
                bom_barcode BarDef = bomBarCodeDao.GetById(bomBarCodeId);

                if (BarDef == null) { return (false, $"打印模板对象为空！无法打印！"); }

                var dict = pmsPrintInfoDao.getPrintParamListByCode(barcode, GlobalV.runMode);
                if (dict == null || dict.Count == 0)
                {
                    return (false, $"获取【{barcode}】参数字典为空，【{station_no}】工位不能进行打印！");
                }
                dict = DictValChg(dict);
                string err = PrintfFuc.DoPrint(bomBarCodeId, dict);
                if (string.IsNullOrEmpty(err))
                {
                    ok = true;
                    printLogDao.Add(new Dao.Model.print_log()
                    {
                        company_id = GlobalV.c.CompanyId,
                        plant_id = GlobalV.c.PlantId,
                        line = GlobalV.c.Line,
                        station_no = station_no,
                        print_mode = GlobalV.runMode ? "自动" : "手动",
                        barcode = barcode,
                        bom_barcode_id = bomBarCodeId,
                        bom_barcode_desc = BarDef.description,
                        print_date = DateTime.Now.Date,
                        print_params = JsonConvert.SerializeObject(dict),
                        created_at = DateTime.Now,
                    });
                }
                return (ok, err);
            }
            catch (Exception ex)
            {
                string err = ex.Message;
                return (false, $"【{barcode}】【{station_no}】工位打印异常！{err}");
            }
        }

        public static (bool ok, string err) sendZplToPrinter(Dictionary<string, string> dict, string station_no, int bomBarCodeId)
        {
            bool ok = false;
            try
            {
                if (bomBarCodeId == 0)
                {
                    return (false, $"无打印模板，【{station_no}】工位不能进行打印！");
                }
                bom_barcode BarDef = bomBarCodeDao.GetById(bomBarCodeId);

                if (BarDef == null) { return (false, $"打印模板对象为空！无法打印！"); }

                if (dict == null || dict.Count == 0)
                {
                    return (false, $"获取参数字典为空，【{station_no}】工位不能进行打印！");
                }
                string barcode = dict.ContainsKey("工字轮条码") ? dict["工字轮条码"] : "-";
                dict = DictValChg(dict);
                string err = PrintfFuc.DoPrint(bomBarCodeId, dict);
                if (string.IsNullOrEmpty(err))
                {
                    ok = true;
                    printLogDao.Add(new Dao.Model.print_log()
                    {
                        company_id = GlobalV.c.CompanyId,
                        plant_id = GlobalV.c.PlantId,
                        line = GlobalV.c.Line,
                        station_no = station_no,
                        print_mode = GlobalV.runMode ? "自动" : "手动",
                        barcode = barcode,
                        bom_barcode_id = bomBarCodeId,
                        bom_barcode_desc = BarDef.description,
                        print_date = DateTime.Now.Date,
                        print_params = JsonConvert.SerializeObject(dict),
                        created_at = DateTime.Now,
                    });
                }
                return (ok, err);
            }
            catch (Exception ex)
            {
                string err = ex.Message;
                return (false, $"【{station_no}】工位打印异常！{err}");
            }
        }
    }
}