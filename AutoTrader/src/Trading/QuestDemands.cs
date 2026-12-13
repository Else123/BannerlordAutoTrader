using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrader.Trading
{
    /// <summary>What a quest asks for: one item id, any livestock, or a weapon class.</summary>
    public enum QuestDemandKind
    {
        Item,
        AnyLivestock,
        WeaponClass
    }

    /// <summary>One thing an active quest needs, and which quest needs it (for the log and the reason text).</summary>
    public readonly struct QuestDemand
    {
        public readonly QuestDemandKind Kind;

        /// <summary>Item id or weapon class name; unused (null) for <see cref="QuestDemandKind.AnyLivestock"/>.</summary>
        public readonly string Key;

        public readonly string QuestTitle;

        public QuestDemand(QuestDemandKind kind, string key, string questTitle)
        {
            Kind = kind;
            Key = key;
            QuestTitle = questTitle;
        }
    }

    /// <summary>An <c>ItemObject</c> field of a quest type, named by the quest's <c>Type.Name</c> and the field name.</summary>
    public readonly struct QuestFieldRef
    {
        public readonly string QuestType;
        public readonly string Field;

        public QuestFieldRef(string questType, string field)
        {
            QuestType = questType;
            Field = field;
        }
    }

    /// <summary>
    /// The goods active quests still need, so the trader does not sell them out from under the player.
    ///
    /// Engine-free on purpose: the connector reads the quests and hands plain demands in, so the
    /// matching rules can be unit-tested without a game install.
    /// </summary>
    public sealed class QuestDemands
    {
        public static readonly QuestDemands None = new QuestDemands(new QuestDemand[0]);

        /// <summary>
        /// Quest type names that <see cref="Implicit"/> knows; kept in step by a unit test and checked
        /// against the game DLL by the drift guard.
        /// </summary>
        public static readonly IReadOnlyList<string> ImplicitQuestTypes = new[]
        {
            "HeadmanNeedsGrainIssueQuest",
            "ArmyNeedsSuppliesIssueQuest"
        };

        /// <summary>
        /// <c>ItemObject</c> fields of vanilla quests that are not demands: a reward, goods the player
        /// is meant to sell on, or goods the quest wants sold. The generic field scan skips them.
        /// A renamed field no longer matches and is protected again (over-protect, never over-sell).
        /// </summary>
        public static readonly IReadOnlyList<QuestFieldRef> NotADemand = new[]
        {
            new QuestFieldRef("VillageNeedsToolsIssueQuest", "_exchangeItem"),
            new QuestFieldRef("GangLeaderNeedsToOffloadStolenGoodsIssueQuest", "_stolenTradeGood"),
            new QuestFieldRef("LandLordTheArtOfTheTradeIssueQuest", "_selectedItemObject")
        };

        /// <returns>True when this quest field is listed in <see cref="NotADemand"/>; false for null or empty arguments.</returns>
        public static bool IsNotADemand(string questTypeName, string fieldName)
        {
            if (string.IsNullOrEmpty(questTypeName) || string.IsNullOrEmpty(fieldName))
                return false;

            foreach (QuestFieldRef r in NotADemand)
            {
                if (string.Equals(r.QuestType, questTypeName, StringComparison.Ordinal)
                    && string.Equals(r.Field, fieldName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private readonly QuestDemand[] _demands;

        public QuestDemands(IEnumerable<QuestDemand> demands)
        {
            _demands = demands == null ? new QuestDemand[0] : demands.ToArray();
        }

        /// <summary>
        /// Builds the demands from many quests. One quest that throws while being read (a modded or
        /// future quest type with an unexpected shape) is reported and skipped, so it cannot hide
        /// the demands of the other quests.
        /// </summary>
        /// <param name="read">Reads one quest's demands; may enumerate lazily.</param>
        /// <param name="onError">Called for each quest that failed; may be null.</param>
        public static QuestDemands Collect<TQuest>(IEnumerable<TQuest> quests,
            Func<TQuest, IEnumerable<QuestDemand>> read, Action<TQuest, Exception> onError)
        {
            var all = new List<QuestDemand>();
            if (quests == null)
                return None;

            foreach (TQuest quest in quests)
            {
                try
                {
                    // Materialised inside the try: a lazy sequence throws on enumeration, not on the call.
                    IEnumerable<QuestDemand> demands = read(quest);
                    if (demands != null)
                        all.AddRange(demands.ToList());
                }
                catch (Exception ex)
                {
                    if (onError != null)
                        onError(quest, ex);
                }
            }

            return all.Count == 0 ? None : new QuestDemands(all);
        }

        /// <returns>True when an active quest needs this item; <paramref name="questTitle"/> names the first such quest.</returns>
        public bool TryMatch(string itemId, bool isLivestock, string weaponClass, out string questTitle)
        {
            foreach (QuestDemand d in _demands)
            {
                bool hit;
                switch (d.Kind)
                {
                    case QuestDemandKind.Item:
                        hit = d.Key != null && itemId != null && string.Equals(d.Key, itemId, StringComparison.Ordinal);
                        break;
                    case QuestDemandKind.AnyLivestock:
                        hit = isLivestock;
                        break;
                    case QuestDemandKind.WeaponClass:
                        hit = d.Key != null && weaponClass != null && string.Equals(d.Key, weaponClass, StringComparison.Ordinal);
                        break;
                    default:
                        hit = false;
                        break;
                }

                if (hit)
                {
                    questTitle = d.QuestTitle;
                    return true;
                }
            }

            questTitle = null;
            return false;
        }

        /// <summary>
        /// Demands of quests that hard-code their goods instead of exposing them as a field, so there
        /// is nothing to read from the quest object itself.
        /// </summary>
        public static IEnumerable<QuestDemand> Implicit(string questTypeName, string questTitle)
        {
            switch (questTypeName)
            {
                case "HeadmanNeedsGrainIssueQuest":
                    return new[] { new QuestDemand(QuestDemandKind.Item, "grain", questTitle) };
                case "ArmyNeedsSuppliesIssueQuest":
                    return new[]
                    {
                        new QuestDemand(QuestDemandKind.Item, "grain", questTitle),
                        new QuestDemand(QuestDemandKind.Item, "wine", questTitle),
                        new QuestDemand(QuestDemandKind.AnyLivestock, null, questTitle)
                    };
                default:
                    return new QuestDemand[0];
            }
        }

        /// <summary>Short text for the log: which quests protect what.</summary>
        public string Describe()
        {
            if (_demands.Length == 0)
                return "none";

            return string.Join("; ", _demands.Select(d => d.QuestTitle + " -> " + DescribeWhat(d)));
        }

        private static string DescribeWhat(QuestDemand d)
        {
            switch (d.Kind)
            {
                case QuestDemandKind.Item: return "item " + d.Key;
                case QuestDemandKind.AnyLivestock: return "any livestock";
                case QuestDemandKind.WeaponClass: return "weapon class " + d.Key;
                default: return "?";
            }
        }
    }
}
