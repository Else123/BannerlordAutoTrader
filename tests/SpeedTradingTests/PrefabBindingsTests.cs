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
    /// Every "@Name" / "{Name}" binding and every Command.* target in the trade report prefab must exist in
    /// the view-model sources (AutoTrader/src/UI/*.cs). A misspelt binding fails silently in the game (the
    /// widget just stays empty), so this is the only place it is caught. Engine-free: it reads text only.
    /// The check is by name over all UI view models together, not per nesting level.
    /// </summary>
    public class PrefabBindingsTests
    {
        private const string PrefabName = "AutoTraderSpeedTradeReport.xml";

        // Bindings that resolve against vanilla view models, not ours: the ImageIdentifierVM
        // (ItemImageIdentifierVM: Id, AdditionalArgs, TextureProviderName) and HintViewModel.
        private static readonly string[] VanillaBindings = { "Id", "AdditionalArgs", "TextureProviderName" };
        private static readonly string[] VanillaCommands = { "ExecuteBeginHint", "ExecuteEndHint" };

        private static readonly Regex PropertyDecl = new Regex(
            @"\[DataSourceProperty\]\s*public\s+[\w<>\[\],.?]+\s+(\w+)", RegexOptions.Compiled);
        private static readonly Regex MethodDecl = new Regex(
            @"public\s+void\s+(Execute\w+)\s*\(", RegexOptions.Compiled);

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "AutoTrader", "src", "AutoTrader.csproj")))
                    return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            Assert.Fail("Repo root not found above " + AppContext.BaseDirectory);
            return null;
        }

        private static string ReadPrefab()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "AutoTrader", "GUI", "Prefabs", PrefabName));
        }

        private static string ReadViewModelSources()
        {
            string dir = Path.Combine(RepoRoot(), "AutoTrader", "src", "UI");
            string[] files = Directory.GetFiles(dir, "*.cs");
            Assert.True(files.Length > 0, "No view model source in " + dir);
            return string.Join("\n", files.Select(File.ReadAllText));
        }

        /// <summary>The bindings and commands the prefab uses that the sources do not declare.</summary>
        internal static List<string> Missing(string prefabXml, string sources)
        {
            var properties = new HashSet<string>(PropertyDecl.Matches(sources).Cast<Match>().Select(m => m.Groups[1].Value));
            var methods = new HashSet<string>(MethodDecl.Matches(sources).Cast<Match>().Select(m => m.Groups[1].Value));
            var missing = new List<string>();

            foreach (XAttribute attribute in XDocument.Parse(prefabXml).Descendants().SelectMany(e => e.Attributes()))
            {
                string value = attribute.Value.Trim();
                string name = attribute.Name.LocalName;
                if (name.StartsWith("Command.", StringComparison.Ordinal))
                {
                    if (!methods.Contains(value) && !VanillaCommands.Contains(value))
                        missing.Add(name + "=" + value);
                }
                else if (value.Length > 1 && value[0] == '@')
                {
                    string binding = value.Substring(1);
                    if (!properties.Contains(binding) && !VanillaBindings.Contains(binding))
                        missing.Add(name + "=" + value);
                }
                else if (value.Length > 2 && value[0] == '{' && value[value.Length - 1] == '}' && value != "{..}")
                {
                    string binding = value.Substring(1, value.Length - 2);
                    if (!properties.Contains(binding))
                        missing.Add(name + "=" + value);
                }
            }
            return missing;
        }

        [Fact]
        public void EveryPrefabBindingExistsInAViewModel()
        {
            Assert.Empty(Missing(ReadPrefab(), ReadViewModelSources()));
        }

        [Fact]
        public void AMisspeltBindingOrCommandIsFound()
        {
            string prefab = ReadPrefab();
            string sources = ReadViewModelSources();
            Assert.Contains("@NetGoldText", prefab);
            Assert.Contains("ExecuteClose", prefab);

            Assert.Equal(new[] { "Text=@NetGoldTxt" }, Missing(prefab.Replace("@NetGoldText", "@NetGoldTxt"), sources).ToArray());
            Assert.Single(Missing(prefab.Replace("\"{Rows}\"", "\"{Rowz}\""), sources));
            Assert.All(Missing(prefab.Replace("ExecuteClose", "ExecuteCloze"), sources), m => Assert.EndsWith("=ExecuteCloze", m));
        }

        /// <summary>
        /// Colour bindings whose backing field starts as an empty string or null. Gauntlet binds every property
        /// when the movie loads, also on the empty state, and Color.ConvertStringToColor throws on "" (rig job
        /// 20261215-081511-7e69: ArgumentOutOfRangeException, the window never opened). A colour property backed
        /// by a field must therefore start with a valid "#RRGGBBAA" value.
        /// </summary>
        internal static List<string> EmptyStartingColors(string prefabXml, string sources)
        {
            var offenders = new List<string>();
            IEnumerable<string> colorBindings = XDocument.Parse(prefabXml).Descendants().SelectMany(e => e.Attributes())
                .Where(a => a.Name.LocalName.EndsWith("Color", StringComparison.Ordinal) && a.Value.Trim().StartsWith("@", StringComparison.Ordinal))
                .Select(a => a.Value.Trim().Substring(1))
                .Distinct();
            foreach (string binding in colorBindings)
            {
                string field = "_" + char.ToLowerInvariant(binding[0]) + binding.Substring(1);
                Match declaration = Regex.Match(sources, @"\bstring\s+" + Regex.Escape(field) + @"\s*(=\s*([^;]+))?;");
                if (!declaration.Success)
                    continue; // get-only property, assigned in the constructor
                string initializer = declaration.Groups[2].Success ? declaration.Groups[2].Value.Trim() : "null";
                if (initializer == "string.Empty" || initializer == "\"\"" || initializer == "null")
                    offenders.Add(binding + " starts as " + initializer);
            }
            return offenders;
        }

        [Fact]
        public void NoColorBindingStartsEmpty()
        {
            Assert.Empty(EmptyStartingColors(ReadPrefab(), ReadViewModelSources()));
        }

        [Fact]
        public void AnEmptyStartingColorIsFound()
        {
            string prefab = ReadPrefab();
            const string sources = "private string _netGoldColor = string.Empty; private string _profitColor; private string _speedColor = ColorOf(ReportStatus.Neutral);";
            Assert.Contains("@NetGoldColor", prefab);
            Assert.Equal(new[] { "NetGoldColor starts as string.Empty", "ProfitColor starts as null" },
                EmptyStartingColors(prefab, sources).ToArray());
        }
    }
}
