# 工业打印机诊断系统架构设计
**版本**: 1.0 | **日期**: 2026-01-02

## 一、设计原则

### 1.1 多品牌兼容性 (Multi-Vendor Support)
本系统必须支持以下主流工业打印机协议:
- **ZPL** (Zebra Programming Language) - Zebra, Honeywell
- **TSPL** (TSC Printer Language) - TSC, Argox
- **CPCL** (Common Printer Command Language) - Intermec, Honeywell
- **ESC/POS** (Epson Standard Code for POS) - Epson, Star, Citizen

### 1.2 架构分层
```
┌─────────────────────────────────────────┐
│   UI Layer (厂级维护控制台)              │
├─────────────────────────────────────────┤
│   Service Layer (诊断服务抽象)          │
│   - DiagnosticService (统一接口)        │
│   - ProtocolAdapter (协议适配器)        │
├─────────────────────────────────────────┤
│   Protocol Layer (协议实现层)           │
│   - ZplDiagnostic                       │
│   - TsplDiagnostic                      │
│   - CpclDiagnostic                      │
│   - EscPosDiagnostic                    │
├─────────────────────────────────────────┤
│   Transport Layer (通讯层)              │
│   - TCP/IP, USB, Serial                 │
└─────────────────────────────────────────┘
```

---

## 二、诊断功能矩阵 (Diagnostic Feature Matrix)

### 2.1 设备指纹 (Device Fingerprinting)

| 功能项 | ZPL | TSPL | CPCL | ESC/POS | 实现优先级 |
|--------|-----|------|------|---------|-----------|
| 序列号/主板ID | ~HI | <ESC>A | ID | GS I 65 | P0 |
| 固件版本 | ^HH | <ESC>A | VERSION | GS I 66 | P0 |
| 内存状态 | ~HM | <ESC>!M | MEMORY | GS I 67 | P1 |
| 打印里程 | ~HD | <ESC>!T | ODOMETER | - | P1 |
| 切刀计数 | ~HD | <ESC>!C | - | - | P2 |

### 2.2 传感器监测 (Sensor Monitoring)

| 功能项 | ZPL | TSPL | CPCL | ESC/POS | 实现优先级 |
|--------|-----|------|------|---------|-----------|
| 介质传感器 | ~HS | <ESC>!? | STATUS SENSOR | GS a | P0 |
| 打印头温度 | ~HQES | <ESC>!T | TEMP | - | P1 |
| 碳带传感器 | ~HS | <ESC>!R | RIBBON | - | P1 |
| 开盖检测 | ~HS | <ESC>!? | HEAD | GS r 1 | P0 |

### 2.3 协议调试 (Protocol Debugging)

| 功能项 | 说明 | 实现优先级 |
|--------|------|-----------|
| 原始指令REPL | 支持Text/HEX双模式 | P0 (已实现) |
| 指令嗅探器 | 记录双向通讯流 | P1 |
| 字体/资源列表 | 列出Flash存储内容 | P2 |
| 配置备份/还原 | 导出/导入设备配置 | P2 |

### 2.4 维护工具 (Maintenance Tools)

| 功能项 | ZPL | TSPL | CPCL | ESC/POS | 实现优先级 |
|--------|-----|------|------|---------|-----------|
| 传感器校准 | ~JC | <ESC>A | AUTOSENSE | - | P0 |
| 自检打印 | ~WC | SELFTEST | SELFTEST | GS ( A | P0 |
| 恢复出厂 | ^JUF | <ESC>R | RESET | GS ( E | P1 |
| 清理缓存 | ~JA | KILL | KILL | - | P1 |

---

## 三、实现路线图 (Implementation Roadmap)

### Phase 1: 核心架构 (Week 1-2)
**目标**: 建立可扩展的诊断框架

1. **创建诊断接口抽象**
   - `IDiagnosticProvider` 接口
   - `DiagnosticResult` 统一数据模型
   - `ProtocolCapability` 能力声明

2. **实现ZPL诊断引擎** (作为参考实现)
   - 完整的指纹提取
   - 传感器状态解析
   - 里程表读取

3. **前端诊断看板重构**
   - 协议自适应UI
   - 多标签页展示(指纹/传感器/工具)
   - 实时数据刷新

### Phase 2: 多协议支持 (Week 3-4)
**目标**: 扩展到TSPL、CPCL、ESC/POS

1. **TSPL诊断实现**
   - TSC特有的DUMP模式
   - 碳带节省模式检测

2. **CPCL诊断实现**
   - Intermec专有状态码

3. **ESC/POS诊断实现**
   - 票据打印机专用功能

### Phase 3: 高级功能 (Week 5-6)
**目标**: 智能分析与远程支持

1. **智能诊断引擎**
   - 故障预测(基于历史数据)
   - 配置优化建议

2. **诊断报告生成**
   - PDF导出
   - JSON结构化数据

3. **指令嗅探器**
   - WebSocket实时推送
   - 十六进制/ASCII双视图

---

## 四、数据模型设计

### 4.1 统一诊断结果模型
```csharp
public class DiagnosticResult
{
    public string Protocol { get; set; }           // ZPL/TSPL/CPCL/ESCPOS
    public DeviceFingerprint Fingerprint { get; set; }
    public SensorStatus Sensors { get; set; }
    public OdometerData Odometer { get; set; }
    public List<CapabilityInfo> Capabilities { get; set; }
    public DateTime Timestamp { get; set; }
}

public class DeviceFingerprint
{
    public string SerialNumber { get; set; }
    public string FirmwareVersion { get; set; }
    public string ModelName { get; set; }
    public MemoryInfo Memory { get; set; }
}

public class SensorStatus
{
    public SensorReading MediaSensor { get; set; }
    public SensorReading RibbonSensor { get; set; }
    public TemperatureReading HeadTemperature { get; set; }
    public bool IsHeadOpen { get; set; }
}

public class OdometerData
{
    public long TotalPrintedLength { get; set; }  // 单位: 英寸
    public long JobCount { get; set; }
    public long CutterCount { get; set; }
}
```

### 4.2 协议能力声明
```csharp
public class ProtocolCapability
{
    public string ProtocolName { get; set; }
    public bool SupportsFingerprint { get; set; }
    public bool SupportsSensorMonitor { get; set; }
    public bool SupportsOdometer { get; set; }
    public bool SupportsCalibration { get; set; }
    public List<string> SupportedCommands { get; set; }
}
```

---

## 五、UI设计规范

### 5.1 协议自适应显示
- 根据打印机协议类型,动态显示/隐藏功能模块
- 不支持的功能显示为灰色并标注"该协议不支持"

### 5.2 数据可视化
- **里程表**: 进度条 + 数值显示
- **传感器**: 实时波形图(类似示波器)
- **温度**: 温度计图标 + 色彩预警(绿/黄/红)

### 5.3 操作反馈
- 所有诊断操作显示进度条
- 成功/失败使用Toast通知
- 关键操作(如恢复出厂)需要二次确认

---

## 六、安全与权限

### 6.1 操作分级
- **Level 1 (只读)**: 查看指纹、传感器状态
- **Level 2 (维护)**: 校准、自检打印
- **Level 3 (管理员)**: 恢复出厂、固件升级

### 6.2 审计日志
- 所有诊断操作记录到 `DiagnosticAuditLog` 表
- 包含操作人、时间、设备、操作类型

---

## 七、性能指标

- 单次指纹提取: < 2秒
- 传感器实时刷新: 500ms间隔
- 诊断报告生成: < 5秒
- 支持并发诊断: 10台设备同时

---

*本文档将随着开发进度持续更新*
