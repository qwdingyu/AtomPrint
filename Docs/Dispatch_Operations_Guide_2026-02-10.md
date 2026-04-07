# AtomPrint 分发队列运维指南_2026-02-10

## 1. 目标

针对工业现场“任务积压、死信恢复、卡死任务回收”三类高频问题，提供轻量且可直接执行的运维接口，不引入重型调度系统。

## 2. 新增接口

### 2.1 队列总览

- 方法：`GET /api/maintenance/dispatch/overview`
- 权限：`Admin`
- 作用：快速判断当前是否积压、是否有死信、是否有陈旧 `Processing` 任务。

返回字段（核心）：
- `queued`：当前排队任务数
- `processing`：执行中任务数
- `deadLetter`：死信任务数
- `dueQueued`：已到执行时间的排队任务数
- `staleProcessing`：超过超时阈值的执行中任务数
- `topQueuedPartitions`：积压最多的前 10 个分组

### 2.2 死信重放

- 方法：`POST /api/maintenance/dispatch/deadletter/replay`
- 权限：`Admin`
- 作用：现场修复参数/网络后，把死信重新投递回队列。

请求示例：
```json
{
  "taskId": "optional-task-id",
  "limit": 20
}
```

说明：
- 传 `taskId`：仅重放该任务（若其状态为 `DeadLetter`）
- 不传 `taskId`：按时间顺序重放前 `limit` 条死信（`1-200`）

### 2.3 手动回收陈旧 Processing

- 方法：`POST /api/maintenance/dispatch/recover-stale`
- 权限：`Admin`
- 作用：手动触发“卡在 Processing 的超时任务”回收到 `Queued`。

## 3. 代码位置

- 服务实现：`WebAgent/Services/PrintDispatchService.cs`
- 控制器入口：`WebAgent/Controllers/MaintenanceController.cs`
- Worker 稳定性补强（分组限速缓存清理）：`WebAgent/Services/PrintDispatchWorker.cs`

## 4. 运维建议

1. 先看 `dispatch/overview` 判断问题类型，再决定是否执行重放或回收。
2. 死信重放前应先修复根因（协议、网络、配置），避免重放后再次死信。
3. 作为发布前回归，建议固定执行：`Tools/StressTest/dispatch_ops_smoke_test.sh`。
