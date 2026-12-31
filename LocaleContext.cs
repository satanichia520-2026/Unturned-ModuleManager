using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace ModuleManager
{
    /// <summary>
    /// Pure, runtime-agnostic Locale Context: canonicalizes raw Unturned/OS language identifiers
    /// and resolves bilingual UI strings plus multilingual Sidecar Schema text maps.
    /// </summary>
    internal sealed class LocaleContext
    {
        public static readonly LocaleContext English = new LocaleContext("English", "en");
        public static readonly LocaleContext SimplifiedChinese = new LocaleContext("Schinese", "zh-CN");

        public string RawLanguage { get; }
        public string CanonicalLocale { get; }
        public bool IsChinese => CanonicalLocale.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

        public LocaleContext(string rawLanguage, string fallbackLocale = "en")
        {
            RawLanguage = string.IsNullOrWhiteSpace(rawLanguage) ? string.Empty : rawLanguage.Trim();
            CanonicalLocale = Canonicalize(RawLanguage, fallbackLocale);
        }

        public static string Canonicalize(string rawLanguage, string fallbackLocale = "en")
        {
            if (!string.IsNullOrWhiteSpace(rawLanguage))
            {
                string lower = rawLanguage.Trim().ToLowerInvariant();
                if (lower == "schinese" || lower == "chinese" || lower == "simplifiedchinese"
                    || lower == "zh-cn" || lower == "zh_cn" || lower == "chs")
                {
                    return "zh-CN";
                }

                if (lower == "tchinese" || lower == "traditionalchinese"
                    || lower == "zh-tw" || lower == "zh_tw" || lower == "zh-hk" || lower == "cht")
                {
                    return "zh-TW";
                }

                if (lower == "english" || lower.StartsWith("en-", StringComparison.Ordinal) || lower == "en")
                {
                    return "en";
                }

                if (lower == "japanese" || lower == "ja" || lower == "jp")
                {
                    return "ja";
                }

                if (lower == "koreana" || lower == "korean" || lower == "ko")
                {
                    return "ko";
                }

                if (lower == "russian" || lower == "ru")
                {
                    return "ru";
                }

                return lower;
            }

            return string.IsNullOrWhiteSpace(fallbackLocale) ? "en" : fallbackLocale.Trim();
        }

        /// <summary>
        /// Built-in zh-CN / en selector for ModuleManager's own UI text.
        /// </summary>
        public string T(string zhCN, string en)
        {
            return IsChinese ? zhCN : en;
        }

        /// <summary>
        /// Resolves a schema localized text token: either a plain string or an object keyed by
        /// locale / Unturned language name (e.g. { "zh-CN": "...", "en": "..." }).
        /// </summary>
        public string Resolve(JToken token, string fallback = "")
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback ?? string.Empty;
            }

            if (token.Type == JTokenType.String)
            {
                string s = token.Value<string>();
                return string.IsNullOrEmpty(s) ? (fallback ?? string.Empty) : s;
            }

            JObject map = token as JObject;
            if (map == null)
            {
                return fallback ?? string.Empty;
            }

            List<string> candidates = new List<string>(8);
            if (!string.IsNullOrEmpty(RawLanguage))
            {
                candidates.Add(RawLanguage);
            }

            if (!string.IsNullOrEmpty(CanonicalLocale))
            {
                candidates.Add(CanonicalLocale);
                int dash = CanonicalLocale.IndexOf('-');
                if (dash > 0)
                {
                    candidates.Add(CanonicalLocale.Substring(0, dash));
                }
            }

            if (string.Equals(CanonicalLocale, "zh-TW", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add("zh-CN");
            }
            else if (string.Equals(CanonicalLocale, "zh-CN", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add("Schinese");
                candidates.Add("Chinese");
            }

            candidates.Add("en");
            candidates.Add("English");
            candidates.Add("zh-CN");
            candidates.Add("zh");

            for (int i = 0; i < candidates.Count; i++)
            {
                if (TryGetStringIgnoreCase(map, candidates[i], out string val))
                {
                    return val;
                }
            }

            foreach (JProperty prop in map.Properties())
            {
                if (prop.Value != null && prop.Value.Type == JTokenType.String)
                {
                    string v = prop.Value.Value<string>();
                    if (!string.IsNullOrEmpty(v))
                    {
                        return v;
                    }
                }
            }

            return fallback ?? string.Empty;
        }

        private static bool TryGetStringIgnoreCase(JObject map, string key, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            foreach (JProperty prop in map.Properties())
            {
                if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase)
                    && prop.Value != null
                    && prop.Value.Type == JTokenType.String)
                {
                    string s = prop.Value.Value<string>();
                    if (!string.IsNullOrEmpty(s))
                    {
                        value = s;
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
