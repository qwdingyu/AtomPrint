using Serilog;
using Scalar.AspNetCore;
using ZL.Print.WebAgent.Services;
using ZL.Print.Services;
using ZL.Print.WebAgent.Data;
using ZL.Print.Sentinel.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using System.Reflection;
using System.Globalization;
using Microsoft.AspNetCore.Localization;
using ZL.Print.WebAgent.Services.Security;
using ZL.Print.WebAgent.Models;

var runtimeEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
var isDevelopment = string.Equals(runtimeEnvironment, Environments.Development, StringComparison.OrdinalIgnoreCase);
var executableRoot = AppContext.BaseDirectory;
var executableHasRuntimeAssets =
    File.Exists(Path.Combine(executableRoot, "appsettings.json")) &&
    File.Exists(Path.Combine(executableRoot, "wwwroot", "index.html")) &&
    File.Exists(Path.Combine(executableRoot, "wwwroot", "atomprint-sdk.js"));
var useExecutableContentRoot = !isDevelopment && executableHasRuntimeAssets;

// 在生产/预发环境中，优先使用可执行文件目录作为内容根目录，
// 确保从任意工作目录启动时依然稳定读取配置与静态资源。
var builder = useExecutableContentRoot
    ? WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        ContentRootPath = executableRoot
    })
    : WebApplication.CreateBuilder(args);

// 注册服务
builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddSignalR();
builder.Services.AddOpenApi(); 
builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors", policy =>
    {
        var allowedOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim())
            .ToArray();
        if (builder.Environment.IsDevelopment())
        {
            policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
            return;
        }

        if (allowedOrigins.Length == 0)
        {
            throw new InvalidOperationException("Production CORS origins are not configured. Set Cors:AllowedOrigins.");
        }

        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});
builder.Services.AddHttpClient();
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? builder.Configuration["Database:ConnectionString"]
    ?? "Data Source=print_agent.db";
connectionString = NormalizeSqlitePath(connectionString, builder.Environment.ContentRootPath);
builder.Services.AddDbContext<PrintDbContext>(options => 
    options.UseSqlite(connectionString));
builder.Services.AddSingleton<DeviceDiscoveryService>();
builder.Services.AddSingleton<LiveLogService>(); // 实时日志中转
builder.Services.AddSingleton<PrinterManager>();
builder.Services.AddSingleton<DiagnosticOrchestrator>();
builder.Services.AddSingleton<TelemetryService>(); // 遥测上报服务
builder.Services.AddSingleton<LicenseManager>(); // 授权管理服务
builder.Services.AddSingleton<LabelPreviewService>();
builder.Services.AddSingleton<PdfPrintService>(); 
builder.Services.AddScoped<CounterService>();
builder.Services.AddScoped<SmartPrintService>();
builder.Services.AddSingleton<JobLogService>();
builder.Services.AddSingleton<WebhookService>();
builder.Services.AddSingleton<I18nService>();
builder.Services.AddSingleton<LogAnalysisService>();
builder.Services.AddSingleton<ZL.Print.WebAgent.Services.Layout.LayoutRenderService>();
builder.Services.AddSingleton<ApiKeyService>();
builder.Services.AddSingleton<AuthTokenService>();
builder.Services.AddSingleton<PasswordHashService>();
builder.Services.Configure<PrintDispatchOptions>(builder.Configuration.GetSection("PrintDispatch"));
builder.Services.Configure<ProtocolGuardOptions>(builder.Configuration.GetSection("ProtocolGuard"));
builder.Services.Configure<TelemetryOptions>(builder.Configuration.GetSection("Telemetry"));
builder.Services.Configure<CloudBridgeOptions>(builder.Configuration.GetSection("CloudBridge"));
builder.Services.AddSingleton<PrintExecutionService>();
builder.Services.AddSingleton<PrintDispatchService>();
builder.Services.AddSingleton<PrintProtocolGuardService>();
builder.Services.AddHostedService<CloudBridgeService>();
builder.Services.AddHostedService<TelemetryDispatchService>();
builder.Services.AddHostedService<PrintDispatchWorker>();
builder.Services.AddHostedService<PrintDispatchArchiveService>();
builder.Services.AddHostedService<DiagnosticSettingsWatcherService>();
builder.Services.AddHostedService<PhysicalTracingService>();
builder.Services.AddHostedService<ModbusBridgeService>();
builder.Services.AddHostedService<IoTriggerService>();
builder.Services.AddHostedService<HealthCheckService>();

// 配置结构化日志组件
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();
builder.Host.UseSerilog();

var app = builder.Build();

// 启动时执行安全配置校验
var apiKeyService = app.Services.GetRequiredService<ApiKeyService>();
apiKeyService.ValidateStartupConfiguration();

// 将打印管理器日志转发到实时日志服务
var printerMgr = app.Services.GetRequiredService<PrinterManager>();
var liveLog = app.Services.GetRequiredService<LiveLogService>();
var diagnostics = app.Services.GetRequiredService<DiagnosticOrchestrator>();

printerMgr.OnLog = (addr, lvl, msg, tid) => liveLog.Log(addr, lvl, msg, tid);

// 将哨兵诊断器挂载到连接池维护循环（统一感知链路）
printerMgr.StatusInspector = async (connection, type, protocol) => 
{
    try 
    {
        return await diagnostics.TryGetHealthSummaryAsync(connection, type, protocol);
    }
    catch { return string.Empty; }
};



// 确保数据库与表结构存在
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
    db.Database.EnsureCreated();

    // 自动补丁：仅用于历史数据库兼容迁移
    try 
    {
        // 1) 确保关键表存在
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"PrinterEventLogs\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"PrinterId\" TEXT NOT NULL, \"PrinterName\" TEXT NOT NULL, \"EventType\" TEXT NOT NULL, \"Status\" TEXT NOT NULL, \"Details\" TEXT, \"Timestamp\" TEXT NOT NULL);");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"ModbusPointMappings\" (\"TemplateName\" TEXT NOT NULL, \"VariableName\" TEXT NOT NULL, \"RegisterAddress\" INTEGER NOT NULL, \"Length\" INTEGER NOT NULL, \"DataType\" TEXT NOT NULL, \"IsEnabled\" INTEGER NOT NULL, PRIMARY KEY(\"TemplateName\", \"VariableName\"));");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"IoTriggerConfigs\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"Name\" TEXT NOT NULL, \"IsEnabled\" INTEGER NOT NULL, \"RemoteIp\" TEXT NOT NULL, \"RemotePort\" INTEGER NOT NULL, \"SlaveId\" INTEGER NOT NULL, \"IoType\" TEXT NOT NULL, \"Address\" INTEGER NOT NULL, \"TriggerValue\" INTEGER NOT NULL, \"TemplateName\" TEXT NOT NULL, \"TargetPrinterId\" TEXT, \"LastTriggerTime\" TEXT);");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"SystemUsers\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"Username\" TEXT NOT NULL, \"PasswordHash\" TEXT NOT NULL, \"Role\" TEXT NOT NULL, \"CreatedAt\" TEXT NOT NULL);");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"SystemParameters\" (\"Key\" TEXT NOT NULL PRIMARY KEY, \"Value\" TEXT NOT NULL, \"Description\" TEXT, \"Category\" TEXT NOT NULL, \"UpdatedAt\" TEXT NOT NULL);");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"PrintDispatchJobs\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"TaskId\" TEXT NOT NULL, \"JobType\" TEXT NOT NULL, \"Priority\" INTEGER NOT NULL DEFAULT 0, \"PartitionKey\" TEXT NOT NULL DEFAULT '', \"Address\" TEXT NOT NULL, \"Type\" TEXT NOT NULL, \"Protocol\" TEXT NOT NULL, \"PayloadJson\" TEXT NOT NULL, \"Status\" TEXT NOT NULL, \"AttemptCount\" INTEGER NOT NULL, \"MaxAttempts\" INTEGER NOT NULL, \"NextAttemptAtUtc\" TEXT NOT NULL, \"CreatedAtUtc\" TEXT NOT NULL, \"UpdatedAtUtc\" TEXT NOT NULL, \"ProcessingStartedAtUtc\" TEXT NULL, \"CompletedAtUtc\" TEXT NULL, \"LastError\" TEXT NULL, \"Source\" TEXT NULL);");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"TelemetryOutboxItems\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"Source\" TEXT NOT NULL, \"EventType\" TEXT NOT NULL, \"PayloadJson\" TEXT NOT NULL, \"Endpoint\" TEXT NOT NULL, \"Status\" TEXT NOT NULL, \"AttemptCount\" INTEGER NOT NULL, \"NextAttemptAtUtc\" TEXT NOT NULL, \"CreatedAtUtc\" TEXT NOT NULL, \"UpdatedAtUtc\" TEXT NOT NULL, \"CompletedAtUtc\" TEXT NULL, \"LastError\" TEXT NOT NULL DEFAULT '');");
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"CloudBridgeStates\" (\"AgentId\" TEXT NOT NULL PRIMARY KEY, \"Enabled\" INTEGER NOT NULL, \"ServerUrl\" TEXT NOT NULL, \"LastPollAtUtc\" TEXT NULL, \"LastSuccessAtUtc\" TEXT NULL, \"PollCount\" INTEGER NOT NULL, \"AcceptedJobs\" INTEGER NOT NULL, \"DuplicateJobs\" INTEGER NOT NULL, \"LastError\" TEXT NOT NULL DEFAULT '', \"UpdatedAtUtc\" TEXT NOT NULL);");
        db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_SystemUsers_Username\" ON \"SystemUsers\" (\"Username\");");
        db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_PrintDispatchJobs_TaskId\" ON \"PrintDispatchJobs\" (\"TaskId\");");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_PrintDispatchJobs_Status_NextAttemptAtUtc\" ON \"PrintDispatchJobs\" (\"Status\", \"NextAttemptAtUtc\");");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_PrintDispatchJobs_Status_PartitionKey_NextAttemptAtUtc\" ON \"PrintDispatchJobs\" (\"Status\", \"PartitionKey\", \"NextAttemptAtUtc\");");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_PrintDispatchJobs_Status_UpdatedAtUtc\" ON \"PrintDispatchJobs\" (\"Status\", \"UpdatedAtUtc\");");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_PrintDispatchJobs_Status_Priority_CreatedAtUtc\" ON \"PrintDispatchJobs\" (\"Status\", \"Priority\", \"CreatedAtUtc\");");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_PrintDispatchJobs_CreatedAtUtc\" ON \"PrintDispatchJobs\" (\"CreatedAtUtc\");");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_TelemetryOutboxItems_Status_NextAttemptAtUtc\" ON \"TelemetryOutboxItems\" (\"Status\", \"NextAttemptAtUtc\");");
        
        // 2) 检查并补齐缺失列
        var columns = db.Database.SqlQueryRaw<string>("SELECT name FROM pragma_table_info('PrintJobLogs')").ToList();
        if (!columns.Contains("MergedProtocol"))
        {
             db.Database.ExecuteSqlRaw("ALTER TABLE \"PrintJobLogs\" ADD COLUMN \"MergedProtocol\" TEXT NULL;");
        }

        var dispatchColumns = db.Database.SqlQueryRaw<string>("SELECT name FROM pragma_table_info('PrintDispatchJobs')").ToList();
        if (!dispatchColumns.Contains("Priority"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"PrintDispatchJobs\" ADD COLUMN \"Priority\" INTEGER NOT NULL DEFAULT 0;");
        }

        if (!dispatchColumns.Contains("PartitionKey"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"PrintDispatchJobs\" ADD COLUMN \"PartitionKey\" TEXT NOT NULL DEFAULT '';");
        }

        if (!dispatchColumns.Contains("ProcessingStartedAtUtc"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"PrintDispatchJobs\" ADD COLUMN \"ProcessingStartedAtUtc\" TEXT NULL;");
        }

        if (!dispatchColumns.Contains("ExpiresAtUtc"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"PrintDispatchJobs\" ADD COLUMN \"ExpiresAtUtc\" TEXT NULL;");
        }

        var ioTriggerColumns = db.Database.SqlQueryRaw<string>("SELECT name FROM pragma_table_info('IoTriggerConfigs')").ToList();
        if (!ioTriggerColumns.Contains("LastPolledAt"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"IoTriggerConfigs\" ADD COLUMN \"LastPolledAt\" TEXT NULL;");
        }

        if (!ioTriggerColumns.Contains("LastSignalValue"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"IoTriggerConfigs\" ADD COLUMN \"LastSignalValue\" INTEGER NULL;");
        }

        if (!ioTriggerColumns.Contains("LastResult"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"IoTriggerConfigs\" ADD COLUMN \"LastResult\" TEXT NOT NULL DEFAULT '';");
        }

        if (!ioTriggerColumns.Contains("LastError"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"IoTriggerConfigs\" ADD COLUMN \"LastError\" TEXT NOT NULL DEFAULT '';");
        }
    }
    catch (Exception ex)
    {
        // 多数情况下只是“列已存在”，按调试级别记录，避免干扰生产告警
        Log.Debug("Schema check complete. Note: {Msg}", ex.Message);
    }

    await DbSeeder.SeedAsync(db);

    // 同步诊断引擎配置
    var diagnosticOrchestrator = scope.ServiceProvider.GetRequiredService<DiagnosticOrchestrator>();
    await diagnosticOrchestrator.SyncSettingsAsync(db);
}


// 静态资源配置：开发环境优先本地 wwwroot，发布/单文件环境可回退到嵌入资源
var staticFileOptions = new StaticFileOptions();
var physicalWwwroot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (Directory.Exists(physicalWwwroot))
{
    staticFileOptions.FileProvider = new PhysicalFileProvider(physicalWwwroot);
}
else
{
    // 回退：嵌入式静态资源（适配单文件发布或裁剪发布）
    try
    {
        staticFileOptions.FileProvider = new ManifestEmbeddedFileProvider(typeof(Program).Assembly, "wwwroot");
    }
    catch (Exception ex)
    {
        Log.Warning("Static files unavailable. No physical wwwroot and no embedded manifest: {Message}", ex.Message);
        staticFileOptions.FileProvider = new NullFileProvider();
    }
}

var defaultFileOptions = new DefaultFilesOptions
{
    FileProvider = staticFileOptions.FileProvider
};
defaultFileOptions.DefaultFileNames.Clear();
defaultFileOptions.DefaultFileNames.Add("index.html");

// 为所有响应统一附加服务端时间戳响应头，便于客户端判断是否获得新响应。
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Server-Time-Utc"] = DateTimeOffset.UtcNow.ToString("O");
        return Task.CompletedTask;
    });

    await next();
});

app.UseDefaultFiles(defaultFileOptions);
app.UseStaticFiles(staticFileOptions);

// ---------------------------------------------------------
// 多语言与国际化配置（后端）
// ---------------------------------------------------------
var supportedCultures = new[] { new CultureInfo("zh"), new CultureInfo("en") };
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("zh"),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures
});

app.UseCors("AppCors");
app.UseAuthorization();

app.MapControllers();
app.MapHub<ZL.Print.WebAgent.Hubs.MonitoringHub>("/hubs/monitoring");

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options => {
        options.WithTitle("AtomPrint API")
               .WithTheme(ScalarTheme.Mars)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);
    });
}

// 启动打印机后台健康监测服务（30 秒轮询一次，保证状态实时并维持物理链路活跃）
printerMgr.StartBackgroundMonitoring(30);

app.Run();

static string NormalizeSqlitePath(string connectionString, string contentRootPath)
{
    try
    {
        var sqliteBuilder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(sqliteBuilder.DataSource) ||
            sqliteBuilder.DataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(sqliteBuilder.DataSource))
        {
            return connectionString;
        }

        sqliteBuilder.DataSource = Path.GetFullPath(Path.Combine(contentRootPath, sqliteBuilder.DataSource));
        return sqliteBuilder.ToString();
    }
    catch
    {
        // 非 SQLite 或连接字符串格式异常时，保持原始值，避免启动失败。
        return connectionString;
    }
}
