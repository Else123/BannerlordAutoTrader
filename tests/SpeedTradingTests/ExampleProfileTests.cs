using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// The README section "Custom profiles" shows the same text as docs/examples/example-profile.json (the
    /// in-game scenario autotrader.custom-preset writes that file), so the two cannot drift apart.
    /// </summary>
    public class ExampleProfileTests
    {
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

        // Trimmed non-empty lines, so indentation and line endings do not matter.
        private static string Normalize(string text)
        {
            return string.Join("\n", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        }

        [Fact]
        public void ReadmeCodeBlockEqualsExampleFile()
        {
            string root = RepoRoot();
            string readme = File.ReadAllText(Path.Combine(root, "README.md"));
            string section = readme.Substring(readme.IndexOf("## Custom profiles", StringComparison.Ordinal));
            Match block = Regex.Match(section, "```json\\r?\\n(.*?)```", RegexOptions.Singleline);
            Assert.True(block.Success, "README section 'Custom profiles' has no json code block");

            string example = File.ReadAllText(Path.Combine(root, "docs", "examples", "example-profile.json"));
            Assert.Equal(Normalize(example), Normalize(block.Groups[1].Value));
        }
    }
}
