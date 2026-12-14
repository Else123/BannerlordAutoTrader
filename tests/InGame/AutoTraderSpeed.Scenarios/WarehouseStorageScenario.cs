using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AutoTrader;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.LogEntries;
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
    /// autotrader.warehouse-storage: the warehouse deposit in a town the player clan owns, which no other
    /// scenario ran in (every earlier rig log says "[warehouse] not a town this clan owns, nothing stored").
    /// Closes the evidence gap of SPEC-QUEST-GOODS AC1 and AC4 and SPEC-LOSS-FLOOR AC1.
    ///
    /// Setup: the nearest foreign town at peace is made owned by the player clan by setting
    /// <c>Town.OwnerClan</c> (the property the mod's <c>IsInOwnedTown</c> reads through <c>Settlement.OwnerClan</c>),
    /// not by <c>ChangeOwnerOfSettlementAction</c>, whose garrison, governor, army and dozens of
    /// OnSettlementOwnerChanged listeners cannot be undone. The merchant has 0 gold, so every good the trader
    /// would sell is gold-blocked and stored (warehouse mode "store what the merchant cannot afford"). The party
    /// holds four kinds of stack, all of them goods the trader would otherwise sell (sell threshold 0):
    /// the control good C (plain), the good D demanded by an ongoing scenario-only quest (protection on), a
    /// roster element Q flagged IsQuestItem, and the good H that the loss floor holds (phase A of
    /// autotrader.loss-floor: average paid between what this town pays and the best net offer nearby).
    /// Run A: C is stored (all of it, and it left the party), D and Q are in the party and not in the stash,
    /// H is in the party, not in the stash, and counted as priceBlocked next to a "[floor] Hold" line.
    /// Run B (cargo quota 0 %, sell threshold 300 %): every stack that reaches the price check is price-blocked
    /// and the party is over its quota, so H is stored; D and Q still stay. A floor-held stack cannot be the one
    /// stored: the floor releases every stack ("Overloaded") while the party is over its quota, so the stored
    /// price-blocked stack here is held by the threshold, which takes the same branch of the deposit.
    /// The finally block restores owner, MCM values, hero gold, party items, troops, the purchase records, the
    /// town's gold, market and stash, and removes the quest and its journal entries; the campaign is never saved.
    /// </summary>
    public sealed class WarehouseStorageScenario : IScenario
    {
        private const string QuestId = "autotrader_scenario_storage_quest";

        private const int HeldCount = 10;
        private const int DemandedCount = 10;
        private const int ControlCount = 20;
        private const int QuestItemCount = 3;
        private const int PlayerGold = 50000;
        private const int FixedThresholdsIndex = 1;
        private const int NearbyTownsIndex = 0;
        private const int SellThreshold = 0;
        private const int UnreachableSellThreshold = 300;
        private const int MountManagementOffIndex = 0;
        private const int HardwoodSupplyOffIndex = 0;

        // The first of these that the lookup finds and IsPlainTradeGood accepts become D and C (neither may be H).
        private static readonly string[] PlainCandidates = { "pottery", "clay", "tools", "cotton", "wool", "salt" };

        // Q must be an item the party does not carry yet: ItemRoster merges elements by item and modifier only.
        private static readonly string[] QuestItemCandidates = { "linen", "velvet", "leather", "jewelry" };

        private const float QuestDays = 30f;
        private const int ScreenTicks = 30;
        private const int SettleTicks = 5;
        private const double OpenTimeoutSeconds = 10;

        private const string CrashLogMarker = "Something terrible happened";

        public string Id => "autotrader.warehouse-storage";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");

            // The quest type has no SaveableTypeDefiner: a save while it is in QuestManager.Quests would fail.
            int autoSaveInterval = Campaign.Current.SaveHandler.AutoSaveInterval;
            ctx.Check("setup.autosave-off", autoSaveInterval == -1, "AutoSaveInterval == -1", autoSaveInterval.ToString());

            string recordProblem;
            LossFloorScenario.TradeRecord record = LossFloorScenario.TradeRecord.Open(out recordProblem);
            ctx.Check("setup.trade-record", record != null, "vanilla ItemsTradeData reachable by reflection", record != null ? "ok" : recordProblem);
            if (settings == null || trade == null || autoSaveInterval != -1 || record == null)
            {
                yield break;
            }

            // Foreign and at peace now; the scenario makes it the player's and hands it back to this owner clan
            // (RestoreOwner uses the clan only; the Leader filter just skips towns of leaderless clans).
            Settlement town = TownFixture.FindTown(s => s.OwnerClan != null && s.OwnerClan != Clan.PlayerClan && s.OwnerClan.Leader != null
                && TownFixture.IsAtPeaceWithPlayer(s));
            ctx.Check("setup.town", town != null, "a foreign town at peace with the player", town != null ? town.StringId : "none");
            if (town == null)
            {
                yield break;
            }

            Hero giver = QuestGoodsScenario.PickQuestGiver(town);
            if (giver == null)
            {
                throw new InvalidOperationException("no living, untracked notable or owner in " + town.StringId + " to give the quest");
            }

            ctx.Log("trade town " + town.StringId + " (owner " + town.OwnerClan.StringId + ", gold " + town.Town.Gold + "), quest giver " + giver.StringId);
            ctx.Log("mod log " + ModLogFile.Path);

            // Captured before record.IsolateFromEarlierPurchases(), for the same reason as in LossFloorScenario: the
            // scenario's own restore runs first and is the one cleanup.purchase-records-restored checks; the backup
            // restores the identical pre-scenario table afterwards.
            TradeStateBackup backup = TradeStateBackup.Capture(town);
            Clan originalOwner = town.Town.OwnerClan;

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
            bool originalProtect = settings.ProtectQuestGoods;
            int originalWarehouse = settings.WarehouseMode.SelectedIndex;
            int originalMountMode = settings.MountManagement.SelectedIndex;
            bool originalReserve = settings.ReserveUpgradeMounts;
            bool originalBuyPack = settings.BuyPackAnimals;
            bool originalBuyLivestock = settings.BuyLivestock;
            bool originalBuyConsumables = settings.BuyConsumables;
            bool originalBuyWeapons = settings.BuyWeapons;
            bool originalBuyArmor = settings.BuyArmor;
            int originalHardwoodSupply = settings.HardwoodSupply.SelectedIndex;

            ItemRoster party = MobileParty.MainParty.ItemRoster;
            ItemObject held = null;
            FixedTroops troops = null;
            QuestGoodsScenario.ScenarioDeliveryQuest quest = null;
            HashSet<LogEntry> logsBefore = null;
            try
            {
                // The party size decides capacity and with it the cargo quota (see FixedTroops).
                troops = FixedTroops.Add(FixedTroops.DefaultCount);
                ctx.Log("added " + troops.Added + " x " + troops.TroopId + ", members " + MobileParty.MainParty.Party.NumberOfAllMembers
                    + ", capacity " + MobileParty.MainParty.InventoryCapacity);

                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.ScanMode.SelectedIndex = NearbyTownsIndex;
                settings.SellThreshold = SellThreshold;
                settings.SearchRadius = LossFloorScenario.Radius;
                ctx.Log("purchase records set aside for the scenario: " + record.IsolateFromEarlierPurchases());
                settings.DebugMode = true;
                settings.SellGoods = true;
                // No purchases of trade goods: they could change the counts below.
                settings.BuyGoods = false;
                // No animal purchases either: with 50 foot troops the mount plan buys riding mounts
                // before the sell pass, the merchant then has gold again and nothing is gold-blocked.
                settings.MountManagement.SelectedIndex = MountManagementOffIndex;
                settings.ReserveUpgradeMounts = false;
                settings.BuyPackAnimals = false;
                settings.BuyLivestock = false;
                // Nor weapons, armor, food, hardwood or smelt fodder: any purchase refills the merchant's purse.
                // Supply index 0 ("Off") switches off both hardwood and the smeltable weapons.
                settings.BuyWeapons = false;
                settings.BuyArmor = false;
                settings.BuyConsumables = false;
                settings.HardwoodSupply.SelectedIndex = HardwoodSupplyOffIndex;
                settings.NoLossSales = true;
                settings.LossFloorMarginPercent = 0;
                settings.TransportPercentPer100Distance = LossFloorScenario.Transport;
                settings.Resupply = false;
                settings.ProtectQuestGoods = true;
                settings.WarehouseMode.SelectedIndex = AutoTraderConfig.WarehouseDeposit;
                AutoTraderMcmSettings.Apply();
                ctx.Check("setup.config", AutoTraderConfig.SellThresholdValue == SellThreshold && !AutoTraderConfig.SimpleTradingAI
                        && AutoTraderConfig.DebugMode && AutoTraderConfig.NoLossSalesValue && AutoTraderConfig.LossFloorMarginPercentValue == 0
                        && AutoTraderConfig.ProtectQuestGoodsValue && AutoTraderConfig.WarehouseModeValue == AutoTraderConfig.WarehouseDeposit
                        && !AutoTraderConfig.UseWeightedValue,
                    "fixed thresholds, sell " + SellThreshold + ", debug, loss floor on, quest protection on, warehouse mode deposit, nearby scan",
                    (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds") + ", sell " + AutoTraderConfig.SellThresholdValue
                        + ", debug " + AutoTraderConfig.DebugMode + ", floor " + AutoTraderConfig.NoLossSalesValue
                        + ", protect " + AutoTraderConfig.ProtectQuestGoodsValue + ", warehouse " + AutoTraderConfig.WarehouseModeValue
                        + ", weighted " + AutoTraderConfig.UseWeightedValue);

                Hero.MainHero.ChangeHeroGold(PlayerGold - Hero.MainHero.Gold);
                // The merchant cannot pay for anything: every good the trader would sell is gold-blocked.
                town.Town.ChangeGold(-town.Town.Gold);

                // The town is made the player's before the quest starts and the screen opens. The quest is
                // started outside the town (StartQuest ends a peaceful encounter, see QuestGoodsScenario).
                town.Town.OwnerClan = Clan.PlayerClan;
                bool owned = town.OwnerClan == Clan.PlayerClan;
                ctx.Check("setup.owned", owned, town.StringId + " owned by the player clan", town.OwnerClan == null ? "nobody" : town.OwnerClan.StringId);
                if (!owned)
                {
                    yield break;
                }

                // Goods: D and C are plain trade goods; H is picked below from live prices; Q is not in the party yet.
                ItemObject[] plain = PlainCandidates
                    .Select(id => MBObjectManager.Instance.GetObject<ItemObject>(id))
                    .Where(item => item != null && LossFloorScenario.IsPlainTradeGood(item))
                    .ToArray();
                ItemObject questItemGoods = QuestItemCandidates
                    .Select(id => MBObjectManager.Instance.GetObject<ItemObject>(id))
                    .FirstOrDefault(item => item != null && party.FindIndexOfItem(item) < 0);
                ctx.Check("setup.items", plain.Length >= 3 && questItemGoods != null,
                    "at least 3 plain trade goods of " + string.Join("/", PlainCandidates) + " and one of " + string.Join("/", QuestItemCandidates) + " not in the party",
                    plain.Length + " plain goods, quest item " + (questItemGoods != null ? questItemGoods.StringId : "none free"));
                if (plain.Length < 3 || questItemGoods == null)
                {
                    yield break;
                }

                // The prices are read from market data with the party outside; entering does not move it.
                int local;
                int bestNet;
                string bestTown;
                held = LossFloorScenario.PickGoods(town, out local, out bestNet, out bestTown);
                ctx.Check("setup.price-gap", held != null,
                    "a plain trade good that another town in radius " + LossFloorScenario.Radius + " pays 25 % more for after transport",
                    held != null ? held.StringId + ": here " + local + ", best net " + bestNet + " in " + bestTown : "none found");
                if (held == null)
                {
                    yield break;
                }

                // D and C: the first two plain goods that are not H; Q must differ from all three.
                ItemObject[] others = plain.Where(item => item != held).Take(2).ToArray();
                ItemObject demanded = others[0];
                ItemObject control = others[1];
                if (questItemGoods == held || questItemGoods == demanded || questItemGoods == control)
                {
                    questItemGoods = QuestItemCandidates
                        .Select(id => MBObjectManager.Instance.GetObject<ItemObject>(id))
                        .FirstOrDefault(item => item != null && item != held && item != demanded && item != control && party.FindIndexOfItem(item) < 0);
                }

                ctx.Check("setup.distinct-goods", questItemGoods != null, "H, D, C and Q are four different items",
                    "H " + held.StringId + ", D " + demanded.StringId + ", C " + control.StringId + ", Q " + (questItemGoods != null ? questItemGoods.StringId : "none"));
                if (questItemGoods == null)
                {
                    yield break;
                }

                int gap = bestNet - local;
                int averageBetween = local + gap / 2;
                ctx.Log("H " + held.StringId + ": here " + local + ", best net " + bestNet + " (" + bestTown + "), average paid " + averageBetween
                    + "; D " + demanded.StringId + ", C " + control.StringId + ", Q " + questItemGoods.StringId);

                // Purchase records: H as in phase A of autotrader.loss-floor (the floor holds it). C was
                // "bought" at 1 gold, so the floor never holds it whatever the market pays and its only
                // blocker is the merchant's empty purse, however the savegame's own records look.
                record.Seed(held, averageBetween, HeldCount);
                record.Seed(control, 1, ControlCount);

                party.AddToCounts(held, HeldCount - Total(party, held));
                party.AddToCounts(demanded, DemandedCount - Total(party, demanded));
                party.AddToCounts(control, ControlCount - Total(party, control));
                party.AddToCounts(new EquipmentElement(questItemGoods, null, null, true), QuestItemCount);
                int flaggedBefore = Flagged(party, questItemGoods);
                ctx.Check("setup.quest-item-flagged", flaggedBefore == QuestItemCount, QuestItemCount + " " + questItemGoods.StringId + " flagged IsQuestItem",
                    flaggedBefore.ToString());

                // Weight within the quota for run A (hand calculation, 51 healthy members and no perks: capacity
                // 10 + 51 * 20 = 1030, quota 90 % = 927; the four stacks weigh a few hundred at most, so the
                // room is positive and the deposit is not "over the cargo quota" in run A).
                float quota = MobileParty.MainParty.InventoryCapacity * (AutoTraderConfig.UseInventorySpaceValue / 100f);
                float weight = MobileParty.MainParty.TotalWeightCarried;
                ctx.Check("setup.quota-room", weight <= quota, "cargo weight within the quota", weight + " of " + quota);
                if (weight > quota)
                {
                    yield break;
                }

                // The quest demands D. Started outside the town: StartQuest ends a peaceful encounter.
                logsBefore = new HashSet<LogEntry>(Campaign.Current.LogEntryHistory.GameActionLogs);
                quest = new QuestGoodsScenario.ScenarioDeliveryQuest(QuestId, giver, CampaignTime.DaysFromNow(QuestDays), demanded);
                quest.StartQuest();
                bool started = quest.IsOngoing && Campaign.Current.QuestManager.Quests.Contains(quest);
                ctx.Check("quest.started", started, "ongoing and in QuestManager.Quests", quest.IsOngoing ? (started ? "ok" : "not listed") : "not ongoing");
                if (!started)
                {
                    yield break;
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                // ---- Run A -------------------------------------------------------------------------------
                int heldParty = Total(party, held);
                int demandedParty = Total(party, demanded);
                int controlParty = Total(party, control);
                Dictionary<ItemObject, int> stashBefore = StashOf(town, held, demanded, control, questItemGoods);

                var round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "a", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                // 1. The storage path runs: C left the party for the stash, whole stack, and the log says so.
                OwnedTownLine owned1 = ParseOwnedTown(round.Log);
                ctx.Check("a.log-owned-town", owned1 != null && owned1.GoldBlocked >= 1, "'[warehouse] owned town:' with goldBlocked >= 1",
                    owned1 == null ? "missing" : "goldBlocked " + owned1.GoldBlocked + ", priceBlocked " + owned1.PriceBlocked + ", overCargoQuota " + owned1.OverQuota);
                int controlStash = StashCount(town.Stash,control) - stashBefore[control];
                ctx.Check("a.control-stored", controlStash == controlParty, controlParty + " " + control.StringId + " added to the stash",
                    controlStash.ToString());
                ctx.Check("a.control-left-party", Total(party, control) == 0, "0 " + control.StringId + " in the party", Total(party, control).ToString());
                CheckContains(ctx, "a.log-stored", round.Log, "[warehouse] stored " + controlParty + "x " + control.Name);

                // 2. AC1 of quest goods: the demanded good is neither sold nor stored.
                int demandedStash = StashCount(town.Stash,demanded) - stashBefore[demanded];
                ctx.Check("a.demanded-in-party", Total(party, demanded) == demandedParty, demandedParty + " " + demanded.StringId + " in the party",
                    Total(party, demanded).ToString());
                ctx.Check("a.demanded-not-stored", demandedStash == 0, "0 " + demanded.StringId + " added to the stash", demandedStash.ToString());
                CheckContains(ctx, "a.log-demanded-protected", round.Log, "needed for quest: " + quest.Title);
                CheckAbsent(ctx, "a.log-no-store-demanded", round.Log, "[warehouse] stored " + demandedParty + "x " + demanded.Name);

                // 3. AC4 of quest goods: the IsQuestItem element is neither sold nor stored.
                int questItemStash = StashCount(town.Stash,questItemGoods) - stashBefore[questItemGoods];
                ctx.Check("a.quest-item-in-party", Flagged(party, questItemGoods) == QuestItemCount, QuestItemCount + " flagged " + questItemGoods.StringId + " in the party",
                    Flagged(party, questItemGoods).ToString());
                ctx.Check("a.quest-item-not-stored", questItemStash == 0, "0 " + questItemGoods.StringId + " added to the stash", questItemStash.ToString());
                CheckContains(ctx, "a.log-quest-item-protected", round.Log, "needed for quest: quest item");
                CheckAbsent(ctx, "a.log-no-store-quest-item", round.Log, "[warehouse] stored " + QuestItemCount + "x " + questItemGoods.Name);

                // 4. AC1 of the loss floor: the held stack is price-blocked, not stored (the party is within its quota).
                CheckMatches(ctx, "a.log-hold", round.Log, @"\[floor\] Hold here=\d+ paid=" + averageBetween + @" best=",
                    "'[floor] Hold ... paid=" + averageBetween + "' in the run's log lines");
                ctx.Check("a.price-blocked", owned1 != null && owned1.PriceBlocked >= 1, "priceBlocked >= 1 in the '[warehouse] owned town:' line",
                    owned1 == null ? "no line" : "priceBlocked " + owned1.PriceBlocked);
                ctx.Check("a.within-quota", owned1 != null && !owned1.OverQuota, "overCargoQuota=False", owned1 == null ? "no line" : "overCargoQuota " + owned1.OverQuota);
                int heldStash = StashCount(town.Stash,held) - stashBefore[held];
                ctx.Check("a.held-in-party", Total(party, held) == heldParty && heldStash == 0, heldParty + " " + held.StringId + " in the party, 0 added to the stash",
                    Total(party, held) + " in the party, " + heldStash + " added to the stash");

                // ---- Run B: over the cargo quota, price-blocked by the threshold ---------------------------
                // Cargo quota 0 % puts the party over its quota (the check is capacity * quota % - weight < 0).
                // A sell threshold of 300 % is never reached, so every stack that gets as far as the price check
                // is price-blocked, and over the quota those are stored. H is such a stack. D and Q never get as
                // far (the quest filter comes first) and must still stay.
                settings.MaxTotalCapacity = 0;
                settings.SellThreshold = UnreachableSellThreshold;
                AutoTraderMcmSettings.Apply();
                heldParty = Total(party, held);
                demandedParty = Total(party, demanded);
                stashBefore = StashOf(town, held, demanded, control, questItemGoods);

                round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "b", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                OwnedTownLine owned2 = ParseOwnedTown(round.Log);
                ctx.Check("b.log-over-quota", owned2 != null && owned2.PriceBlocked >= 1 && owned2.OverQuota,
                    "'[warehouse] owned town:' with priceBlocked >= 1 and overCargoQuota=True",
                    owned2 == null ? "missing" : "priceBlocked " + owned2.PriceBlocked + ", overCargoQuota " + owned2.OverQuota);
                heldStash = StashCount(town.Stash,held) - stashBefore[held];
                ctx.Check("b.held-stored", heldStash == heldParty && Total(party, held) == 0, heldParty + " " + held.StringId + " moved to the stash",
                    heldStash + " added to the stash, " + Total(party, held) + " left in the party");
                demandedStash = StashCount(town.Stash,demanded) - stashBefore[demanded];
                questItemStash = StashCount(town.Stash,questItemGoods) - stashBefore[questItemGoods];
                ctx.Check("b.demanded-kept", Total(party, demanded) == demandedParty && demandedStash == 0, demandedParty + " " + demanded.StringId + " in the party, 0 stored",
                    Total(party, demanded) + " in the party, " + demandedStash + " stored");
                ctx.Check("b.quest-item-kept", Flagged(party, questItemGoods) == QuestItemCount && questItemStash == 0,
                    QuestItemCount + " flagged " + questItemGoods.StringId + " in the party, 0 stored",
                    Flagged(party, questItemGoods) + " in the party, " + questItemStash + " stored");

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("town.left", outside, "no encounter, party outside any settlement", outside ? "outside" : "still inside");
            }
            finally
            {
                // The quest first: nothing may keep a reference to the unregistered quest type.
                QuestGoodsScenario.EndQuest(ctx, quest, giver, logsBefore, "cleanup.quest-gone");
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
                settings.ProtectQuestGoods = originalProtect;
                settings.WarehouseMode.SelectedIndex = originalWarehouse;
                settings.MountManagement.SelectedIndex = originalMountMode;
                settings.ReserveUpgradeMounts = originalReserve;
                settings.BuyPackAnimals = originalBuyPack;
                settings.BuyLivestock = originalBuyLivestock;
                settings.BuyConsumables = originalBuyConsumables;
                settings.BuyWeapons = originalBuyWeapons;
                settings.BuyArmor = originalBuyArmor;
                settings.HardwoodSupply.SelectedIndex = originalHardwoodSupply;
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                RestoreOwner(ctx, town, originalOwner);
                backup.RestoreAndCheck(ctx);
                if (troops != null)
                {
                    ctx.Log(troops.Remove());
                }
            }
        }

        // Hands the town back by the same property the scenario set. Never throws: a cleanup error must not hide
        // the scenario's own outcome.
        private static void RestoreOwner(IScenarioContext ctx, Settlement town, Clan originalOwner)
        {
            try
            {
                if (town.Town.OwnerClan != originalOwner)
                {
                    town.Town.OwnerClan = originalOwner;
                }

                bool back = town.OwnerClan == originalOwner;
                ctx.Check("cleanup.owner-restored", back, town.StringId + " owned by " + originalOwner.StringId,
                    town.OwnerClan == null ? "nobody" : town.OwnerClan.StringId);
            }
            catch (Exception e)
            {
                ctx.Check("cleanup.owner-restored", false, "owner restored", e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>Outcome of one trade run; <see cref="Completed"/> is false when the screen did not open or close.</summary>
        private sealed class TradeRound
        {
            public bool Completed;
            public string Log = string.Empty;
        }

        // The figures of the run's " - [warehouse] owned town: goldBlocked=N priceBlocked=N overCargoQuota=B" line.
        private sealed class OwnedTownLine
        {
            public int GoldBlocked;
            public int PriceBlocked;
            public bool OverQuota;
        }

        private static OwnedTownLine ParseOwnedTown(string log)
        {
            Match match = Regex.Match(log, @"\[warehouse\] owned town: goldBlocked=(\d+) priceBlocked=(\d+) overCargoQuota=(True|False)");
            if (!match.Success)
            {
                return null;
            }

            return new OwnedTownLine
            {
                GoldBlocked = int.Parse(match.Groups[1].Value),
                PriceBlocked = int.Parse(match.Groups[2].Value),
                OverQuota = match.Groups[3].Value == "True"
            };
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

        // Units of the item in unflagged stacks (any modifier).
        private static int Total(ItemRoster roster, ItemObject item)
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

        // Units of the item in stacks flagged IsQuestItem.
        private static int Flagged(ItemRoster roster, ItemObject item)
        {
            int total = 0;
            foreach (ItemRosterElement element in roster)
            {
                if (element.EquipmentElement.Item == item && element.EquipmentElement.IsQuestItem)
                {
                    total += element.Amount;
                }
            }

            return total;
        }

        // Units of each item in the town's stash, flagged or not (the stash must hold none of D and Q at all).
        private static Dictionary<ItemObject, int> StashOf(Settlement town, params ItemObject[] items)
        {
            var units = new Dictionary<ItemObject, int>();
            foreach (ItemObject item in items)
            {
                int count = 0;
                foreach (ItemRosterElement element in town.Stash)
                {
                    if (element.EquipmentElement.Item == item)
                    {
                        count += element.Amount;
                    }
                }

                units[item] = count;
            }

            return units;
        }

        // Units of the item in all stacks, flagged or not.
        private static int StashCount(ItemRoster roster, ItemObject item)
        {
            int count = 0;
            foreach (ItemRosterElement element in roster)
            {
                if (element.EquipmentElement.Item == item)
                {
                    count += element.Amount;
                }
            }

            return count;
        }

        private static void CheckContains(IScenarioContext ctx, string name, string log, string text)
        {
            bool found = log.IndexOf(text, StringComparison.Ordinal) >= 0;
            ctx.Check(name, found, "'" + text + "' in the run's log lines", found ? "found" : "missing");
        }

        private static void CheckAbsent(IScenarioContext ctx, string name, string log, string text)
        {
            bool found = log.IndexOf(text, StringComparison.Ordinal) >= 0;
            ctx.Check(name, !found, "no '" + text + "' in the run's log lines", found ? "found" : "none");
        }

        private static void CheckMatches(IScenarioContext ctx, string name, string log, string pattern, string expected)
        {
            bool found = Regex.IsMatch(log, pattern);
            ctx.Check(name, found, expected, found ? "found" : "missing");
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }
    }
}
