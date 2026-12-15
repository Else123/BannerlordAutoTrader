using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader;
using Helpers;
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
    /// autotrader.stash-cancel: T-0609. The warehouse deposit moves goods past InventoryLogic, so a Reset or
    /// Cancel of the trade screen (which restores the party roster from the screen's opening snapshot) used to
    /// leave the goods in the party AND in the stash. The mod now takes the run's deposits back out of the stash
    /// on <c>InventoryLogic.AfterReset</c>, once.
    ///
    /// Setup as in autotrader.warehouse-storage, reduced to one control good C: the nearest foreign town at peace is
    /// owned by setting <c>Town.OwnerClan</c>, the merchant has 0 gold (every sellable good is gold-blocked and
    /// stored), warehouse mode "store what the merchant cannot afford", loss floor and quest protection off. The
    /// stash is seeded with <see cref="SeedStash"/> units of C, so an undo that removes too much (a second Reset)
    /// shows as a stash below its starting count. All figures are per item over the whole party and the whole
    /// stash, so any other good the run stores is covered as well. One town visit, five runs:
    /// A Cancel (<c>a.*</c>, <c>stash-cancel.sum-unchanged</c>, <c>stash-cancel.stash-rolled-back</c>),
    /// B Reset twice, then Cancel (<c>stash-cancel.reset-twice</c>), C Done (<c>stash-cancel.done-keeps</c>),
    /// D a new screen after C, closed with Cancel: it must not undo C's deposits (<c>stash-cancel.reopen-keeps</c>),
    /// E store, then <c>InventoryLogic.SlaughterItem</c> on a party animal (vanilla then takes a new snapshot that no
    /// longer holds the stored goods), then Reset: the deposits must stay in the stash and out of the party
    /// (<c>stash-cancel.resnapshot-keeps</c>).
    /// The finally block restores the owner, MCM values and (through TradeStateBackup) gold, party, stash, market and
    /// purchase records; the campaign is never saved.
    /// </summary>
    public sealed class WarehouseStashCancelScenario : IScenario
    {
        private const int ControlCount = 20;
        private const int ExtraCount = 9;
        private const int SeedStash = 7;
        private const int PlayerGold = 50000;
        private const int FixedThresholdsIndex = 1;
        private const int NearbyTownsIndex = 0;
        private const int SellThreshold = 0;
        private const int MountManagementOffIndex = 0;
        private const int HardwoodSupplyOffIndex = 0;
        private const int ScreenTicks = 30;
        private const int SettleTicks = 5;
        private const double OpenTimeoutSeconds = 10;
        private const string CrashLogMarker = "Something terrible happened";

        private const int SlaughterCount = 3;

        private static readonly string[] PlainCandidates = { "pottery", "clay", "tools", "cotton", "wool", "salt" };

        public string Id => "autotrader.stash-cancel";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");
            if (settings == null || trade == null)
            {
                yield break;
            }

            Settlement town = TownFixture.FindTown(s => s.OwnerClan != null && s.OwnerClan != Clan.PlayerClan && s.OwnerClan.Leader != null
                && TownFixture.IsAtPeaceWithPlayer(s));
            ctx.Check("setup.town", town != null, "a foreign town at peace with the player", town != null ? town.StringId : "none");
            if (town == null)
            {
                yield break;
            }

            ctx.Log("trade town " + town.StringId + " (owner " + town.OwnerClan.StringId + ", gold " + town.Town.Gold + ")");
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);
            Clan originalOwner = town.Town.OwnerClan;

            int originalPricing = settings.PricingMode.SelectedIndex;
            int originalScan = settings.ScanMode.SelectedIndex;
            int originalSell = settings.SellThreshold;
            bool originalDebug = settings.DebugMode;
            bool originalBuyGoods = settings.BuyGoods;
            bool originalSellGoods = settings.SellGoods;
            bool originalNoLoss = settings.NoLossSales;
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
            try
            {
                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.ScanMode.SelectedIndex = NearbyTownsIndex;
                settings.SellThreshold = SellThreshold;
                settings.DebugMode = true;
                settings.SellGoods = true;
                // No purchases of any kind: a purchase would refill the merchant's purse or change the counts.
                settings.BuyGoods = false;
                settings.MountManagement.SelectedIndex = MountManagementOffIndex;
                settings.ReserveUpgradeMounts = false;
                settings.BuyPackAnimals = false;
                settings.BuyLivestock = false;
                settings.BuyWeapons = false;
                settings.BuyArmor = false;
                settings.BuyConsumables = false;
                settings.HardwoodSupply.SelectedIndex = HardwoodSupplyOffIndex;
                // No loss floor and no quest filter: the only blocker of the sale is the empty purse.
                settings.NoLossSales = false;
                settings.ProtectQuestGoods = false;
                settings.Resupply = false;
                settings.WarehouseMode.SelectedIndex = AutoTraderConfig.WarehouseDeposit;
                AutoTraderMcmSettings.Apply();
                ctx.Check("setup.config", AutoTraderConfig.SellThresholdValue == SellThreshold && !AutoTraderConfig.SimpleTradingAI
                        && AutoTraderConfig.DebugMode && !AutoTraderConfig.NoLossSalesValue
                        && AutoTraderConfig.WarehouseModeValue == AutoTraderConfig.WarehouseDeposit,
                    "fixed thresholds, sell " + SellThreshold + ", debug, loss floor off, warehouse mode deposit",
                    (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds") + ", sell " + AutoTraderConfig.SellThresholdValue
                        + ", debug " + AutoTraderConfig.DebugMode + ", floor " + AutoTraderConfig.NoLossSalesValue
                        + ", warehouse " + AutoTraderConfig.WarehouseModeValue);

                Hero.MainHero.ChangeHeroGold(PlayerGold - Hero.MainHero.Gold);
                town.Town.ChangeGold(-town.Town.Gold);
                town.Town.OwnerClan = Clan.PlayerClan;
                bool owned = town.OwnerClan == Clan.PlayerClan;
                ctx.Check("setup.owned", owned, town.StringId + " owned by the player clan", town.OwnerClan == null ? "nobody" : town.OwnerClan.StringId);
                if (!owned)
                {
                    yield break;
                }

                ItemObject control = PlainCandidates
                    .Select(id => MBObjectManager.Instance.GetObject<ItemObject>(id))
                    .FirstOrDefault(item => item != null && LossFloorScenario.IsPlainTradeGood(item));
                ctx.Check("setup.control-good", control != null, "a plain trade good of " + string.Join("/", PlainCandidates),
                    control != null ? control.StringId : "none");
                if (control == null)
                {
                    yield break;
                }

                party.AddToCounts(control, ControlCount - Count(party, control));
                town.Stash.AddToCounts(control, SeedStash - Count(town.Stash, control));

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                // ---- A: store, then Cancel ---------------------------------------------------------------
                Dictionary<string, int> partyBefore = Units(party);
                Dictionary<string, int> stashBefore = Units(town.Stash);
                var run = new TradeRun();
                foreach (ScenarioStep step in OpenAndTrade(ctx, trade, "a", run))
                {
                    yield return step;
                }

                if (!run.Opened)
                {
                    yield break;
                }

                int stored = Count(town.Stash, control) - stashBefore[control.StringId];
                ctx.Check("a.stored", stored == ControlCount && Count(party, control) == 0,
                    ControlCount + " " + control.StringId + " moved from the party to the stash",
                    stored + " added to the stash, " + Count(party, control) + " left in the party");
                foreach (ScenarioStep step in Close(ctx, "a", true))
                {
                    yield return step;
                }

                if (stored != ControlCount)
                {
                    yield break;
                }

                CheckRolledBack(ctx, "stash-cancel", party, town.Stash, partyBefore, stashBefore);
                string logA = ModLogFile.ReadSince(run.LogOffset);
                bool undoneLogged = logA.IndexOf("[warehouse] undone " + ControlCount + "x", StringComparison.Ordinal) >= 0;
                ctx.Check("stash-cancel.log-undone", undoneLogged, "'[warehouse] undone " + ControlCount + "x' in the run's log lines",
                    undoneLogged ? "found" : "missing");

                // ---- B: store, Reset twice, then Cancel ----------------------------------------------------
                partyBefore = Units(party);
                stashBefore = Units(town.Stash);
                run = new TradeRun();
                foreach (ScenarioStep step in OpenAndTrade(ctx, trade, "b", run))
                {
                    yield return step;
                }

                if (!run.Opened)
                {
                    yield break;
                }

                ctx.Check("b.stored", Count(town.Stash, control) - stashBefore[control.StringId] == ControlCount && Count(party, control) == 0,
                    ControlCount + " " + control.StringId + " moved from the party to the stash",
                    (Count(town.Stash, control) - stashBefore[control.StringId]) + " added to the stash, " + Count(party, control) + " left in the party");

                InventoryLogic logic = InventoryScreenHelper.GetActiveInventoryState().InventoryLogic;
                logic.Reset(false);
                bool afterFirst = Same(Units(party), partyBefore) && Same(Units(town.Stash), stashBefore);
                logic.Reset(false);
                bool afterSecond = Same(Units(party), partyBefore) && Same(Units(town.Stash), stashBefore);
                foreach (ScenarioStep step in Close(ctx, "b", true))
                {
                    yield return step;
                }

                bool afterCancel = Same(Units(party), partyBefore) && Same(Units(town.Stash), stashBefore);
                ctx.Check("stash-cancel.reset-twice", afterFirst && afterSecond && afterCancel,
                    "party and stash as before the screen after Reset, Reset again and Cancel (the stash keeps its " + SeedStash + " seeded units)",
                    "after first Reset " + afterFirst + ", after second " + afterSecond + ", after Cancel " + afterCancel
                        + "; stash " + Count(town.Stash, control) + " of " + control.StringId);

                // ---- C: store, Done ----------------------------------------------------------------------
                stashBefore = Units(town.Stash);
                run = new TradeRun();
                foreach (ScenarioStep step in OpenAndTrade(ctx, trade, "c", run))
                {
                    yield return step;
                }

                if (!run.Opened)
                {
                    yield break;
                }

                foreach (ScenarioStep step in Close(ctx, "c", false))
                {
                    yield return step;
                }

                int keptInStash = Count(town.Stash, control) - stashBefore[control.StringId];
                int inParty = Count(party, control);
                ctx.Check("stash-cancel.done-keeps", keptInStash == ControlCount && inParty == 0,
                    ControlCount + " " + control.StringId + " added to the stash and none in the party after Done",
                    keptInStash + " added to the stash, " + inParty + " in the party");

                // ---- D: a later screen must not undo C ---------------------------------------------------
                party.AddToCounts(control, ExtraCount);
                partyBefore = Units(party);
                stashBefore = Units(town.Stash);
                run = new TradeRun();
                foreach (ScenarioStep step in OpenAndTrade(ctx, trade, "d", run))
                {
                    yield return step;
                }

                if (!run.Opened)
                {
                    yield break;
                }

                foreach (ScenarioStep step in Close(ctx, "d", true))
                {
                    yield return step;
                }

                bool kept = Same(Units(party), partyBefore) && Same(Units(town.Stash), stashBefore)
                    && Count(town.Stash, control) == SeedStash + ControlCount;
                ctx.Check("stash-cancel.reopen-keeps", kept,
                    "after Cancel of a later screen the stash still holds " + (SeedStash + ControlCount) + " " + control.StringId + " and the party " + ExtraCount,
                    "stash " + Count(town.Stash, control) + ", party " + Count(party, control));

                // ---- E: store, then the screen takes a new snapshot (slaughter), then Reset ---------------
                // SlaughterItem and DonateItem are the only InventoryLogic calls that run SetCurrentStateAsInitial;
                // slaughter has no side effect outside the rosters (donating would give troop XP).
                ItemObject animal = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                    .Where(item => item.HasHorseComponent && item.HorseComponent.MeatCount > 0)
                    .OrderBy(item => item.Value)
                    .FirstOrDefault();
                ctx.Check("setup.animal", animal != null, "an item with a horse component and meat", animal != null ? animal.StringId : "none");
                if (animal != null)
                {
                    party.AddToCounts(control, ExtraCount - Count(party, control));
                    stashBefore = Units(town.Stash);
                    run = new TradeRun();
                    foreach (ScenarioStep step in OpenAndTrade(ctx, trade, "e", run))
                    {
                        yield return step;
                    }

                    if (!run.Opened)
                    {
                        yield break;
                    }

                    int storedE = Count(town.Stash, control) - stashBefore[control.StringId];
                    ctx.Check("e.stored", storedE == ExtraCount && Count(party, control) == 0,
                        ExtraCount + " " + control.StringId + " moved from the party to the stash",
                        storedE + " added to the stash, " + Count(party, control) + " left in the party");

                    // The animal comes after the run, so the run cannot have stored it.
                    party.AddToCounts(animal, SlaughterCount);
                    int animalIndex = party.FindIndexOfItem(animal);
                    InventoryLogic logicE = InventoryScreenHelper.GetActiveInventoryState().InventoryLogic;
                    logicE.SlaughterItem(party.GetElementCopyAtIndex(animalIndex));
                    int animalAfterSlaughter = Count(party, animal);
                    Dictionary<string, int> partyAfterSlaughter = Units(party);
                    Dictionary<string, int> stashAfterRun = Units(town.Stash);
                    logicE.Reset(false);
                    bool partyAsSnapshot = Same(Units(party), partyAfterSlaughter);
                    bool stashKept = Same(Units(town.Stash), stashAfterRun);
                    ctx.Check("stash-cancel.resnapshot-keeps",
                        partyAsSnapshot && stashKept && animalAfterSlaughter == SlaughterCount - 1
                            && Count(party, control) == 0 && Count(town.Stash, control) == stashBefore[control.StringId] + ExtraCount,
                        "after slaughter and Reset the party is the new snapshot (" + control.StringId + " 0, " + animal.StringId + " " + (SlaughterCount - 1)
                            + ") and the stash keeps the run's " + ExtraCount + " (party + stash of " + control.StringId + " unchanged)",
                        "party as snapshot " + partyAsSnapshot + ", stash kept " + stashKept + ", " + animal.StringId + " " + animalAfterSlaughter
                            + ", party " + control.StringId + " " + Count(party, control) + ", stash " + control.StringId + " " + Count(town.Stash, control));
                    foreach (ScenarioStep step in Close(ctx, "e", true))
                    {
                        yield return step;
                    }
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("town.left", outside, "no encounter, party outside any settlement", outside ? "outside" : "still inside");
            }
            finally
            {
                settings.PricingMode.SelectedIndex = originalPricing;
                settings.ScanMode.SelectedIndex = originalScan;
                settings.SellThreshold = originalSell;
                settings.DebugMode = originalDebug;
                settings.BuyGoods = originalBuyGoods;
                settings.SellGoods = originalSellGoods;
                settings.NoLossSales = originalNoLoss;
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
            }
        }

        /// <summary>One trade run: whether its screen opened and where its log lines start.</summary>
        private sealed class TradeRun
        {
            public bool Opened;
            public long LogOffset;
        }

        // Runs AutoTrader and leaves the screen open for the caller to Reset, Cancel or finish.
        private static IEnumerable<ScenarioStep> OpenAndTrade(IScenarioContext ctx, TradeBehavior trade, string phase, TradeRun run)
        {
            run.LogOffset = ModLogFile.Length();
            trade.AutoTradeGoodsConsequence(null);

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(run.LogOffset), OpenTimeoutSeconds,
                phase + ": inventory screen open or '" + CrashLogMarker + "' logged");

            bool crashed = HasCrashSince(run.LogOffset);
            ctx.Check(phase + ".no-crash", !crashed, "no '" + CrashLogMarker + "'", crashed ? "found" : "none");
            run.Opened = ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-opened", run.Opened, "inventory state active", run.Opened ? "open" : "not open");
            if (run.Opened)
            {
                // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
                yield return ScenarioStep.Ticks(ScreenTicks);
            }
        }

        private static IEnumerable<ScenarioStep> Close(IScenarioContext ctx, string phase, bool cancel)
        {
            foreach (ScenarioStep step in ScreenFixture.CloseInventory(cancel))
            {
                yield return step;
            }

            bool closed = !ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-closed", closed, "no inventory state", closed ? "closed" : "still open");
            yield return ScenarioStep.Ticks(SettleTicks);
        }

        // Party and stash back at their figures before the screen, per item.
        private static void CheckRolledBack(IScenarioContext ctx, string prefix, ItemRoster party, ItemRoster stash,
            Dictionary<string, int> partyBefore, Dictionary<string, int> stashBefore)
        {
            Dictionary<string, int> partyNow = Units(party);
            Dictionary<string, int> stashNow = Units(stash);

            string stashDiff = Diff(stashBefore, stashNow);
            ctx.Check(prefix + ".stash-rolled-back", stashDiff.Length == 0,
                "stash holds none of this run's deposits after Cancel (every item as before the screen)", stashDiff.Length == 0 ? "ok" : stashDiff);

            string partyDiff = Diff(partyBefore, partyNow);
            Dictionary<string, int> sumBefore = Sum(partyBefore, stashBefore);
            Dictionary<string, int> sumNow = Sum(partyNow, stashNow);
            string sumDiff = Diff(sumBefore, sumNow);
            ctx.Check(prefix + ".sum-unchanged", sumDiff.Length == 0 && partyDiff.Length == 0,
                "party + stash per item as before the screen (no duplication, no loss), party back as before",
                sumDiff.Length == 0 && partyDiff.Length == 0 ? "ok" : "sum: " + sumDiff + "; party: " + partyDiff);
        }

        private static Dictionary<string, int> Sum(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            var sum = new Dictionary<string, int>(a);
            foreach (KeyValuePair<string, int> entry in b)
            {
                int have;
                sum[entry.Key] = (sum.TryGetValue(entry.Key, out have) ? have : 0) + entry.Value;
            }

            return sum;
        }

        private static bool Same(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            return Diff(a, b).Length == 0;
        }

        // "item: expected -> actual" for every item whose figures differ; empty when equal.
        private static string Diff(Dictionary<string, int> expected, Dictionary<string, int> actual)
        {
            var lines = new List<string>();
            foreach (string key in expected.Keys.Union(actual.Keys))
            {
                int e;
                int a;
                expected.TryGetValue(key, out e);
                actual.TryGetValue(key, out a);
                if (e != a)
                {
                    lines.Add(key + ": " + e + " -> " + a);
                }
            }

            return string.Join(", ", lines.ToArray());
        }

        // Units per item id, any modifier or quest flag.
        private static Dictionary<string, int> Units(ItemRoster roster)
        {
            var units = new Dictionary<string, int>();
            foreach (ItemRosterElement element in roster)
            {
                if (element.EquipmentElement.Item == null || element.Amount <= 0)
                {
                    continue;
                }

                string id = element.EquipmentElement.Item.StringId;
                int have;
                units[id] = (units.TryGetValue(id, out have) ? have : 0) + element.Amount;
            }

            return units;
        }

        private static int Count(ItemRoster roster, ItemObject item)
        {
            int have;
            return Units(roster).TryGetValue(item.StringId, out have) ? have : 0;
        }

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

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }
    }
}
