using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ZL.Print.Models;

namespace ZL.Print.Templates
{
    /// <summary>
    /// ZPL Template Engine
    /// Helps to merge data into ZPL templates (e.g. replacing ${Variable} placeholders).
    /// </summary>
    public static class TemplateEngine
    {
        /// <summary>
        /// Merges the template with the provided data dictionary.
        /// Replaces occurrences of ${Key} with the corresponding value from the dictionary.
        /// </summary>
        /// <param name="templateContent">The raw ZPL template content (e.g. from a .prn file).</param>
        /// <param name="data">Key-value pairs to replace.</param>
        /// <returns>The merged ZPL command string.</returns>
        public static string Merge(string templateContent, Dictionary<string, string> data)
        {
            if (string.IsNullOrEmpty(templateContent))
                return string.Empty;

            if (data == null) data = new Dictionary<string, string>();

            // Support both ${Key} and {{Key}}
            string result = templateContent;

            // 1. ${Key}
            result = Regex.Replace(result, @"\$\{([^\}]+)\}", match =>
            {
                var key = match.Groups[1].Value;
                return data.TryGetValue(key, out var val) ? val : match.Value;
            });

            // 2. {{Key}} (Legacy support)
            result = Regex.Replace(result, @"\{\{([^\}]+)\}\}", match =>
            {
                var key = match.Groups[1].Value;
                return data.TryGetValue(key, out var val) ? val : match.Value;
            });

            return result;
        }

        /// <summary>
        /// 检查模板中缺失的参数 (Legacy CheckParms)
        /// </summary>
        public static List<string> GetMissingParams(string template, Dictionary<string, string> data)
        {
            var required = GetRequiredParams(template);
            var missing = new List<string>();
            foreach (var req in required)
            {
                if (!data.ContainsKey(req)) missing.Add(req);
            }
            return missing;
        }

        public static List<string> GetRequiredParams(string template)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(template)) return list;

            // Extract from both formats
            var matches1 = Regex.Matches(template, @"\$\{([^\}]+)\}");
            var matches2 = Regex.Matches(template, @"\{\{([^\}]+)\}\}");

            foreach (Match m in matches1) list.Add(m.Groups[1].Value);
            foreach (Match m in matches2) if(!list.Contains(m.Groups[1].Value)) list.Add(m.Groups[1].Value);

            return list;
        }

        /// <summary>
        /// Merges the template with a LabelData object (Param1...Param20).
        /// </summary>
        /// <param name="templateContent"></param>
        /// <param name="labelData"></param>
        /// <returns></returns>
        public static string Merge(string templateContent, LabelData labelData)
        {
            if (labelData == null) return templateContent;

            var dict = new Dictionary<string, string>();
            var props = typeof(LabelData).GetProperties();
            foreach (var prop in props)
            {
                var val = prop.GetValue(labelData) as string;
                if (val != null)
                {
                    dict[prop.Name] = val; // e.g. Param1
                }
            }
            return Merge(templateContent, dict);
        }
    }
}
