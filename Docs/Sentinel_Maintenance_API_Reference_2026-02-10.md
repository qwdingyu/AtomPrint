# Sentinel 维护接口与错误码说明_2026-02-10

## 1. 目的

说明 `WebAgent` 中 Sentinel 维护相关 API 的调用方式、危险命令保护机制、错误码语义，方便前端/MES/运维系统直接对接。

适用文件：
- `WebAgent/Controllers/MaintenanceController.cs`
- `WebAgent/Models/ApiResult.cs`

---

## 2. 响应结构

统一响应：

```json
{
  "success": true,
  "message": "操作成功",
  "errorCode": null,
  "data": {}
}
```

说明：
- `success=false` 时，`errorCode` 会提供标准错误码。
- `success=true` 时，`errorCode` 通常为 `null`。

---

## 3. 接口清单

### 3.1 远程校准
- 路由：`POST /api/maintenance/diagnostic/calibrate`
- 说明：触发设备校准；若协议不支持，返回能力不支持错误。

请求体：

```json
{
  "printerId": "SIM-19100",
  "printerName": "SIM-ZPL",
  "address": "127.0.0.1:19100",
  "type": "tcp",
  "protocol": "ZPL"
}
```

---

### 3.2 设备自检
- 路由：`POST /api/maintenance/diagnostic/self-test`
- 说明：触发设备自检页。

请求体：同 `calibrate`。

---

### 3.3 清空缓存（危险命令）
- 路由：`POST /api/maintenance/diagnostic/clear-buffer`
- 说明：清空设备缓存/队列。必须显式确认。

请求体：

```json
{
  "printerId": "SIM-19100",
  "printerName": "SIM-ZPL",
  "address": "127.0.0.1:19100",
  "type": "tcp",
  "protocol": "ZPL",
  "force": true,
  "confirmation": "CLEAR_BUFFER"
}
```

安全要求：
1. `force=true`
2. `confirmation=CLEAR_BUFFER`（忽略大小写）

---

### 3.4 恢复出厂（危险命令）
- 路由：`POST /api/maintenance/diagnostic/factory-reset`
- 说明：恢复出厂设置。必须显式确认。

请求体：

```json
{
  "printerId": "SIM-19100",
  "printerName": "SIM-ZPL",
  "address": "127.0.0.1:19100",
  "type": "tcp",
  "protocol": "ZPL",
  "force": true,
  "confirmation": "FACTORY_RESET"
}
```

安全要求：
1. `force=true`
2. `confirmation=FACTORY_RESET`（忽略大小写）

---

## 4. 标准错误码

| 错误码 | 含义 | 常见触发场景 |
|---|---|---|
| `SENTINEL_LICENSE_REQUIRED` | Sentinel 诊断功能未授权 | License 校验未通过 |
| `SENTINEL_CAPABILITY_UNSUPPORTED` | 设备/协议不支持该维护能力 | 例如 ESC/POS 校准 |
| `SENTINEL_OPERATION_FAILED` | 操作执行失败 | 链路异常、设备拒绝命令 |
| `SENTINEL_SAFETY_CONFIRMATION_REQUIRED` | 缺少危险操作确认 | `force` 或 `confirmation` 不满足要求 |
| `SENTINEL_HWID_READ_FAILED` | 读取硬件指纹失败 | 系统信息获取异常 |

---

## 5. 鉴权说明

接口受 `AuthorizeRole` 保护，推荐使用 API Key：
- 请求头：`X-Atom-ApiKey: <your-key>`

---

## 6. 对接建议

1. 前端/MES 接到 `SENTINEL_SAFETY_CONFIRMATION_REQUIRED` 时，弹出二次确认 UI。
2. 接到 `SENTINEL_CAPABILITY_UNSUPPORTED` 时，直接灰显对应按钮，不重复重试。
3. 接到 `SENTINEL_OPERATION_FAILED` 时，提示用户检查链路与设备状态，并允许稍后重试。
4. 发布前可执行 `Tools/StressTest/sentinel_maintenance_smoke_test.sh` 做最小回归。
