using System;
using System.Collections.Generic;
using System.Globalization;

namespace AutoTrader.Report
{
    /// <summary>
    /// Maps the game's active text language (MBTextManager.ActiveTextLanguage, e.g. "Deutsch") to the culture
    /// the report formats numbers with. Engine-free. The Windows culture is not used: the report follows the
    /// game's language. (The game's own LanguageData, which lists ISO codes, is internal to its assembly.)
    /// </summary>
    public static class ReportCulture
    {
        // Language ids of the v1.5.7 Native language_data.xml files, with the first of their supported_iso codes.
        private static readonly Dictionary<string, string> IsoByLanguageId = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "English", "en" },
            { "Deutsch", "de" },
            { "Fran\u00e7ais", "fr" },
            { "Italiano", "it" },
            { "Polski", "pl" },
            { "Espa\u00f1ol (LA)", "es-419" }, // Latin America; resolves on net48 (NLS) and net10 (ICU), checked
            { "Portugu\u00eas (BR)", "pt-BR" },
            { "T\u00fcrk\u00e7e", "tr" },
            { "\u0420\u0443\u0441\u0441\u043a\u0438\u0439", "ru" },
            { "\u65e5\u672c\u8a9e", "ja" },
            { "\ud55c\uad6d\uc5b4", "ko-KR" },
            { "\u7b80\u4f53\u4e2d\u6587", "zh-CN" },
            { "\u7e41\u9ad4\u4e2d\u6587", "zh-TW" }
        };

        /// <summary>The culture of a game language id; the invariant culture for an unknown id (e.g. a language mod), null or empty.</summary>
        public static CultureInfo FromLanguageId(string languageId)
        {
            string iso;
            if (languageId != null && IsoByLanguageId.TryGetValue(languageId, out iso))
            {
                return FromIsoCodes(new[] { iso });
            }
            return FromIsoCodes(new[] { languageId });
        }

        /// <summary>First code that names a known culture; the invariant culture for none, null or garbage.</summary>
        public static CultureInfo FromIsoCodes(IEnumerable<string> isoCodes)
        {
            if (isoCodes != null)
            {
                foreach (string code in isoCodes)
                {
                    if (string.IsNullOrWhiteSpace(code))
                    {
                        continue;
                    }
                    try
                    {
                        return CultureInfo.GetCultureInfo(code.Trim());
                    }
                    catch (CultureNotFoundException)
                    {
                        // Not a culture (the game lists three-letter codes such as "eng"); try the next one.
                    }
                    catch (ArgumentException)
                    {
                    }
                }
            }
            return CultureInfo.InvariantCulture;
        }
    }
}
