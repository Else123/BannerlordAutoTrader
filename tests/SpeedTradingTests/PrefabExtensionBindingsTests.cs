using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// The "Trade report" button injected into the vanilla inventory movie binds to members of
    /// TradeReportButtonMixin (and to vanilla SPInventoryVM properties). A misspelt binding fails silently in the
    /// game, so every "@Name" and Command target of the extension XML must be declared by the mixin source or be
    /// on the short list of vanilla names. Engine-free: it reads text only.
    /// </summary>
    public class PrefabExtensionBindingsTests
    {
        private const string ExtensionName = "AutoTraderSpeedTradeReportButton";

        // SPInventoryVM properties the extension reads (ilspycmd, TaleWorlds.CampaignSystem.ViewModelCollection 1.5.7).
        private static readonly string[] VanillaBindings = { "IsTrading" };

        private static readonly Regex PropertyDecl = new Regex(
            @"\[DataSourceProperty\]\s*public\s+[\w<>\[\],.?]+\s+(\w+)", RegexOptions.Compiled);
        private static readonly Regex MethodDecl = new Regex(
            @"\[DataSourceMethod\]\s*public\s+void\s+(\w+)\s*\(", RegexOptions.Compiled);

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

        private static string Read(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));
        }

        private static XDocument Extension()
        {
            return XDocument.Parse(Read("AutoTrader", "GUI", "PrefabExtensions", ExtensionName + ".xml"));
        }

        [Fact]
        public void Extension_IsOneRootWidget_NotAPrefabFile()
        {
            XDocument doc = Extension();
            Assert.NotEqual("Prefab", doc.Root.Name.LocalName);
            Assert.Equal("AutoTraderSpeedReportButton", (string)doc.Root.Attribute("Id"));
        }

        [Fact]
        public void Extension_Bindings_ExistInMixinOrAreVanilla()
        {
            string mixin = Read("AutoTrader", "src", "UI", "TradeReportButtonMixin.cs");
            var properties = PropertyDecl.Matches(mixin).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(properties);

            var missing = Extension().Descendants().Attributes()
                .Where(a => a.Value.StartsWith("@"))
                .Select(a => a.Value.Substring(1))
                .Where(name => !properties.Contains(name) && !VanillaBindings.Contains(name))
                .ToList();
            Assert.True(missing.Count == 0, "bindings without a member: " + string.Join(", ", missing));
        }

        [Fact]
        public void Extension_Commands_ExistInMixin()
        {
            string mixin = Read("AutoTrader", "src", "UI", "TradeReportButtonMixin.cs");
            var methods = MethodDecl.Matches(mixin).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(methods);

            var commands = Extension().Descendants().Attributes()
                .Where(a => a.Name.LocalName.StartsWith("Command."))
                .Select(a => a.Value)
                .ToList();
            Assert.NotEmpty(commands);
            var missing = commands.Where(c => !methods.Contains(c)).ToList();
            Assert.True(missing.Count == 0, "commands without a method: " + string.Join(", ", missing));
        }

        [Fact]
        public void Patch_NamesTheExtensionFile_AndTheVanillaInventoryMovie()
        {
            string patch = Read("AutoTrader", "src", "UI", "TradeReportButtonPatch.cs");
            Assert.Contains("\"" + ExtensionName + "\"", patch);
            Assert.Contains("[PrefabExtension(\"Inventory\"", patch);
            Assert.DoesNotContain("InsertType.Replace", patch);
        }
    }
}
