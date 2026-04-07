using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace ZL.Print
{
    public static class LogKit
    {
        private static readonly object _initLock = new object();
        private static volatile bool _inited = false;

        private static BlockingCollection<string>? _queue;
        private static Thread? _worker;
        private static string? _logFilePath;
        private static int _maxFileBytes = 10 * 1024 * 1024; // 10MB
        private static int _maxRollFiles = 5;

        /// <summary>
        /// 初始化日志系统（建议程序启动时调用一次）
        /// </summary>
        public static void Init(string logDir="", string fileNamePrefix = "device", int maxFileBytes = 10 * 1024 * 1024, int maxRollFiles = 5)
        {
            if (_inited) return;

            lock (_initLock)
            {
                if (_inited) return;

                if (string.IsNullOrWhiteSpace(logDir))
                    logDir = AppDomain.CurrentDomain.BaseDirectory;

                Directory.CreateDirectory(logDir);

                _maxFileBytes = Math.Max(1024 * 1024, maxFileBytes);
                _maxRollFiles = Math.Max(1, maxRollFiles);

                _logFilePath = Path.Combine(logDir, $"{fileNamePrefix}.log");

                _queue = new BlockingCollection<string>(new ConcurrentQueue<string>());
                _worker = new Thread(WriterLoop)
                {
                    IsBackground = true,
                    Name = "LoggerWriter"
                };
                _worker.Start();

                AppDomain.CurrentDomain.ProcessExit += (_, __) => Shutdown();

                _inited = true;
            }
        }

        /// <summary>
        /// 关闭并尽量刷盘
        /// </summary>
        public static void Shutdown()
        {
            try
            {
                if (!_inited) return;
                _queue?.CompleteAdding();

                // 给一点时间让后台线程刷完
                if (_worker != null && _worker.IsAlive)
                {
                    _worker.Join(1500);
                }
            }
            catch
            {
                // 避免在退出时再抛异常
            }
        }

        public static void Info(string message) => Enqueue("INFO", message, null);
        public static void Warn(string message) => Enqueue("WARN", message, null);
        public static void Error(string message) => Enqueue("ERROR", message, null);
        public static void Error(string message, Exception ex) => Enqueue("ERROR", message, ex);

        private static void Enqueue(string level, string message, Exception? ex)
        {
            try
            {
                if (!_inited)
                {
                    // 未初始化时也不要做复杂事：直接丢到Console，避免引入任何依赖
                    Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}");
                    if (ex != null) Console.WriteLine(ex.ToString());
                    return;
                }

                var sb = new StringBuilder(256);
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] ");
                sb.Append('[').Append(level).Append("] ");
                sb.Append(message ?? string.Empty);

                if (ex != null)
                {
                    sb.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                    sb.AppendLine();
                    sb.Append(ex.ToString());
                }

                _queue?.Add(sb.ToString());
            }
            catch
            {
                // 日志绝不影响业务
            }
        }

        private static void WriterLoop()
        {
            StreamWriter? sw = null;
            try
            {
                var queue = _queue;
                if (queue == null)
                {
                    return;
                }

                while (!queue.IsCompleted)
                {
                    string line;
                    try
                    {
                        line = queue.Take();
                    }
                    catch (InvalidOperationException)
                    {
                        break;
                    }

                    EnsureWriter(ref sw);
                    if (sw == null)
                    {
                        continue;
                    }
                    sw.WriteLine(line);
                    sw.Flush(); // 工控现场建议直接Flush，降低丢日志概率
                }
            }
            catch
            {
                // 避免后台线程异常导致进程问题
            }
            finally
            {
                try { sw?.Dispose(); } catch { }
            }
        }

        private static void EnsureWriter(ref StreamWriter? sw)
        {
            if (sw != null)
            {
                TryRoll(ref sw);
            }

            if (sw == null)
            {
                if (string.IsNullOrWhiteSpace(_logFilePath))
                {
                    return;
                }

                sw = new StreamWriter(new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.Read),
                                      Encoding.UTF8);
                sw.AutoFlush = false;
            }
        }

        private static void TryRoll(ref StreamWriter? sw)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_logFilePath))
                {
                    return;
                }

                var fi = new FileInfo(_logFilePath);
                if (!fi.Exists) return;
                if (fi.Length < _maxFileBytes) return;
                if (sw == null) return;

                sw.Flush();
                sw.Dispose();
                sw = null;

                // 轮转：device.log -> device.log.1 -> ... -> device.log.N
                for (int i = _maxRollFiles - 1; i >= 1; i--)
                {
                    var src = _logFilePath + "." + i;
                    var dst = _logFilePath + "." + (i + 1);
                    if (File.Exists(dst)) File.Delete(dst);
                    if (File.Exists(src)) File.Move(src, dst);
                }

                var first = _logFilePath + ".1";
                if (File.Exists(first)) File.Delete(first);
                if (File.Exists(_logFilePath)) File.Move(_logFilePath, first);

                // 重新打开
                // 注意：这里不能递归调用 EnsureWriter（避免复杂度），直接创建即可
                // 由调用方下一次 EnsureWriter 再创建
            }
            catch
            {
                // 忽略轮转异常
            }
        }
    }
}
