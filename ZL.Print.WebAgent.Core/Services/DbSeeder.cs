using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Services.Security;

namespace ZL.Print.WebAgent.Services
{
    public static class DbSeeder
    {
        public static async Task SeedAsync(
            PrintDbContext db,
            bool includeExtendedFeatures = true,
            bool includeSampleData = true)
        {
            bool hasChanges = false;

            if (includeSampleData)
            {
                // 1. Seed Printers
                if (!await db.PrinterConfigs.AnyAsync())
                {
                    var p1 = new PrinterConfig
                    {
                        Id = "p-net-01",
                        Name = "仓库-1号网络打印机",
                        Address = "127.0.0.1:9100",
                        Type = "tcp",
                        GroupName = "Main_Warehouse",
                        Priority = 10
                    };
                    var p2 = new PrinterConfig
                    {
                        Id = "p-com-01",
                        Name = "产线-2号串口打标机",
                        Address = "COM1",
                        Type = "serial",
                        GroupName = "Line_Production"
                    };
                    var p3 = new PrinterConfig
                    {
                        Id = "p-usb-01",
                        Name = "办公-3号桌面打印机 (USB)",
                        Address = "USB001",
                        Type = "usb",
                        GroupName = "Office",
                        Protocol = "TSPL"
                    };
                    var p4 = new PrinterConfig
                    {
                        Id = "p-file-01",
                        Name = "测试-4号虚拟打印机 (File)",
                        Address = "/tmp/printer_output.zpl",
                        Type = "file",
                        GroupName = "Lab",
                        Protocol = "ZPL"
                    };

                    db.PrinterConfigs.AddRange(p1, p2, p3, p4);
                    hasChanges = true;
                }

                // 2. Seed Templates
                if (!await db.LabelTemplates.AnyAsync())
                {
                    db.LabelTemplates.AddRange(
                        new LabelTemplate
                        {
                            Name = "成品合格证 (生产线)",
                            Description = "用于成品包装，包含自动流水号和班次信息",
                            DefaultPrinterId = "p-net-01",
                            Content = @"^XA^CI28
^FO50,50^A0N,40,40^FDPRODUCT PASS^FS
^FO50,110^A0N,30,30^FDMaterial: {{MaterialName}}^FS
^FO50,150^A0N,30,30^FDDate: {{Date_Today}}  Shift: {{Shift}}^FS
^FO50,200^A0N,30,30^FDSN: {{AUTO_SN:Prod_SN}}^FS
^FO50,250^B3N,N,100,Y,N^FD{{AUTO_SN:Prod_SN}}^FS
^XZ"
                        },
                        new LabelTemplate
                        {
                            Name = "原材料入库单",
                            Description = "仓库收货使用，支持${}占位符",
                            DefaultPrinterId = "p-net-01",
                            Content = @"^XA^CI28
^FO50,50^A0N,40,40^FDWH RECEIPT^FS
^FO50,110^A0N,30,30^FDLot: ${LotNo}^FS
^FO50,150^A0N,30,30^FDQty: ${Quantity} ${Unit}^FS
^FO50,200^B3N,N,80,Y,N^FD${LotNo}^FS
^XZ"
                        }
                    );
                    hasChanges = true;
                }

                // 3. Seed Default Admin (hashed password)
                if (!await db.SystemUsers.AnyAsync())
                {
                    var passwordHasher = new PasswordHashService();
                    db.SystemUsers.Add(new SystemUser
                    {
                        Username = "admin",
                        PasswordHash = passwordHasher.HashPassword("admin123"),
                        Role = "Admin"
                    });
                    hasChanges = true;
                }
            }

            // 4. Seed/补齐 Default System Params（兼容老版本库）
            async Task EnsureSystemParameterAsync(SystemParameter item)
            {
                if (await db.SystemParameters.AnyAsync(p => p.Key == item.Key))
                {
                    return;
                }

                db.SystemParameters.Add(item);
                hasChanges = true;
            }

            if (includeExtendedFeatures)
            {
                await EnsureSystemParameterAsync(new SystemParameter
                {
                    Key = "Feature.IoTrigger.Enabled",
                    Value = "true",
                    Description = "试验性功能：启用 IO 边缘触发引擎 (Master Polling)",
                    Category = "Feature"
                });

                await EnsureSystemParameterAsync(new SystemParameter { Key = "Diagnostic.RetryCount", Value = "2", Category = "Config", Description = "诊断指令重试次数" });
                await EnsureSystemParameterAsync(new SystemParameter { Key = "Diagnostic.TimeoutMs", Value = "2000", Category = "Config", Description = "诊断指令全局超时时间(ms)" });
                await EnsureSystemParameterAsync(new SystemParameter { Key = "Diagnostic.ProbeEnabled", Value = "true", Category = "Config", Description = "是否在执行详细诊断前自动探测连接能力" });
                await EnsureSystemParameterAsync(new SystemParameter { Key = "Diagnostic.FallbackEnabled", Value = "true", Category = "Config", Description = "诊断读取失败时是否允许降级返回部分数据" });
                await EnsureSystemParameterAsync(new SystemParameter { Key = "Diagnostic.HealthCheckTimeoutMs", Value = "350", Category = "Config", Description = "后台健康探测单次命令超时时间(ms)" });
            }
            else
            {
                var removableKeys = await db.SystemParameters
                    .Where(p => p.Key == "Feature.IoTrigger.Enabled" || p.Key.StartsWith("Diagnostic."))
                    .ToListAsync();
                if (removableKeys.Count > 0)
                {
                    db.SystemParameters.RemoveRange(removableKeys);
                    hasChanges = true;
                }
            }

            if (hasChanges)
            {
                await db.SaveChangesAsync();
            }
        }
    }
}
