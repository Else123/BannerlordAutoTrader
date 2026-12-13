using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// Keeps the <c>{=AutoTrader_...}</c> ids in the mod code and the German language file in step.
    /// Engine-free: it only reads the source files and the XML (SPEC-LOCALIZATION-DE.md).
    /// </summary>
    public class LocalizationKeysTests
    {
        private const string IdPrefix = "AutoTrader_";
        private const string DeFolder = "AutoTrader/ModuleData/Languages/DE";
        private const string DeStrings = "std_autotrader_strings_de.xml";

        // A C# string literal (optionally interpolated / verbatim) without line breaks.
        private static readonly Regex Literal = new Regex("(\\$?@?)\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"", RegexOptions.Compiled);
        private static readonly Regex Concat = new Regex("\\G\\s*\\+\\s*\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"", RegexOptions.Compiled);
        private static readonly Regex KeyedText = new Regex("^\\{=([^}]*)\\}(.*)$", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex Variable = new Regex("\\{([A-Z][A-Z0-9_]*)\\}", RegexOptions.Compiled);

        private sealed class CodeText
        {
            public string Id;
            public string English;
            public string File;
            public bool Interpolated;
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "AutoTrader", "src", "AutoTrader.csproj")))
                    return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            Assert.Fail("Repo root (the folder holding AutoTrader/src/AutoTrader.csproj) not found above " + AppContext.BaseDirectory);
            return null;
        }

        private static IEnumerable<string> SourceFiles()
        {
            string src = Path.Combine(RepoRoot(), "AutoTrader", "src");
            string sep = Path.DirectorySeparatorChar.ToString();
            return Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep))
                .OrderBy(f => f, StringComparer.Ordinal);
        }

        // Source without comments (full-line and trailing), so documentation may quote ids and literals.
        // A "//" inside a string literal (a URL) is kept.
        private static string Code(string file)
        {
            return string.Join("\n", File.ReadAllLines(file).Select(StripLineComment));
        }

        private static string StripLineComment(string line)
        {
            bool inString = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inString)
                {
                    if (c == '\\')
                        i++;
                    else if (c == '"')
                        inString = false;
                }
                else if (c == '"')
                    inString = true;
                else if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
                    return line.Substring(0, i);
            }
            return line;
        }

        private static List<CodeText> CodeTexts()
        {
            var result = new List<CodeText>();
            foreach (string file in SourceFiles())
            {
                string code = Code(file);
                foreach (Match m in Literal.Matches(code))
                {
                    string text = m.Groups[2].Value;
                    int end = m.Index + m.Length;
                    // Adjacent literals joined by '+' form one constant (long hints).
                    Match next = Concat.Match(code, end);
                    while (next.Success)
                    {
                        text += next.Groups[1].Value;
                        end = next.Index + next.Length;
                        next = Concat.Match(code, end);
                    }

                    bool interpolated = m.Groups[1].Value.Contains("$");
                    Match keyed = KeyedText.Match(m.Groups[2].Value);
                    if (!keyed.Success)
                    {
                        if (interpolated && m.Groups[2].Value.Contains("{="))
                            result.Add(new CodeText { Id = "?", English = text, File = file, Interpolated = true });
                        continue;
                    }

                    result.Add(new CodeText
                    {
                        Id = keyed.Groups[1].Value,
                        English = KeyedText.Match(text).Groups[2].Value,
                        File = file,
                        Interpolated = interpolated
                    });
                }
            }
            return result;
        }

        private static string DeStringsPath()
        {
            return Path.Combine(RepoRoot(), DeFolder.Replace('/', Path.DirectorySeparatorChar), DeStrings);
        }

        private static List<(string Id, string Text)> XmlStrings()
        {
            string path = DeStringsPath();
            Assert.True(File.Exists(path), "German string file missing: " + path);
            XDocument doc = XDocument.Load(path);
            return doc.Descendants("string")
                .Select(e => ((string)e.Attribute("id") ?? "", (string)e.Attribute("text") ?? ""))
                .ToList();
        }

        private static HashSet<string> Vars(string text)
        {
            return new HashSet<string>(Variable.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value));
        }

        [Fact]
        public void CodeHasKeyedTexts()
        {
            Assert.True(CodeTexts().Count > 100, "expected well over 100 keyed texts in the code");
        }

        [Fact]
        public void Rule1_EveryCodeIdHasAGermanEntry()
        {
            var xml = new HashSet<string>(XmlStrings().Select(s => s.Id));
            string[] missing = CodeTexts().Where(c => !c.Interpolated).Select(c => c.Id).Distinct().Where(id => !xml.Contains(id)).OrderBy(i => i).ToArray();
            Assert.True(missing.Length == 0, "ids without German text: " + string.Join(", ", missing));
        }

        [Fact]
        public void Rule2_NoOrphanOrDuplicateGermanEntries()
        {
            var strings = XmlStrings();
            var code = new HashSet<string>(CodeTexts().Select(c => c.Id));
            string[] orphans = strings.Select(s => s.Id).Where(id => !code.Contains(id)).OrderBy(i => i).ToArray();
            Assert.True(orphans.Length == 0, "German ids not used in the code: " + string.Join(", ", orphans));

            string[] dupes = strings.GroupBy(s => s.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
            Assert.True(dupes.Length == 0, "duplicate German ids: " + string.Join(", ", dupes));
        }

        [Fact]
        public void Rule3_OneIdHasOneEnglishFallback()
        {
            string[] clashes = CodeTexts().Where(c => !c.Interpolated).GroupBy(c => c.Id)
                .Where(g => g.Select(c => c.English).Distinct().Count() > 1)
                .Select(g => g.Key).ToArray();
            Assert.True(clashes.Length == 0, "ids with different English fallbacks: " + string.Join(", ", clashes));
        }

        [Fact]
        public void Rule4_GermanTextKeepsTheVariablesOfTheEnglishText()
        {
            var german = XmlStrings().GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Text);
            var bad = new List<string>();
            foreach (CodeText c in CodeTexts().Where(c => !c.Interpolated).GroupBy(c => c.Id).Select(g => g.First()))
            {
                string de;
                if (!german.TryGetValue(c.Id, out de))
                    continue; // reported by rule 1
                if (!Vars(c.English).SetEquals(Vars(de)))
                    bad.Add(c.Id + " (en: " + string.Join(",", Vars(c.English)) + " / de: " + string.Join(",", Vars(de)) + ")");
            }
            Assert.True(bad.Count == 0, "variable sets differ: " + string.Join("; ", bad));
        }

        [Fact]
        public void Rule5_EveryIdStartsWithTheModPrefix()
        {
            string[] bad = CodeTexts().Where(c => !c.Interpolated).Select(c => c.Id).Distinct().Where(id => !id.StartsWith(IdPrefix, StringComparison.Ordinal)).ToArray();
            Assert.True(bad.Length == 0, "ids without the " + IdPrefix + " prefix: " + string.Join(", ", bad));
            string[] xmlBad = XmlStrings().Select(s => s.Id).Where(id => !id.StartsWith(IdPrefix, StringComparison.Ordinal)).ToArray();
            Assert.True(xmlBad.Length == 0, "German ids without the prefix: " + string.Join(", ", xmlBad));
        }

        [Fact]
        public void Rule6_NoInterpolatedLiteralCarriesAKey()
        {
            string[] bad = CodeTexts().Where(c => c.Interpolated).Select(c => Path.GetFileName(c.File) + ": " + c.English).ToArray();
            Assert.True(bad.Length == 0, "interpolated literals with {=: " + string.Join(" | ", bad));
        }

        [Fact]
        public void Rule7_NothingOnTheMcmPageIsLeftUnkeyed()
        {
            string file = Path.Combine(RepoRoot(), "AutoTrader", "src", "AutoTraderMcmSettings.cs");
            string code = Code(file);
            string keyed = "{=" + IdPrefix;
            var unkeyed = new List<string>();

            void Expect(string what, MatchCollection matches, Func<Match, string> text)
            {
                Assert.True(matches.Count > 0, what + ": nothing found, the pattern no longer matches the file");
                foreach (Match m in matches)
                {
                    string t = text(m);
                    if (!t.StartsWith(keyed, StringComparison.Ordinal))
                        unkeyed.Add(what + ": " + t);
                }
            }

            Expect("option name", Regex.Matches(code, "\\[SettingProperty(?:Bool|Integer|Dropdown)\\(\\s*\"([^\"]*)\""), m => m.Groups[1].Value);
            Expect("hint", Regex.Matches(code, "HintText\\s*=\\s*\"([^\"]*)\""), m => m.Groups[1].Value);
            Expect("group", Regex.Matches(code, "private const string \\w+Group\\s*=\\s*\"([^\"]*)\""), m => m.Groups[1].Value);
            Expect("preset", Regex.Matches(code, "new AutoTraderPreset\\(Id,\\s*\"[^\"]+\",\\s*\"([^\"]*)\""), m => m.Groups[1].Value);

            MatchCollection arrays = Regex.Matches(code, "static readonly string\\[\\] \\w+\\s*=\\s*\\{(.*?)\\};");
            Assert.True(arrays.Count > 0, "dropdown arrays: nothing found");
            foreach (Match arr in arrays)
            {
                foreach (Match item in Regex.Matches(arr.Groups[1].Value, "\"([^\"]*)\""))
                {
                    if (!item.Groups[1].Value.StartsWith(keyed, StringComparison.Ordinal))
                        unkeyed.Add("dropdown value: " + item.Groups[1].Value);
                }
            }

            Assert.True(unkeyed.Count == 0, "texts without a key: " + string.Join(" | ", unkeyed));
        }

        [Fact]
        public void Rule8_XmlIsWellFormedAndComplete()
        {
            string folder = Path.Combine(RepoRoot(), DeFolder.Replace('/', Path.DirectorySeparatorChar));
            XDocument data = XDocument.Load(Path.Combine(folder, "language_data.xml"));
            Assert.Equal("Deutsch", (string)data.Root.Attribute("id"));
            string[] listed = data.Root.Elements("LanguageFile").Select(e => (string)e.Attribute("xml_path")).ToArray();
            Assert.Contains("DE/" + DeStrings, listed);

            var strings = XmlStrings();
            Assert.NotEmpty(strings);
            foreach (var s in strings)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Id), "string without id");
                Assert.False(string.IsNullOrWhiteSpace(s.Text), "empty text for " + s.Id);
            }
        }

        private static readonly Regex TextObjectStart = new Regex("new TextObject\\(\\s*\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"", RegexOptions.Compiled);
        private static readonly Regex SetVar = new Regex("\\.SetTextVariable\\(\\s*\"([A-Za-z0-9_]+)\"", RegexOptions.Compiled);

        [Fact]
        public void Rule9_SetTextVariableNamesMatchThePlaceholders()
        {
            var bad = new List<string>();
            int checkedCount = 0;
            foreach (string file in SourceFiles())
            {
                string code = Code(file);
                foreach (Match m in TextObjectStart.Matches(code))
                {
                    Match keyed = KeyedText.Match(m.Groups[1].Value);
                    if (!keyed.Success)
                        continue;

                    string text = m.Groups[1].Value;
                    int end = m.Index + m.Length;
                    Match next = Concat.Match(code, end);
                    while (next.Success)
                    {
                        text += next.Groups[1].Value;
                        end = next.Index + next.Length;
                        next = Concat.Match(code, end);
                    }

                    // The statement: up to the next ';' or the next TextObject, whichever comes first.
                    int stop = code.IndexOf(';', end);
                    int other = code.IndexOf("new TextObject(", end, StringComparison.Ordinal);
                    if (stop < 0 || (other >= 0 && other < stop))
                        stop = other >= 0 ? other : code.Length;
                    string statement = code.Substring(end, stop - end);

                    var set = new HashSet<string>(SetVar.Matches(statement).Cast<Match>().Select(x => x.Groups[1].Value));
                    var expected = Vars(KeyedText.Match(text).Groups[2].Value);
                    checkedCount++;
                    if (!set.SetEquals(expected))
                        bad.Add(keyed.Groups[1].Value + " (literal: " + string.Join(",", expected) + " / set: " + string.Join(",", set) + ")");
                }
            }
            Assert.True(checkedCount > 10, "expected more than 10 keyed TextObject statements, found " + checkedCount);
            Assert.True(bad.Count == 0, "SetTextVariable names differ from the placeholders: " + string.Join("; ", bad));
        }

        [Fact]
        public void Rule10_NoStrayBracesInEnglishOrGermanTexts()
        {
            var bad = new List<string>();
            foreach (CodeText c in CodeTexts().Where(c => !c.Interpolated))
            {
                if (Variable.Replace(c.English, "").IndexOfAny(new[] { '{', '}' }) >= 0)
                    bad.Add("en " + c.Id);
            }
            foreach (var s in XmlStrings())
            {
                if (Variable.Replace(s.Text, "").IndexOfAny(new[] { '{', '}' }) >= 0)
                    bad.Add("de " + s.Id);
            }
            Assert.True(bad.Count == 0, "stray braces in: " + string.Join(", ", bad.Distinct()));
        }
    }
}
