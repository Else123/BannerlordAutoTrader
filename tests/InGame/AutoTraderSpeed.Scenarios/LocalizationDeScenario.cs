using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using AutoTrader;
using TaleWorlds.Localization;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.localization-de (T-0577, AC6 of docs/SPEC-LOCALIZATION-DE.md): the game loads the mod's German
    /// strings. Switches the active text language to "Deutsch" with MBTextManager.ChangeLanguage (the call the
    /// options screen makes through BannerlordConfig.Language), resolves a sample of the mod's keys the way the
    /// mod does (<c>new TextObject("{=key}English").ToString()</c>) and compares them with the German text read
    /// from the deployed std_autotrader_strings_de.xml; for the samples with variables it also requires each
    /// {VAR} of the English literal in the German XML text and no {...} left in the result. Back in English the same
    /// keys must give the English literals. The original language is restored in finally and checked. Proves: folder,
    /// language_data.xml, language id and that the ids typed in this scenario resolve to the German XML texts. Does
    /// not prove: that the mod's own source uses these ids (the unit tests in LocalizationKeysTests compare the source
    /// ids with the XML), layout, text length, the other 130 texts, or how MCM renders a label (a human looks at the
    /// options screen in German).
    /// </summary>
    public sealed class LocalizationDeScenario : IScenario
    {
        private const string GermanId = "Deutsch";

        private sealed class Sample
        {
            public string Key;
            public string English;
            public string[] Vars; // name, value, name, value ...
        }

        private static readonly Sample[] Samples =
        {
            new Sample { Key = "AutoTrader_Mcm_PricingMode_Name", English = "Pricing mode" },
            new Sample { Key = "AutoTrader_Mcm_BuyThreshold_Name", English = "Buy threshold (%)" },
            new Sample { Key = "AutoTrader_Mcm_SearchRadius_Name", English = "Search radius" },
            new Sample { Key = "AutoTrader_Mcm_PricingMode_Hint", English = "Trade rumours: judge prices from what your party knows. Fixed thresholds: use the two sliders below." },
            new Sample { Key = "AutoTrader_Mcm_Group_Pricing", English = "1. Pricing" },
            new Sample { Key = "AutoTrader_Mcm_PricingMode_Opt1", English = "Fixed thresholds" },
            new Sample { Key = "AutoTrader_Mcm_Preset_merchant", English = "Merchant (max margin)" },
            new Sample { Key = "AutoTrader_Menu_TradeOption", English = "Automatically trade wares" },
            new Sample { Key = "AutoTrader_Msg_RunFailed", English = "My Lord! Something terrible happened to our autotraders! The last we heard of them is:" },
            new Sample { Key = "AutoTrader_Msg_HeldForMarket", English = "Held for a better market: {WHAT}", Vars = new[] { "WHAT", "Pottery" } },
            new Sample { Key = "AutoTrader_Msg_TradeSummary", English = "AutoTrader: sold {SOLD}, bought {BOUGHT} items, net {NET} gold.", Vars = new[] { "SOLD", "3", "BOUGHT", "4", "NET", "120" } },
        };

        public string Id => "autotrader.localization-de";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            string original = MBTextManager.ActiveTextLanguage;
            ctx.Log("active text language at start: " + original);

            bool exists = MBTextManager.LanguageExistsInCurrentConfiguration(GermanId, true);
            ctx.Check("setup.german-installed", exists, "language '" + GermanId + "' registered in this game", exists ? "ok" : "missing");
            if (!exists)
            {
                yield break;
            }

            Dictionary<string, string> german = ReadGermanXml(ctx);
            ctx.Check("setup.xml-read", german != null && german.Count > 0, "deployed std_autotrader_strings_de.xml read",
                german != null ? german.Count + " texts" : "not found or unreadable");
            if (german == null || german.Count == 0)
            {
                yield break;
            }

            try
            {
                bool switched = MBTextManager.ChangeLanguage(GermanId);
                ctx.Check("setup.switch-to-german", switched && MBTextManager.ActiveTextLanguage == GermanId,
                    "ChangeLanguage(Deutsch) true, active = Deutsch", switched + ", active = " + MBTextManager.ActiveTextLanguage);
                if (switched)
                {
                    foreach (Sample s in Samples)
                    {
                        string de;
                        if (!german.TryGetValue(s.Key, out de))
                        {
                            ctx.Check("de." + s.Key, false, "key present in the German XML", "missing in XML");
                            continue;
                        }

                        string expected = Substitute(de, s.Vars);
                        string english = Substitute(s.English, s.Vars);
                        string actual = Resolve(s);
                        ctx.Check("de." + s.Key, actual == expected && actual != english,
                            "German XML text '" + Cut(expected) + "' (not the English literal)", "'" + Cut(actual) + "'");
                        if (s.Vars != null)
                        {
                            // Expected is the XML text with the variables substituted, so a defect in the XML (a renamed or
                            // dropped variable) would sit in both sides: check the XML text and the result separately.
                            var missing = new List<string>();
                            for (int i = 0; i + 1 < s.Vars.Length; i += 2)
                            {
                                if (de.IndexOf("{" + s.Vars[i] + "}", StringComparison.Ordinal) < 0)
                                {
                                    missing.Add(s.Vars[i]);
                                }
                            }

                            Match leftover = Regex.Match(actual, "\\{[^{}]*\\}");
                            ctx.Check("de." + s.Key + ".variables", missing.Count == 0 && !leftover.Success,
                                "every {VAR} of the English literal is in the German XML text, and no {...} is left in the resolved text",
                                (missing.Count == 0 ? "all variables present" : "missing in XML: " + string.Join(", ", missing))
                                + "; " + (leftover.Success ? "left over: " + leftover.Value : "no placeholder left"));
                        }
                    }
                }
            }
            finally
            {
                bool restored = MBTextManager.ChangeLanguage(original);
                ctx.Check("restore.language", restored && MBTextManager.ActiveTextLanguage == original,
                    "active language back to " + original, restored + ", active = " + MBTextManager.ActiveTextLanguage);
            }

            // Back in the original language (English on the rig): the same keys give the English literals again.
            if (MBTextManager.ActiveTextLanguage == "English")
            {
                foreach (Sample s in Samples)
                {
                    string expected = Substitute(s.English, s.Vars);
                    string actual = Resolve(s);
                    ctx.Check("en." + s.Key, actual == expected, "English literal '" + Cut(expected) + "'", "'" + Cut(actual) + "'");
                }
            }
            else
            {
                ctx.Log("original language is " + original + ", English re-check skipped");
            }

            // Not checked: how MCM renders a label. MCM resolves {=id}text itself and caches it per settings
            // instance; probing that costs more than a few steps, so the options screen stays a human look.
        }

        private static string Resolve(Sample s)
        {
            TextObject to = new TextObject("{=" + s.Key + "}" + s.English);
            if (s.Vars != null)
            {
                for (int i = 0; i + 1 < s.Vars.Length; i += 2)
                {
                    to.SetTextVariable(s.Vars[i], s.Vars[i + 1]);
                }
            }

            return to.ToString();
        }

        private static string Substitute(string text, string[] vars)
        {
            if (vars != null)
            {
                for (int i = 0; i + 1 < vars.Length; i += 2)
                {
                    text = text.Replace("{" + vars[i] + "}", vars[i + 1]);
                }
            }

            return text;
        }

        private static string Cut(string text)
        {
            return text != null && text.Length > 60 ? text.Substring(0, 60) + "..." : text;
        }

        // Module folder = three levels above AutoTrader.dll (<module>\bin\Win64_Shipping_Client\AutoTrader.dll).
        private static Dictionary<string, string> ReadGermanXml(IScenarioContext ctx)
        {
            try
            {
                string dll = typeof(AutoTraderMcmSettings).Assembly.Location;
                DirectoryInfo module = new FileInfo(dll).Directory.Parent.Parent;
                string path = Path.Combine(module.FullName, "ModuleData", "Languages", "DE", "std_autotrader_strings_de.xml");
                ctx.Log("German XML: " + path);
                if (!File.Exists(path))
                {
                    return null;
                }

                XmlDocument doc = new XmlDocument();
                doc.Load(path);
                Dictionary<string, string> result = new Dictionary<string, string>();
                foreach (XmlNode node in doc.SelectNodes("//strings/string"))
                {
                    result[node.Attributes["id"].Value] = node.Attributes["text"].Value;
                }

                return result;
            }
            catch (Exception ex)
            {
                ctx.Log("reading the German XML failed: " + ex.Message);
                return null;
            }
        }
    }
}
