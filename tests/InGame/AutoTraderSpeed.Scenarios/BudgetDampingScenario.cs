using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader;
using AutoTrader.Trading;
using TaleWorlds.CampaignSystem;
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
    /// autotrader.budget-damping (SPEC-BUDGET-DAMPING, AC1): two AutoTrader runs in one visit to a town
    /// whose market lists livestock. The party starts with no livestock and 10 pack animals, buying
    /// livestock is on with the "manage herd" policy and a 10 % buy-back buffer. Run 1 may buy livestock only
    /// up to members - band - pack animals; run 2, with the same party, must not sell any of it (the old
    /// rules bought up to the party size and sold the excess again). The party gets <see cref="FixedTroops"/>
    /// first: the savegame's lone hero (1 member, band 1) leaves no room for livestock next to 10 pack
    /// animals. Food restocking is off: a large party has no food days left, and the restock pass would
    /// spend gold before the livestock is bought. MCM values, gold, party items, troops and the town's gold,
    /// market and stash are restored at the end; the campaign is never saved.
    /// </summary>
    public sealed class BudgetDampingScenario : IScenario
    {
        private const int PlayerGold = 50000;
        private const int PackAnimalCount = 10;
        private const int BufferPercent = 10;
        private const int FixedThresholdsIndex = 1;
        private const int ManageHerdIndex = 1;
        private const int MountManagementOffIndex = 0;

        // Highest buy threshold of the MCM range (0..200): the buy gate stays open. The sell threshold is the
        // highest of its range (0..300): a stack that reaches the price check is sold only at 3 times the
        // average price, which no market offers, so the ordinary price path can neither sell the livestock in
        // run 2 nor, with the loss floor off, hold it back. Only the herd rule can remove it from the party.
        private const int BuyThreshold = 200;
        private const int SellThreshold = 300;

        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const int SettleTicks = 30;
        private const double OpenTimeoutSeconds = 10;

        private const string CrashLogMarker = "Something terrible happened";
        private const string HerdSurplusMarker = "livestock herd surplus";
        private const string SellCheckPriceMarker = "[sell] CheckPrice";
        private const string SellPassMarker = "##### Selling #####";
        private const string BlockStartPrefix = "Found by key: ";
        private const string PriceBlockedMarker = "do not sell because price factor is less than sell threshold";

        public string Id => "autotrader.budget-damping";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            if (settings == null)
            {
                yield break;
            }

            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");
            if (trade == null)
            {
                yield break;
            }

            ItemObject packAnimal = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .FirstOrDefault(i => i.HorseComponent != null && i.HorseComponent.IsPackAnimal);
            ctx.Check("setup.pack-animal-item", packAnimal != null, "a pack animal item exists",
                packAnimal != null ? packAnimal.StringId : "none");
            if (packAnimal == null)
            {
                yield break;
            }

            // Foreign and at peace, and its market must list livestock for the party to buy.
            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s)
                && s.ItemRoster.NumberOfLivestockAnimals > 0);
            if (town == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player that lists livestock");
            }

            ctx.Log("trade town " + town.StringId + " (livestock on offer " + town.ItemRoster.NumberOfLivestockAnimals + ")");
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);

            int originalPricing = settings.PricingMode.SelectedIndex;
            int originalBuy = settings.BuyThreshold;
            int originalSell = settings.SellThreshold;
            bool originalBuyLivestock = settings.BuyLivestock;
            int originalPolicy = settings.LivestockPolicy.SelectedIndex;
            int originalBuffer = settings.TradeBufferPercent;
            int originalWages = settings.KeepWages;
            int originalMountMode = settings.MountManagement.SelectedIndex;
            bool originalReserve = settings.ReserveUpgradeMounts;
            bool originalBuyPack = settings.BuyPackAnimals;
            bool originalDebug = settings.DebugMode;
            bool originalResupply = settings.Resupply;
            bool originalNoLoss = settings.NoLossSales;
            FixedTroops troops = null;
            try
            {
                // The party size is the base of every figure below; do not depend on the savegame's.
                troops = FixedTroops.Add(FixedTroops.DefaultCount);
                ctx.Log("added " + troops.Added + " x " + troops.TroopId);

                // No wage reserve, so the gold the pass sees is the gold the scenario set. Mount management
                // off, no upgrade reserve and no pack-animal buying keep mounts and the herd out of the
                // plan, so the livestock cap below is exactly members - band - pack animals.
                settings.KeepWages = 0;
                settings.MountManagement.SelectedIndex = MountManagementOffIndex;
                settings.ReserveUpgradeMounts = false;
                settings.BuyPackAnimals = false;
                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.BuyThreshold = BuyThreshold;
                settings.SellThreshold = SellThreshold;
                settings.BuyLivestock = true;
                settings.LivestockPolicy.SelectedIndex = ManageHerdIndex;
                settings.TradeBufferPercent = BufferPercent;
                settings.DebugMode = true;
                settings.Resupply = false;
                // Loss floor off: with it on, run 2 held the sheep bought in run 1 ("[floor] Hold"), so the
                // herd rule was never the only thing between the sheep and a sale.
                settings.NoLossSales = false;
                AutoTraderMcmSettings.Apply();

                Hero.MainHero.ChangeHeroGold(PlayerGold - Hero.MainHero.Gold);
                SetAnimals(packAnimal);

                int members = MobileParty.MainParty.Party.NumberOfAllMembers;
                int band = TradeBuffer.Band(members, BufferPercent);
                int pack = CountPackAnimals();
                // Hand calculation: 50 troops and the hero are 51 members, the band is ceil(51 * 10 / 100) = 6
                // and there are 10 pack animals, so the cap is 51 - 6 - 10 = 35. The town lists 37 livestock
                // (36 sheep, 1 hog in the 20261213 run), run 1 buys up to the 35 of the budget, run 2 finds
                // herd 10 + 35 = 45 <= 51 members: nothing to sell and 51 - 6 - 10 - 35 = 0 left to buy.
                int cap = members - band - pack;
                ctx.Log("members " + members + ", band " + band + ", pack animals " + pack + " -> livestock cap " + cap);
                ctx.Check("setup.room-for-livestock", cap >= 1, "members - band - pack >= 1", "cap " + cap);
                if (cap < 1)
                {
                    yield break;
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                var run1 = new RunResult();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "run1", run1))
                {
                    yield return step;
                }

                if (!run1.Completed)
                {
                    yield break;
                }

                int livestock1 = MobileParty.MainParty.ItemRoster.NumberOfLivestockAnimals;
                ctx.Check("run1.bought-livestock", livestock1 > 0, "livestock bought", "livestock " + livestock1);
                ctx.Check("run1.within-cap", livestock1 <= cap, "livestock <= members - band - pack = " + cap,
                    "livestock " + livestock1);

                List<string> herdNames = LivestockNames();
                var run2 = new RunResult();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "run2", run2))
                {
                    yield return step;
                }

                if (!run2.Completed)
                {
                    yield break;
                }

                int livestock2 = MobileParty.MainParty.ItemRoster.NumberOfLivestockAnimals;
                ctx.Check("run2.no-livestock-sold", livestock2 >= livestock1, "livestock not lower than after run 1 (" + livestock1 + ")",
                    "livestock " + livestock2);
                ctx.Check("run2.within-cap", livestock2 <= cap, "livestock <= " + cap, "livestock " + livestock2);

                // The herd rule in isolation: run 2 never judged any livestock as surplus, and the price path
                // (threshold 300 %, loss floor off) was the one that turned the livestock down, so it cannot
                // have sold or held it. Without the second check the first would be vacuous if the stack
                // had never reached the sell decision.
                bool surplusLine = run2.Log.IndexOf(HerdSurplusMarker, StringComparison.Ordinal) >= 0;
                ctx.Check("run2.no-herd-surplus-line", !surplusLine, "no '" + HerdSurplusMarker + "' in run 2's log lines",
                    surplusLine ? "found" : "none");
                // The marker line carries no item name, so it is read per stack: the mod log prints one block per
                // item, from "Found by key: <name> == <key>" to a line of dashes. A livestock block of the sell
                // pass must show the price check and the price-factor line.
                List<List<string>> herdBlocks = SellPassBlocks(run2.Log).Where(b => herdNames.Contains(b.Key)).Select(b => b.Value).ToList();
                bool priceBlocked = herdBlocks.Any(b => b.Any(l => l.IndexOf(SellCheckPriceMarker, StringComparison.Ordinal) >= 0)
                    && b.Any(l => l.IndexOf(PriceBlockedMarker, StringComparison.Ordinal) >= 0));
                ctx.Check("run2.price-path-closed", priceBlocked,
                    "a livestock block of run 2's sell pass has '" + SellCheckPriceMarker + "' and '" + PriceBlockedMarker + "'",
                    herdBlocks.Count + " livestock block(s) for [" + string.Join(", ", herdNames) + "], "
                    + herdBlocks.Count(b => b.Any(l => l.IndexOf(PriceBlockedMarker, StringComparison.Ordinal) >= 0)) + " with the price-factor line");
                bool herdSurplusInBlock = SellPassBlocks(run2.Log).Any(b => herdNames.Contains(b.Key)
                    && b.Value.Any(l => l.IndexOf(HerdSurplusMarker, StringComparison.Ordinal) >= 0));
                ctx.Check("run2.no-herd-surplus-in-livestock-block", !herdSurplusInBlock,
                    "no '" + HerdSurplusMarker + "' inside a livestock block of the sell pass", herdSurplusInBlock ? "found" : "none");

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }
            finally
            {
                settings.PricingMode.SelectedIndex = originalPricing;
                settings.BuyThreshold = originalBuy;
                settings.SellThreshold = originalSell;
                settings.BuyLivestock = originalBuyLivestock;
                settings.LivestockPolicy.SelectedIndex = originalPolicy;
                settings.TradeBufferPercent = originalBuffer;
                settings.KeepWages = originalWages;
                settings.MountManagement.SelectedIndex = originalMountMode;
                settings.ReserveUpgradeMounts = originalReserve;
                settings.BuyPackAnimals = originalBuyPack;
                settings.DebugMode = originalDebug;
                settings.Resupply = originalResupply;
                settings.NoLossSales = originalNoLoss;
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

        // Names of the livestock stacks in the party (the log prints the item name in "Found by key: <name> == ...").
        private static List<string> LivestockNames()
        {
            var names = new List<string>();
            foreach (ItemRosterElement element in MobileParty.MainParty.ItemRoster)
            {
                ItemObject item = element.EquipmentElement.Item;
                if (item != null && item.HasHorseComponent && item.HorseComponent.IsLiveStock && element.Amount > 0)
                {
                    names.Add(item.Name.ToString());
                }
            }

            return names;
        }

        // The per-stack blocks after the "##### Selling #####" line: item name -> the block's lines. A block starts at
        // "Found by key: <name> == <key>" and ends at the next line of dashes (or the next start).
        private static List<KeyValuePair<string, List<string>>> SellPassBlocks(string log)
        {
            var blocks = new List<KeyValuePair<string, List<string>>>();
            int sell = log.IndexOf(SellPassMarker, StringComparison.Ordinal);
            if (sell < 0)
            {
                return blocks;
            }

            string name = null;
            List<string> lines = null;
            foreach (string raw in log.Substring(sell).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith(BlockStartPrefix, StringComparison.Ordinal))
                {
                    int end = line.LastIndexOf(" == ", StringComparison.Ordinal);
                    name = line.Substring(BlockStartPrefix.Length, (end > BlockStartPrefix.Length ? end : line.Length) - BlockStartPrefix.Length);
                    lines = new List<string>();
                    blocks.Add(new KeyValuePair<string, List<string>>(name, lines));
                }
                else if (line.Length >= 10 && line.All(c => c == '-'))
                {
                    name = null;
                    lines = null;
                }
                else if (lines != null)
                {
                    lines.Add(line);
                }
            }

            return blocks;
        }

        // Removes all livestock, pack animals and riding mounts (they would count as kept spares or
        // upgrade reserve), then adds PackAnimalCount pack animals. The backup restores them.
        private static void SetAnimals(ItemObject packAnimal)
        {
            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            var remove = new List<ItemRosterElement>();
            foreach (ItemRosterElement element in roster)
            {
                ItemObject item = element.EquipmentElement.Item;
                if (item != null && item.HorseComponent != null)
                {
                    remove.Add(element);
                }
            }

            foreach (ItemRosterElement element in remove)
            {
                roster.AddToCounts(element.EquipmentElement, -element.Amount);
            }

            roster.AddToCounts(packAnimal, PackAnimalCount);
        }

        private static int CountPackAnimals()
        {
            int count = 0;
            foreach (ItemRosterElement element in MobileParty.MainParty.ItemRoster)
            {
                ItemObject item = element.EquipmentElement.Item;
                if (item != null && item.HorseComponent != null && item.HorseComponent.IsPackAnimal)
                {
                    count += element.Amount;
                }
            }

            return count;
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        private sealed class RunResult
        {
            public bool Completed;
            public string Log = string.Empty;
        }

        // One AutoTrader run through TradeBehavior directly (AT-1 covers the menu wiring), closed with Done.
        private static IEnumerable<ScenarioStep> RunTrade(IScenarioContext ctx, TradeBehavior trade, string phase, RunResult result)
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
            result.Log = ModLogFile.ReadSince(logOffset);
            result.Completed = true;
        }
    }
}
