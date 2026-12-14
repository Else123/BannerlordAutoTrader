using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AutoTrader.Report;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// Guards the UI rubric (docs/design/PRINZIPIEN.md, principles 1, 5, 6 and 9) on the Gauntlet prefabs in
    /// AutoTrader/GUI/Prefabs: no own colours, no restyling of vanilla brushes, no replace patches, a hint on
    /// every list row. Engine-free: it only reads the XML files.
    /// </summary>
    public class PrefabPrinciplesTests
    {
        // A colour literal as an attribute value: "#RRGGBB" or "#RRGGBBAA".
        private static readonly Regex Hex = new Regex("^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$", RegexOptions.Compiled);

        // Colours other than the ReportColors status values that a prefab may contain.
        // "#000000DD": the dim layer behind the popup, copied from the vanilla popup
        // SandBox/GUI/Prefabs/Map/OverlayPopup.xml line 15 (BlankWhiteSquare_9, Color #000000DD).
        private static readonly string[] AllowedVanillaColors = { "#000000DD" };

        private static readonly string[] StatusColors = { ReportColors.Positive, ReportColors.Negative, ReportColors.Neutral };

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

        private static List<string> PrefabFiles()
        {
            string dir = Path.Combine(RepoRoot(), "AutoTrader", "GUI", "Prefabs");
            List<string> files = Directory.Exists(dir)
                ? Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories).ToList()
                : new List<string>();
            Assert.True(files.Count > 0, "No prefab found in " + dir);
            return files;
        }

        private static string Name(string file)
        {
            return Path.GetFileName(file);
        }

        [Fact]
        public void Prefabs_AreWellFormedXml()
        {
            foreach (string file in PrefabFiles())
            {
                XDocument doc = XDocument.Load(file);
                Assert.Equal("Prefab", doc.Root.Name.LocalName);
            }
        }

        [Fact]
        public void Prefabs_UseOnlyStatusColoursOrTheAllowedVanillaDim()
        {
            var offenders = new List<string>();
            foreach (string file in PrefabFiles())
            {
                foreach (XAttribute attribute in XDocument.Load(file).Descendants().Attributes())
                {
                    string value = attribute.Value.Trim();
                    if (!Hex.IsMatch(value))
                    {
                        continue;
                    }
                    bool status = StatusColors.Any(c => string.Equals(c, value.Substring(0, 7), StringComparison.OrdinalIgnoreCase));
                    bool allowed = AllowedVanillaColors.Any(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase));
                    if (!status && !allowed)
                    {
                        offenders.Add(Name(file) + ": " + attribute.Name.LocalName + "=\"" + value + "\"");
                    }
                }
            }
            Assert.True(offenders.Count == 0, "Colours outside ReportColors and the allowlist: " + string.Join("; ", offenders));
        }

        [Fact]
        public void Prefabs_DoNotRestyleVanillaBrushes()
        {
            var offenders = new List<string>();
            foreach (string file in PrefabFiles())
            {
                foreach (XAttribute attribute in XDocument.Load(file).Descendants().Attributes())
                {
                    if (attribute.Name.LocalName == "Brush.GlobalColor" || attribute.Name.LocalName == "Brush.FontSize")
                    {
                        offenders.Add(Name(file) + ": " + attribute.Name.LocalName);
                    }
                }
            }
            Assert.True(offenders.Count == 0, "Brush overrides the rubric forbids: " + string.Join("; ", offenders));
        }

        [Fact]
        public void Prefabs_DoNotReplaceVanillaPrefabs()
        {
            foreach (string file in PrefabFiles())
            {
                Assert.DoesNotContain("PrefabExtensionReplacePatch", File.ReadAllText(file));
            }
        }

        [Fact]
        public void EveryRowTemplate_HasAHintWidget()
        {
            int templates = 0;
            foreach (string file in PrefabFiles())
            {
                foreach (XElement template in XDocument.Load(file).Descendants("ItemTemplate"))
                {
                    templates++;
                    Assert.True(template.Descendants("HintWidget").Any(), Name(file) + ": a row template has no HintWidget");
                }
            }
            Assert.True(templates > 0, "No ItemTemplate found: the trade report prefab must have a row template");
        }
    }
}
