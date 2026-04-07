using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 发送前协议防护服务：
    /// 1) 品牌-协议兼容矩阵校验（支持配置覆盖）
    /// 2) 协议指令最小语义修正（补头尾/补 PRINT）
    /// 3) 载荷大小安全阈值校验
    /// </summary>
    public class PrintProtocolGuardService
    {
        // 内置品牌-协议矩阵（作为默认值；可被配置覆盖）。
        private static readonly Dictionary<string, HashSet<string>> VendorProtocolMatrix =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Zebra"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ZPL", "CPCL" },
                ["TSC"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TSPL" },
                ["Honeywell"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ZPL", "CPCL", "TSPL" },
                ["Godex"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "EZPL", "GEPL", "GZPL", "ZPL" },
                ["SATO"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SBPL", "ZPL" },
                ["Epson"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ESCPOS", "ESC/POS" }
            };

        // 内置品牌识别关键词（作为兜底规则；可被配置覆盖）。
        private static readonly (string keyword, string vendor)[] VendorKeywords =
        {
            ("zebra", "Zebra"),
            ("zt", "Zebra"),
            ("gx", "Zebra"),
            ("tsc", "TSC"),
            ("te", "TSC"),
            ("tx", "TSC"),
            ("honeywell", "Honeywell"),
            ("px", "Honeywell"),
            ("godex", "Godex"),
            ("sato", "SATO"),
            ("epson", "Epson"),
            ("tm-", "Epson")
        };

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<PrintProtocolGuardService> _logger;
        private readonly ProtocolGuardOptions _options;

        public PrintProtocolGuardService(
            IServiceScopeFactory scopeFactory,
            IOptions<ProtocolGuardOptions> options,
            ILogger<PrintProtocolGuardService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value ?? new ProtocolGuardOptions();
        }

        public async Task<ProtocolGuardContext> EnsureCompatibleAsync(
            string address,
            string type,
            string protocol,
            int payloadBytes)
        {
            // 统一归一化，保证后续比较和日志口径一致。
            var normalizedProtocol = NormalizeProtocol(protocol);
            var normalizedAddress = address?.Trim() ?? string.Empty;
            var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type.Trim().ToLowerInvariant();

            // 先做载荷大小校验，尽早失败，避免无意义的连接占用和发送成本。
            if (_options.MaxPayloadBytes > 0 && payloadBytes > _options.MaxPayloadBytes)
            {
                throw new PrintRequestRejectedException(
                    $"Payload size {payloadBytes} bytes exceeds ProtocolGuard:MaxPayloadBytes={_options.MaxPayloadBytes}.",
                    errorCode: "PAYLOAD_TOO_LARGE");
            }

            // 根据 address/type 关联打印机配置，推断品牌。
            var (printerName, vendor) = await ResolvePrinterVendorAsync(normalizedAddress, normalizedType);
            if (!_options.Enabled)
            {
                return new ProtocolGuardContext(normalizedProtocol, vendor, printerName, false);
            }

            // 严格模式下执行品牌-协议匹配，不匹配直接拒绝。
            if (!string.IsNullOrWhiteSpace(vendor) &&
                TryResolveAllowedProtocols(vendor, out var allowedProtocols) &&
                _options.StrictVendorCompatibility &&
                !allowedProtocols.Contains(normalizedProtocol))
            {
                throw new PrintRequestRejectedException(
                    $"Protocol '{normalizedProtocol}' is not in vendor profile '{vendor}'. Allowed: {string.Join(", ", allowedProtocols)}.",
                    errorCode: "PROTOCOL_INCOMPATIBLE");
            }

            return new ProtocolGuardContext(normalizedProtocol, vendor, printerName, true);
        }

        public string NormalizeCommand(string command, string normalizedProtocol)
        {
            var raw = command ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return raw;
            }

            // 只对明确已支持的协议做“最小语义修正”，不做复杂模板重写。
            if (string.Equals(normalizedProtocol, "ZPL", StringComparison.OrdinalIgnoreCase))
            {
                return WrapZpl(raw);
            }

            if (string.Equals(normalizedProtocol, "TSPL", StringComparison.OrdinalIgnoreCase))
            {
                return NormalizeTspl(raw);
            }

            if (string.Equals(normalizedProtocol, "CPCL", StringComparison.OrdinalIgnoreCase))
            {
                return NormalizeCpcl(raw);
            }

            return raw;
        }

        private async Task<(string printerName, string vendor)> ResolvePrinterVendorAsync(string address, string type)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            // 同地址可能存在多条配置：按优先级高 -> 创建时间早排序，保证识别稳定。
            var configs = await db.PrinterConfigs.AsNoTracking()
                .Where(p => p.Address == address && p.Type == type)
                .OrderByDescending(p => p.Priority)
                .ThenBy(p => p.CreatedAt)
                .ToListAsync();
            if (configs.Count == 0)
            {
                return (string.Empty, string.Empty);
            }

            foreach (var config in configs)
            {
                var printerName = config.Name?.Trim() ?? string.Empty;
                var vendor = InferVendorFromName(printerName);
                if (!string.IsNullOrWhiteSpace(vendor))
                {
                    return (printerName, vendor);
                }
            }

            // 未识别品牌时不阻断发送，仅在严格匹配阶段无法执行品牌矩阵校验。
            var fallbackName = configs[0].Name?.Trim() ?? string.Empty;
            _logger.LogDebug("ProtocolGuard could not infer vendor from printer name '{PrinterName}'.", fallbackName);
            return (fallbackName, string.Empty);
        }

        private string InferVendorFromName(string printerName)
        {
            var normalizedName = printerName?.Trim().ToLowerInvariant() ?? string.Empty;

            // 优先使用配置覆盖关键词，方便现场按品牌/机型快速适配，无需改代码发版。
            if (TryInferVendorByOverrideKeywords(normalizedName, out var overrideVendor))
            {
                return overrideVendor;
            }

            // 回退到内置关键词兜底。
            foreach (var pair in VendorKeywords)
            {
                if (normalizedName.Contains(pair.keyword, StringComparison.Ordinal))
                {
                    return pair.vendor;
                }
            }

            return string.Empty;
        }

        // 解析某个品牌允许的协议集合：配置覆盖优先，内置矩阵兜底。
        private bool TryResolveAllowedProtocols(string vendor, out HashSet<string> allowedProtocols)
        {
            allowedProtocols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(vendor))
            {
                return false;
            }

            if (TryGetOverrideProtocols(vendor, out var overrideProtocols))
            {
                allowedProtocols = overrideProtocols;
                return true;
            }

            if (VendorProtocolMatrix.TryGetValue(vendor, out var builtIn))
            {
                allowedProtocols = builtIn;
                return true;
            }

            return false;
        }

        // 读取 ProtocolGuard:VendorProtocolOverrides 中的品牌协议覆盖配置。
        private bool TryGetOverrideProtocols(string vendor, out HashSet<string> protocols)
        {
            protocols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_options.VendorProtocolOverrides == null || _options.VendorProtocolOverrides.Count == 0)
            {
                return false;
            }

            string[]? configured = null;
            if (!_options.VendorProtocolOverrides.TryGetValue(vendor, out configured))
            {
                foreach (var pair in _options.VendorProtocolOverrides)
                {
                    if (string.Equals(pair.Key, vendor, StringComparison.OrdinalIgnoreCase))
                    {
                        configured = pair.Value;
                        break;
                    }
                }
            }

            if (configured == null || configured.Length == 0)
            {
                return false;
            }

            foreach (var protocol in configured)
            {
                if (!string.IsNullOrWhiteSpace(protocol))
                {
                    protocols.Add(protocol.Trim().ToUpperInvariant());
                }
            }

            return protocols.Count > 0;
        }

        // 读取 ProtocolGuard:VendorKeywordOverrides 覆盖关键词，按“先配置先匹配”返回品牌。
        private bool TryInferVendorByOverrideKeywords(string normalizedPrinterName, out string vendor)
        {
            vendor = string.Empty;
            var overrides = _options.VendorKeywordOverrides;
            if (overrides == null || overrides.Count == 0 || string.IsNullOrWhiteSpace(normalizedPrinterName))
            {
                return false;
            }

            foreach (var pair in overrides)
            {
                var vendorName = pair.Key?.Trim();
                if (string.IsNullOrWhiteSpace(vendorName))
                {
                    continue;
                }

                var keywords = pair.Value;
                if (keywords == null || keywords.Length == 0)
                {
                    continue;
                }

                foreach (var keyword in keywords)
                {
                    if (string.IsNullOrWhiteSpace(keyword))
                    {
                        continue;
                    }

                    var normalizedKeyword = keyword.Trim().ToLowerInvariant();
                    if (normalizedPrinterName.Contains(normalizedKeyword, StringComparison.Ordinal))
                    {
                        vendor = vendorName;
                        return true;
                    }
                }
            }

            return false;
        }

        private static string NormalizeProtocol(string protocol)
        {
            return string.IsNullOrWhiteSpace(protocol)
                ? "ZPL"
                : protocol.Trim().ToUpperInvariant();
        }

        private static string WrapZpl(string command)
        {
            // 输入是普通文本时，生成最小可打印 ZPL，避免空白/乱码单据。
            var looksLikeRawZpl = command.Contains("^", StringComparison.Ordinal);
            if (!looksLikeRawZpl)
            {
                var safe = command.Replace("^", " ").Replace("~", " ").Trim();
                return $"^XA^FO50,50^A0N,40,40^FD{safe}^FS^XZ";
            }

            var hasStart = command.Contains("^XA", StringComparison.OrdinalIgnoreCase);
            var hasEnd = command.Contains("^XZ", StringComparison.OrdinalIgnoreCase);
            if (hasStart && hasEnd)
            {
                return command;
            }

            var content = command;
            if (hasStart && !hasEnd)
            {
                return $"{content}^XZ";
            }

            if (!hasStart && hasEnd)
            {
                return $"^XA{content}";
            }

            return $"^XA{content}^XZ";
        }

        private static string NormalizeTspl(string command)
        {
            var upper = command.ToUpperInvariant();
            var looksLikeTsplScript =
                upper.Contains("SIZE ") ||
                upper.Contains("CLS") ||
                upper.Contains("TEXT ") ||
                upper.Contains("BARCODE ") ||
                upper.Contains("QRCODE ");

            if (!looksLikeTsplScript)
            {
                var safe = command.Replace("\"", "'");
                return $"SIZE 60 mm,40 mm\r\nGAP 2 mm,0 mm\r\nCLS\r\nTEXT 20,20,\"3\",0,1,1,\"{safe}\"\r\nPRINT 1,1\r\n";
            }

            if (upper.Contains("PRINT "))
            {
                return command;
            }

            return $"{command.TrimEnd()}\r\nPRINT 1,1\r\n";
        }

        private static string NormalizeCpcl(string command)
        {
            var upper = command.ToUpperInvariant();
            var looksLikeCpcl = upper.Contains("! 0 ") || upper.Contains("FORM");
            if (!looksLikeCpcl)
            {
                var safe = command.Replace("\r", " ").Replace("\n", " ");
                safe = Regex.Replace(safe, "\\s+", " ").Trim();
                return $"! 0 200 200 220 1\r\nTEXT 4 0 20 30 {safe}\r\nFORM\r\nPRINT\r\n";
            }

            if (upper.Contains("\nPRINT") || upper.EndsWith("PRINT", StringComparison.OrdinalIgnoreCase))
            {
                return command;
            }

            return $"{command.TrimEnd()}\r\nPRINT\r\n";
        }
    }

    public class ProtocolGuardOptions
    {
        /// <summary>
        /// 是否启用协议防护。
        /// </summary>
        public bool Enabled { get; set; } = true;
        /// <summary>
        /// 是否启用严格品牌-协议兼容校验。
        /// </summary>
        public bool StrictVendorCompatibility { get; set; } = true;
        /// <summary>
        /// 允许的最大载荷字节数（<=0 表示不限制）。
        /// </summary>
        public int MaxPayloadBytes { get; set; } = 1_048_576;
        /// <summary>
        /// 品牌协议覆盖配置：{ Vendor: [Protocols...] }。
        /// 配置后优先于内置矩阵。
        /// </summary>
        public Dictionary<string, string[]> VendorProtocolOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// 品牌识别关键词覆盖配置：{ Vendor: [Keywords...] }。
        /// 用于识别非标准命名设备。
        /// </summary>
        public Dictionary<string, string[]> VendorKeywordOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public readonly record struct ProtocolGuardContext(
        string NormalizedProtocol,
        string Vendor,
        string PrinterName,
        bool Enabled);
}
