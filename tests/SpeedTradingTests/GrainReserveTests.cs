using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The grain reserve rules of SPEC-GRAIN-RESERVE.md (T-0647).</summary>
    public class GrainReserveTests
    {
        // --- the figures ----------------------------------------------------

        [Theory]
        [InlineData(0, 4.0, 0)]
        [InlineData(15, 4.0, 3)]     // floor, not round
        [InlineData(16, 4.0, 4)]
        [InlineData(100, 0.0, int.MaxValue)]   // the party eats nothing: never short
        public void GrainDays_IsGrainUnitsOverDailyUse_RoundedDown(int grain, double use, int expected)
        {
            Assert.Equal(expected, FoodReserve.GrainDays(grain, use));
        }

        [Theory]
        [InlineData(100, 5, 30.0, 150)]   // the target needs 150: the reserve is always reachable
        [InlineData(100, 5, 2.0, 100)]    // the cap is the larger one
        [InlineData(100, 14, 7.5, 105)]   // 105 exactly
        [InlineData(100, 0, 30.0, 100)]
        [InlineData(100, 5, 0.0, 100)]
        public void GrainCap_IsTheLargerOfTheCapAndWhatTheTargetNeeds(int cap, int target, double use, int expected)
        {
            Assert.Equal(expected, FoodReserve.GrainCap(cap, target, use));
        }

        [Fact]
        public void Stopgap_OnlyWithoutGrainOnSale_AndWhileTheLiveTotalFoodIsShort()
        {
            Assert.True(FoodReserve.StopgapAllowed(true, false, 2, 5));
            Assert.False(FoodReserve.StopgapAllowed(true, true, 2, 5));    // the town sells grain
            Assert.False(FoodReserve.StopgapAllowed(true, false, 5, 5));   // total food already lasts
            Assert.False(FoodReserve.StopgapAllowed(false, false, 2, 5));  // Resupply off: no reserve buying at all
        }

        [Fact]
        public void TopUp_NeedsRestock_Comfortable_AndShortTotalFood()
        {
            Assert.True(FoodReserve.TopUpWanted(true, true, 13, 14));
            Assert.False(FoodReserve.TopUpWanted(true, true, 14, 14));
            Assert.False(FoodReserve.TopUpWanted(true, false, 3, 14));     // below Comfortable: only the reserve
            Assert.False(FoodReserve.TopUpWanted(false, true, 3, 14));
        }

        // --- K1: other food never starves the party, grain is a floor -----------------

        [Theory]
        [InlineData(true, 60, 60, 5, true)]     // u=10, R=5: grain units above the 50 reserve may go
        [InlineData(true, 51, 51, 5, true)]     // 51 - 1 = 50: still the whole reserve afterwards
        [InlineData(true, 50, 300, 5, false)]   // grain at the reserve never goes, whatever the other food
        [InlineData(false, 50, 60, 5, true)]    // grain covers the reserve: other food is free
        [InlineData(false, 0, 60, 5, true)]     // 60 fish, u=10: ten units may go (50 stay = 5 days)
        [InlineData(false, 0, 51, 5, true)]     // 50 would be left
        [InlineData(false, 0, 50, 5, false)]    // one more would leave 4 days
        public void MayLeave_GrainIsAFloor_OtherFoodKeepsTheReserveDays(bool grain, int grainUnits, int foodUnits, int keep, bool expected)
        {
            Assert.Equal(expected, FoodReserve.MayLeave(grain, grainUnits, foodUnits, keep, 10.0));
        }

        [Theory]
        [InlineData(0.05, 2, true)]     // R=5: ceil(0.25) = 1 unit; 2 -> 1 is fine ...
        [InlineData(0.05, 1, false)]    // ... but the last unit must stay
        [InlineData(0.5, 3, false)]     // ceil(2.5) = 3: 6 days of grain, yet the unit would leave 2 units = 4 days
        [InlineData(0.5, 4, true)]
        [InlineData(10.0, 50, false)]
        [InlineData(10.0, 51, true)]
        public void MayLeave_GrainIsMeasuredAfterTheUnit_AlsoBelowOneUnitADay(double use, int grainUnits, bool expected)
        {
            // Regression of the off-by-one: the days were measured BEFORE the unit left (grain 2 at u=0.05 went to 0).
            Assert.Equal(expected, FoodReserve.MayLeave(true, grainUnits, grainUnits, 5, use));
        }

        [Theory]
        [InlineData(0.05, 5)]
        [InlineData(0.5, 8)]
        [InlineData(10.0, 80)]
        public void SellingGrainUnitByUnit_NeverEndsBelowTheReserveUnits(double use, int start)
        {
            int units = start;
            int reserve = FoodReserve.ReserveUnits(5, use);
            while (FoodReserve.MayLeave(true, units, units, 5, use))
            {
                units--;
            }
            Assert.Equal(reserve, units);
        }

        // --- K-1: the warehouse deposit moves only what may leave ---------------------

        [Theory]
        [InlineData(true, 60, 60, 60, 10.0, 5, 10)]     // grain 6 days at R=5 (u=10), broke merchant: one day goes, 50 stay
        [InlineData(true, 50, 50, 50, 10.0, 5, 0)]      // at the reserve: nothing
        [InlineData(true, 3, 3, 3, 0.05, 5, 2)]         // u=0.05: one unit is the reserve
        [InlineData(false, 40, 0, 40, 10.0, 5, 0)]      // beer as the only food: all of it is the food
        [InlineData(false, 40, 0, 90, 10.0, 5, 40)]     // 90 food, 40 beer: 50 stay after all of it leaves
        [InlineData(false, 40, 0, 70, 10.0, 5, 20)]     // 70 food: only 20 may leave
        [InlineData(false, 40, 50, 90, 10.0, 5, 40)]    // the grain covers the reserve: other food is free
        [InlineData(true, 40, 40, 40, 0.0, 5, 40)]      // no daily use: nothing is eaten
        public void LeavableUnits_IsTheLargestRunOfUnitsThatMayLeave(bool grain, int stack, int grainUnits, int total, double use, int keep, int expected)
        {
            Assert.Equal(expected, FoodReserve.LeavableUnits(grain, stack, grainUnits, total, use, keep));
        }

        [Fact]
        public void LeavableUnits_AgreesWithMayLeaveUnitByUnit()
        {
            foreach (bool grain in new[] { true, false })
            {
                for (int grainUnits = 0; grainUnits <= 70; grainUnits += 7)
                {
                    for (int other = 0; other <= 70; other += 10)
                    {
                        int stack = grain ? grainUnits : other;
                        int total = grainUnits + other;
                        int n = 0;
                        int g = grainUnits;
                        int t = total;
                        while (n < stack && FoodReserve.MayLeave(grain, g, t, 5, 10.0))
                        {
                            n++;
                            t--;
                            g -= grain ? 1 : 0;
                        }
                        Assert.Equal(n, FoodReserve.LeavableUnits(grain, stack, grainUnits, total, 10.0, 5));
                    }
                }
            }
        }

        [Fact]
        public void SixtyFish_NoGrain_OnlyTheSurplusAboveTheReserveIsSold_AndTheStopgapCoversTheRest()
        {
            // 60 Fish, u = 10: foodDays 6. The sell gate used to sell 40 (cap 20) and leave 2 days.
            int units = 60;
            int sold = 0;
            while (true)
            {
                var s = new SellSettings(3, true, false, 0, 0, 0, true, false, 0, 0, 5, 10.0, 100, 20, false, foodUnits: units);
                var view = new ItemView(11, units, 1, false, false, false, 0, false, false, false, false, false, true, false, false);
                if (SellGate.Evaluate(view, s, new SellBudgets(0, 0, 0, 0, 0)).Verdict != SellVerdict.Sell)
                {
                    break;
                }
                units--;
                sold++;
            }
            Assert.Equal(10, sold);                                         // 50 left = 5 days
            Assert.True(FoodReserve.GrainDays(units, 10.0) >= 5);
        }

        [Fact]
        public void SellThenStopgapInTheSameRun_TheShortfallIsComputedLive()
        {
            // 3 days of fish (30 units, u = 10), no grain on sale, reserve 5. A later buy pass still covers the shortfall,
            // also after other units were sold in the run, because nothing is frozen at the run start.
            int units = 30;
            Assert.True(FoodReserve.StopgapAllowed(true, false, FoodReserve.GrainDays(units, 10.0), 5));
            units -= 10;                                                    // a sale in the same run (e.g. the release pass)
            int bought = 0;
            while (FoodReserve.StopgapAllowed(true, false, FoodReserve.GrainDays(units, 10.0), 5))
            {
                units++;
                bought++;
            }
            Assert.Equal(30, bought);                                       // back to 5 days: 50 units
            Assert.Equal(50, units);
            Assert.False(FoodReserve.StopgapAllowed(true, false, FoodReserve.GrainDays(units, 10.0), 5));
        }

        [Fact]
        public void SellGate_OtherFoodIsKept_WhenSellingWouldLeaveLessThanTheReserve_AndNoGrainCoversIt()
        {
            var fish = new ItemView(11, 40, 1, false, false, false, 0, false, false, false, false, false, true, false, false);
            var short5 = new SellSettings(3, true, false, 0, 0, 0, true, false, 0, 0, 5, 10.0, 100, 20, false, foodUnits: 50);
            SellDecision d = SellGate.Evaluate(fish, short5, new SellBudgets(0, 0, 0, 0, 0));
            Assert.Equal(SellVerdict.Keep, d.Verdict);
            Assert.Equal(ReportReason.FoodReserve, d.Code);
            // Grain covering the reserve frees the other food again.
            var covered = new SellSettings(3, true, false, 0, 0, 0, true, false, 0, 50, 5, 10.0, 100, 20, false, foodUnits: 50);
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(fish, covered, new SellBudgets(0, 0, 0, 0, 0)).Verdict);
        }

        [Fact]
        public void FoodReserveFloor_KeepsTheReleaseFromStarvingTheParty()
        {
            // The release loop asks per unit: the unit that would drop other food below the reserve stays.
            Assert.True(FoodReserve.MayLeave(false, 0, 51, 5, 10.0));
            Assert.False(FoodReserve.MayLeave(false, 0, 50, 5, 10.0));
            Assert.False(FoodReserve.MayLeave(true, 50, 50, 5, 10.0));
            Assert.True(CashFloor.IsReleasable(false, 5, true, false, false, true, SellVerdict.CheckPrice));
            Assert.False(CashFloor.IsReleasable(false, 5, true, false, false, true, SellVerdict.Keep));
        }

        // --- the player's clarification: grain is a floor, above it a trade good -------

        private static SellSettings GrainSell(int grainUnits, int foodUnits = int.MaxValue, bool restock = true, int keepGrainsMax = 100)
        {
            return new SellSettings(3, true, false, 0, 0, 0, true, false, 0, grainUnits, 5, 4.0, keepGrainsMax, 20, false,
                foodUnits: foodUnits, restockFood: restock);
        }

        private static ItemView GrainItem(int amount)
        {
            return new ItemView(6, amount, 1, false, false, false, 0, false, false, false, false, false, true, true, false);
        }

        [Fact]
        public void Grain_IsNeverSoldBelowTheReserve_AndGoesThroughThePriceLogicAboveIt()
        {
            var none = new SellBudgets(0, 0, 0, 0, 0);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(GrainItem(20), GrainSell(20), none).Verdict);   // at R (20 units): kept
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(GrainItem(8), GrainSell(8), none).Verdict);
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(GrainItem(30), GrainSell(30), none).Verdict);   // above R, under the cap: price logic
        }

        [Fact]
        public void Grain_SoldDownToTheReserveOnly()
        {
            // 40 grain, u = 4, R = 5 (20 units): the loop of the sell pass stops with the grain days at R.
            int units = 40;
            var none = new SellBudgets(0, 0, 0, 0, 0);
            while (SellGate.Evaluate(GrainItem(units), GrainSell(units, keepGrainsMax: 10), none).Verdict == SellVerdict.Sell)
            {
                units--;
            }
            Assert.True(FoodReserve.GrainDays(units, 4.0) >= 5);
            Assert.True(units >= 20);
        }

        [Fact]
        public void GrainCapRaise_OnlyWhileTheFoodRestockIsOn()
        {
            var none = new SellBudgets(0, 0, 0, 0, 0);
            // u = 30, R = 5: the reserve needs 150 units. Cap 100: raised to 150 with the restock on, 100 off.
            ItemView grain = GrainItem(120);
            var on = new SellSettings(3, true, false, 0, 0, 0, true, false, 0, 180, 5, 30.0, 100, 20, false, restockFood: true);
            var off = new SellSettings(3, true, false, 0, 0, 0, true, false, 0, 180, 5, 30.0, 100, 20, false, restockFood: false);
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(grain, on, none).Verdict);
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(grain, off, none).Verdict);
            Assert.Equal(150, FoodReserve.GrainCap(100, 5, 30.0, true));
            Assert.Equal(100, FoodReserve.GrainCap(100, 5, 30.0, false));
        }

        private static BuySettings BuyS(bool restock = true, int foodDays = 8, int grainDays = 6, bool comfortable = true,
            bool grainOnSale = true)
        {
            return new BuySettings(true, true, false, false, false, false, 0, 0, 0, 0, restock, foodDays, grainDays, 5, 14,
                comfortable, 1.0, grainOnSale, 100, 20);
        }

        private static ItemView FoodView(bool grain)
        {
            return new ItemView(6, 1, 1, false, false, false, 0, false, false, false, false, false, true, grain, false);
        }

        [Fact]
        public void GrainAboveTheReserve_IsATradeGood_BoughtByThePriceLogicWhenNotTopping()
        {
            // Not Comfortable (no top-up), reserve covered: grain is resale.
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(FoodView(true), BuyS(comfortable: false), new BuyBudgets(0, 0), 10).Verdict);
        }

        [Fact]
        public void TopUp_ToKeepFoodDays_TakesGrainFirst_AndOtherFoodOnlyWithoutGrainOnSale()
        {
            BuyDecision grain = BuyGate.Evaluate(FoodView(true), BuyS(), new BuyBudgets(0, 0), 10);
            Assert.Equal(BuyVerdict.Buy, grain.Verdict);
            Assert.Equal(ReportReason.FoodReserveRestock, grain.Code);
            // Grain on sale: no expensive food for the top-up.
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(FoodView(false), BuyS(), new BuyBudgets(0, 0), 0).Verdict);
            // No grain on sale: the cheapest other food tops up.
            BuyDecision fish = BuyGate.Evaluate(FoodView(false), BuyS(grainOnSale: false), new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.Buy, fish.Verdict);
            Assert.Equal(ReportReason.FoodReserveRestock, fish.Code);
            // Below Comfortable and with the restock off: no top-up.
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(FoodView(true), BuyS(comfortable: false), new BuyBudgets(0, 0), 10).Verdict);
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(FoodView(true), BuyS(restock: false), new BuyBudgets(0, 0), 10).Verdict);
            // Total food already at KeepFoodDays: done.
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(FoodView(true), BuyS(foodDays: 14), new BuyBudgets(0, 0), 10).Verdict);
        }

        [Fact]
        public void FoodTier_OtherFoodOnlyWhileTheStopgapOrTheTopUpWithoutGrainAllowsIt()
        {
            // food first alone (e.g. urgent) no longer lifts other food into the tier
            Assert.False(FoodReserve.InFoodTier(true, false, true, true, false, false, true));
            Assert.True(FoodReserve.InFoodTier(true, false, true, true, false, true, false));    // stopgap
            Assert.False(FoodReserve.InFoodTier(true, false, false, false, true, false, true));  // top-up, grain on sale
            Assert.True(FoodReserve.InFoodTier(true, false, false, false, true, false, false));  // top-up, no grain
            Assert.True(FoodReserve.InFoodTier(true, true, true, false, false, false, true));    // grain while food is first
            Assert.True(FoodReserve.InFoodTier(true, true, false, true, false, false, true));
            Assert.False(FoodReserve.InFoodTier(true, true, false, false, false, false, true));  // resale grain: normal ranking
            Assert.False(FoodReserve.InFoodTier(false, true, true, true, true, true, false));    // not food at all
        }

        [Fact]
        public void TopUpTier_GrainFirstThenUnitPrice()
        {
            var order = BuyRanking.Order(new[]
            {
                new BuyCandidate("cheese", 40, 1f, 60f, BuyPurpose.FoodFirst),
                new BuyCandidate("fish", 3, 1f, 5f, BuyPurpose.FoodFirst),
                new BuyCandidate("grain", 9, 1f, 10f, BuyPurpose.FoodFirst, isGrain: true)
            }, 1000f, 1000f);
            Assert.Equal(new[] { "grain", "fish", "cheese" }, order.Select(c => c.StackKey).ToArray());
        }

                // --- F: grain price here, fallback cheapest food ---------------------

        [Fact]
        public void F_UsesTheGrainPrice_AndFallsBackToTheCheapestFoodWithoutGrainOnSale()
        {
            // 2 grain days of 5 missing 3 x 4 per day x grain price 6.
            Assert.Equal(72, CashFloor.FoodNeed(5, 2, 4.0, FoodReserve.ReservePrice(6, 9)));
            Assert.Equal(108, CashFloor.FoodNeed(5, 2, 4.0, FoodReserve.ReservePrice(0, 9)));    // fish at 9
            Assert.Equal(0, CashFloor.FoodNeed(5, 2, 4.0, FoodReserve.ReservePrice(0, 0)));      // no food on sale at all
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(8)]
        public void DefaultsWithAGrainOnlyStock_KeepTheCashFloorOfBefore(int foodDays)
        {
            // Before: max(0, 5 - foodDays) x use x cheapest price, with grain the cheapest food.
            int before = foodDays >= 5 ? 0 : (int)System.Math.Ceiling((5 - foodDays) * 4.0 * 6);
            Assert.Equal(before, CashFloor.FoodNeed(5, FoodReserve.GrainDays(foodDays * 4, 4.0), 4.0, 6));
        }

        [Fact]
        public void F_CountsOnlyGrain_FishDoesNotCoverTheReserve()
        {
            // 10 days of fish, no grain: total food is fine, the grain reserve is still empty.
            Assert.Equal(120, CashFloor.FoodNeed(5, FoodReserve.GrainDays(0, 4.0), 4.0, 6));
        }

        // --- buy order: grain first, then unit price -------------------------

        [Fact]
        public void FoodFirstTier_GrainBeforeCheaperOtherFood()
        {
            var order = BuyRanking.Order(new[]
            {
                new BuyCandidate("fish", 3, 1f, 5f, BuyPurpose.FoodFirst),
                new BuyCandidate("beer", 140, 1f, 400f, BuyPurpose.FoodFirst),
                new BuyCandidate("grain", 9, 1f, 10f, BuyPurpose.FoodFirst, isGrain: true),
                new BuyCandidate("cheese", 40, 1f, 60f, BuyPurpose.FoodFirst)
            }, 1000f, 1000f);
            Assert.Equal(new[] { "grain", "fish", "cheese", "beer" }, order.Select(c => c.StackKey).ToArray());
        }

        [Fact]
        public void StopgapTier_OtherFoodByUnitPriceAscending()
        {
            var order = BuyRanking.Order(new[]
            {
                new BuyCandidate("meat", 30, 1f, 90f, BuyPurpose.FoodFirst),
                new BuyCandidate("fish", 11, 1f, 12f, BuyPurpose.FoodFirst),
                new BuyCandidate("cheese", 40, 1f, 200f, BuyPurpose.FoodFirst)
            }, 1000f, 1000f);
            Assert.Equal(new[] { "fish", "meat", "cheese" }, order.Select(c => c.StackKey).ToArray());
        }

        // --- the urgent and band rules ------------------------------------------

        [Fact]
        public void UrgentRule_StillFirstAtAnyGold_AndTheBandRuleUsesGrainDays()
        {
            Assert.True(CashFloor.FoodFirst(2, 0, 5, CashBand.Comfortable, true));          // urgent: total food < 3
            Assert.False(CashFloor.FoodFirst(9, 0, 5, CashBand.Comfortable, true));         // Comfortable, only the top-up applies
            Assert.True(CashFloor.FoodFirst(9, 4, 5, CashBand.Recovering, true));           // grain short, total food fine
            Assert.False(CashFloor.FoodFirst(9, 5, 5, CashBand.Recovering, true));
        }

        [Fact]
        public void ResupplyOff_NoFoodFirst_NoReserveBuys_NoStopgap_SellGateStillKeepsGrain()
        {
            Assert.False(CashFloor.FoodFirst(0, 0, 5, CashBand.Short, false));
            Assert.False(FoodReserve.StopgapAllowed(false, false, 0, 5));
            var grain = new ItemView(6, 40, 1, false, false, false, 0, false, false, false, false, false, true, true, false);
            var buy = new BuySettings(true, true, false, false, false, false, 0, 0, 0, 0, false, 0, 0, 5, 14, true, 4.0, true, 100, 20);
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(grain, buy, new BuyBudgets(0, 0), 0).Verdict);
        }

        // --- the release pass and the reserve buy reasons ------------------------

        [Fact]
        public void IsReleasable_FoodIsATradeGood_TheReserveFloorIsPerUnit()
        {
            Assert.True(CashFloor.IsReleasable(false, 5, true, false, false, true, SellVerdict.CheckPrice));
            Assert.False(CashFloor.IsReleasable(false, 5, false, false, false, false, SellVerdict.CheckPrice));
        }

        [Fact]
        public void ReserveBuys_AreFreeAfterTheRelease_OnlyWhileTheGrainIsBelowTheReserveDays()
        {
            foreach (ReportReason reason in new[] { ReportReason.GrainReserve, ReportReason.FoodStopgap })
            {
                Assert.True(CashFloor.AllowedAfterRelease(reason, 4, 5, 900, 1117, 321));
                Assert.False(CashFloor.AllowedAfterRelease(reason, 5, 5, 900, 1117, 321));
                Assert.True(CashFloor.WageReserveSpendable(true, reason, 4, 5));
                Assert.False(CashFloor.WageReserveSpendable(true, reason, 5, 5));
            }
        }

        // --- report persistence ------------------------------------------------------

        [Fact]
        public void NewReasons_AndGrainFigures_SurviveTheHistoryRoundTrip()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            recorder.RecordUnit(ReportAction.Bought, "grain", "grain", "Grain", 6, ReportReason.GrainReserve, 0);
            recorder.RecordUnit(ReportAction.Bought, "fish", "fish", "Fish", 11, ReportReason.FoodStopgap, 0);
            recorder.SetGrainReserve(6, 5);
            TradeRunReport report = recorder.Close(83, 10f, 50f, 5f, false);

            TradeRunReport read = TradeReportSerializer.Read(TradeReportSerializer.Write(new[] { report })).Single();
            Assert.Equal(new[] { ReportReason.GrainReserve, ReportReason.FoodStopgap }, read.Lines.Select(l => l.Reason).ToArray());
            Assert.Equal(6, read.GrainDays);
            Assert.Equal(5, read.GrainTarget);
            Assert.NotNull(ReportTexts.ReasonText(ReportReason.GrainReserve));
            Assert.NotNull(ReportTexts.ReasonText(ReportReason.FoodStopgap));
        }

        [Fact]
        public void HistoryWithoutGrainFigures_StillLoads_AndAnUnknownReasonNameBecomesNone()
        {
            // The ATR2 format (cash floor, no grain tokens).
            string v2 = "4:ATR21:1" + "1:T1:11:01:51:61:11:11:11:11:11:0" + "4:1240" + "1:0";
            TradeRunReport old = TradeReportSerializer.Read(v2).Single();
            Assert.Equal(1240, old.CashFloor);
            Assert.Null(old.GrainDays);
            Assert.Null(old.GrainTarget);

            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            recorder.RecordUnit(ReportAction.Bought, "grain", "grain", "Grain", 6, ReportReason.GrainReserve, 0);
            string data = TradeReportSerializer.Write(new[] { recorder.Close(94, 10f, 50f, 5f, false) });
            string foreign = data.Replace("12:GrainReserve", "12:GrainReservX");
            Assert.NotEqual(data, foreign);
            Assert.Equal(ReportReason.None, TradeReportSerializer.Read(foreign).Single().Lines.Single().Reason);
        }

        // --- the food log line ----------------------------------------------------------

        [Fact]
        public void FoodRunLog_DescribesTheRunInOneCompactLine()
        {
            var log = new FoodRunLog();
            for (int i = 0; i < 15; i++)
            {
                log.AddBought("Grain", 6, true, false);
            }
            log.AddBought("Fish", 10, false, true);
            log.AddBought("Fish", 12, false, true);
            for (int i = 0; i < 4; i++)
            {
                log.AddSold("Beer", 52);
            }

            string line = log.DescribeRun(new[]
            {
                new KeyValuePair<string, int>("Grain", 30), new KeyValuePair<string, int>("Cheese", 3),
                new KeyValuePair<string, int>("Gone", 0)
            }, 6, 5, 9);

            Assert.Equal("bought Grain 15@6, Fish 2@11; sold Beer 4@52; kept Grain 30, Cheese 3; grain 6/5 days, total 9 days", line);
            Assert.Equal(15, log.GrainReserveUnits);
            Assert.Equal("2 Fish", log.DescribeStopgap());
            Assert.True(log.HasChatNews);
        }

        [Fact]
        public void FoodRunLog_QuietRun_HasNoChatNews_AndReadsNone()
        {
            var log = new FoodRunLog();
            log.AddBought("Wool", 5, false, false);   // not food in practice, but resale food is not reserve news
            Assert.False(log.HasChatNews);
            Assert.Equal("bought Wool 1@5; sold none; kept none; grain 0/5 days, total 0 days",
                log.DescribeRun(new KeyValuePair<string, int>[0], 0, 5, 0));
        }
    }
}
