using System;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using ZL.Print.Contracts;

namespace ZL.Print.WebAgent.Services
{
    public class LabelPreviewService
    {
        private readonly HttpClient _httpClient;
        private readonly Microsoft.Extensions.Caching.Memory.IMemoryCache _cache;
        private readonly Microsoft.Extensions.Logging.ILogger<LabelPreviewService> _logger;

        public LabelPreviewService(
            HttpClient httpClient, 
            Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
            Microsoft.Extensions.Logging.ILogger<LabelPreviewService> logger)
        {
            _httpClient = httpClient;
            _cache = cache;
            _logger = logger;
        }

        public async Task<byte[]?> RenderZplAsync(string zpl, string dpmm = "8", string width = "4", string height = "6")
        {
            string zplHash = ComputeHash(zpl);
            string cacheKey = $"preview_{dpmm}_{width}_{height}_{zplHash}";

            if (_cache.TryGetValue<byte[]>(cacheKey, out var cachedPreview) && cachedPreview != null)
            {
                _logger.LogDebug("Returning cached preview for ZPL (Hash: {Hash})", zplHash);
                return cachedPreview;
            }

            string url = $"https://api.labelary.com/v1/printers/{dpmm}dpmm/labels/{width}x{height}/0/";
            _logger.LogInformation("Requesting ZPL preview from Labelary: {Url}", url);
            
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Post, url);
                var bytes = System.Text.Encoding.UTF8.GetBytes(zpl);
                request.Content = new ByteArrayContent(bytes);
                request.Content.Headers.ContentType = null;
                request.Headers.Add("User-Agent", "AtomPrint-IndustryX-Agent");
                
                var response = await _httpClient.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    var data = await response.Content.ReadAsByteArrayAsync();
                    // 缓存 30 分钟，工业场景下模板相对固定
                    _cache.Set(cacheKey, data, TimeSpan.FromMinutes(30));
                    return data;
                }
                
                string errorMsg = await response.Content.ReadAsStringAsync();
                _logger.LogError("Labelary API returned error {Status}: {Msg}", response.StatusCode, errorMsg);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception while calling Labelary API");
                return null;
            }
        }

        private string ComputeHash(string input)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(input));
                return Convert.ToBase64String(bytes);
            }
        }
    }
}
