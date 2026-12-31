using Newtonsoft.Json.Linq;
using SDG.Unturned;
using UnityEngine;

namespace ModuleManager
{
    /// <summary>
    /// Thin Unturned/Unity runtime adapter feeding active game and OS language into <see cref="LocaleContext"/>.
    /// </summary>
    internal static class ModuleLocalization
    {
        public static LocaleContext Current()
        {
            return new LocaleContext(GetRawUnturnedLanguage(), GetSystemFallbackLocale());
        }

        public static string GetCanonicalLocale() => Current().CanonicalLocale;

        public static string T(string zhCN, string en) => Current().T(zhCN, en);

        public static string Resolve(JToken token, string fallback = "") => Current().Resolve(token, fallback);

        private static string GetRawUnturnedLanguage()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(Provider.language))
                {
                    return Provider.language.Trim();
                }
            }
            catch
            {
                // Ignore if Provider is not ready yet.
            }

            return string.Empty;
        }

        private static string GetSystemFallbackLocale()
        {
            try
            {
                switch (Application.systemLanguage)
                {
                    case SystemLanguage.ChineseSimplified:
                    case SystemLanguage.Chinese:
                        return "zh-CN";
                    case SystemLanguage.ChineseTraditional:
                        return "zh-TW";
                    case SystemLanguage.Japanese:
                        return "ja";
                    case SystemLanguage.Korean:
                        return "ko";
                    case SystemLanguage.Russian:
                        return "ru";
                    default:
                        return "en";
                }
            }
            catch
            {
                return "en";
            }
        }
    }
}
