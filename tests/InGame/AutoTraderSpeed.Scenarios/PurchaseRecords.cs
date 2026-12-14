using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.Core;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// Vanilla's purchase records (TradeSkillCampaignBehavior.ItemsTradeData: a private Dictionary of ItemObject to
    /// the internal struct ItemTradeData(float averagePrice, int numItemsPurchased)), reached by reflection. Test code
    /// only. Shared by <see cref="TradeStateBackup"/> (snapshot and restore of the whole table) and
    /// <see cref="LossFloorScenario.TradeRecord"/> (isolation and seeding for the loss-floor scenarios).
    /// </summary>
    internal sealed class PurchaseRecords
    {
        private readonly IDictionary _entries;
        private readonly Type _entryType;

        private PurchaseRecords(IDictionary entries, Type entryType)
        {
            _entries = entries;
            _entryType = entryType;
        }

        /// <summary>Number of records in the live table.</summary>
        public int Count => _entries.Count;

        /// <summary>
        /// The live table of the running campaign, or null with <paramref name="problem"/> set when it cannot be
        /// reached (behavior missing, field renamed, unexpected type). Never throws.
        /// </summary>
        public static PurchaseRecords Open(out string problem)
        {
            problem = null;
            try
            {
                object behavior = Campaign.Current.GetCampaignBehavior<IPlayerTradeBehavior>();
                if (behavior == null)
                {
                    problem = "IPlayerTradeBehavior not registered";
                    return null;
                }

                FieldInfo field = behavior.GetType().GetField("ItemsTradeData", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                IDictionary entries = field == null ? null : field.GetValue(behavior) as IDictionary;
                if (entries == null)
                {
                    problem = "no ItemsTradeData dictionary on " + behavior.GetType().Name;
                    return null;
                }

                Type[] arguments = entries.GetType().GetGenericArguments();
                if (arguments.Length != 2)
                {
                    problem = "ItemsTradeData is not a two-argument dictionary";
                    return null;
                }

                return new PurchaseRecords(entries, arguments[1]);
            }
            catch (Exception e)
            {
                problem = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        /// <summary>A copy of every record (keys and boxed struct values) as it is now.</summary>
        public List<DictionaryEntry> Snapshot()
        {
            var snapshot = new List<DictionaryEntry>(_entries.Count);
            foreach (DictionaryEntry entry in _entries)
            {
                snapshot.Add(entry);
            }

            return snapshot;
        }

        public void Clear()
        {
            _entries.Clear();
        }

        /// <summary>Sets the record of <paramref name="item"/> to the given average price and count.</summary>
        public void Set(ItemObject item, int averagePrice, int count)
        {
            _entries[item] = Activator.CreateInstance(_entryType, (float)averagePrice, count);
        }

        /// <summary>The boxed record of <paramref name="item"/>, or null when it has none.</summary>
        public object Get(ItemObject item)
        {
            return _entries.Contains(item) ? _entries[item] : null;
        }

        /// <summary>Puts a boxed record back (from <see cref="Get"/>), or removes the item's record when it is null.</summary>
        public void Put(ItemObject item, object entry)
        {
            if (entry == null)
            {
                _entries.Remove(item);
            }
            else
            {
                _entries[item] = entry;
            }
        }

        /// <summary>
        /// Replaces the table with <paramref name="snapshot"/> (records added since then are dropped) and checks the
        /// result: same keys, same values, same count. Never throws (cleanup must not hide the scenario's own outcome);
        /// returns false and names the problem in <paramref name="detail"/> when the table is not exactly the snapshot.
        /// </summary>
        public bool RestoreSnapshot(List<DictionaryEntry> snapshot, out string detail)
        {
            try
            {
                _entries.Clear();
                foreach (DictionaryEntry entry in snapshot)
                {
                    _entries[entry.Key] = entry.Value;
                }

                int wrong = 0;
                foreach (DictionaryEntry entry in snapshot)
                {
                    // Vanilla's entry type is a struct: the table hands out boxed copies, so compare by value.
                    if (!_entries.Contains(entry.Key) || !Equals(_entries[entry.Key], entry.Value))
                    {
                        wrong++;
                    }
                }

                if (_entries.Count != snapshot.Count)
                {
                    wrong += Math.Abs(_entries.Count - snapshot.Count);
                }

                detail = snapshot.Count + " records expected, " + _entries.Count + " in the table, " + wrong + " wrong";
                return wrong == 0;
            }
            catch (Exception e)
            {
                detail = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }
    }
}
