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
    /// autotrader.custom-preset: the README section "Custom profiles" works at the level of MCM's provider API.
    /// The scenario sets every value of the example to a different one, writes the example file
    /// docs/examples/example-profile.json (embedded in this DLL as "example-profile.json", the same text the
    /// README shows; written under the scenario's own file name) to <c>Configs\ModSettings\Presets\&lt;settings id&gt;\</c>,
    /// then asks MCM whether <see cref="BaseSettingsProvider.GetPresets"/> lists the preset (id and name from the file
    /// body), loads it (<see cref="ISettingsPreset.LoadPreset"/>) and applies it
    /// (<see cref="BaseSettingsProvider.OverrideSettings"/>); integer, dropdown and true/false values of the file must
    /// arrive in the live settings, and one omitted option must be at its default. The expected values are read from the
    /// embedded file. The file, the folders created and every changed MCM value are removed or restored at the end
    /// (file and folders in their own guarded step); nothing is saved. Not covered: the Mod Options dropdown widget
    /// and picking the preset in it (human look), duplicate ids, and every omitted option beyond the one probed.
    /// </summary>
    public sealed class CustomPresetScenario : IScenario
    {
        private const string ResourceName = "example-profile.json";
        // Not the README's file name: a user who followed the README has that file, and the scenario never touches it.
        // MCM takes the id and the name from the file body, not from the file name.
        private const string FileName = "autotrader-scenario-example-profile.json";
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
            Dictionary<string, bool> expectedBools = ParseBoolBlock(body);
            bool bodyOk = !string.IsNullOrEmpty(presetId) && expected.Count >= 2 && expectedBools.Count >= 1
                && !expected.ContainsKey("SearchRadius") && !expectedBools.ContainsKey("SearchRadius");
            ctx.Check("setup.example-body", bodyOk,
                "embedded example has an Id, at least 2 integer values and 1 true/false value in Settings, and omits SearchRadius (the omitted-option probe)",
                "id '" + presetId + "', " + expected.Count + " integers: " + string.Join(", ", expected.Select(kv => kv.Key + "=" + kv.Value))
                + "; " + expectedBools.Count + " bools: " + string.Join(", ", expectedBools.Select(kv => kv.Key + "=" + kv.Value))
                + "; SearchRadius " + (expected.ContainsKey("SearchRadius") || expectedBools.ContainsKey("SearchRadius") ? "present" : "omitted"));
            if (!bodyOk)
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

            bool fileOwned = false;
            bool settingsTouched = false;
            try
            {
                // Control before the write: the preset is not listed, so a later hit is caused by the file.
                // (GetPresets creates the Presets folders when they are missing; the finally block removes them.)
                List<string> listedBefore = ExternalPresets(provider, settings).Select(p => p.Id).ToList();
                bool idFree = !listedBefore.Contains(presetId);
                ctx.Check("control.not-listed-before", idFree, "preset '" + presetId + "' not listed before the file exists",
                    string.Join(", ", listedBefore));
                if (!idFree)
                {
                    yield break;
                }

                // The four presets of the mod (and MCM's own "default") come from the settings class.
                List<string> builtIn = settings.GetBuiltInPresets().Select(p => p.Id).ToList();
                bool four = new[] { "merchant", "warlord", "blacksmith", "minimalist" }.All(builtIn.Contains) && builtIn.Contains("default");
                ctx.Check("builtin.listed", four, "built-in presets: default, merchant, warlord, blacksmith, minimalist", string.Join(", ", builtIn));

                // Set every value of the file to a deliberately different one (whatever the PC holds), and set one
                // value the file omits. The real values come back from the snapshot in the finally block.
                int defaultSearchRadius = ((AutoTraderMcmSettings)settings.GetBuiltInPresets().First(p => p.Id == "default").LoadPreset()).SearchRadius;
                settingsTouched = true;
                foreach (KeyValuePair<string, int> kv in expected)
                {
                    SetDifferent(settings, kv.Key, kv.Value);
                }

                foreach (KeyValuePair<string, bool> kv in expectedBools)
                {
                    SetBool(settings, kv.Key, !kv.Value);
                }

                settings.SearchRadius = OmittedProbeValue;

                int differing = 0;
                foreach (KeyValuePair<string, int> kv in expected)
                {
                    int current;
                    if (TryRead(settings, kv.Key, out current) && current != kv.Value)
                    {
                        differing++;
                    }
                }

                foreach (KeyValuePair<string, bool> kv in expectedBools)
                {
                    bool current;
                    if (TryReadBool(settings, kv.Key, out current) && current != kv.Value)
                    {
                        differing++;
                    }
                }

                int total = expected.Count + expectedBools.Count;
                ctx.Check("setup.values-differ", differing == total,
                    "every value in the example was set to a different one before the write (the apply checks prove something)",
                    differing + " of " + total + " differ");

                Directory.CreateDirectory(folder);
                fileOwned = true;
                File.WriteAllText(presetFile, body, new UTF8Encoding(false));

                List<ISettingsPreset> listed = ExternalPresets(provider, settings).ToList();
                ISettingsPreset ours = listed.FirstOrDefault(p => p.Id == presetId);
                ctx.Check("list.preset-listed", ours != null && ours.SettingsId == settings.Id,
                    "BaseSettingsProvider.GetPresets('" + settings.Id + "') lists '" + presetId + "' (read from disk on this call, no restart)",
                    string.Join(", ", listed.Select(p => p.Id + "/" + p.Name)));
                ctx.Check("list.name", ours != null && ours.Name == Regex.Match(body, "\"Name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value,
                    "listed name equals the Name in the file", ours != null ? ours.Name : "(not listed)");
                // Only what the provider API shows: the id is listed once and is none of the built-in ids. The dropdown
                // widget of the Mod Options page is not exercised.
                ctx.Check("list.unique-id", listed.Count(p => p.Id == presetId) == 1 && !builtIn.Contains(presetId),
                    "the id is listed once and is not a built-in preset id",
                    listed.Count(p => p.Id == presetId) + " time(s); built-in: " + string.Join(", ", builtIn));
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

                foreach (KeyValuePair<string, bool> kv in expectedBools)
                {
                    bool now;
                    bool read = TryReadBool(settings, kv.Key, out now);
                    ctx.Check("apply." + kv.Key, read && now == kv.Value, kv.Key + " = " + kv.Value.ToString().ToLowerInvariant() + " (from the file)",
                        read ? now.ToString() : "unreadable");
                }

                ctx.Check("apply.omitted-falls-back-to-default", settings.SearchRadius == defaultSearchRadius,
                    "SearchRadius (not in the file) = default " + defaultSearchRadius + ", was " + OmittedProbeValue + " before",
                    settings.SearchRadius.ToString());
            }
            finally
            {
                // Step 1, always: the file this scenario wrote, independent of the MCM restore below.
                try
                {
                    if (fileOwned && File.Exists(presetFile))
                    {
                        File.Delete(presetFile);
                    }
                }
                catch (Exception ex)
                {
                    ctx.Log("could not delete the preset file: " + ex.Message);
                }

                // Step 2: the MCM values.
                try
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
                }
                catch (Exception ex)
                {
                    ctx.Log("could not restore the MCM values: " + ex.Message);
                }

                SettingSnapshot after = null;
                try
                {
                    after = Snapshot(provider, settings);
                }
                catch (Exception ex)
                {
                    ctx.Log("could not snapshot the MCM values: " + ex.Message);
                }

                ctx.Check("restore.settings", after != null && after.JsonContent == baseline.JsonContent, "MCM values identical to the start",
                    after != null && after.JsonContent == baseline.JsonContent ? "identical" : "differ");
                ctx.Check("restore.preset-file-gone", !File.Exists(presetFile), "preset file removed", File.Exists(presetFile) ? "still there" : "gone");

                // GetPresets creates the preset folders when they are missing, so it runs before the folders are removed.
                List<string> listedAfter = null;
                try
                {
                    listedAfter = ExternalPresets(provider, settings).Select(p => p.Id).ToList();
                }
                catch (Exception ex)
                {
                    ctx.Log("could not list the presets: " + ex.Message);
                }

                ctx.Check("restore.not-listed", listedAfter != null && !listedAfter.Contains(presetId),
                    "preset no longer listed", listedAfter != null ? string.Join(", ", listedAfter) : "listing failed");

                // Step 3: the folders this scenario (or its GetPresets calls) created, once nothing asks MCM any more.
                try
                {
                    RemoveIfEmptyAndCreated(folder, folderExisted);
                    RemoveIfEmptyAndCreated(presetsDir, presetsDirExisted);
                }
                catch (Exception ex)
                {
                    ctx.Log("could not remove the preset folders: " + ex.Message);
                }

                ctx.Check("restore.folders-gone", (folderExisted || !Directory.Exists(folder)) && (presetsDirExisted || !Directory.Exists(presetsDir)),
                    "folders this scenario created are removed", "folder " + Directory.Exists(folder) + ", Presets " + Directory.Exists(presetsDir));
                ctx.Check("restore.settings-file-unchanged", FileState(settingsFile) == settingsFileState,
                    "the MCM settings file is untouched (nothing was saved)", FileState(settingsFile));
                ctx.Log("restored MCM values, removed " + (fileOwned ? "the preset file" : "nothing"));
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

        // "Settings": { "Key": true, ... } -> Key -> true.
        private static Dictionary<string, bool> ParseBoolBlock(string body)
        {
            var result = new Dictionary<string, bool>();
            Match block = Regex.Match(body ?? string.Empty, "\"Settings\"\\s*:\\s*\\{([^}]*)\\}");
            if (!block.Success)
            {
                return result;
            }

            foreach (Match m in Regex.Matches(block.Groups[1].Value, "\"(\\w+)\"\\s*:\\s*(true|false)"))
            {
                result[m.Groups[1].Value] = m.Groups[2].Value == "true";
            }

            return result;
        }

        private static bool TryReadBool(object settings, string name, out bool value)
        {
            PropertyInfo property = settings.GetType().GetProperty(name);
            object raw = property != null ? property.GetValue(settings, null) : null;
            value = raw is bool && (bool)raw;
            return raw is bool;
        }

        private static void SetBool(object settings, string name, bool value)
        {
            PropertyInfo property = settings.GetType().GetProperty(name);
            if (property != null && property.PropertyType == typeof(bool) && property.CanWrite)
            {
                property.SetValue(settings, value, null);
            }
        }

        // Sets an int property (or the SelectedIndex of a Dropdown<T> property) to a value other than fileValue.
        private static void SetDifferent(object settings, string name, int fileValue)
        {
            PropertyInfo property = settings.GetType().GetProperty(name);
            object raw = property != null ? property.GetValue(settings, null) : null;
            if (raw is int && property.CanWrite)
            {
                property.SetValue(settings, fileValue + 1, null);
                return;
            }

            PropertyInfo index = raw != null ? raw.GetType().GetProperty("SelectedIndex") : null;
            if (index != null && index.CanWrite)
            {
                index.SetValue(raw, fileValue == 0 ? 1 : 0, null);
            }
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
