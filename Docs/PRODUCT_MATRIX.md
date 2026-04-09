# AtomPrint 产品矩阵定义

## 1. 定位

AtomPrint 是一套面向工业自动化标签打印的完整解决方案，分为 **核心库 (Core Library)**、**轻量代理 (SimpleAgent)** 和 **企业中台 (WebAgent)** 三个层次。

## 2. 差异化矩阵

| 特性           | ZL.Print (Core)         | SimpleAgent             | WebAgent                    |
| :------------- | :---------------------- | :---------------------- | :-------------------------- |
| **形态**       | NuGet 包                | 独立运行的 Web 服务     | 工业级管理系统              |
| **适用人群**   | .NET 开发者             | 前端/Java/Python 开发者 | 打印机厂家/系统集成商       |
| **渲染能力**   | 全协议支持 + 跨平台字体 | API 转发渲染            | API 转发渲染                |
| **持久化**     | 无                      | 基础作业记录 (SQLite)   | 任务队列 + 历史归档         |
| **可靠性控制** | 基础重试引擎            | API 即时反馈            | 抢占式调度 + 任务过期 (TTL) |
| **硬件诊断**   | 无                      | 无                      | 实时 SNMP/PJL/DPL 状态监控  |
| **物联联动**   | 无                      | 无                      | Modbus TCP 寄存器触发       |

## 3. ZL.Print NuGet 发布标准

- **包 ID**: `ZL.Print`
- **目标框架**: `netstandard2.0` (最大化兼容性)
- **依赖说明**: 自动携带 `SkiaSharp` 和 `ZXing.Net`
- **核心承诺**: 跨平台文字渲染不乱码，DPI 转换高精度。

## 4. SimpleAgent 无脑使用手册

1. 启动 `SimpleAgent.exe`。
2. 访问 `http://localhost:5097/quick`。
3. 点击“一键自检”，按提示确认后发送测试单，或直接点击“发送文本打印”。
4. **API 对接**：POST JSON 到 `/api/print/text` 即可。
