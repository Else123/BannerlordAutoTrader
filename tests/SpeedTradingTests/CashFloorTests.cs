using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The cash floor rules of SPEC-CASH-FLOOR.md (T-0628).</summary>
    public class CashFloorTests
    {
        private static ReleaseCandidate Stack(string key, int price, int paid, float weight = 1f)
        {
            return new ReleaseCandidate(key, price, paid, weight);
        }

        private static string[] Keys(IEnumerable<ReleaseCandidate> list)
        {
            return list.Select(c => c.StackKey).ToArray();
        }

        // --- C = W + F ------------------------------------------------------

        [Theory]
        [InlineData(5, 4.0, 10, 0)]     // the grain lasts the reserve days: nothing missing
        [InlineData(9, 4.0, 10, 0)]     // more than needed
        [InlineData(3, 4.0, 10, 80)]    // 2 days x 4 per day x 10
        [InlineData(0, 2.0, 12, 120)]   // 5 x 2 x 12
        [InlineData(4, 1.5, 7, 11)]     // 10.5 rounds up
        [InlineData(2, 0.0, 10, 0)]     // no daily use known
        [InlineData(2, 4.0, 0, 0)]      // merchant sells no food
        public void FoodNeed_IsMissingGrainDaysTimesUseTimesGrainPrice(int grainDays, double use, int price, int expected)
        {
            Assert.Equal(expected, CashFloor.FoodNeed(5, grainDays, use, price));
        }

        [Fact]
        public void Floor_IsWagesPlusFood()
        {
            Assert.Equal(180, CashFloor.Compute(120, 60));
            Assert.Equal(120, CashFloor.Compute(120, 0));
            Assert.Equal(0, CashFloor.Compute(0, 0));
        }

        [Fact]
        public void Floor_NeverNegativeAndSaturates()
        {
            Assert.Equal(0, CashFloor.Compute(-5, -5));
            Assert.Equal(int.MaxValue, CashFloor.Compute(int.MaxValue, 100));
            Assert.Equal(int.MaxValue, CashFloor.FoodNeed(5, 0, 1e12, 1000));
        }

        // --- bands ----------------------------------------------------------

        [Theory]
        [InlineData(0, CashBand.Short)]
        [InlineData(99, CashBand.Short)]
        [InlineData(100, CashBand.Recovering)]   // C itself is not Short
        [InlineData(199, CashBand.Recovering)]
        [InlineData(200, CashBand.Comfortable)]  // 2C itself is Comfortable
        [InlineData(50000, CashBand.Comfortable)]
        public void Bands_AtTheBoundaries(int gold, CashBand expected)
        {
            Assert.Equal(expected, CashFloor.BandOf(gold, 100));
        }

        [Fact]
        public void ZeroFloor_IsComfortableFromZeroGold()
        {
            Assert.Equal(CashBand.Comfortable, CashFloor.BandOf(0, 0));
        }

        [Fact]
        public void Release_NeedsTheSwitchAndShortGold()
        {
            Assert.True(CashFloor.ReleaseNeeded(true, 99, 0, 100));
            Assert.False(CashFloor.ReleaseNeeded(true, 100, 0, 100));
            Assert.False(CashFloor.ReleaseNeeded(false, 0, 0, 100));
            Assert.False(CashFloor.ReleaseGoalReached(199, 100));
            Assert.True(CashFloor.ReleaseGoalReached(200, 100));
        }

        // --- release order --------------------------------------------------

        [Fact]
        public void ReleaseOrder_SmallestRelativeLossFirst()
        {
            var order = CashFloor.ReleaseOrder(new[]
            {
                Stack("heavyLoss", 50, 100),     // 50 %
                Stack("noRecord", 80, 0),        // 0 % (no purchase record)
                Stack("profit", 120, 100),       // 0 % (sells above cost)
                Stack("smallLoss", 90, 100)      // 10 %
            });

            // Zero-loss stacks first (the dearer per weight before the other), then by growing loss.
            Assert.Equal(new[] { "profit", "noRecord", "smallLoss", "heavyLoss" }, Keys(order));
        }

        [Fact]
        public void ReleaseOrder_TiesByHigherPricePerWeight()
        {
            var order = CashFloor.ReleaseOrder(new[]
            {
                Stack("bulky", 100, 0, 10f),   // 10 per weight
                Stack("dense", 100, 0, 2f),    // 50 per weight
                Stack("mid", 100, 0, 5f)       // 20 per weight
            });

            Assert.Equal(new[] { "dense", "mid", "bulky" }, Keys(order));
        }

        [Fact]
        public void ReleaseOrder_LossBeatsPricePerWeight()
        {
            var order = CashFloor.ReleaseOrder(new[]
            {
                Stack("lossyButDense", 1000, 2000, 1f),   // 50 % loss
                Stack("cheapNoLoss", 10, 10, 100f)        // 0 % loss
            });

            Assert.Equal(new[] { "cheapNoLoss", "lossyButDense" }, Keys(order));
        }

        [Fact]
        public void ReleaseOrder_EqualKeysKeepInputOrder()
        {
            var order = CashFloor.ReleaseOrder(new[] { Stack("a", 10, 0), Stack("b", 10, 0), Stack("c", 10, 0) });
            Assert.Equal(new[] { "a", "b", "c" }, Keys(order));
        }

        [Fact]
        public void ReleaseOrder_WeightlessGoodsDoNotDivideByZero()
        {
            var order = CashFloor.ReleaseOrder(new[] { Stack("light", 10, 0, 0f), Stack("heavy", 10, 0, 5f) });
            Assert.Equal(new[] { "light", "heavy" }, Keys(order));
        }

        /// <summary>A fake trade screen: stacks with a unit price, an amount and optional price drop per unit sold.</summary>
        private sealed class FakeMarket : CashFloor.IReleaseMarket
        {
            public readonly Dictionary<string, int> Amounts = new Dictionary<string, int>();
            public readonly Dictionary<string, int> Prices = new Dictionary<string, int>();
            public readonly List<string> Sold = new List<string>();
            private string _current;

            public long Gold { get; set; }
            public long MerchantGold { get; set; }
            public int Amount { get { return Amounts[_current]; } }
            public int UnitPrice { get { return Prices[_current]; } }

            public FakeMarket Add(string key, int amount, int price)
            {
                Amounts[key] = amount;
                Prices[key] = price;
                return this;
            }

            public bool Select(string stackKey)
            {
                _current = stackKey;
                return Amounts.ContainsKey(stackKey);
            }

            public bool SellUnit(string stackKey, int price)
            {
                Amounts[stackKey]--;
                Gold += price;
                MerchantGold -= price;
                Sold.Add(stackKey);
                return true;
            }
        }

        [Fact]
        public void ReleaseLoop_StopsExactlyAtTwiceTheFloor()
        {
            // C = 100, gold 40. Pottery first (0 % loss), then linen. One unit at a time, stop at 200.
            var market = new FakeMarket { Gold = 40, MerchantGold = 100000 }.Add("pottery", 20, 25).Add("linen", 20, 30);
            var order = CashFloor.ReleaseOrder(new[] { Stack("linen", 30, 60), Stack("pottery", 25, 25) });

            var outcomes = CashFloor.RunRelease(market, order, 100);

            // 40 + 7 x 25 = 215: the seventh unit crosses 2C = 200, so the pass stops there and never touches the linen.
            Assert.Equal(215, market.Gold);
            Assert.Equal(7, market.Sold.Count);
            Assert.All(market.Sold, k => Assert.Equal("pottery", k));
            Assert.Equal(CashFloor.ReleaseStop.GoalReached, outcomes.Single().Stop);
        }

        [Fact]
        public void ReleaseLoop_ReachingTheGoalOnTheLastUnit_AndGoldAlreadyAtTheGoal()
        {
            var market = new FakeMarket { Gold = 75, MerchantGold = 100000 }.Add("a", 5, 25);
            var outcomes = CashFloor.RunRelease(market, new[] { Stack("a", 25, 0) }, 100);

            Assert.Equal(5, market.Sold.Count);
            Assert.Equal(200, market.Gold);
            Assert.Equal(CashFloor.ReleaseStop.OutOfStock, outcomes.Single().Stop);

            var atGoal = new FakeMarket { Gold = 200, MerchantGold = 100000 }.Add("a", 5, 25);
            Assert.Empty(CashFloor.RunRelease(atGoal, new[] { Stack("a", 25, 0) }, 100));
            Assert.Empty(atGoal.Sold);
        }

        [Fact]
        public void ReleaseLoop_SoldOutStackReportsOutOfStock_AndTheNextOneContinues()
        {
            var market = new FakeMarket { Gold = 0, MerchantGold = 100000 }.Add("a", 2, 10).Add("b", 3, 10);
            var outcomes = CashFloor.RunRelease(market, new[] { Stack("a", 10, 0), Stack("b", 10, 0) }, 100);

            Assert.Equal(2, outcomes.Count);
            Assert.Equal(CashFloor.ReleaseStop.OutOfStock, outcomes[0].Stop);
            Assert.Equal(2, outcomes[0].UnitsSold);
            Assert.Equal(3, outcomes[1].UnitsSold);
            Assert.Equal(CashFloor.ReleaseStop.OutOfStock, outcomes[1].Stop);
        }

        [Fact]
        public void ReleaseLoop_MerchantGoldExhausted_MovesOnToTheNextCandidate()
        {
            // The merchant can pay 25 only: the 40-gold stack stops at once, the 10-gold stack sells until his gold is gone.
            var market = new FakeMarket { Gold = 0, MerchantGold = 25 }.Add("dear", 5, 40).Add("cheap", 5, 10);
            var outcomes = CashFloor.RunRelease(market, new[] { Stack("dear", 40, 0), Stack("cheap", 10, 0) }, 1000);

            Assert.Equal(CashFloor.ReleaseStop.MerchantGold, outcomes[0].Stop);
            Assert.Equal(0, outcomes[0].UnitsSold);
            Assert.Equal("cheap", outcomes[1].StackKey);
            Assert.Equal(CashFloor.ReleaseStop.MerchantGold, outcomes[1].Stop);
            Assert.Equal(2, outcomes[1].UnitsSold);   // merchant gold 25 -> 15 -> 5: a third unit (10 >= 5) is refused
        }

        [Fact]
        public void ReleaseLoop_PriceZeroOrLess_StopsThatCandidateOnly()
        {
            var market = new FakeMarket { Gold = 0, MerchantGold = 100000 }.Add("free", 5, 0).Add("neg", 5, -3).Add("ok", 2, 10);
            var outcomes = CashFloor.RunRelease(market, new[] { Stack("free", 0, 0), Stack("neg", -3, 0), Stack("ok", 10, 0) }, 100);

            Assert.Equal(CashFloor.ReleaseStop.NoPrice, outcomes[0].Stop);
            Assert.Equal(CashFloor.ReleaseStop.NoPrice, outcomes[1].Stop);
            Assert.Equal(0, outcomes[0].UnitsSold + outcomes[1].UnitsSold);
            Assert.Equal(2, outcomes[2].UnitsSold);
        }

        [Fact]
        public void ReleaseTally_ListsGoodsAndSumsTheLoss()
        {
            var tally = new ReleaseTally();
            for (int i = 0; i < 15; i++) tally.Add("Pottery", 80, 100);
            for (int i = 0; i < 3; i++) tally.Add("Linen", 50, 0);   // no purchase record: no loss counted

            Assert.Equal(18, tally.TotalUnits);
            Assert.Equal(300, tally.LossGold);
            Assert.Equal("15 Pottery, 3 Linen", tally.Describe(4, n => "and " + n + " more"));
        }

        [Fact]
        public void ReleaseTally_GainsDoNotOffsetLosses()
        {
            var tally = new ReleaseTally();
            tally.Add("Pottery", 80, 100);   // loss 20
            tally.Add("Salt", 150, 100);     // gain 50: not subtracted

            Assert.Equal(20, tally.LossGold);
        }

        [Fact]
        public void ReleaseTally_LimitsTheList_AndNeverShowsANegativeLoss()
        {
            var tally = new ReleaseTally();
            foreach (string n in new[] { "A", "B", "C" }) tally.Add(n, 150, 100);

            Assert.Equal(0, tally.LossGold);
            Assert.Equal("1 A, 1 B and 1 more", tally.Describe(2, n => "and " + n + " more"));
        }

        // --- exclusions: the release pass sells only what the caller marks as candidates; the reasons are the contract ---

        [Fact]
        public void SoldToCoverWages_HasAReportText()
        {
            Assert.Contains("Sold to cover wages", ReportTexts.ReasonText(ReportReason.SoldToCoverWages));
        }

        [Fact]
        public void ForcedSale_AppearsAsALossInTheLinesProfit()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            for (int i = 0; i < 3; i++)
            {
                recorder.RecordUnit(ReportAction.Sold, "pottery", "pottery", "Pottery", 80, ReportReason.SoldToCoverWages, 100);
            }
            TradeRunReport report = recorder.Close(340, 10f, 50f, 5f, false);

            ReportLine line = report.Lines.Single();
            Assert.Equal(ReportReason.SoldToCoverWages, line.Reason);
            Assert.Equal(-60, line.Profit);
        }

        [Fact]
        public void RemoveKept_DropsOnlyTheKeptLine()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            recorder.RecordKept("pottery", "pottery", "Pottery", ReportReason.BelowPurchasePrice, null);
            recorder.RecordUnit(ReportAction.Sold, "pottery", "pottery", "Pottery", 80, ReportReason.SoldToCoverWages, 100);
            recorder.RemoveKept("pottery");
            TradeRunReport report = recorder.Close(180, 10f, 50f, 5f, false);

            Assert.Equal(ReportAction.Sold, report.Lines.Single().Action);
        }

        // --- release eligibility -----------------------------------------------

        private static bool Eligible(bool filtered = false, int amount = 5, bool tradeGood = true, bool horse = false,
            bool livestock = false, bool consumable = false, SellVerdict verdict = SellVerdict.CheckPrice)
        {
            return CashFloor.IsReleasable(filtered, amount, tradeGood, horse, livestock, consumable, verdict);
        }

        [Fact]
        public void Releasable_PlainTradeGoodWithCheckPriceVerdict()
        {
            Assert.True(Eligible());
        }

        [Fact]
        public void Releasable_Exclusions()
        {
            Assert.False(Eligible(filtered: true));              // locked, quest, already traded, bought this run
            Assert.False(Eligible(amount: 0));
            Assert.False(Eligible(tradeGood: false));            // gear
            Assert.False(Eligible(horse: true));
            Assert.False(Eligible(livestock: true));
            Assert.True(Eligible(consumable: true));             // food above the reserve is ordinary resale (the floor is per unit)
            Assert.False(Eligible(verdict: SellVerdict.Keep));   // smithing reserves, equipped, crafted
            Assert.False(Eligible(verdict: SellVerdict.Sell));   // the normal pass handles these
        }

        // --- K1: the run's own resale spending ---------------------------------

        [Fact]
        public void ReleaseTrigger_CountsGoldTheRunSpentOnNonFoodBuys()
        {
            // C = 321, gold 160 after the sell pass, but 400 of it went into non-food buys this run: 560 >= 321, no release.
            Assert.False(CashFloor.ReleaseNeeded(true, 160, 400, 321));
            // Without that spending the run is Short.
            Assert.True(CashFloor.ReleaseNeeded(true, 160, 0, 321));
            // Spending that does not lift the sum to C leaves it Short.
            Assert.True(CashFloor.ReleaseNeeded(true, 160, 100, 321));
        }

        [Fact]
        public void FloorIsRecomputed_FoodBoughtByTheRestockLowersIt()
        {
            int wage = 300;
            int before = CashFloor.Compute(wage, CashFloor.FoodNeed(5, 3, 4.0, 5));    // 2 days x 4 x 5 = 40
            int after = CashFloor.Compute(wage, CashFloor.FoodNeed(5, 5, 4.0, 5));     // food covered
            Assert.Equal(340, before);
            Assert.Equal(300, after);
            // A run at gold 320 was Short against the first figure and is not against the second.
            Assert.True(CashFloor.ReleaseNeeded(true, 320, 0, before));
            Assert.False(CashFloor.ReleaseNeeded(true, 320, 0, after));
        }

        [Theory]
        [InlineData(1000, 321, 1000 - 642)]
        [InlineData(642, 321, 0)]
        [InlineData(500, 321, 0)]
        public void AfterReleaseBudget_IsGoldAboveTwiceTheFloor(long gold, int floor, long expected)
        {
            Assert.Equal(expected, CashFloor.AfterReleaseBudget(gold, floor));
        }

        // --- W3: the band the run started in ----------------------------------

        [Fact]
        public void RunBand_ComfortableStartStaysComfortableWhateverTheRunSpends()
        {
            CashBand start = CashFloor.BandOf(1000, 100);                  // Comfortable
            CashBand now = CashFloor.RunBand(start, false);

            Assert.Equal(CashBand.Comfortable, now);
            Assert.False(CashFloor.SkipsDiscretionary(now));               // even if the gold later drops below 2C
            Assert.False(CashFloor.FoodFirst(3, 3, 5, now, true));
        }

        [Fact]
        public void RunBand_AfterAReleaseTheShortRulesApply()
        {
            CashBand now = CashFloor.RunBand(CashBand.Comfortable, true);
            Assert.Equal(CashBand.Short, now);
            Assert.True(CashFloor.SkipsDiscretionary(now));
            Assert.True(CashFloor.FoodFirst(4, 4, 5, now, true));
        }

        [Fact]
        public void RigVariantB_AfterTheReleaseFoodUpToFiveDaysIsFree_EverythingElseOnlyAboveTwiceTheFloor()
        {
            // Rig job 20261215-153313-3e2e, variant B: W=300 F=21 C=321, gold 160, food days 3, one pottery sold -> gold 1117.
            int floor = CashFloor.Compute(300, 21);
            Assert.Equal(321, floor);
            CashBand start = CashFloor.BandOf(160, floor);
            Assert.Equal(CashBand.Short, start);
            Assert.True(CashFloor.ReleaseNeeded(true, 160, 0, floor));

            long goldAfterRelease = 1117;
            CashBand band = CashFloor.RunBand(start, true);

            Assert.True(CashFloor.FoodFirst(3, 3, 5, band, true));                           // food days 3 is not < 3, but the run is Short and the grain is short
            Assert.True(CashFloor.SkipsDiscretionary(band));                        // no horse, no hardwood
            Assert.Equal(1117 - 642, CashFloor.AfterReleaseBudget(goldAfterRelease, floor));
            // Short band: no top-up to KeepFoodDays (only Comfortable tops up), the reserve is 5 grain days.
            Assert.False(FoodReserve.TopUpWanted(true, band == CashBand.Comfortable, 6, 14));

            // Food up to 5 days: the normal gold, whatever it costs within it.
            Assert.True(CashFloor.AllowedAfterRelease(ReportReason.FoodReserveRestock, 3, 5, 900, goldAfterRelease, floor));
            Assert.True(CashFloor.AllowedAfterRelease(ReportReason.FoodReserveRestock, 4, 5, 900, goldAfterRelease, floor));
            // Food beyond 5 days and any non-food buy: only gold above 642 (475 here).
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.FoodReserveRestock, 5, 5, 476, goldAfterRelease, floor));
            Assert.True(CashFloor.AllowedAfterRelease(ReportReason.FoodReserveRestock, 5, 5, 475, goldAfterRelease, floor));
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.PackAnimalForCargo, 3, 5, 476, goldAfterRelease, floor));
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.LivestockForHerd, 3, 5, 476, goldAfterRelease, floor));
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.ResaleProfit, 3, 5, 476, goldAfterRelease, floor));
            Assert.True(CashFloor.AllowedAfterRelease(ReportReason.ResaleProfit, 3, 5, 475, goldAfterRelease, floor));
        }

        [Fact]
        public void AllowedAfterRelease_NothingAboveTwiceTheFloor_OnlyFoodUpToFiveDays()
        {
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.ResaleProfit, 3, 5, 1, 642, 321));
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.PackAnimalForCargo, 3, 5, 1, 300, 321));
            Assert.True(CashFloor.AllowedAfterRelease(ReportReason.FoodReserveRestock, 4, 5, 50, 300, 321));
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.FoodReserveRestock, 6, 5, 50, 300, 321));
        }

        [Fact]
        public void ReviewerExample_PurposeBuysSpendTheGoldDown_NoReleaseBecauseSpentNonFoodCounts()
        {
            // Comfortable start: W=300 F=60 -> C=360, gold 1000 (>= 2C). Purpose buys (mounts, pack animals) spend it down to 320.
            int floor = CashFloor.Compute(300, 60);
            Assert.Equal(360, floor);
            Assert.Equal(CashBand.Comfortable, CashFloor.BandOf(1000, floor));
            long spent = 1000 - 320;

            Assert.True(CashFloor.ReleaseNeeded(true, 320, 0, floor));              // gold alone: would sell held goods
            Assert.False(CashFloor.ReleaseNeeded(true, 320, spent, floor));         // 320 + 680 >= 360: no release
            Assert.False(CashFloor.FoodOnly(320, spent, 60 + 100, true));                 // and not food-only either
            Assert.True(CashFloor.FoodOnly(320, 0, 400, true));
        }

        [Theory]
        [InlineData(true, false, true)]     // buying a non-food good counts
        [InlineData(true, true, false)]     // buying food does not
        [InlineData(false, false, false)]   // a sale never counts
        [InlineData(false, true, false)]
        public void CountsAsNonFoodSpend_OnlyNonFoodBuys(bool isBuying, bool isConsumable, bool expected)
        {
            Assert.Equal(expected, CashFloor.CountsAsNonFoodSpend(isBuying, isConsumable));
        }

        [Fact]
        public void FoodOnly_CountsGoldTheRunSpentOnNonFood()
        {
            Assert.True(CashFloor.FoodOnly(50, 0, 120, true));
            Assert.False(CashFloor.FoodOnly(50, 70, 120, true));
            Assert.True(CashFloor.FoodOnly(50, 69, 120, true));
        }

        // --- W2: wage reserve only for the food restock in food-only mode -----

        [Theory]
        [InlineData(true, ReportReason.FoodReserveRestock, 4, true)]
        [InlineData(true, ReportReason.FoodReserveRestock, 5, false)]   // the grain reserve days reached
        [InlineData(true, ReportReason.ResaleProfit, 2, false)]         // food found through the resale price path
        [InlineData(true, ReportReason.HardwoodForSmithing, 2, false)]
        [InlineData(false, ReportReason.FoodReserveRestock, 2, false)]  // not food-only: never
        public void WageReserve_OnlyForTheFoodRestockInFoodOnlyMode(bool foodOnly, ReportReason reason, int foodDays, bool expected)
        {
            Assert.Equal(expected, CashFloor.WageReserveSpendable(foodOnly, reason, foodDays, 5));
        }

        // --- food first -------------------------------------------------------

        [Theory]
        [InlineData(0, 1000000, true)]    // starving: any gold
        [InlineData(2, 1000000, true)]
        [InlineData(3, 1000000, false)]   // at 3 days and Comfortable: as today
        [InlineData(4, 150, true)]        // below 2C up to the grain reserve days
        [InlineData(4, 50, true)]         // Short
        [InlineData(5, 150, false)]       // the grain reserve days reached
        [InlineData(4, 200, false)]       // 2C reached
        public void FoodFirst_Cases(int foodDays, int gold, bool expected)
        {
            Assert.Equal(expected, CashFloor.FoodFirst(foodDays, foodDays, 5, gold, 100, true));
        }

        [Fact]
        public void FoodFirst_RanksAboveEveryPurposeAndResale()
        {
            var input = new List<BuyCandidate>
            {
                new BuyCandidate("resale", 10, 1f, 1000f, BuyPurpose.None),
                new BuyCandidate("riding", 10, 0f, 11f, BuyPurpose.RidingMount),
                new BuyCandidate("wood", 10, 1f, 11f, BuyPurpose.Hardwood),
                new BuyCandidate("grain", 10, 1f, 11f, BuyPurpose.FoodFirst)
            };

            Assert.Equal("grain", BuyRanking.Order(input, 1000f, 1000f)[0].StackKey);
        }

        [Fact]
        public void FoodFirst_TierOrdersByUnitPriceAscending_EvenWhenBeerScoresHigher()
        {
            var input = new List<BuyCandidate>
            {
                new BuyCandidate("beer", 140, 1f, 400f, BuyPurpose.FoodFirst),
                new BuyCandidate("grain", 6, 1f, 7f, BuyPurpose.FoodFirst),
                new BuyCandidate("cheese", 40, 1f, 60f, BuyPurpose.FoodFirst)
            };

            Assert.True(BuyRanking.Score(input[0], 1000f, 1000f) > BuyRanking.Score(input[1], 1000f, 1000f));
            var keys = new List<string>();
            foreach (BuyCandidate c in BuyRanking.Order(input, 1000f, 1000f))
            {
                keys.Add(c.StackKey);
            }
            Assert.Equal(new[] { "grain", "cheese", "beer" }, keys);
        }

        [Fact]
        public void FoodFirst_EqualPrice_FallsBackToScore()
        {
            var input = new List<BuyCandidate>
            {
                new BuyCandidate("low", 10, 1f, 12f, BuyPurpose.FoodFirst),
                new BuyCandidate("high", 10, 1f, 30f, BuyPurpose.FoodFirst)
            };

            Assert.Equal("high", BuyRanking.Order(input, 1000f, 1000f)[0].StackKey);
        }

        [Fact]
        public void FoodFirst_EqualPriceAndScore_KeepsInputOrder()
        {
            var input = new List<BuyCandidate>
            {
                new BuyCandidate("first", 10, 1f, 20f, BuyPurpose.FoodFirst),
                new BuyCandidate("second", 10, 1f, 20f, BuyPurpose.FoodFirst)
            };

            var ordered = BuyRanking.Order(input, 1000f, 1000f);

            Assert.Equal(new[] { "first", "second" }, new[] { ordered[0].StackKey, ordered[1].StackKey });
        }

        [Fact]
        public void FoodFirst_ExpensiveFoodStillBeatsCheaperLowerTier()
        {
            var input = new List<BuyCandidate>
            {
                new BuyCandidate("cheap-hardwood", 5, 1f, 90f, BuyPurpose.Hardwood),
                new BuyCandidate("dear-beer", 140, 1f, 1f, BuyPurpose.FoodFirst)
            };

            Assert.Equal("dear-beer", BuyRanking.Order(input, 1000f, 1000f)[0].StackKey);
        }

        [Fact]
        public void OtherTiers_StillOrderByScoreNotByPrice()
        {
            var input = new List<BuyCandidate>
            {
                new BuyCandidate("cheap", 6, 1f, 7f, BuyPurpose.None),
                new BuyCandidate("dear", 140, 1f, 400f, BuyPurpose.None),
                new BuyCandidate("woodCheap", 5, 1f, 6f, BuyPurpose.Hardwood),
                new BuyCandidate("woodDear", 50, 1f, 200f, BuyPurpose.Hardwood)
            };

            var keys = new List<string>();
            foreach (BuyCandidate c in BuyRanking.Order(input, 1000f, 1000f))
            {
                keys.Add(c.StackKey);
            }
            Assert.Equal(new[] { "woodDear", "woodCheap", "dear", "cheap" }, keys);
        }

        [Fact]
        public void PurposeFor_FoodFirstOnlyWhenFlagged_AndNeverForAnimals()
        {
            Assert.Equal(BuyPurpose.FoodFirst, BuyRanking.PurposeFor(false, false, false, false, true, true, 0, 0, 100, true));
            Assert.Equal(BuyPurpose.RidingMount, BuyRanking.PurposeFor(true, false, false, false, true, true, 0, 0, 100, true));
            // Unflagged: exactly the ranking of today.
            Assert.Equal(BuyPurpose.None, BuyRanking.PurposeFor(false, false, false, false, true, true, 0, 0, 100));
            Assert.Equal(BuyPurpose.Hardwood, BuyRanking.PurposeFor(false, false, false, true, true, true, 0, 0, 100));
        }

        [Fact]
        public void AtOrAboveTwiceTheFloorWithFoodDaysAtLeastThree_NothingChanges()
        {
            // Food first off, discretionary buys allowed, no food-only mode: the ranking of before the cash floor.
            Assert.False(CashFloor.FoodFirst(3, 3, 5, 200, 100, true));
            Assert.False(CashFloor.SkipsDiscretionary(CashFloor.BandOf(200, 100)));
            Assert.False(CashFloor.FoodOnly(200, 0, 60, true));
        }

        // --- food switch (Resupply) off: the cash floor buys no food ------------

        [Theory]
        [InlineData(0, 50)]     // Short, food gone
        [InlineData(0, 50000)]  // Comfortable, food gone
        [InlineData(2, 150)]    // Tight
        [InlineData(5, 120)]    // Tight, grain at the reserve days
        public void ResupplyOff_FoodIsNeverFirst_AndNoTopUp(int foodDays, int gold)
        {
            bool foodFirst = CashFloor.FoodFirst(foodDays, foodDays, 5, gold, 100, false);
            Assert.False(foodFirst);
            // The top-up is off with Resupply off, whatever the band.
            Assert.False(FoodReserve.TopUpWanted(false, CashFloor.BandOf(gold, 100) == CashBand.Comfortable, foodDays, 14));
        }

        [Theory]
        [InlineData(50, 0, 120)]   // gold below the food need
        [InlineData(0, 0, 400)]
        public void ResupplyOff_NoFoodOnlyMode_EvenWhenGoldIsBelowTheFoodNeed(long gold, long spent, int foodNeed)
        {
            Assert.True(CashFloor.FoodOnly(gold, spent, foodNeed, true));
            Assert.False(CashFloor.FoodOnly(gold, spent, foodNeed, false));
        }

        [Fact]
        public void ResupplyOff_FoodFirstPurposeIsNotReachedBecauseTheFlagStaysFalse()
        {
            // The caller passes foodFirst && IsConsumable into BuyRanking.PurposeFor; with the switch off the flag is false.
            bool foodFirst = CashFloor.FoodFirst(0, 0, 5, CashBand.Short, false);
            Assert.NotEqual(BuyPurpose.FoodFirst, BuyRanking.PurposeFor(false, false, false, false, true, true, 0, 0, 100, foodFirst));
        }

        // --- discretionary purposes --------------------------------------------

        [Fact]
        public void LivestockForTrade_IsNotDiscretionary()
        {
            Assert.False(CashFloor.IsDiscretionary(ReportReason.LivestockForTrade));
            Assert.False(CashFloor.IsFoodReserveBuy(ReportReason.LivestockForTrade));
            // Animals are not consumable food, so a trade buy counts as non-food spend (and is no food-reserve buy).
            Assert.True(CashFloor.CountsAsNonFoodSpend(true, false));
        }

        [Fact]
        public void LivestockForTrade_AfterRelease_OnlyAboveTwoC()
        {
            const int floor = 321;                       // 2C = 642
            const long goldAfterRelease = 1117;          // budget 475
            Assert.True(CashFloor.AllowedAfterRelease(ReportReason.LivestockForTrade, 3, 5, 475, goldAfterRelease, floor));
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.LivestockForTrade, 3, 5, 476, goldAfterRelease, floor));
            // Not even a short grain reserve frees it (only the food reserve buy is free).
            Assert.False(CashFloor.AllowedAfterRelease(ReportReason.LivestockForTrade, 0, 5, 476, goldAfterRelease, floor));
        }

        [Theory]
        [InlineData(false, 0, 5)]
        [InlineData(true, 0, 5)]
        [InlineData(true, 5, 5)]
        public void LivestockForTrade_NeverUsesTheWageReserve(bool foodOnly, int grainDays, int keepGrainDays)
        {
            Assert.False(CashFloor.WageReserveSpendable(foodOnly, ReportReason.LivestockForTrade, grainDays, keepGrainDays));
        }

        [Theory]
        [InlineData(ReportReason.HardwoodForSmithing, true)]
        [InlineData(ReportReason.RidingMountForSpeed, true)]
        [InlineData(ReportReason.PackAnimalForCargo, false)]   // the overload rule stays
        [InlineData(ReportReason.FoodReserveRestock, false)]
        [InlineData(ReportReason.LivestockForHerd, false)]
        [InlineData(ReportReason.ResaleProfit, false)]
        public void Discretionary_ReasonsAreHardwoodAndSpeedMounts(ReportReason reason, bool expected)
        {
            Assert.Equal(expected, CashFloor.IsDiscretionary(reason));
        }

        [Theory]
        [InlineData(CashBand.Short, true)]
        [InlineData(CashBand.Recovering, true)]
        [InlineData(CashBand.Comfortable, false)]
        public void DiscretionaryBuys_WaitBelowTwiceTheFloor(CashBand band, bool skipped)
        {
            Assert.Equal(skipped, CashFloor.SkipsDiscretionary(band));
        }

        // --- never deadlock ----------------------------------------------------

        [Theory]
        [InlineData(50, 120, true)]    // gold below F and nothing more to release: only food
        [InlineData(120, 120, false)]  // gold covers F
        [InlineData(0, 0, false)]      // no food missing: nothing to starve on
        public void FoodOnly_WhenGoldIsBelowTheFoodNeed(int gold, int foodNeed, bool expected)
        {
            Assert.Equal(expected, CashFloor.FoodOnly(gold, 0, foodNeed, true));
        }

        [Fact]
        public void NeverDeadlock_ScenarioFromSpec()
        {
            // Wages 400, food need 120: C = 520. Gold 60, nothing releasable.
            int floor = CashFloor.Compute(400, 120);
            long gold = 60;

            Assert.Equal(CashBand.Short, CashFloor.BandOf(gold, floor));
            Assert.True(CashFloor.ReleaseNeeded(true, gold, 0, floor));        // the pass runs, finds nothing
            Assert.True(CashFloor.FoodOnly(gold, 0, 120, true));                      // so only food is bought
            Assert.True(CashFloor.FoodFirst(2, 2, 5, gold, floor, true));                // and it ranks first
        }

        // --- report summary persistence ---------------------------------------

        [Fact]
        public void CashFloor_SurvivesTheHistoryRoundTrip_AndOldHistoryStillLoads()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            recorder.SetCashFloor(1240);
            TradeRunReport report = recorder.Close(100, 10f, 50f, 5f, false);

            List<TradeRunReport> read = TradeReportSerializer.Read(TradeReportSerializer.Write(new[] { report }));
            Assert.Equal(1240, read.Single().CashFloor);

            // The format before the cash floor (header ATR1, no floor token) is still read, floor unknown.
            string legacy = "4:ATR11:1" + "1:T1:11:01:51:61:11:11:11:11:11:01:0";
            TradeRunReport old = TradeReportSerializer.Read(legacy).Single();
            Assert.Null(old.CashFloor);
            Assert.Equal("T", old.Town);
        }

        [Fact]
        public void NullCashFloor_SurvivesTheRoundTrip()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            TradeRunReport report = recorder.Close(100, 10f, 50f, 5f, false);
            Assert.Null(report.CashFloor);

            List<TradeRunReport> read = TradeReportSerializer.Read(TradeReportSerializer.Write(new[] { report }));
            Assert.Null(read.Single().CashFloor);
            Assert.Equal("Town", read.Single().Town);
        }

        [Fact]
        public void CorruptFloorToken_GivesAnEmptyList()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            recorder.SetCashFloor(1240);
            string data = TradeReportSerializer.Write(new[] { recorder.Close(100, 10f, 50f, 5f, false) });
            Assert.Contains("4:1240", data);

            Assert.Empty(TradeReportSerializer.Read(data.Replace("4:1240", "4:12x0")));
        }

        [Fact]
        public void Presenter_ShowsTheFloorGrouped_OrADashWhenUnknown()
        {
            var report = new TradeRunReport { Town = "T" };
            Assert.Equal("-", TradeReportPresenter.Present(report, 1, 1, CultureInfo.InvariantCulture).CashFloorText);
            typeof(TradeRunReport).GetProperty("CashFloor").SetValue(report, 1240);
            Assert.Equal("1,240", TradeReportPresenter.Present(report, 1, 1, CultureInfo.InvariantCulture).CashFloorText);
        }
    }
}
