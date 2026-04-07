# AtomPrint 上线冻结检查清单_2026-02-10

## 1. 目标

在发布冻结前，确保核心链路（`WebAgent`、`ZL.Print`、`ZL.Print.Sentinel`）满足：
- 可构建（无编译告警/错误）
- 可鉴权（严格模式下拒绝未授权）
- 可调用（合法 API Key 可稳定下发打印）
- 可失败（错误配置 fail-fast，防止带病启动）

## 2. 一键预检脚本

脚本路径：
- `Tools/Preflight/preflight_release_check.sh`
- `Tools/Preflight/network_recovery_check.sh`

推荐执行（含仿真打印联调）：
```bash
Tools/Preflight/preflight_release_check.sh --with-simulator
Tools/Preflight/network_recovery_check.sh
```

可配置环境变量：
- `ATOMPRINT_PREFLIGHT_WEB_PORT`（默认 `5096`）
- `ATOMPRINT_PREFLIGHT_SIM_PORT`（默认 `9100`）
- `ATOMPRINT_PREFLIGHT_API_KEY`（默认 `mes_prod_2026`）
- `ATOMPRINT_PREFLIGHT_TOKEN_KEY`（默认 `prod_token_signing_key_2026`）
- `ATOMPRINT_PREFLIGHT_ORIGIN`（默认 `http://127.0.0.1:5173`）

## 3. 本次执行结果（2026-02-10）

执行命令：
```bash
Tools/Preflight/preflight_release_check.sh --with-simulator
```

结果摘要：
- `PASS` Rebuild 三核心项目
- `PASS` 默认生产配置 fail-fast（占位符 key 被拒绝，进程退出）
- `PASS` 生产模式 + 运行时密钥启动成功
- `PASS` 无 Key 调用 `POST /api/print/text` 返回 `401`
- `PASS` 有 Key 调用 `GET /api/auth/me` 成功
- `PASS` 有 Key 调用 `POST /api/print/text` 返回 `200`

关键响应样例：
- 无 Key：`{"success":false,"message":"Access Denied: Valid API key is required."}`
- 有 Key：`{"success":true,"message":"操作成功","data":{"status":"Success"}}`

## 4. 冻结前必须确认

1. 生产环境必须通过环境变量注入真实密钥，不可使用 `appsettings.json` 占位值。
2. `Security:StrictMode` 必须为 `true`。
3. `Cors:AllowedOrigins` 必须替换为真实前端域名列表，不可用示例域名。
4. 发布包必须包含与当前代码一致的预检脚本与文档（含弱网/断网恢复脚本）。
5. 上线窗口前再执行一次脚本，并归档日志到变更单。
6. 必须完成一次“断网恢复脚本”验证，确认 `transportFailureCount` 与 `reconnectCount` 指标可用。
7. 必须完成一次“双打印机并发 + 多条码类型”验证（至少覆盖 `CODE_128/EAN_13/QR_CODE/DATA_MATRIX/PDF_417`）。
