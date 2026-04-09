using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Serilog;
using ZL.Print.Services;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services;
using ZL.Print.WebAgent.Services.Security;
using ZL.Print.WebAgent.Simple.Data;

var runtimeEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
var isDevelopment = string.Equals(runtimeEnvironment, Environments.Development, StringComparison.OrdinalIgnoreCase);
var hasExplicitUrls =
    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) ||
    args.Any(arg => arg.StartsWith("--urls", StringComparison.OrdinalIgnoreCase));
if (!hasExplicitUrls)
{
    // macOS 常见 5000 端口被系统服务占用，简单版默认改为 5097，避免“看似启动但网页不可访问”的冲突。
    Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://127.0.0.1:5097");
}
var executableRoot = AppContext.BaseDirectory;
var executableHasRuntimeAssets =
    File.Exists(Path.Combine(executableRoot, "appsettings.json")) &&
    File.Exists(Path.Combine(executableRoot, "wwwroot", "index.html")) &&
    File.Exists(Path.Combine(executableRoot, "wwwroot", "atomprint-sdk.js"));
var useExecutableContentRoot = !isDevelopment && executableHasRuntimeAssets;

// 在生产/预发环境中，优先使用可执行文件目录作为内容根目录。
// 这样即使用户在任意工作目录启动二进制，也不会出现配置/静态资源丢失。
var builder = useExecutableContentRoot
    ? WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        ContentRootPath = executableRoot
    })
    : WebApplication.CreateBuilder(args);

// 仅注册简单版所需的核心服务
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors", policy =>
    {
        var allowAnyOrigin = builder.Configuration.GetValue("Cors:AllowAnyOrigin", builder.Environment.IsDevelopment());
        var allowLoopbackOrigins = builder.Configuration.GetValue("Cors:AllowLoopbackOrigins", true);
        var allowedOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim())
            .ToArray();

        if (allowAnyOrigin || builder.Environment.IsDevelopment())
        {
            policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
            return;
        }

        if (allowedOrigins.Length == 0 && !allowLoopbackOrigins)
        {
            throw new InvalidOperationException("Production CORS origins are not configured. Set Cors:AllowedOrigins or enable Cors:AllowLoopbackOrigins.");
        }

        policy.SetIsOriginAllowed(origin => IsOriginAllowed(origin, allowedOrigins, allowLoopbackOrigins))
            .AllowAnyMethod()
            .AllowAnyHeader();
    });
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? builder.Configuration["Database:ConnectionString"]
    ?? "Data Source=simple_agent.db";
connectionString = NormalizeSqlitePath(connectionString, builder.Environment.ContentRootPath);

builder.Services.AddDbContext<PrintDbContext, SimplePrintDbContext>(options =>
    options.UseSqlite(connectionString));

// 复用核心库中的共享服务
builder.Services.AddSingleton<PrinterManager>();
// 简单版不包含预览页面，但 PDF 转换打印仍然需要该服务
builder.Services.AddSingleton<PdfPrintService>();
builder.Services.AddSingleton<JobLogService>();
builder.Services.AddSingleton<PrintExecutionService>();
builder.Services.AddSingleton<PrintProtocolGuardService>();
builder.Services.Configure<ProtocolGuardOptions>(builder.Configuration.GetSection("ProtocolGuard"));

// 安全能力：接口密钥与令牌认证
builder.Services.AddSingleton<ZL.Print.WebAgent.Services.Security.ApiKeyService>();
builder.Services.AddSingleton<ZL.Print.WebAgent.Services.Security.AuthTokenService>();

// 日志：Serilog
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();
builder.Host.UseSerilog();

var app = builder.Build();
var appStartedAtUtc = DateTime.UtcNow;

// 启动时安全校验（与企业版规则保持一致）
var apiKeyService = app.Services.GetRequiredService<ApiKeyService>();
var bootstrapKeyFilePath = Path.Combine(app.Environment.ContentRootPath, "simpleagent.apikey");
if (apiKeyService.IsStrictModeEnabled() && !apiKeyService.HasAnyValidKey())
{
    var persistedApiKey = TryReadApiKeyFromFile(bootstrapKeyFilePath);

    if (string.IsNullOrWhiteSpace(persistedApiKey))
    {
        persistedApiKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        File.WriteAllText(bootstrapKeyFilePath, persistedApiKey + Environment.NewLine);
    }

    Environment.SetEnvironmentVariable("ATOMPRINT_API_KEYS", $"SimpleClient:{persistedApiKey}:Operator");
    Log.Logger.Warning("No valid API key configured. Generated/loaded bootstrap API key at {KeyFilePath}", bootstrapKeyFilePath);
}

apiKeyService.ValidateStartupConfiguration();

// 确保数据库已创建并完成基础种子数据初始化
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
    db.Database.EnsureCreated();
    await ZL.Print.WebAgent.Services.DbSeeder.SeedAsync(
        db,
        includeExtendedFeatures: false,
        includeSampleData: false);
}

// 为所有响应统一附加服务端时间戳响应头，便于客户端判定“是否为新返回”。
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Server-Time-Utc"] = DateTimeOffset.UtcNow.ToString("O");
        return Task.CompletedTask;
    });

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseCors("AppCors");

// 本地开发时复用 WebAgent 中的共享 SDK；
// 发布包中优先使用 SimpleAgent/wwwroot/atomprint-sdk.js。
app.MapGet("/atomprint-sdk.js", async context =>
{
    var localSdkPath = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "atomprint-sdk.js");
    var sharedSdkPath = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "WebAgent", "wwwroot", "atomprint-sdk.js"));
    var resolvedPath = File.Exists(localSdkPath)
        ? localSdkPath
        : File.Exists(sharedSdkPath) ? sharedSdkPath : null;

    if (resolvedPath == null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsync("atomprint-sdk.js not found.");
        return;
    }

    context.Response.ContentType = "application/javascript; charset=utf-8";
    await context.Response.SendFileAsync(resolvedPath);
});

// 极简体验页：固定文本打印主路径，降低首次上手成本。
app.MapGet("/quick", async context =>
{
    var quickPagePath = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "quick.html");
    if (!File.Exists(quickPagePath))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsync("quick.html not found.");
        return;
    }

    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(quickPagePath);
});

// 仅用于 SimpleAgent 首页引导：返回当前运行时的密钥来源与状态。
// 为避免泄露，仅允许回环地址请求返回可自动填充的明文 key。
app.MapGet("/api/runtime/key-status", (HttpContext context) =>
{
    var strictMode = apiKeyService.IsStrictModeEnabled();
    var hasValidApiKey = apiKeyService.HasAnyValidKey();
    var keyFileExists = File.Exists(bootstrapKeyFilePath);
    var keySource = DetectApiKeySource(app.Configuration, bootstrapKeyFilePath);
    var preferredApiKey = GetPreferredApiKeyForDemo(app.Configuration, bootstrapKeyFilePath);
    var allowLocalDemoAutoFill = app.Configuration.GetValue("Security:AllowLocalDemoAutoFillApiKey", true);
    var remoteIp = context.Connection.RemoteIpAddress;
    var isLoopbackRequest = remoteIp == null || IPAddress.IsLoopback(remoteIp);
    var canAutoFill = allowLocalDemoAutoFill && isLoopbackRequest && !string.IsNullOrWhiteSpace(preferredApiKey);

    var data = new
    {
        strictMode,
        hasValidApiKey,
        keySource,
        keyFilePath = bootstrapKeyFilePath,
        keyFileExists,
        keyPreview = MaskApiKey(preferredApiKey),
        canAutoFill,
        apiKey = canAutoFill ? preferredApiKey : string.Empty
    };

    return Results.Ok(ApiResult<object>.Ok(data));
});

// 运行态基础信息：用于首页展示“当前是否连对服务”。
app.MapGet("/api/runtime/info", (HttpContext context) =>
{
    var strictMode = apiKeyService.IsStrictModeEnabled();
    var hasValidApiKey = apiKeyService.HasAnyValidKey();
    var duplicateTaskIdPolicy = app.Configuration["Print:DuplicateTaskIdPolicy"];
    if (string.IsNullOrWhiteSpace(duplicateTaskIdPolicy))
    {
        duplicateTaskIdPolicy = "Reject";
    }

    var data = new
    {
        edition = "Standard",
        agent = "SimpleAgent",
        serviceBaseUrl = $"{context.Request.Scheme}://{context.Request.Host}",
        sdkPath = "/atomprint-sdk.js",
        quickStartPage = "/",
        strictMode,
        hasValidApiKey,
        duplicateTaskIdPolicy,
        startedAtUtc = appStartedAtUtc
    };

    return Results.Ok(ApiResult<object>.Ok(data));
});

// 一键自检：给前端返回“是否可直接打印”以及推荐的默认参数，减少用户手动决策。
app.MapGet("/api/runtime/self-check", async (HttpContext context) =>
{
    var strictMode = apiKeyService.IsStrictModeEnabled();
    var hasValidApiKey = apiKeyService.HasAnyValidKey();
    var tcpProbeHost = app.Configuration["Print:SelfCheck:TcpProbeHost"] ?? "127.0.0.1";
    var tcpProbePort = app.Configuration.GetValue("Print:SelfCheck:TcpProbePort", 9100);
    var tcpProbeTimeoutMs = app.Configuration.GetValue("Print:SelfCheck:TcpProbeTimeoutMs", 450);
    var fileFallbackPath = app.Configuration["Print:SelfCheck:FileFallbackPath"] ?? GetDefaultFileFallbackPath();
    var quickSmokeEnabled = app.Configuration.GetValue("Print:SelfCheck:QuickSmoke:Enabled", true);
    var quickSmokeAutoRun = app.Configuration.GetValue("Print:SelfCheck:QuickSmoke:AutoRun", false);
    var quickSmokeStatusDelayMs = app.Configuration.GetValue("Print:SelfCheck:QuickSmoke:StatusDelayMs", 250);
    var quickSmokeContent = app.Configuration["Print:SelfCheck:QuickSmoke:Content"];
    if (string.IsNullOrWhiteSpace(quickSmokeContent))
    {
        quickSmokeContent = "^XA^FO40,40^A0N,30,30^FDSIMPLE SELF-CHECK^FS^FO40,90^A0N,24,24^FDPRINT PATH OK^FS^XZ";
    }

    var tcpReachable = await TryProbeTcpEndpointAsync(tcpProbeHost, tcpProbePort, tcpProbeTimeoutMs, context.RequestAborted);
    var recommendedType = tcpReachable ? "tcp" : "file";
    var recommendedAddress = tcpReachable ? $"{tcpProbeHost}:{tcpProbePort}" : fileFallbackPath;
    var authReady = !strictMode || hasValidApiKey;

    var checks = new[]
    {
        new { key = "service", ok = true, message = "服务已启动。", action = "可直接使用当前页面。" },
        new
        {
            key = "auth",
            ok = authReady,
            message = strictMode ? "StrictMode 已启用。" : "StrictMode 已关闭。",
            action = strictMode
                ? (hasValidApiKey ? "鉴权可用。" : "请检查 API Key 配置。")
                : "当前允许无 API Key 调用。"
        },
        new { key = "simulator", ok = tcpReachable, message = tcpReachable ? "检测到 127.0.0.1:9100 可连接。" : "未检测到本地 9100 打印端口。", action = tcpReachable ? "建议使用 tcp 模式。" : "建议先用 file 模式验证链路，或启动 PrinterSimulator。" }
    };

    var data = new
    {
        overallReady = checks.All(x => x.ok || x.key == "simulator"),
        recommended = new
        {
            type = recommendedType,
            address = recommendedAddress,
            protocol = "ZPL"
        },
        quickSmoke = new
        {
            enabled = quickSmokeEnabled,
            autoRun = quickSmokeAutoRun,
            canAutoRun = authReady,
            type = recommendedType,
            address = recommendedAddress,
            protocol = "ZPL",
            content = quickSmokeContent,
            statusDelayMs = quickSmokeStatusDelayMs
        },
        checks
    };

    return Results.Ok(ApiResult<object>.Ok(data));
});

app.MapControllers();

// 启动完成后输出友好的中文引导信息
var listenUrl = app.Urls.FirstOrDefault() ?? "http://127.0.0.1:5097";
Log.Logger.Information("╔════════════════════════════════════════════════════════════╗");
Log.Logger.Information("║              AtomPrint SimpleAgent 标准版                  ║");
Log.Logger.Information("╠════════════════════════════════════════════════════════════╣");
Log.Logger.Information("║  极简体验页: {ListenUrl}/quick                              ║", listenUrl);
Log.Logger.Information("║  完整功能页: {ListenUrl}/                                   ║", listenUrl);
Log.Logger.Information("║  API 文档:   {ListenUrl}/openapi/v1.json                    ║", listenUrl);
if (apiKeyService.IsStrictModeEnabled())
{
    var keyFile = Path.Combine(app.Environment.ContentRootPath, "simpleagent.apikey");
    Log.Logger.Information("╠────────────────────────────────────────────────────────────╣");
    Log.Logger.Information("║  ⚠️  StrictMode 已启用，API Key 文件路径:                   ║");
    Log.Logger.Information("║  {KeyFile,-52} ║", keyFile);
    if (File.Exists(keyFile))
    {
        Log.Logger.Information("║  首次使用请点击「读取 Key」自动填充。                       ║");
    }
}
Log.Logger.Information("╚════════════════════════════════════════════════════════════╝");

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

static bool IsOriginAllowed(string origin, string[] allowedOrigins, bool allowLoopbackOrigins)
{
    if (string.IsNullOrWhiteSpace(origin))
    {
        return false;
    }

    if (allowedOrigins.Any(item => string.Equals(item, origin, StringComparison.OrdinalIgnoreCase)))
    {
        return true;
    }

    if (!allowLoopbackOrigins)
    {
        return false;
    }

    return Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback;
}

static string TryReadApiKeyFromFile(string keyFilePath)
{
    if (!File.Exists(keyFilePath))
    {
        return string.Empty;
    }

    return File.ReadAllText(keyFilePath).Trim();
}

static string DetectApiKeySource(IConfiguration configuration, string keyFilePath)
{
    var envKey = GetFirstApiKeyFromEnvironment();
    if (!string.IsNullOrWhiteSpace(envKey))
    {
        return "environment";
    }

    var fileKey = TryReadApiKeyFromFile(keyFilePath);
    if (!string.IsNullOrWhiteSpace(fileKey))
    {
        return "file";
    }

    var configKey = GetFirstApiKeyFromConfiguration(configuration);
    return string.IsNullOrWhiteSpace(configKey) ? "none" : "configuration";
}

static string GetPreferredApiKeyForDemo(IConfiguration configuration, string keyFilePath)
{
    var envKey = GetFirstApiKeyFromEnvironment();
    if (!string.IsNullOrWhiteSpace(envKey))
    {
        return envKey;
    }

    var fileKey = TryReadApiKeyFromFile(keyFilePath);
    if (!string.IsNullOrWhiteSpace(fileKey))
    {
        return fileKey;
    }

    return GetFirstApiKeyFromConfiguration(configuration);
}

static string GetFirstApiKeyFromEnvironment()
{
    var envRaw = Environment.GetEnvironmentVariable("ATOMPRINT_API_KEYS");
    if (string.IsNullOrWhiteSpace(envRaw))
    {
        return string.Empty;
    }

    var entries = envRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var entry in entries)
    {
        var parts = entry.Split(':', StringSplitOptions.TrimEntries);
        var key = parts.Length switch
        {
            >= 2 => parts[1],
            1 => parts[0],
            _ => string.Empty
        };

        if (!string.IsNullOrWhiteSpace(key) && !ApiKeyService.IsPlaceholderKey(key))
        {
            return key;
        }
    }

    return string.Empty;
}

static string GetFirstApiKeyFromConfiguration(IConfiguration configuration)
{
    var configured = configuration.GetSection("Security:ApiKeys").Get<List<ApiKeyConfig>>() ?? new List<ApiKeyConfig>();
    foreach (var item in configured)
    {
        if (!item.Enabled || string.IsNullOrWhiteSpace(item.Key) || ApiKeyService.IsPlaceholderKey(item.Key))
        {
            continue;
        }

        return item.Key.Trim();
    }

    return string.Empty;
}

static string MaskApiKey(string apiKey)
{
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        return "N/A";
    }

    if (apiKey.Length <= 8)
    {
        return "****";
    }

    return $"{apiKey[..4]}...{apiKey[^4..]}";
}

static async Task<bool> TryProbeTcpEndpointAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken)
{
    try
    {
        using var client = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Math.Max(100, timeoutMs));

        await client.ConnectAsync(host, port, cts.Token);
        return true;
    }
    catch
    {
        return false;
    }
}

static string GetDefaultFileFallbackPath()
{
    var tempDir = Path.GetTempPath();
    return Path.Combine(tempDir, "simple_text.zpl");
}
