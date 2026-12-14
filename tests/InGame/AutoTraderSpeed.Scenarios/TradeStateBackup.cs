using System;
using System.Collections;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// Gold, item rosters and purchase records a trade scenario may change: the player hero's gold, the main party's
    /// roster, one town's gold, market roster and stash, and vanilla's purchase records
    /// (<see cref="PurchaseRecords"/>; all scenarios of a suite share one game session, so records left behind
    /// would count as "bought" in the next one). <see cref="Restore"/> puts them back without game ticks, so a
    /// scenario can call it from its finally block. Town ownership and anything vanilla changed on its own
    /// (prosperity, food, AI) are not covered.
    /// </summary>
    internal sealed class TradeStateBackup
    {
        private bool _recordsRestored;
        private string _recordsDetail = "restore not run";
        private readonly Settlement _town;
        private readonly int _heroGold;
        private readonly int _townGold;
        private readonly ItemRoster _partyItems;
        private readonly ItemRoster _townItems;
        private readonly ItemRoster _stashItems;
        private readonly PurchaseRecords _records;
        private readonly List<DictionaryEntry> _recordSnapshot;
        private readonly string _recordProblem;

        private TradeStateBackup(Settlement town)
        {
            _town = town;
            _heroGold = Hero.MainHero.Gold;
            _townGold = town.Town.Gold;
            _partyItems = new ItemRoster(MobileParty.MainParty.ItemRoster);
            _townItems = new ItemRoster(town.ItemRoster);
            _stashItems = new ItemRoster(town.Stash);

            // A failed snapshot must not stop the scenario: Restore() reports it instead.
            _records = PurchaseRecords.Open(out _recordProblem);
            if (_records != null)
            {
                try
                {
                    _recordSnapshot = _records.Snapshot();
                }
                catch (Exception e)
                {
                    _recordProblem = "snapshot failed: " + e.GetType().Name + ": " + e.Message;
                }
            }
        }

        public static TradeStateBackup Capture(Settlement town)
        {
            return new TradeStateBackup(town);
        }

        /// <summary>
        /// Restores the captured values and returns a line for the scenario log. Never throws: a cleanup
        /// error must not hide the scenario's own outcome, so it is reported in the returned line instead.
        /// Gold and items on one side and the purchase records on the other are restored independently, so a
        /// failure of one does not skip the other. Call it after any open inventory was cancelled, as Cancel
        /// resets the rosters to its own backup.
        /// </summary>
        public string Restore()
        {
            return RestoreGoldAndItems() + "; " + RestorePurchaseRecords();
        }

        /// <summary>
        /// <see cref="Restore"/> plus a check that the purchase records are back, so a failed restore turns
        /// the suite red instead of silently leaving records for the following scenarios. The check id is
        /// <c>cleanup.backup-purchase-records</c>.
        /// </summary>
        public void RestoreAndCheck(IScenarioContext ctx)
        {
            ctx.Log(Restore());
            ctx.Check("cleanup.backup-purchase-records", _recordsRestored,
                "vanilla purchase records as before the scenario (central backup)", _recordsDetail);
        }

        private string RestoreGoldAndItems()
        {
            try
            {
                Hero.MainHero.ChangeHeroGold(_heroGold - Hero.MainHero.Gold);
                _town.Town.ChangeGold(_townGold - _town.Town.Gold);
                Replace(MobileParty.MainParty.ItemRoster, _partyItems);
                Replace(_town.ItemRoster, _townItems);
                Replace(_town.Stash, _stashItems);
                return "restored hero gold " + _heroGold + ", party items and " + _town.StringId
                    + " gold " + _townGold + ", market and stash";
            }
            catch (Exception e)
            {
                return "restoring gold and items failed: " + e.GetType().Name + ": " + e.Message;
            }
        }

        private string RestorePurchaseRecords()
        {
            _recordsRestored = false;
            if (_records == null || _recordSnapshot == null)
            {
                _recordsDetail = "not restored: " + _recordProblem;
                return "purchase records not restored: " + _recordProblem;
            }

            string detail;
            bool exact = _records.RestoreSnapshot(_recordSnapshot, out detail);
            _recordsRestored = exact;
            _recordsDetail = detail;
            return exact
                ? "restored " + _recordSnapshot.Count + " purchase records (" + detail + ")"
                : "restoring purchase records failed: " + detail;
        }

        private static void Replace(ItemRoster target, ItemRoster saved)
        {
            target.Clear();
            target.Add(saved);
        }
    }
}
