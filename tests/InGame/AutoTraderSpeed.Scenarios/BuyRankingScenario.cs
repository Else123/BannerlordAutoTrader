using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader;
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
    /// autotrader.buy-ranking: the buy pass lists its candidates by purpose tier, then by profit per
    /// share of the remaining gold and cargo space, and logs the score and the scarcer resource of each
    /// (the "[rank]" lines of the mod log). Phase A has little gold (a fraction of the cargo room) and no
    /// cargo goods, so the resale candidates must be gold-bound; phase B has plenty of gold and a cargo
    /// filled to just under the quota, so they must be capacity-bound. In both, the resale candidates must
    /// be listed by descending score. The party gets <see cref="FixedTroops"/> first: the savegame's lone
    /// hero has a cargo capacity of 30, where every trade good (weight 10) is capacity-bound whatever the
    /// gold. Food restocking is off: with a large party the food days drop below the reserve, and the
    /// restock pass would spend the phase's gold and cargo room before the pass under test. Runs the trade
    /// through TradeBehavior directly (the menu wiring is covered by autotrader.town-trade). MCM values,
    /// gold, party items, troops and the town's gold, market and stash are restored at the end; the
    /// campaign is never saved.
    /// </summary>
    public sealed class BuyRankingScenario : IScenario
    {
        private const string BallastItemId = "iron";
        // Phase A gold as a fraction of the cargo room: a candidate is gold-bound when
        // price / gold > weight / room, which with gold = room / 4 means price > weight / 4.
        private const int GoldBoundRoomDivisor = 4;

        // Smallest cargo room phase A means anything at: several goods of weight 10 must fit.
        private const float MinCargoRoom = 100f;
        private const int CapacityBoundGold = 50000;
        private const int FixedThresholdsIndex = 1;
        private const int BuyThreshold = 150;
        private const int MinResaleCandidates = 3;

        // Weight left below the quota in phase B; small against the capacity, large against one unit.
        private const float QuotaMargin = 5f;

        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const double OpenTimeoutSeconds = 10;

        private const string CandidateMarker = "[rank] score=";
        private const string PassEndMarker = "[rank] pass end";
        private const string CrashLogMarker = "Something terrible happened";

        public string Id => "autotrader.buy-ranking";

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
            ItemObject ballast = MBObjectManager.Instance.GetObject<ItemObject>(BallastItemId);
            ctx.Check("setup.ballast", ballast != null && ballast.Weight > 0f, BallastItemId + " exists and weighs something",
                ballast != null ? ballast.Weight.ToString() : "not found");
            if (trade == null || ballast == null || ballast.Weight <= 0f)
            {
                yield break;
            }

            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            if (town == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            ctx.Log("trade town " + town.StringId + " (gold " + town.Town.Gold + ")");
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);

            int originalPricing = settings.PricingMode.SelectedIndex;
            int originalBuy = settings.BuyThreshold;
            int originalWages = settings.KeepWages;
            bool originalDebug = settings.DebugMode;
            bool originalNoLoss = settings.NoLossSales;
            bool originalResupply = settings.Resupply;
            FixedTroops troops = null;
            try
            {
                // The party size decides capacity, members and food days; do not depend on the savegame's.
                troops = FixedTroops.Add(FixedTroops.DefaultCount);
                ctx.Log("added " + troops.Added + " x " + troops.TroopId + ", members " + MobileParty.MainParty.Party.NumberOfAllMembers
                    + ", capacity " + MobileParty.MainParty.InventoryCapacity);

                // A high buy threshold lets nearly every good pass the price gate, so the town's own
                // price level does not decide how many candidates there are. No wage reserve, so the
                // gold the pass sees is the gold the scenario set.
                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.BuyThreshold = BuyThreshold;
                settings.KeepWages = 0;
                settings.DebugMode = true;
                // The pass may sell between its buy rounds; keep the loss floor out of the way.
                settings.NoLossSales = false;
                settings.Resupply = false;
                AutoTraderMcmSettings.Apply();

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                // Phase A: little gold, no cargo goods. Gold is the scarce resource by construction: the
                // gold is a fraction of the cargo room, both read from the party as it is.
                // Hand calculation, party of 51 healthy members and no perks: capacity 10 + 51 * 20 = 1030,
                // quota 90 % -> room 927 with an empty cargo, gold 927 / 4 = 231. The mod weighs
                // price / 231 against weight / 927: jewelry (448, weight 10) 1.94 vs 0.011, the cheapest
                // listed good (grain, 14, weight 10) 0.061 vs 0.011. Gold-bound means price > weight / 4 = 2.5,
                // so every resale candidate is. Perks only raise the capacity and with it the gold.
                ClearCargoGoods(MobileParty.MainParty.ItemRoster);
                float roomA = QuotaRoom();
                ctx.Check("setup.cargo-room", roomA >= MinCargoRoom, "cargo room of at least " + MinCargoRoom,
                    roomA.ToString());
                if (roomA < MinCargoRoom)
                {
                    yield break;
                }

                int goldA = Math.Max(1, (int)(roomA / GoldBoundRoomDivisor));
                Hero.MainHero.ChangeHeroGold(goldA - Hero.MainHero.Gold);
                ctx.Log("phase A gold " + Hero.MainHero.Gold + ", capacity " + MobileParty.MainParty.InventoryCapacity
                    + ", weight " + MobileParty.MainParty.TotalWeightCarried + ", room " + roomA);
                foreach (ScenarioStep step in RunPhase(ctx, trade, "A", ScarceResourceName.Gold))
                {
                    yield return step;
                }

                // Phase B: plenty of gold, cargo filled to just under the quota.
                // Hand calculation as in phase A: room 927, minus the margin 5 -> 92 iron (weight 920), 7 left
                // (5 to 15 whatever the capacity). Capacity-bound means price / 50000 < weight / left, i.e.
                // price < 50000 * 10 / 7: every good. The room left stays positive, so the ranking is not skipped.
                ClearCargoGoods(MobileParty.MainParty.ItemRoster);
                Hero.MainHero.ChangeHeroGold(CapacityBoundGold - Hero.MainHero.Gold);
                float room = QuotaRoom() - QuotaMargin;
                int ballastCount = Math.Max(0, (int)(room / ballast.Weight));
                MobileParty.MainParty.ItemRoster.AddToCounts(ballast, ballastCount);
                ctx.Log("phase B ballast " + ballastCount + " x " + BallastItemId + ", weight "
                    + MobileParty.MainParty.TotalWeightCarried + " of capacity " + MobileParty.MainParty.InventoryCapacity);
                foreach (ScenarioStep step in RunPhase(ctx, trade, "B", ScarceResourceName.Capacity))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }
            finally
            {
                settings.PricingMode.SelectedIndex = originalPricing;
                settings.BuyThreshold = originalBuy;
                settings.KeepWages = originalWages;
                settings.DebugMode = originalDebug;
                settings.NoLossSales = originalNoLoss;
                settings.Resupply = originalResupply;
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup. The restore
                // also takes the ballast out of the party.
                TownFixture.LeaveTownNow();
                backup.RestoreAndCheck(ctx);
                if (troops != null)
                {
                    ctx.Log(troops.Remove());
                }
            }
        }

        // The cargo room the mod's buy pass starts with (AutoTraderLogic.UpdateAvailableInventoryCapacity):
        // the share of the capacity it may fill, minus the weight carried.
        private static float QuotaRoom()
        {
            return MobileParty.MainParty.InventoryCapacity * (AutoTraderConfig.UseInventorySpaceValue / 100f)
                - MobileParty.MainParty.TotalWeightCarried;
        }

        // Removes every stack except animals: they carry the cargo quota, so without them the
        // capacity would drop and the phase could end up capacity-bound instead of gold-bound.
        private static void ClearCargoGoods(ItemRoster roster)
        {
            var goods = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement element = roster.GetElementCopyAtIndex(i);
                if (element.EquipmentElement.Item != null && !element.EquipmentElement.Item.IsAnimal)
                {
                    goods.Add(new KeyValuePair<EquipmentElement, int>(element.EquipmentElement, element.Amount));
                }
            }
            foreach (KeyValuePair<EquipmentElement, int> good in goods)
            {
                roster.AddToCounts(good.Key, -good.Value);
            }
        }

        private static IEnumerable<ScenarioStep> RunPhase(IScenarioContext ctx, TradeBehavior trade, string phase, string expectedDominant)
        {
            long logOffset = ModLogFile.Length();
            trade.AutoTradeGoodsConsequence(null);

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                "inventory screen open or '" + CrashLogMarker + "' logged");

            bool crashed = HasCrashSince(logOffset);
            ctx.Check(phase + ".no-crash", !crashed, "no '" + CrashLogMarker + "'", crashed ? "found" : "none");
            bool opened = ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-opened", opened, "inventory state active", opened ? "open" : "not open");
            if (opened)
            {
                yield return ScenarioStep.Ticks(ScreenTicks);
                foreach (ScenarioStep step in ScreenFixture.CloseInventory(true))
                {
                    yield return step;
                }
            }

            string log = ModLogFile.ReadSince(logOffset);
            List<RankLine> resale = FindProfitPass(log);

            // The scenario needs a town that offers enough resale goods; say so instead of passing vacuously.
            ctx.Check(phase + ".resale-candidates", resale.Count >= MinResaleCandidates,
                "a pass with at least " + MinResaleCandidates + " resale candidates",
                resale.Count + " in the best pass");
            if (resale.Count < MinResaleCandidates)
            {
                yield break;
            }

            bool descending = true;
            for (int i = 1; i < resale.Count; i++)
            {
                descending &= resale[i - 1].Score >= resale[i].Score;
            }
            ctx.Check(phase + ".descending", descending, "resale candidates by descending score",
                string.Join(", ", resale.Select(r => r.Score.ToString("0.##"))));

            int matching = resale.Count(r => r.Dominant == expectedDominant);
            ctx.Check(phase + ".dominant", matching * 2 > resale.Count && resale[0].Dominant == expectedDominant,
                "most candidates (and the first) " + expectedDominant + "-bound",
                matching + " of " + resale.Count + " " + expectedDominant + ", first " + resale[0].Dominant);

            ctx.Check(phase + ".pass-end", log.IndexOf(PassEndMarker, StringComparison.Ordinal) >= 0,
                "'" + PassEndMarker + "' line logged", "see mod log");
        }

        // The mod writes the ranked candidates of one pass, then the pass-end line. The first pass with
        // the most resale candidates is the profit pass (the restock pass lists far fewer).
        private static List<RankLine> FindProfitPass(string log)
        {
            var best = new List<RankLine>();
            var current = new List<RankLine>();
            foreach (string line in log.Split('\n'))
            {
                if (line.IndexOf(CandidateMarker, StringComparison.Ordinal) >= 0)
                {
                    RankLine parsed = RankLine.Parse(line);
                    if (parsed != null && parsed.Purpose == "None")
                    {
                        current.Add(parsed);
                    }
                }
                else if (line.IndexOf(PassEndMarker, StringComparison.Ordinal) >= 0)
                {
                    if (current.Count > best.Count)
                    {
                        best = current;
                    }
                    current = new List<RankLine>();
                }
            }
            return best;
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        private static class ScarceResourceName
        {
            public const string Gold = "Gold";
            public const string Capacity = "Capacity";
        }

        private sealed class RankLine
        {
            public float Score;
            public string Dominant;
            public string Purpose;

            // " - [rank] score=<s> dominant=<d> purpose=<p> key=<k>"; the score is written with the
            // game's current culture, so it is read back with it.
            public static RankLine Parse(string line)
            {
                string tail = line.Substring(line.IndexOf(CandidateMarker, StringComparison.Ordinal) + CandidateMarker.Length);
                string[] parts = tail.Trim().Split(' ');
                float score;
                if (parts.Length < 3 || !float.TryParse(parts[0], out score))
                {
                    return null;
                }
                return new RankLine
                {
                    Score = score,
                    Dominant = parts[1].Replace("dominant=", string.Empty),
                    Purpose = parts[2].Replace("purpose=", string.Empty)
                };
            }
        }
    }
}
