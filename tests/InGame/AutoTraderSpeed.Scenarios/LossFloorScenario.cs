using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AutoTrader;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.loss-floor: "Never sell below purchase price" in a real town trade (docs/SPEC-LOSS-FLOOR.md).
    /// Fixed thresholds with sell threshold 0, so the mode trigger always says "sell" and only the veto can
    /// keep the good. A plain trade good X is picked from live market data: L is what the trade town pays for it,
    /// B the best net offer (transport discount applied) of the other towns in the search radius. The vanilla
    /// purchase record of X (TradeSkillCampaignBehavior.ItemsTradeData, private, set by reflection in this test
    /// code only) is seeded before each run.
    /// Phase A (average paid between L and B): X is kept, the log has "[floor] Hold" for that average and the
    /// run prints one "Held for a better market:" line naming X and the best town (AC1, AC11).
    /// Phase B (average paid above B): X is sold, the log has "[floor] NoBetterMarket" (AC2).
    /// Phase C (average as in A, cargo quota set to 0 %): X is sold, the log has "[floor] Overloaded" (AC3).
    /// The party gets <see cref="FixedTroops"/> first: the savegame's lone hero has a cargo capacity of 30,
    /// which the 10 units of X alone overload, and an overloaded party is not vetoed (phase A would sell the
    /// units above the quota and hold only the rest). Food restocking is off, so the run's own purchases
    /// do not change the cargo the quota check below is made for. The finally block restores the purchase
    /// record, the MCM values, hero gold, party items, troops and the town's gold, market and stash; the
    /// campaign is never saved.
    /// </summary>
    public sealed class LossFloorScenario : IScenario
    {
        private const int XCount = 10;
        private const int PlayerGold = 50000;
        private const int MinTownGold = 30000;
        private const int FixedThresholdsIndex = 1;
        private const int NearbyTownsIndex = 0;
        private const int SellThreshold = 0;
        internal const int Radius = 300;
        internal const int Transport = 5;

        // The price gap must be wide enough that the inventory's own price for one unit, which can differ a
        // little from the market-data price read here, cannot move the average out of the L..B window.
        private const float MinGapRatio = 0.25f;
        private const int MinLocalPrice = 30;

        private const int ScreenTicks = 30;
        private const int SettleTicks = 5;
        private const double OpenTimeoutSeconds = 10;

        private const string CrashLogMarker = "Something terrible happened";
        private const string HeldMarker = "Held for a better market:";

        public string Id => "autotrader.loss-floor";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");

            string recordProblem;
            TradeRecord record = TradeRecord.Open(out recordProblem);
            ctx.Check("setup.trade-record", record != null, "vanilla ItemsTradeData reachable by reflection", record != null ? "ok" : recordProblem);
            if (settings == null || trade == null || record == null)
            {
                yield break;
            }

            // Foreign and at peace, so the warehouse deposit stays out and the town grants trade access.
            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            ctx.Check("setup.town", town != null, "a foreign town at peace with the player", town != null ? town.StringId : "none");
            if (town == null)
            {
                yield break;
            }

            ctx.Log("trade town " + town.StringId + " (gold " + town.Town.Gold + ")");
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);

            int originalPricing = settings.PricingMode.SelectedIndex;
            int originalScan = settings.ScanMode.SelectedIndex;
            int originalSell = settings.SellThreshold;
            int originalRadius = settings.SearchRadius;
            int originalCapacity = settings.MaxTotalCapacity;
            bool originalDebug = settings.DebugMode;
            bool originalBuyGoods = settings.BuyGoods;
            bool originalSellGoods = settings.SellGoods;
            bool originalNoLoss = settings.NoLossSales;
            int originalMargin = settings.LossFloorMarginPercent;
            int originalTransport = settings.TransportPercentPer100Distance;
            bool originalResupply = settings.Resupply;
            bool originalBuyConsumables = settings.BuyConsumables;

            ItemObject x = null;
            FixedTroops troops = null;
            ItemRoster party = MobileParty.MainParty.ItemRoster;
            try
            {
                // The party size decides capacity and with it the cargo quota; do not depend on the savegame's.
                troops = FixedTroops.Add(FixedTroops.DefaultCount);
                ctx.Log("added " + troops.Added + " x " + troops.TroopId + ", members " + MobileParty.MainParty.Party.NumberOfAllMembers
                    + ", capacity " + MobileParty.MainParty.InventoryCapacity);

                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.ScanMode.SelectedIndex = NearbyTownsIndex;
                settings.SellThreshold = SellThreshold;
                settings.SearchRadius = Radius;
                ctx.Log("purchase records set aside for the scenario: " + record.IsolateFromEarlierPurchases());
                settings.DebugMode = true;
                settings.SellGoods = true;
                // No trade-good purchases: X is a trade good, so buying could change its count and record.
                settings.BuyGoods = false;
                // No food purchases either: food bought in phase A would have a record in phase B and could be held there.
                settings.BuyConsumables = false;
                settings.NoLossSales = true;
                settings.LossFloorMarginPercent = 0;
                settings.TransportPercentPer100Distance = Transport;
                settings.Resupply = false;
                AutoTraderMcmSettings.Apply();
                ctx.Check("setup.config", AutoTraderConfig.SellThresholdValue == SellThreshold && !AutoTraderConfig.SimpleTradingAI
                        && AutoTraderConfig.DebugMode && AutoTraderConfig.NoLossSalesValue && AutoTraderConfig.LossFloorMarginPercentValue == 0
                        && AutoTraderConfig.TransportPercentPer100DistanceValue == Transport && AutoTraderConfig.SearchRadiusValue == Radius
                        && !AutoTraderConfig.UseWeightedValue,
                    "fixed thresholds, sell " + SellThreshold + ", debug, loss floor on, margin 0, transport " + Transport + ", radius " + Radius + ", nearby scan",
                    (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds") + ", sell " + AutoTraderConfig.SellThresholdValue
                        + ", debug " + AutoTraderConfig.DebugMode + ", floor " + AutoTraderConfig.NoLossSalesValue
                        + ", margin " + AutoTraderConfig.LossFloorMarginPercentValue + ", transport " + AutoTraderConfig.TransportPercentPer100DistanceValue
                        + ", radius " + AutoTraderConfig.SearchRadiusValue + ", weighted " + AutoTraderConfig.UseWeightedValue);

                Hero.MainHero.ChangeHeroGold(PlayerGold - Hero.MainHero.Gold);
                if (town.Town.Gold < MinTownGold)
                {
                    town.Town.ChangeGold(MinTownGold - town.Town.Gold);
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                int local;
                int bestNet;
                string bestTown;
                x = PickGoods(town, out local, out bestNet, out bestTown);
                ctx.Check("setup.price-gap", x != null,
                    "a plain trade good worth >= " + MinLocalPrice + " here that another town in radius " + Radius + " pays " + (int)(MinGapRatio * 100) + " % more for after transport",
                    x != null ? x.StringId + ": here " + local + ", best net " + bestNet + " in " + bestTown : "none found");
                if (x == null)
                {
                    yield break;
                }

                int gap = bestNet - local;
                int averageBetween = local + gap / 2;
                int averageAbove = (int)Math.Ceiling(bestNet * 1.25f);
                ctx.Log("good " + x.StringId + ": here " + local + ", best net " + bestNet + " (" + bestTown + "), average between " + averageBetween + ", above " + averageAbove);

                // Phase A: average paid between L and B - the veto holds X.
                record.Seed(x, averageBetween, XCount);
                party.AddToCounts(x, XCount - Count(party, x));
                int before = Count(party, x);

                // The veto does not apply while the party is over its cargo quota (the mod's check is
                // capacity * quota % - weight < 0), so the cargo must be within it for the whole run.
                // Hand calculation, party of 51 healthy members and no perks: capacity 10 + 51 * 20 = 1030,
                // quota 90 % = 927; weight = 10 X of weight 10 (100) plus the party's few other goods
                // (about 10) = 110, so the room is about 817 at the start. Buying is off for goods; the only
                // purchases left (mounts, pack animals) weigh nothing, and the mod does not buy a good
                // heavier than the room it has left, so the room cannot turn negative.
                float quota = MobileParty.MainParty.InventoryCapacity * (AutoTraderConfig.UseInventorySpaceValue / 100f);
                float weight = MobileParty.MainParty.TotalWeightCarried;
                ctx.Check("setup.quota-room", weight <= quota, "cargo weight with " + XCount + " " + x.StringId + " within the quota",
                    weight + " of " + quota);
                if (weight > quota)
                {
                    yield break;
                }

                var round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "a", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                int after = Count(party, x);
                ctx.Check("a.good-kept", after == before, before + " " + x.StringId, after.ToString());
                CheckMatches(ctx, "a.log-hold", round.Log, @"\[floor\] Hold here=\d+ paid=" + averageBetween + @" best=", "'[floor] Hold ... paid=" + averageBetween + "' in the run's log lines");
                string heldLine = HeldLines(round.Log).FirstOrDefault();
                bool heldNamesGood = heldLine != null && heldLine.Contains(x.Name.ToString() + " (" + bestTown + ")");
                ctx.Check("a.log-held-note", heldNamesGood, "one '" + HeldMarker + "' line naming " + x.Name + " (" + bestTown + ")",
                    heldLine ?? "none");

                // Phase B: average paid above every net offer - nothing to wait for, X goes.
                record.Seed(x, averageAbove, XCount);
                party.AddToCounts(x, XCount - Count(party, x));
                before = Count(party, x);
                round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "b", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                after = Count(party, x);
                ctx.Check("b.good-sold", after < before, "< " + before + " " + x.StringId, after.ToString());
                CheckMatches(ctx, "b.log-no-better-market", round.Log, @"\[floor\] NoBetterMarket here=\d+ paid=" + averageAbove + @" best=", "'[floor] NoBetterMarket ... paid=" + averageAbove + "' in the run's log lines");
                CheckAbsentMatch(ctx, "b.log-no-held-note", round.Log, HeldMarker);

                // Phase C: average as in A, but the party is over its cargo quota (0 % of the capacity may be used).
                settings.MaxTotalCapacity = 0;
                AutoTraderMcmSettings.Apply();
                party.AddToCounts(x, XCount - Count(party, x));
                record.Seed(x, averageBetween, XCount);
                before = Count(party, x);
                round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "c", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                after = Count(party, x);
                ctx.Check("c.good-sold", after < before, "< " + before + " " + x.StringId, after.ToString());
                CheckMatches(ctx, "c.log-overloaded", round.Log, @"\[floor\] Overloaded here=\d+ paid=" + averageBetween + @" best=", "'[floor] Overloaded ... paid=" + averageBetween + "' in the run's log lines");

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("town.left", outside, "no encounter, party outside any settlement", outside ? "outside" : "still inside");
            }
            finally
            {
                // Unconditional: the records are set aside before the good is picked, so a failed pick must restore them too.
                string recordDetail;
                bool recordsBack = record.RestoreOriginal(out recordDetail);
                ctx.Check("cleanup.purchase-records-restored", recordsBack, "vanilla purchase records back as before the scenario", recordDetail);

                settings.PricingMode.SelectedIndex = originalPricing;
                settings.ScanMode.SelectedIndex = originalScan;
                settings.SellThreshold = originalSell;
                settings.SearchRadius = originalRadius;
                settings.MaxTotalCapacity = originalCapacity;
                settings.DebugMode = originalDebug;
                settings.BuyGoods = originalBuyGoods;
                settings.SellGoods = originalSellGoods;
                settings.NoLossSales = originalNoLoss;
                settings.LossFloorMarginPercent = originalMargin;
                settings.TransportPercentPer100Distance = originalTransport;
                settings.Resupply = originalResupply;
                settings.BuyConsumables = originalBuyConsumables;
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                ctx.Log(backup.Restore());
                if (troops != null)
                {
                    ctx.Log(troops.Remove());
                }
            }
        }

        /// <summary>
        /// The plain trade good with the widest gap between what the town pays and the best net offer of the
        /// other towns in the radius, or null when no good has a gap of at least <see cref="MinGapRatio"/>.
        /// The net offer is the mod's own formula: price * max(0, 1 - transport / 100 * distance / 100).
        /// </summary>
        internal static ItemObject PickGoods(Settlement town, out int local, out int bestNet, out string bestTown)
        {
            local = 0;
            bestNet = 0;
            bestTown = null;
            var distances = new List<KeyValuePair<Town, float>>();
            foreach (Town other in Town.AllTowns)
            {
                if (other == town.Town)
                {
                    continue;
                }

                float ratio;
                float distance = Campaign.Current.Models.MapDistanceModel.GetDistance(MobileParty.MainParty, other.Settlement, false, MobileParty.NavigationType.Default, out ratio);
                if (distance < (float)Radius)
                {
                    distances.Add(new KeyValuePair<Town, float>(other, distance));
                }
            }

            ItemObject pick = null;
            float pickRatio = 0f;
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (!IsPlainTradeGood(item))
                {
                    continue;
                }

                int here = town.Town.MarketData.GetPrice(item, MobileParty.MainParty, true);
                if (here < MinLocalPrice)
                {
                    continue;
                }

                double net = 0.0;
                string netTown = null;
                foreach (KeyValuePair<Town, float> entry in distances)
                {
                    double factor = 1.0 - Transport / 100.0 * entry.Value / 100.0;
                    double candidate = entry.Key.MarketData.GetPrice(item, MobileParty.MainParty, true) * (factor > 0.0 ? factor : 0.0);
                    if (candidate > net)
                    {
                        net = candidate;
                        netTown = entry.Key.Name.ToString();
                    }
                }

                float gapRatio = (float)((net - here) / here);
                if (gapRatio >= MinGapRatio && gapRatio > pickRatio)
                {
                    pick = item;
                    pickRatio = gapRatio;
                    local = here;
                    // The town choice used the exact net like LossFloor.NetPrice; only the average math below is integer.
                    bestNet = (int)net;
                    bestTown = netTown;
                }
            }

            return pick;
        }

        internal static bool IsPlainTradeGood(ItemObject item)
        {
            return AutoTraderHelpers.IsTradeGood(item) && !AutoTraderHelpers.IsConsumable(item)
                && !AutoTraderHelpers.IsLivestock(item) && !AutoTraderHelpers.IsSmithingMaterial(item)
                && !AutoTraderHelpers.IsHorse(item) && !AutoTraderHelpers.IsWeapon(item) && !AutoTraderHelpers.IsArmor(item);
        }

        // Units of the item in all unflagged stacks.
        private static int Count(ItemRoster roster, ItemObject item)
        {
            int total = 0;
            foreach (ItemRosterElement element in roster)
            {
                if (element.EquipmentElement.Item == item && !element.EquipmentElement.IsQuestItem)
                {
                    total += element.Amount;
                }
            }

            return total;
        }

        /// <summary>
        /// Vanilla's purchase record (TradeSkillCampaignBehavior.ItemsTradeData: a private
        /// Dictionary of ItemObject to the internal struct ItemTradeData(float averagePrice, int numItemsPurchased)),
        /// reached by reflection. Remembers the first entry it replaced per item and puts it back.
        /// </summary>
        internal sealed class TradeRecord
        {
            private readonly IDictionary _entries;
            private readonly Type _entryType;
            private readonly Dictionary<ItemObject, object> _originals = new Dictionary<ItemObject, object>();
            private List<DictionaryEntry> _snapshot;

            private TradeRecord(IDictionary entries, Type entryType)
            {
                _entries = entries;
                _entryType = entryType;
            }

            public static TradeRecord Open(out string problem)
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

                    return new TradeRecord(entries, arguments[1]);
                }
                catch (Exception e)
                {
                    problem = e.GetType().Name + ": " + e.Message;
                    return null;
                }
            }

            /// <summary>
            /// Removes every purchase record for the length of the scenario and returns how many there were.
            /// Earlier scenarios of the same game session buy goods; their item backup restores the rosters but
            /// not vanilla's records, so without this a good bought there counts as "bought" here and can be
            /// held by the loss floor. <see cref="RestoreOriginal"/> puts all of them back.
            /// </summary>
            public int IsolateFromEarlierPurchases()
            {
                _snapshot = new List<DictionaryEntry>();
                foreach (DictionaryEntry entry in _entries)
                {
                    _snapshot.Add(entry);
                }

                _entries.Clear();
                return _snapshot.Count;
            }

            public void Seed(ItemObject item, int averagePrice, int count)
            {
                if (!_originals.ContainsKey(item))
                {
                    _originals[item] = _entries.Contains(item) ? _entries[item] : null;
                }

                _entries[item] = Activator.CreateInstance(_entryType, (float)averagePrice, count);
            }

            /// <summary>
            /// Puts the records back. Never throws (cleanup must not hide the scenario's own outcome); returns false and
            /// names the problem when the table is not exactly the original one afterwards.
            /// </summary>
            public bool RestoreOriginal(out string detail)
            {
                try
                {
                    int wrong = 0;
                    if (_snapshot != null)
                    {
                        // Also drops the records of purchases made during the scenario.
                        _entries.Clear();
                        foreach (DictionaryEntry entry in _snapshot)
                        {
                            _entries[entry.Key] = entry.Value;
                        }

                        foreach (DictionaryEntry entry in _snapshot)
                        {
                            // Vanilla's entry type is a struct: the table hands out boxed copies, so compare by value.
                            if (!_entries.Contains(entry.Key) || !Equals(_entries[entry.Key], entry.Value))
                            {
                                wrong++;
                            }
                        }

                        if (_entries.Count != _snapshot.Count)
                        {
                            wrong += Math.Abs(_entries.Count - _snapshot.Count);
                        }

                        detail = _snapshot.Count + " records expected, " + _entries.Count + " in the table, " + wrong + " wrong";
                        return wrong == 0;
                    }

                    foreach (KeyValuePair<ItemObject, object> original in _originals)
                    {
                        if (original.Value == null)
                        {
                            _entries.Remove(original.Key);
                            if (_entries.Contains(original.Key))
                            {
                                wrong++;
                            }
                        }
                        else
                        {
                            _entries[original.Key] = original.Value;
                            if (!Equals(_entries[original.Key], original.Value))
                            {
                                wrong++;
                            }
                        }
                    }

                    detail = _originals.Count + " seeded records handled, " + wrong + " wrong";
                    return wrong == 0;
                }
                catch (Exception ex)
                {
                    detail = ex.GetType().Name + ": " + ex.Message;
                    return false;
                }
            }
        }

        /// <summary>Outcome of one trade run; <see cref="Completed"/> is false when the screen did not open or close.</summary>
        private sealed class TradeRound
        {
            public bool Completed;
            public string Log = string.Empty;
        }

        // One AutoTrader run through TradeBehavior directly (AT-1 covers the menu wiring), closed with Done.
        private static IEnumerable<ScenarioStep> RunTrade(IScenarioContext ctx, TradeBehavior trade, string phase, TradeRound round)
        {
            long logOffset = ModLogFile.Length();
            trade.AutoTradeGoodsConsequence(null);

            // A crash in PerformAutoTrade means the screen never opens; stop waiting as soon as it is logged.
            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                phase + ": inventory screen open or '" + CrashLogMarker + "' logged");

            bool crashed = HasCrashSince(logOffset);
            ctx.Check(phase + ".no-crash", !crashed, "no '" + CrashLogMarker + "'", crashed ? "found" : "none");
            bool opened = ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-opened", opened, "inventory state active", opened ? "open" : "not open");
            if (!opened)
            {
                yield break;
            }

            // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
            yield return ScenarioStep.Ticks(ScreenTicks);

            foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
            {
                yield return step;
            }

            bool closed = !ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-closed", closed, "no inventory state", closed ? "closed" : "still open");
            if (!closed)
            {
                yield break;
            }

            // Let the town menu come back before the next run opens a screen again.
            yield return ScenarioStep.Ticks(SettleTicks);

            round.Log = ModLogFile.ReadSince(logOffset);
            round.Completed = true;
        }

        private static List<string> HeldLines(string log)
        {
            return log.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.IndexOf(HeldMarker, StringComparison.Ordinal) >= 0)
                .ToList();
        }

        private static void CheckMatches(IScenarioContext ctx, string name, string log, string pattern, string expected)
        {
            bool found = Regex.IsMatch(log, pattern);
            ctx.Check(name, found, expected, found ? "found" : "missing");
        }

        private static void CheckAbsentMatch(IScenarioContext ctx, string name, string log, string text)
        {
            bool found = log.IndexOf(text, StringComparison.Ordinal) >= 0;
            ctx.Check(name, !found, "no '" + text + "' in the run's log lines", found ? "found" : "none");
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }
    }
}
