AtomPrint SDK Demo v2 (Tools/SDK_Demo)
======================================

目标
----
让使用者在 "开启 WebAgent" 或 "接入 SDK 文件" 后，直接上手测试工业打印链路。

推荐场景
--------
1) 单机打印（tcp + ZPL）
2) 双机并发（9100 + 9101，ZPL/TSPL）
3) 条码预览（CODE_128 / EAN_13 / QR_CODE / DATA_MATRIX / PDF_417）
4) Layout 打印（tcp/file）

一键启动（推荐）
----------------
# 启动完整链路：双模拟器 + WebAgent(StrictMode) + SDK Demo 静态页
bash Tools/SDK_Demo/run_full_stack_demo.sh

执行成功后访问：
http://127.0.0.1:8088

手动启动方式
------------
1) 启动模拟器（两个终端）
   dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- 9100
   dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj -- 9101

2) 启动 WebAgent（StrictMode + API Key）
   ASPNETCORE_ENVIRONMENT=Production \
   ASPNETCORE_URLS=http://127.0.0.1:5099 \
   Security__StrictMode=true \
   ATOMPRINT_API_KEYS="MES:mes_key_2026:Operator;ADMIN:admin_key_2026:Admin" \
   Security__TokenSigningKey="atomprint_signing_key_2026_for_demo" \
   Cors__AllowedOrigins__0="http://127.0.0.1:8088" \
   Cors__AllowedOrigins__1="http://localhost:8088" \
   dotnet run --project WebAgent/ZL.Print.WebAgent.csproj

3) 启动 SDK Demo 页面
   bash Tools/SDK_Demo/run_sdk_demo.sh 8088

SDK 认证说明（重要）
-------------------
- 工业调用默认使用 API Key（X-Atom-ApiKey）
- SDK 已支持：API Key / Bearer Token / 请求超时 / queued-inline 分发模式 / 任务状态查询 / priority / partitionKey
- 旧的 "Developer:Admin" 调试写法在 StrictMode 下不再可靠，不建议继续使用

文件说明
--------
- atomprint-sdk.js        SDK 核心封装（v2）
- index.html              交互式场景页
- run_sdk_demo.sh         仅启动静态页
- run_full_stack_demo.sh  一键启动完整链路
