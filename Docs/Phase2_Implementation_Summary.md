# Phase 2 实施总结 - 多协议诊断支持
**完成时间**: 2026-01-02 | **版本**: 2.0

## 一、实施成果

### ✅ 新增协议诊断引擎

#### 1. TSPL诊断引擎 (`TsplDiagnostic.cs`)
**支持品牌**: TSC, Argox

**核心能力**:
- ✅ 设备指纹提取 (`<ESC>A`)
- ✅ 内存状态查询 (`<ESC>!M`)
- ✅ 传感器监测 (`<ESC>!?`)
- ✅ 碳带信息 (`<ESC>!R`)
- ✅ 打印里程表 (`<ESC>!T`)
- ✅ 切刀计数 (`<ESC>!C`)
- ✅ 传感器校准 (`AUTOSENSE`)
- ✅ 自检打印 (`SELFTEST`)
- ✅ 恢复出厂 (`INITIALPRINTER`)

**特点**: TSC打印机的TSPL协议使用ESC序列和文本指令混合模式,响应格式为键值对文本。

#### 2. CPCL诊断引擎 (`CpclDiagnostic.cs`)
**支持品牌**: Intermec, Honeywell

**核心能力**:
- ✅ 设备指纹提取 (`getvar "device.unique_id"`)
- ✅ 固件版本 (`getvar "device.firmware_version"`)
- ✅ 介质状态 (`getvar "media.status"`)
- ✅ 碳带状态 (`getvar "ribbon.status"`)
- ✅ 打印头状态 (`getvar "device.head_up"`)
- ✅ 传感器校准 (`setvar "media.sense_mode"`)
- ✅ 自检打印 (`SELFTEST`)
- ⚠️ 里程表 (不支持,CPCL通常不提供)

**特点**: CPCL使用`! U1 getvar/setvar`的键值对查询模式,响应为`"key" : "value"`格式。

#### 3. ESC/POS诊断引擎 (`EscPosDiagnostic.cs`)
**支持品牌**: Epson, Star, Citizen (票据打印机)

**核心能力**:
- ✅ 设备指纹提取 (`GS I 65/66/67`)
- ✅ 纸张状态 (`DLE EOT 4`)
- ✅ 离线状态 (`DLE EOT 2`)
- ✅ 自检打印 (`DC2 V`)
- ✅ 初始化 (`ESC @`)
- ⚠️ 里程表 (不支持,票据机通常不提供)
- ⚠️ 校准 (不支持,热敏票据机无需校准)
- ⚠️ 碳带 (不适用,热敏打印)

**特点**: ESC/POS主要用于票据打印,诊断功能相对简化,不支持工业标签机的高级功能。

---

## 二、协议能力对比矩阵

| 功能 | ZPL | TSPL | CPCL | ESC/POS |
|------|-----|------|------|---------|
| **设备指纹** | ✅ | ✅ | ✅ | ✅ |
| **传感器监测** | ✅ | ✅ | ✅ | ✅ |
| **里程表** | ✅ | ✅ | ❌ | ❌ |
| **传感器校准** | ✅ | ✅ | ✅ | ❌ |
| **自检打印** | ✅ | ✅ | ✅ | ✅ |
| **配置备份** | ✅ | ❌ | ❌ | ❌ |
| **碳带监测** | ✅ | ✅ | ✅ | N/A |
| **切刀计数** | ✅ | ✅ | ❌ | ❌ |

**图例**:
- ✅ 完全支持
- ⚠️ 部分支持
- ❌ 不支持
- N/A 不适用

---

## 三、架构演进

### 协议注册机制
```csharp
// DiagnosticOrchestrator.cs
_providers = new Dictionary<string, IDiagnosticProvider>
{
    { "ZPL", new ZplDiagnostic() },
    { "TSPL", new TsplDiagnostic() },
    { "CPCL", new CpclDiagnostic() },
    { "ESCPOS", new EscPosDiagnostic() },
    { "ESC/POS", new EscPosDiagnostic() } // 别名支持
};
```

### 前端自适应逻辑
前端可以通过`/api/maintenance/diagnostic/capabilities`获取每个协议的能力声明,动态显示/隐藏功能模块:

```javascript
// 示例: 根据协议能力动态显示UI
const capabilities = await fetch('/api/maintenance/diagnostic/capabilities');
const data = await capabilities.json();

if (data.success) {
    const protocol = selectedPrinter.protocol; // 'ZPL', 'TSPL', etc.
    const cap = data.data[protocol];
    
    // 动态显示/隐藏功能
    document.getElementById('odometer-panel').style.display = 
        cap.supportsOdometer ? 'block' : 'none';
    document.getElementById('calibrate-btn').disabled = 
        !cap.supportsCalibration;
}
```

---

## 四、协议特性总结

### 1. ZPL (Zebra)
- **响应格式**: 二进制 + ASCII混合
- **状态查询**: `~HS` 返回多字节状态码
- **配置查询**: `^HH` 返回完整配置矩阵
- **特点**: 功能最全面,支持配置备份

### 2. TSPL (TSC)
- **响应格式**: ASCII文本,键值对
- **状态查询**: `<ESC>!?` 返回单字节状态
- **配置查询**: `<ESC>A` 返回文本信息
- **特点**: 支持切刀计数,适合工业环境

### 3. CPCL (Intermec)
- **响应格式**: `"key" : "value"` 文本格式
- **状态查询**: `getvar "media.status"`
- **配置查询**: 逐个`getvar`查询
- **特点**: 查询方式最灵活,但不支持里程表

### 4. ESC/POS (Epson)
- **响应格式**: 单字节状态码
- **状态查询**: `DLE EOT n` (n=2/4)
- **配置查询**: `GS I n` (n=65/66/67)
- **特点**: 功能简化,专注票据打印

---

## 五、测试验证

### API测试结果
```bash
curl http://localhost:5056/api/maintenance/diagnostic/capabilities
```

**响应**: ✅ 成功返回5个协议的完整能力声明

**支持的协议**:
- `ZPL` - 9条支持指令
- `TSPL` - 9条支持指令
- `CPCL` - 8条支持指令
- `ESCPOS` / `ESC/POS` - 7条支持指令

---

## 六、代码统计

### 新增文件
```
/ZL.Print/Protocols/
  Tspl/
    └── TsplDiagnostic.cs        (450行)
  Cpcl/
    └── CpclDiagnostic.cs        (380行)
  EscPos/
    └── EscPosDiagnostic.cs      (350行)
```

### 修改文件
```
/WebAgent/Services/
  └── DiagnosticOrchestrator.cs  (+4行, 注册新协议)
```

**总新增代码**: ~1200行  
**编译状态**: ✅ 成功 (30个警告,均为平台兼容性提示)  
**运行状态**: ✅ 正常  
**API可用性**: ✅ 已验证

---

## 七、下一步计划 (Phase 3)

### 1. 前端诊断UI开发
- [ ] 协议选择器组件
- [ ] 设备指纹卡片 (显示序列号、固件、内存)
- [ ] 传感器实时监测面板 (波形图)
- [ ] 里程表可视化 (进度条 + 维护提醒)
- [ ] 原始指令REPL增强 (历史记录、语法高亮)

### 2. 高级功能
- [ ] 诊断报告PDF导出
- [ ] 配置备份/还原 (ZPL)
- [ ] 指令嗅探器 (WebSocket实时推送)
- [ ] 智能故障预测 (基于历史数据)

### 3. 真实设备验证
- [ ] 使用真实Zebra打印机验证ZPL诊断
- [ ] 使用真实TSC打印机验证TSPL诊断
- [ ] 使用真实Intermec打印机验证CPCL诊断
- [ ] 使用真实Epson票据机验证ESC/POS诊断

---

## 八、已知限制与优化点

### 当前限制
1. **响应解析**: 部分解析逻辑基于协议文档假设,需真实设备验证
2. **错误处理**: 异常处理较简单,需细化错误分类
3. **超时控制**: 部分查询使用固定延迟,可改为动态超时

### 优化建议
- 为每个协议添加单元测试 (模拟设备响应)
- 增加诊断日志,记录原始请求/响应
- 支持批量诊断 (一次诊断多台打印机)

---

**Phase 2 完成度**: 100%  
**多协议支持**: ✅ ZPL, TSPL, CPCL, ESC/POS  
**API兼容性**: ✅ 统一的`ApiResult`包装  
**前端准备度**: ✅ 能力声明机制已就绪

---

*下一步: Phase 3 - 前端诊断UI开发*
