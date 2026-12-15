using AutoTrader.Trading;
using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace AutoTrader
{
    /// <summary>
    /// Quest goods: reads what active quests still need so the sell side leaves it alone.
    /// The engine-free matching lives in <see cref="QuestDemands"/>; this part only reads the game.
    /// </summary>
    partial class AutoTraderLogicConnector
    {
        private const string QuestItemNote = "quest item";
        private const string QuestFallbackTitle = "quest";
        private const BindingFlags QuestFieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private QuestDemands _questDemands = QuestDemands.None;

        // Names of the goods held back in this run, in the order they were first seen.
        private readonly List<string> _questKept = new List<string>();

        private void RefreshQuestDemands()
        {
            _questKept.Clear();
            _questDemands = QuestDemands.None;
            try
            {
                if (!AutoTraderConfig.ProtectQuestGoodsValue)
                {
                    AutoTraderHelpers.PrintDebugMessage(" - [quest] protection is off");
                    return;
                }

                var quests = Campaign.Current?.QuestManager?.Quests;
                if (quests != null)
                {
                    _questDemands = QuestDemands.Collect<QuestBase>(
                        quests,
                        quest => quest.IsOngoing ? ReadQuestDemands(quest) : null,
                        (quest, ex) => AutoTraderHelpers.LogErrorText(
                            "ERROR: AutoTraderLogicConnector.Quests.RefreshQuestDemands: could not read " + (quest?.GetType().Name ?? "a quest") + ": " + ex.Message));
                }

                AutoTraderHelpers.PrintDebugMessage(" - [quest] protecting: " + _questDemands.Describe());
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.LogError("AutoTraderLogicConnector.Quests.RefreshQuestDemands", ex);
                _questDemands = QuestDemands.None;
                AutoTraderHelpers.PrintMessage(
                    new TextObject("{=AutoTrader_Msg_QuestReadFailed}Quest goods are not protected this run, the quests could not be read:").ToString()
                    + " " + ex.Message);
            }
        }

        // Quests hold the wanted goods in private fields; reading every ItemObject / WeaponClass field
        // up the type chain also covers quests this mod has never heard of.
        private static IEnumerable<QuestDemand> ReadQuestDemands(QuestBase quest)
        {
            string title = quest.Title?.ToString();
            if (string.IsNullOrEmpty(title))
            {
                title = quest.GetType().Name;
            }

            foreach (QuestDemand implicitDemand in QuestDemands.Implicit(quest.GetType().Name, title))
            {
                yield return implicitDemand;
            }

            for (Type type = quest.GetType(); type != null && type != typeof(QuestBase); type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(QuestFieldFlags))
                {
                    if (QuestDemands.IsNotADemand(type.Name, field.Name))
                    {
                        AutoTraderHelpers.PrintDebugMessage(
                            " - [quest] ignoring " + type.Name + "." + field.Name + " (not a demand)");
                        continue;
                    }

                    if (field.FieldType == typeof(ItemObject))
                    {
                        var item = field.GetValue(quest) as ItemObject;
                        if (item != null)
                        {
                            yield return new QuestDemand(QuestDemandKind.Item, item.StringId, title);
                        }
                    }
                    else if (field.FieldType == typeof(WeaponClass))
                    {
                        var weaponClass = (WeaponClass)field.GetValue(quest);
                        if (weaponClass != WeaponClass.Undefined)
                        {
                            yield return new QuestDemand(QuestDemandKind.WeaponClass, weaponClass.ToString(), title);
                        }
                    }
                }
            }
        }

        // Title of the quest that needs the current item (or a fixed note for a quest item), else null.
        private string GetQuestNeed(ItemRosterElement element)
        {
            if (!AutoTraderConfig.ProtectQuestGoodsValue)
            {
                return null;
            }

            if (element.EquipmentElement.IsQuestItem)
            {
                return QuestItemNote;
            }

            ItemObject item = element.EquipmentElement.Item;
            if (item == null)
            {
                return null;
            }

            WeaponClass? weaponClass = item.WeaponComponent?.PrimaryWeapon.WeaponClass;
            string title;
            return _questDemands.TryMatch(item.StringId, AutoTraderHelpers.IsLivestock(item),
                weaponClass?.ToString(), out title) ? (title ?? QuestFallbackTitle) : null;
        }

        public string GetQuestKeptNote()
        {
            if (_questKept.Count == 0)
            {
                return null;
            }

            string what = string.Join(", ", _questKept.GetRange(0, Math.Min(4, _questKept.Count)).ToArray());
            if (_questKept.Count > 4)
            {
                what += " " + AutoTraderHelpers.AndMore(_questKept.Count - 4);
            }
            return new TextObject("{=AutoTrader_Msg_QuestKept}Kept for quests: {WHAT}")
                .SetTextVariable("WHAT", AutoTraderHelpers.TextSafe(what)).ToString();
        }
    }
}
