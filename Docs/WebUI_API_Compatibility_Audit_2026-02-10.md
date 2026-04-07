# Web UI 与 API 兼容性审查及修复_2026-02-10

## 1. 审查范围

1. `WebAgent/wwwroot/index.html`（实际逻辑在 `WebAgent/wwwroot/js/app.js`）
2. `AtomEditor/index.html` + `AtomEditor/js/main.js`

## 2. 关键结论

### 2.1 WebAgent 前端与最新 WebAPI 的匹配结论

原状态：部分不匹配，存在实质可用性问题。

主要问题：
1. 前端登录后保存的 token 以原值发送 `Authorization`，但后端现行鉴权要求 `Bearer {token}`。
2. 大量接口调用未统一走鉴权封装，StrictMode 下容易出现 401/403。
3. Modbus 映射删除接口参数不匹配后端路由。

已修复：
1. 统一鉴权注入（Bearer/API Key）与语言头注入。
2. 所有 API 请求统一通过 `secureFetch`，避免漏鉴权。
3. 修复 Modbus 删除路径为 `/api/modbusconfig/mappings/{templateName}/{variableName}`。

对应代码：
- `WebAgent/wwwroot/js/app.js`

### 2.2 AtomEditor 与最新 WebAPI 的匹配结论

原状态：不匹配，核心问题是写死 `http://localhost:5056`，在当前多端口/多环境部署下容易直接不可用。

已修复：
1. 去除写死地址，改为可配置 WebAgent 连接。
2. 新增连接配置面板（Base URL / API Key / Bearer / 默认打印地址 / 默认协议）。
3. 预览、打印、深度批量仿真统一走配置化 API 请求。
4. 增加连接状态徽章，便于现场确认当前连接与鉴权模式。

对应代码：
- `AtomEditor/index.html`
- `AtomEditor/js/main.js`

## 3. 本次落地改动清单

1. `WebAgent/wwwroot/js/app.js`
- 新增 `secureFetch`（统一注入 `Bearer`、`X-Atom-ApiKey`、`Accept-Language`）
- 修复 token 存取与发送格式（兼容历史 token）
- `sdk` 初始化改为对象模式（支持 bearer + apiKey）
- 修复 `deleteModbusMapping` 参数与路由

2. `AtomEditor/index.html`
- 新增工具栏 `Agent` 按钮
- 新增连接状态徽章 `agent-conn-badge`
- 新增 WebAgent 连接设置弹窗 `agent-settings-modal`

3. `AtomEditor/js/main.js`
- 新增连接配置持久化（`localStorage`）
- 新增 `_apiRequest` 统一请求方法
- `handlePreview` / `handlePrint` / `handleBatchSimulation(deep)` 改为配置化调用
- 新增连接测试能力（调用 `/api/auth/me`）

## 4. 验证结果

1. 构建验证：
- `dotnet build WebAgent/ZL.Print.WebAgent.csproj -v minimal` 通过（0 warning, 0 error）

2. 前端脚本语法验证：
- `node --check WebAgent/wwwroot/js/app.js` 通过

3. 关键问题回归：
- `AtomEditor` 代码中已无写死 `localhost:5056` 调用。

## 5. 仍建议后续优化（非本次阻断）

1. `WebAgent/wwwroot/js/app.js` 仍存在历史重复函数片段（可继续做一次轻量重构去重）。
2. `AtomEditor` 可补充“最近连接配置”下拉与环境模板（开发/测试/生产）以进一步降误操作。
3. 可为 `AtomEditor` 增加“打印前连接自检”开关，减少现场直接失败。

