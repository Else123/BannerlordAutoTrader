using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AutoTrader;
using MCM.Abstractions;
using MCM.Abstractions.Base;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TestRig.Harness.Logic;
using Path = System.IO.Path;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.custom-preset: the README section "Custom profiles" works. The scenario writes the
    /// example file docs/examples/example-profile.json (embedded in this DLL as "example-profile.json", the
    /// same text the README shows) to <c>Configs\ModSettings\Presets\&lt;settings id&gt;\</c>, then asks MCM
    /// through its public API (<see cref="BaseSettingsProvider.GetPresets"/>, <c>BaseSettings.GetBuiltInPresets</c>)
    /// whether the preset is listed next to the built-in ones, loads it (<see cref="ISettingsPreset.LoadPreset"/>)
    /// and applies it (<see cref="BaseSettingsProvider.OverrideSettings"/>, the call the preset dropdown
    /// ends in as well). The expected values are read from the embedded file, so the file is the one place.
    /// The file, the folders it created and every changed MCM value are removed or restored at the end;
    /// nothing is saved. Not covered: the dropdown widget itself (human look).
    /// </summary>
    public sealed class CustomPresetScenario : IScenario
    {
        private const string ResourceName = "example-profile.json";
        private const string FileName = "example-profile.json";
        private const int OmittedProbeValue = 450;

        public string Id => "autotrader.custom-preset";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            BaseSettingsProvider provider = BaseSettingsProvider.Instance;
            ctx.Check("setup.mcm", settings != null && provider != null, "AutoTraderMcmSettings.Instance and BaseSettingsProvider.Instance exist",
                (settings != null ? "settings ok" : "settings null") + ", " + (provider != null ? "provider ok" : "provider null"));
            if (settings == null || provider == null)
            {
                yield break;
            }

            string body = ReadEmbeddedBody();
            string presetId = Regex.Match(body ?? string.Empty, "\"Id\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            Dictionary<string, int> expected = ParseSettingsBlock(body);
            ctx.Check("setup.example-body", !string.IsNullOrEmpty(presetId) && expected.Count >= 2,
                "embedded example has an Id and at least 2 integer values in Settings",
                "id '" + presetId + "', " + expected.Count + " values: " + string.Join(", ", expected.Select(kv => kv.Key + "=" + kv.Value)));
            if (string.IsNullOrEmpty(presetId) || expected.Count < 2 || expected.ContainsKey("SearchRadius"))
            {
                yield break;
            }

            string settingsFile = SettingsFilePath(settings);
            string settingsFileState = FileState(settingsFile);
            string presetsDir = Path.Combine(ModSettingsDir(), "Presets");
            string folder = Path.Combine(presetsDir, settings.Id);
            string presetFile = Path.Combine(folder, FileName);
            bool presetsDirExisted = Directory.Exists(presetsDir);
            bool folderExisted = Directory.Exists(folder);
            ctx.Log("preset file " + presetFile + "; folder existed: " + folderExisted + ", Presets existed: " + presetsDirExisted);

            SettingSnapshot baseline = Snapshot(provider, settings);
            ctx.Check("setup.snapshot", baseline != null, "MCM snapshot of the current settings", baseline != null ? baseline.Path : "none");
            bool fileFree = !File.Exists(presetFile);
            ctx.Check("setup.file-free", fileFree, "no file " + FileName + " in the preset folder yet (never overwrite a user's file)",
                fileFree ? "free" : "exists");
            if (baseline == null || !fileFree)
            {
                yield break;
            }

            bool fileWritten = false;
            bool settingsTouched = false;
            try
            {
                // Control before the write: the preset is not listed, so a later hit is caused by the file.
                ctx.Check("control.not-listed-before", !ExternalPresets(provider, settings).Any(p => p.Id == presetId),
                    "preset '" + presetId + "' not listed before the file exists", string.Join(", ", ExternalPresets(provider, settings).Select(p => p.Id)));

                // The four presets of the mod (and MCM's own "default") come from the settings class.
                List<string> builtIn = settings.GetBuiltInPresets().Select(p => p.Id).ToList();
                bool four = new[] { "merchant", "warlord", "blacksmith", "minimalist" }.All(builtIn.Contains) && builtIn.Contains("default");
                ctx.Check("builtin.listed", four, "built-in presets: default, merchant, warlord, blacksmith, minimalist", string.Join(", ", builtIn));

                // Make the starting values differ from the file, and set one value the file omits.
                int differing = 0;
                foreach (KeyValuePair<string, int> kv in expected)
                {
                    int current;
                    if (TryRead(settings, kv.Key, out current) && current != kv.Value)
                    {
                        differing++;
                    }
                }

                ctx.Check("setup.values-differ", differing == expected.Count, "every value in the example differs from the current setting (the apply check proves something)",
                    differing + " of " + expected.Count + " differ");
                int defaultSearchRadius = ((AutoTraderMcmSettings)settings.GetBuiltInPresets().First(p => p.Id == "default").LoadPreset()).SearchRadius;
                settingsTouched = true;
                settings.SearchRadius = OmittedProbeValue;

                Directory.CreateDirectory(folder);
                File.WriteAllText(presetFile, body, new UTF8Encoding(false));
                fileWritten = true;

                List<ISettingsPreset> listed = ExternalPresets(provider, settings).ToList();
                ISettingsPreset ours = listed.FirstOrDefault(p => p.Id == presetId);
                ctx.Check("list.preset-listed", ours != null && ours.SettingsId == settings.Id,
                    "BaseSettingsProvider.GetPresets('" + settings.Id + "') lists '" + presetId + "' (read from disk on this call, no restart)",
                    string.Join(", ", listed.Select(p => p.Id + "/" + p.Name)));
                ctx.Check("list.name", ours != null && ours.Name == Regex.Match(body, "\"Name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value,
                    "listed name equals the Name in the file", ours != null ? ours.Name : "(not listed)");
                List<string> dropdownIds = builtIn.Concat(listed.Select(p => p.Id)).ToList();
                ctx.Check("list.next-to-builtin", ours != null && dropdownIds.Contains(presetId) && !builtIn.Contains(presetId)
                    && dropdownIds.Distinct().Count() == dropdownIds.Count,
                    "dropdown source (built-in + external) holds the new id once, next to all built-in ids",
                    string.Join(", ", dropdownIds));
                if (ours == null)
                {
                    yield break;
                }

                BaseSettings loaded = ours.LoadPreset();
                provider.OverrideSettings(loaded);
                AutoTraderMcmSettings.Apply();

                foreach (KeyValuePair<string, int> kv in expected)
                {
                    int now;
                    bool read = TryRead(settings, kv.Key, out now);
                    ctx.Check("apply." + kv.Key, read && now == kv.Value, kv.Key + " = " + kv.Value + " (from the file)", read ? now.ToString() : "unreadable");
                }

                ctx.Check("apply.omitted-falls-back-to-default", settings.SearchRadius == defaultSearchRadius,
                    "SearchRadius (not in the file) = default " + defaultSearchRadius + ", was " + OmittedProbeValue + " before",
                    settings.SearchRadius.ToString());
            }
            finally
            {
                if (settingsTouched)
                {
                    foreach (BaseSettings old in provider.LoadAvailableSnapshots(new[] { baseline }))
                    {
                        if (old.Id == settings.Id)
                        {
                            provider.OverrideSettings(old);
                        }
                    }

                    AutoTraderMcmSettings.Apply();
                }

                if (fileWritten)
                {
                    File.Delete(presetFile);
                }

                RemoveIfEmptyAndCreated(folder, folderExisted);
                RemoveIfEmptyAndCreated(presetsDir, presetsDirExisted);

                SettingSnapshot after = Snapshot(provider, settings);
                ctx.Check("restore.settings", after != null && after.JsonContent == baseline.JsonContent, "MCM values identical to the start",
                    after != null && after.JsonContent == baseline.JsonContent ? "identical" : "differ");
                ctx.Check("restore.preset-file-gone", !File.Exists(presetFile), "preset file removed", File.Exists(presetFile) ? "still there" : "gone");
                ctx.Check("restore.folders-gone", (folderExisted || !Directory.Exists(folder)) && (presetsDirExisted || !Directory.Exists(presetsDir)),
                    "folders this scenario created are removed", "folder " + Directory.Exists(folder) + ", Presets " + Directory.Exists(presetsDir));
                ctx.Check("restore.not-listed", !ExternalPresets(provider, settings).Any(p => p.Id == presetId),
                    "preset no longer listed", string.Join(", ", ExternalPresets(provider, settings).Select(p => p.Id)));
                ctx.Check("restore.settings-file-unchanged", FileState(settingsFile) == settingsFileState,
                    "the MCM settings file is untouched (nothing was saved)", FileState(settingsFile));
                ctx.Log("restored MCM values, removed " + (fileWritten ? "the preset file" : "nothing"));
            }
        }

        private static IEnumerable<ISettingsPreset> ExternalPresets(BaseSettingsProvider provider, BaseSettings settings)
        {
            return provider.GetPresets(settings.Id).ToList();
        }

        private static SettingSnapshot Snapshot(BaseSettingsProvider provider, BaseSettings settings)
        {
            return provider.SaveAvailableSnapshots().FirstOrDefault(s => s.Path.EndsWith("/" + settings.Id + ".json", StringComparison.Ordinal)
                || s.Path == settings.Id + ".json");
        }

        private static string ReadEmbeddedBody()
        {
            using (Stream stream = typeof(CustomPresetScenario).Assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    return null;
                }

                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        // "Settings": { "Key": 1, ... } -> Key -> 1 (integers only; dropdowns are stored as their index).
        private static Dictionary<string, int> ParseSettingsBlock(string body)
        {
            var result = new Dictionary<string, int>();
            Match block = Regex.Match(body ?? string.Empty, "\"Settings\"\\s*:\\s*\\{([^}]*)\\}");
            if (!block.Success)
            {
                return result;
            }

            foreach (Match m in Regex.Matches(block.Groups[1].Value, "\"(\\w+)\"\\s*:\\s*(-?\\d+)"))
            {
                result[m.Groups[1].Value] = int.Parse(m.Groups[2].Value);
            }

            return result;
        }

        // int property, or a Dropdown<T> property (its SelectedIndex).
        private static bool TryRead(object settings, string name, out int value)
        {
            value = 0;
            PropertyInfo property = settings.GetType().GetProperty(name);
            object raw = property != null ? property.GetValue(settings, null) : null;
            if (raw is int)
            {
                value = (int)raw;
                return true;
            }

            PropertyInfo index = raw != null ? raw.GetType().GetProperty("SelectedIndex") : null;
            if (index != null && index.GetValue(raw, null) is int)
            {
                value = (int)index.GetValue(raw, null);
                return true;
            }

            return false;
        }

        // Documents\Mount and Blade II Bannerlord\Configs\ModSettings, resolved like the mod log.
        private static string ModSettingsDir()
        {
            return FileHelper.GetFileFullPath(new PlatformFilePath(EngineFilePaths.ConfigsPath, "ModSettings"));
        }

        private static string SettingsFilePath(AutoTraderMcmSettings settings)
        {
            return Path.Combine(ModSettingsDir(), "Global", settings.FolderName, settings.SubFolder ?? string.Empty, settings.Id + ".json");
        }

        private static string FileState(string path)
        {
            if (!File.Exists(path))
            {
                return "(missing)";
            }

            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty) + " " + File.GetLastWriteTimeUtc(path).Ticks;
            }
        }

        private static void RemoveIfEmptyAndCreated(string directory, bool existedBefore)
        {
            if (!existedBefore && Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
            {
                Directory.Delete(directory);
            }
        }
    }
}
