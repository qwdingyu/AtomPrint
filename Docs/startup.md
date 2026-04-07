

### 启动WebAgent

```bash

rm -rf bin obj && dotnet build && dotnet run --no-build
lsof -ti:5056 | xargs kill -9 || true && dotnet run
lsof -ti:5056 | xargs kill -9 || true && rm -f print_agent.db && rm -rf bin obj && dotnet run

dotnet build && dotnet run --no-build
#  http://localhost:5056

# 通过以下路径访问新的交互式 API 文档：

# OpenAPI JSON: /openapi/v1.json
# Scalar UI: /scalar/v1 (替代原来的 /swagger)
```

### 启动模拟器

```bash
lsof -ti:9100 | xargs kill -9 || true && rm -rf Tools/PrinterSimulator/bin && dotnet run --project Tools/PrinterSimulator/PrinterSimulator.csproj
```


### 启动压力测试

```bash
rm -rf Tools/StressTester/bin && dotnet run --project Tools/StressTester/StressTester.csproj
```
```bash
pkill -f dotnet
rm -rf Tools/StressTester/bin Tools/PrinterSimulator/bin WebAgent/bin
```

### 启动AtomEditor

```bash
python3 -m http.server 8000
```


```
pkill -9 dotnet && echo "All dotnet killed" || echo "None to kill"

``