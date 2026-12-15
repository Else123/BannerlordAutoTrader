using System;
using AutoTrader.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace AutoTrader
{
    public static class AutoTraderHelpers
    {
        private static PlatformFilePath debugLogFilePath = new PlatformFilePath(EngineFilePaths.ConfigsPath, "AutoTrader.log");

        // The log restarts with every game launch. Keep the previous run around so a session can
        // still be analysed after a restart.
        private static PlatformFilePath previousLogFilePath = new PlatformFilePath(EngineFilePaths.ConfigsPath, "AutoTrader.previous.log");

        // The log is capped: past this size the file is moved to AutoTrader.previous.log (one generation) and a new one starts.
        private const long MaxLogBytes = 20L * 1024 * 1024;
        private static readonly LogSizeCap logSize = new LogSizeCap(MaxLogBytes);
        // The session header (version, settings) is written again at the top of a rotated file.
        private static readonly List<string> sessionLines = new List<string>();
        private static bool rotating;
        private static bool rotationFailed;
        private static readonly object logLock = new object();

        public static void Initialize()
        {
            if (FileHelper.FileExists(AutoTraderHelpers.debugLogFilePath))
            {
                string previous = FileHelper.GetFileContentString(AutoTraderHelpers.debugLogFilePath);
                if (!string.IsNullOrEmpty(previous))
                {
                    FileHelper.SaveFileString(previousLogFilePath, previous);
                }
                FileHelper.DeleteFile(AutoTraderHelpers.debugLogFilePath);
            }
            StartLogFile("AutoTrader log - ");
            Write("Proof log (MCM: Diagnostics -> Proof log, on by default): one tagged line per decision, no personal data. Debug logging is the verbose trace (off by default).");
            Write("The previous session is kept as AutoTrader.previous.log; the log is capped at " + (MaxLogBytes / (1024 * 1024)) + " MB.");
        }

        private static void StartLogFile(string title)
        {
            FileHelper.SaveFileString(debugLogFilePath, title + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            FileHelper.AppendLineToFileString(debugLogFilePath, "------------------------------------------------------------------------------");
            logSize.Reset(200);
        }

        // The one place that writes the log file: scrubs the OS user name and rotates at the size cap. The lock guards the
        // rotation state (size counter, session lines, flags) against writes from more than one thread.
        private static void Write(string line)
        {
            lock (logLock)
            {
                string text = ProofLines.Scrub(line, Environment.UserName);
                FileHelper.AppendLineToFileString(debugLogFilePath, text);
                if (logSize.Add(text) && !rotating && !rotationFailed)
                {
                    Rotate();
                }
            }
        }

        // Moves the full log to AutoTrader.previous.log and starts a new file. The current log is deleted only after the
        // previous-log save succeeded, so a locked or full disk never loses data. After one failure rotation stays off
        // for the session (one [error] line) instead of retrying on every line. If the delete of the current log fails, the
        // previous log already holds a full copy and the current log is left as it is: it keeps growing without rotation,
        // nothing is lost and nothing is written twice.
        private static void Rotate()
        {
            rotating = true;
            try
            {
                string current = FileHelper.GetFileContentString(debugLogFilePath);
                if (string.IsNullOrEmpty(current))
                {
                    throw new InvalidOperationException("the log could not be read for rotation");
                }
                SaveResult saved = FileHelper.SaveFileString(previousLogFilePath, current);
                if (saved != SaveResult.Success)
                {
                    throw new InvalidOperationException("the previous log could not be saved: " + saved);
                }
                FileHelper.DeleteFile(debugLogFilePath);
                StartLogFile("AutoTrader log (continued, the log hit its size cap; earlier part in AutoTrader.previous.log) - ");
                if (AutoTraderConfig.ProofLog)
                {
                    foreach (string line in sessionLines)
                    {
                        Write(line);
                    }
                }
            }
            catch (Exception e)
            {
                rotationFailed = true;
                logSize.Reset(0);
                LogError("AutoTraderHelpers.Rotate (log rotation is off for this session)", e);
            }
            finally
            {
                rotating = false;
            }
        }

        /// <summary>The session header once per campaign load: mod version, game version, all MCM values.</summary>
        public static void LogSessionHeader(string gameVersion)
        {
            // Built before the lock: reading the MCM values and the version must not run under the log lock.
            List<string> lines = new List<string>();
            lines.Add(ProofLines.Session(ModVersionText(), gameVersion, AutoTraderConfig.ProofLog, AutoTraderConfig.DebugMode));
            lines.AddRange(ProofLines.Settings(AutoTraderMcmSettings.DumpValues()));
            lock (logLock)
            {
                sessionLines.Clear();
                sessionLines.AddRange(lines);
                foreach (string line in sessionLines)
                {
                    if (AutoTraderConfig.ProofLog)
                    {
                        Write(line);
                    }
                }
            }
        }

        // "1.5.7+abc1234" (or "+unknown" without git, "-dirty" for uncommitted changes): stamped at build time, see AutoTrader.csproj.
        public static string ModVersionText()
        {
            try
            {
                var attribute = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    typeof(AutoTraderHelpers).Assembly, typeof(AssemblyInformationalVersionAttribute));
                return attribute != null ? attribute.InformationalVersion : "unstamped";
            }
            catch (Exception)
            {
                return "unstamped";
            }
        }

        /// <param name="coveredByProofLog">The proof lines already say what this chat line says ([run] end, [buy]/[sell] with their
        /// reasons). Such a line is written to the log only when the Proof log is off or Debug logging (the full trace) is on.</param>
        public static void PrintMessage(string message, bool coveredByProofLog = false)
        {
            InformationManager.DisplayMessage(new InformationMessage(message, Color.FromUint(16753958U)));
            if (!coveredByProofLog || !AutoTraderConfig.ProofLog || AutoTraderConfig.DebugMode)
            {
                Write(message);
            }
        }

        /// <summary>A proof line "[tag] text", written when the Proof log setting is on (independent of Debug logging).</summary>
        public static void Proof(string tag, string text)
        {
            ProofLine(ProofLines.Tagged(tag, text));
        }

        public static void ProofLine(string line)
        {
            if (AutoTraderConfig.ProofLog && line != null)
            {
                Write(line);
            }
        }

        /// <summary>"[error] where: type: message", always written, whatever the settings.</summary>
        public static void LogError(string where, Exception e)
        {
            try
            {
                Write(ProofLines.Error(where, e.GetType().Name, e.Message));
            }
            catch (Exception)
            {
                // The log itself failing must not break the caller.
            }
        }

        /// <summary>A failure reported as text by a component that has no exception at hand (the report guard, the history parser).</summary>
        public static void LogErrorText(string text)
        {
            try
            {
                string body = text != null && text.StartsWith("ERROR: ") ? text.Substring(7) : text;
                Write(ProofLines.Tagged("error", ProofLines.Flatten(body)));
            }
            catch (Exception)
            {
                // See LogError.
            }
        }

        // A TextObject parses the text of a variable again as a template, so braces in a name from the
        // game or another mod (item, town, party) would garble the message. Free text such as an
        // exception message is never passed as a variable; it is appended outside the TextObject.
        public static string TextSafe(string name)
        {
            return name == null ? null : name.Replace('{', '(').Replace('}', ')');
        }

        // The "and N more" tail shared by every list that is cut off after a few entries.
        public static string AndMore(int count)
        {
            return new TextObject("{=AutoTrader_Msg_AndMore}and {COUNT} more")
                .SetTextVariable("COUNT", count.ToString()).ToString();
        }

        public static void PrintDebugMessage(string message)
        {
            if (AutoTraderConfig.DebugMode)
            {
                Write(message);
            }
        }

        public static bool IsArmor(ItemObject itemObject)
        {
            if (itemObject.ItemType == ItemObject.ItemTypeEnum.HeadArmor
                || itemObject.ItemType == ItemObject.ItemTypeEnum.BodyArmor
                || itemObject.ItemType == ItemObject.ItemTypeEnum.LegArmor
                || itemObject.ItemType == ItemObject.ItemTypeEnum.HandArmor
                || itemObject.ItemType == ItemObject.ItemTypeEnum.ChestArmor
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Cape
                || itemObject.ItemType == ItemObject.ItemTypeEnum.HorseHarness)
                return true;
            return false;
        }

        public static bool IsWeapon(ItemObject itemObject)
        {
            if (itemObject.ItemType == ItemObject.ItemTypeEnum.OneHandedWeapon
                || itemObject.ItemType == ItemObject.ItemTypeEnum.TwoHandedWeapon
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Polearm
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Arrows
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Bolts
                || itemObject.ItemType == ItemObject.ItemTypeEnum.SlingStones
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Shield
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Bow
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Crossbow
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Sling
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Thrown
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Pistol
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Musket
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Bullets)
                return true;
            return false;
        }

        public static bool IsHorse(ItemObject itemObject)
        {
            if (itemObject.ItemType == ItemObject.ItemTypeEnum.Horse)
                return true;
            return false;
        }

        public static bool IsTradeGood(ItemObject itemObject)
        {
            if (itemObject.ItemType == ItemObject.ItemTypeEnum.Goods
                || itemObject.ItemType == ItemObject.ItemTypeEnum.Animal)
                return true;
            return false;
        }

        public static bool IsConsumable(ItemObject itemObject)
        {
            if (itemObject.IsFood)
                return true;
            return false;
        }

        public static bool IsSmithingMaterial(ItemObject itemObject)
        {
            if (itemObject == DefaultItems.Charcoal
                || itemObject == DefaultItems.HardWood
                || itemObject == DefaultItems.IronOre
                || itemObject == DefaultItems.IronIngot1
                || itemObject == DefaultItems.IronIngot2
                || itemObject == DefaultItems.IronIngot3
                || itemObject == DefaultItems.IronIngot4
                || itemObject == DefaultItems.IronIngot5
                || itemObject == DefaultItems.IronIngot6)
                return true;
            return false;
        }

        public static bool IsLivestock(ItemObject itemObject)
        {
            if (itemObject.IsAnimal)
                return true;
            return false;
        }
    }
}
