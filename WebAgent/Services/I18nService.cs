using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ZL.Print.WebAgent.Services;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 多语言国际化服务 (I18n Service)。
    /// 支持动态加载资源文件，并根据系统设置返回本地化字符串。
    /// </summary>
    public class I18nService
    {
        private readonly ILogger<I18nService> _logger;
        private readonly string _langsPath;
        private Dictionary<string, Dictionary<string, string>> _translations = new();
        private string _currentLang = "zh-CN";

        public I18nService(ILogger<I18nService> logger)
        {
            _logger = logger;
            _langsPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "langs");
            LoadTranslations();
        }

        public void SetLanguage(string lang)
        {
            if (_translations.ContainsKey(lang))
            {
                _currentLang = lang;
                _logger.LogInformation("Language switched to: {Lang}", lang);
            }
        }

        public string T(string key, params object[] args)
        {
            if (!_translations.TryGetValue(_currentLang, out var langDict) || !langDict.TryGetValue(key, out var template))
            {
                return key; // Key not found, return key as fallback
            }

            try
            {
                return string.Format(template, args);
            }
            catch
            {
                return template;
            }
        }

        public void LoadTranslations()
        {
            try
            {
                if (!Directory.Exists(_langsPath))
                {
                    Directory.CreateDirectory(_langsPath);
                }

                var files = Directory.GetFiles(_langsPath, "*.json");
                foreach (var file in files)
                {
                    string langName = Path.GetFileNameWithoutExtension(file);
                    string json = File.ReadAllText(file);
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                    if (dict != null)
                    {
                        _translations[langName] = dict;
                    }
                }
                _logger.LogInformation("Loaded {Count} languages from {Path}", _translations.Count, _langsPath);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load translations");
            }
        }

        public IEnumerable<string> GetAvailableLanguages() => _translations.Keys;
    }
}
