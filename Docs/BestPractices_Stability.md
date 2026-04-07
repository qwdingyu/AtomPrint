# AtomPrint 工业级稳定性与性能最佳实践

本手册记录了在实时监控功能引入后，为了保障核心打印流水线（Production Line）绝对稳定而实施的底层优化策略与技术细节。

## 1. 核心架构原则：主从隔离
**原则**：监控（Monitoring）是业务（Core Business）的观察者，绝不能成为干扰者。
- **数据源分离**：所有的监控接口（如 `printers-status`）严禁触发同步物理 IO。数据必须通过后台背景服务（如 `HealthCheckService`）定期静默刷新到内存快照中，前端直接读取该快照。
- **逻辑重要性排序**：打印命令投递 > 状态反馈 > 实时日志 > 里程/健康统计。

### 2.1 物理资源标识审计 (Physical Identity Audit)
- **以地址为唯一锁标识**：系统底层的 `PrinterManager` 严格使用“物理地址（Address）”作为连接池的 Key，而非数据库的记录 ID。
  - *优点*：即便用户在后台为同一个物理 COM 口或同一个 IP 配置了多个不同的“逻辑打印机”，系统也能在物理层自动实现互斥与同步，杜绝了多个对象争抢同一个硬件句柄导致的“Access Denied”异常。

## 2. 线程竞争与死锁防御 (Locking Strategy)
- **非阻塞锁尝试**：对打印机等独占资源的访问使用 `WaitAsync(0)` 模式。
  - *实践*：监控探测如果发现设备正忙，应立即返回 `Busy` 或使用缓存状态，严禁进入锁排队。
- **短超时策略**：所有物理通讯（TCP/Serial）必须设置显式的短超时（3s 握手，1s 读取）。
  - *风险*：操作系统默认的 TCP 超时通常为 20-30s，在大量设备离线时会耗尽线程池。

## 3. CPU 与网络浪涌控制 (Communication)
- **长连接复用 (Pooling)**：针对 Modbus 或 IO 触发器，使用 `TcpClient` 连接池。
  - *原因*：短连接（一轮询一建立）会导致大量的 `TIME_WAIT` 状态句柄，并产生不必要的网络握手 CPU 开销。
- **异常退避 (Backoff)**：一旦通讯连续失败，背景探测频率应自动降低，避免在故障期间产生海量异常日志，导致 CPU 爆高。

### 3.1 串口通讯专项加固 (Serial Port Audit)
- **禁用硬件流控**：默认强制设置 `Handshake.None`。
  - *原因*：工业环境下如果采用自制线缆且未焊 DTR/RTS 线，开启流控会导致 `Write` 永久阻塞等待信号，表现为程序卡死。
- **开启超时保护**：针对 `SerialPort.Open()` 实施 Task 包裹的 3s 超时强制判别。
  - *风险*：损坏的驱动或被占用的串口在开启时可能导致主线程挂死。

### 3.2 USB/WinSpool 驱动审计 (Windows USB Audit)
- **RAW 投递模式**：使用 `StartDocPrinter` 模式直接交付原始字节（ZPL/TSPL）。
- **反馈局限性**：Spooler（打印机队列）通常是“异步”的。
  - *注意*：`ExecuteAsync` 返回 SUCCESS 仅代表指令已成功交付给 Windows 打印管理器，不代表物理打印已完成。如需物理反馈，需依赖双向通讯（Bidirectional）支持，但会显著增加延迟。

### 3.3 Linux 设备文件审计 (Linux USB Direct)
- **同步 IO 风险**：Linux 下 `/dev/usb/lpX` 的读操作是高度阻塞的。
  - *加固*：系统已采用 `Task.Wait(timeout)` 包裹读操作。但在某些 Linux 内核版本下，这仍可能占用一个线程池线程。建议在生产环境中对 Linux USB 设备仅进行单向“盲推”打印，或设置极短的读超时。
- **权限管理**：必须确保运行用户已加入 `lp` 或 `dialout` 组，否则 `Open()` 会因 Permission Denied 导致核心作业静默失败。

### 3.4 韧性引擎审计 (Resilience & Retry)
- **自愈机制**：所有的 `Send` 操作均包裹在 `ResilienceEngine` 中，默认支持 3 次自动重连。
- **重试避坑**：如果是因为“缺纸（PaperOut）”导致的报错，引擎识别后**不会**盲目重试数据投递（防止重打），而是将异常垂直向上抛出至业务层进行人工干预。

### 3.5 防止“僵尸任务”死锁 (Deadlock Breaker)
- **锁超时机制**：核心执行引擎 `ExecuteAsync` 增加了 **30秒强制锁超时**。
  - *场景*：如果某个物理设备驱动在底层挂死（如 WinSpool 卡住），锁不会被永远持有。30秒后系统会自动抛出 `TimeoutException` 释放资源，保障后续任务能继续执行。
- **IO 确定性**：TCP 连接强制设定了 `WriteTimeout` (5s) 和 `ReadTimeout` (2s)，防止因网络相关缓冲区满导致的无限期线程阻塞。

## 4. 内存与资源调度 (Resource Lifecycle)
### 4.1 内存与负载防御 (Backpressure)
- **队列背压**：`ActiveTasks`（物理追踪队列）设置了 **2000 条上限**。当追踪服务处理不及或宕机时，系统会自动丢弃最旧的任务，优先保障主进程内存安全（OOM 防御）。
- **配置二级缓存**：IO 触发服务引入了 **10 秒内存快照**，将高频轮询时的数据库查询压力降低了 99%，杜绝了 SQL 刷屏现象。
- **闲置资源裁撤 (Idle Cleanup)**：物理链路在闲置 10 分钟后应主动调用 `Dispose()` 释放句柄。
- **再唤醒机制 (Auto-Wakeup)**：核心打印任务 `ExecuteAsync` 具备 **自动重连** 能力。即便物理连接处于 `Standby`（已释放句柄），打印开始时也会毫秒级重新握手，对业务端完全透明。
- **内存安全上限**：实时日志等内存缓冲区必须设置 `MaxEntries`（如 100 条），采用 `ConcurrentQueue` 实现内存恒定的环形存储，杜绝 OOM。

## 5. 监控状态含义 (Status Semantics)
- **Ready**：设备完全就绪，且物理链路处于活跃连接状态。
- **Standby (待机)**：设备物理在线，但为了节省 OS 资源（如午休、停工期间）已主动释放连接。**这不代表离线**，随时可以被作业唤醒。
- **Busy**：设备正在处理其他作业。
- **Offline**：物理链路完全不通（如断网、关机）。
- **PaperOut / Error**：打印机硬件反馈的具体异常。

## 6. 排查自检清单 (Checklist)
1. 所有的主循环是否都有 `try-catch` 包裹？
2. 循环内是否有 `Task.Delay` 防止死循环 CPU 100%？
3. `BackgroundService` 是否正确捕获了 `OperationCanceledException`？
4. 所有的 `IDisposable`（如 `TcpClient`）是否都在异常后正确关闭？

---
*AtomPrint 坚持“小而美”的瑞士军刀哲学，拒绝过度设计，但对稳定性零容忍。*
