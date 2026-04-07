# ZL.Print Demo v2

面向「拿到 DLL 即上手」的控制台示例，覆盖：
- 单机打印
- 双打印机并发
- 状态与里程查询

## 1. 快速开始

```bash
# 先启动两个模拟器（建议开两个终端）
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- 9100
dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- 9101

# 执行双机并发 Demo
dotnet run --project Tools/Demo/ZL.Print.Demo.csproj -- --quick-multi
```

## 2. 常用命令

```bash
# 交互模式（默认）
dotnet run --project Tools/Demo/ZL.Print.Demo.csproj

# 单机模式
dotnet run --project Tools/Demo/ZL.Print.Demo.csproj -- \
  --mode=single --a1=127.0.0.1:9100 --t1=tcp --p1=ZPL

# 双机并发模式
dotnet run --project Tools/Demo/ZL.Print.Demo.csproj -- \
  --mode=multi --a1=127.0.0.1:9100 --p1=ZPL --a2=127.0.0.1:9101 --p2=TSPL \
  --count=120 --concurrency=20

# 状态查询模式
dotnet run --project Tools/Demo/ZL.Print.Demo.csproj -- \
  --mode=status --a1=127.0.0.1:9100 --p1=ZPL --a2=127.0.0.1:9101 --p2=TSPL
```

## 3. 参数说明

- `--mode=interactive|single|multi|status`
- `--a1/--t1/--p1`: 设备 A 地址/连接类型/协议
- `--a2/--t2/--p2`: 设备 B 地址/连接类型/协议
- `--count`: 多机模式总任务数
- `--concurrency`: 多机模式并发度
- `--content`: 单机模式自定义 raw 指令

## 4. 目标

该 Demo 直接使用 `ZL.Print` 核心能力（`Printer` / `PrinterManager`），用于验证：
- 多设备隔离连接池是否正常
- 协议切换（ZPL/TSPL/CPCL/ESCPOS）是否正常
- 传输失败与重连指标是否可观测
