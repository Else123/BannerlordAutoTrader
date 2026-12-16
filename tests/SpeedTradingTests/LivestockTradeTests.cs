using System;
using System.Collections.Generic;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>Engine-free livestock trade figures (docs/SPEC-LIVESTOCK-TRADE.md).</summary>
    public class LivestockTradeTests
    {
        private static LivestockOffer Offer(int sell, double days = 0.0, string town = "T")
        {
            return new LivestockOffer(sell, days, town);
        }

        // ---- herd figures and room ----

        [Fact]
        public void HerdFigures_FollowTheVanillaFormula()
        {
            // pack + livestock + max(0, mounts - foot)
            var l = HerdLedger.FromRoster(pack: 4, livestock: 6, mounts: 30, menWithoutHorse: 25);
            Assert.Equal(4 + 6 + 5, l.Herd);
            Assert.Equal(15, HerdLedger.FromRoster(4, 6, 30, 25).Herd);
            Assert.Equal(10, HerdLedger.FromRoster(4, 6, 20, 25).Herd);   // fewer mounts than foot soldiers: no excess
        }

        [Fact]
        public void Room_IsStopAtMinusHerdMinusReserved()
        {
            // men 50, band 5 -> stop at 45; herd 10, reserved 7 -> room 28
            Assert.Equal(28, LivestockTrade.Room(50, 10, 10, 7));
        }

        [Fact]
        public void Room_BufferZero_FillsToMenExactly()
        {
            Assert.Equal(40, LivestockTrade.Room(50, 0, 10, 0));
        }

        [Theory]
        [InlineData(50, 10, 60, 0)]
        [InlineData(50, 10, 40, 10)]
        [InlineData(0, 10, 0, 0)]
        [InlineData(-3, 10, 0, 0)]
        public void Room_NeverNegative(int men, int percent, int herd, int reserved)
        {
            Assert.Equal(0, LivestockTrade.Room(men, percent, herd, reserved));
        }

        [Fact]
        public void Cap_HoldsOverRandomBuySequences()
        {
            var rnd = new Random(650);
            for (int round = 0; round < 2000; round++)
            {
                int men = rnd.Next(1, 201);
                int percent = rnd.Next(0, 4) * 10;
                int pack = rnd.Next(0, men + 1);
                int livestock = rnd.Next(0, men - pack + 1);
                int mounts = rnd.Next(0, men + 1);
                int foot = rnd.Next(0, men + 1);
                var ledger = HerdLedger.FromRoster(pack, livestock, mounts, foot);
                if (ledger.Herd > men)
                {
                    continue;   // a party already over the cap is HerdSurplus business, not a buy sequence
                }
                int free = men - ledger.Herd;
                int buyPack = rnd.Next(0, free + 1);
                int buyHerd = rnd.Next(0, free - buyPack + 1);
                int reserved = buyPack + buyHerd;

                for (int pass = 0; pass < 2; pass++)
                {
                    // trade buys as many as the room allows (the live gate may buy fewer, never more)
                    int room = LivestockTrade.Room(men, percent, ledger.Herd, reserved);
                    for (int i = 0; i < room; i++)
                    {
                        ledger.Bought(HerdKind.Livestock);
                        Assert.True(ledger.Herd <= men);
                    }
                    // the entitled budgets still fit afterwards
                    int pk = Math.Min(buyPack, rnd.Next(0, buyPack + 1));
                    for (int i = 0; i < pk; i++)
                    {
                        ledger.Bought(HerdKind.Pack);
                        buyPack--;
                        reserved--;
                        Assert.True(ledger.Herd <= men);
                    }
                    int hd = Math.Min(buyHerd, rnd.Next(0, buyHerd + 1));
                    for (int i = 0; i < hd; i++)
                    {
                        ledger.Bought(HerdKind.Livestock);
                        buyHerd--;
                        reserved--;
                        Assert.True(ledger.Herd <= men);
                    }
                }
                Assert.True(ledger.Herd + reserved <= men);
            }
        }

        [Fact]
        public void Ledger_BoughtAndSold_MoveTheFigures()
        {
            var l = new HerdLedger(2, 3, 1);
            l.Bought(HerdKind.Livestock);
            l.Bought(HerdKind.Pack);
            l.Sold(HerdKind.Livestock);
            l.Sold(HerdKind.Livestock);
            l.Sold(HerdKind.Pack);
            Assert.Equal(2, l.Livestock);
            Assert.Equal(2, l.Pack);
            Assert.Equal(1, l.ExcessMounts);
            Assert.Equal(5, l.Herd);
        }

        // ---- price impact ----

        [Fact]
        public void SellPriceAt_FirstUnitIsExact()
        {
            Assert.Equal(159, LivestockTrade.SellPriceAt(159, 0));
        }

        [Fact]
        public void SellPriceAt_IsBelowTheMeasuredCowAndSheepPoints()
        {
            Assert.True(LivestockTrade.SellPriceAt(159, 11) <= 108);
            Assert.True(LivestockTrade.SellPriceAt(137, 19) <= 66);
            Assert.Equal((int)Math.Floor(159 * Math.Pow(12.0, -LivestockTrade.SellImpactExponent) + 1e-9), LivestockTrade.SellPriceAt(159, 11));
        }

        [Theory]
        [InlineData(283, 4, 186)]
        [InlineData(283, 9, 153)]
        [InlineData(267, 9, 148)]
        [InlineData(131, 4, 93)]
        [InlineData(131, 9, 77)]
        [InlineData(131, 19, 63)]
        [InlineData(96, 4, 67)]
        [InlineData(96, 9, 56)]
        [InlineData(96, 19, 46)]
        [InlineData(90, 4, 64)]
        [InlineData(90, 9, 53)]
        [InlineData(90, 19, 43)]
        public void SellPriceAt_IsAtOrBelowTheM4HighPricePoints(int first, int queue, int measuredLast)
        {
            // last-unit sell prices measured in rig job 20261216-011020-a758 (M4, high-price towns)
            Assert.True(LivestockTrade.SellPriceAt(first, queue) <= measuredLast);
        }

        [Theory]
        [InlineData(283, 10, 1940)]
        [InlineData(271, 5, 1074)]
        [InlineData(131, 10, 953)]
        [InlineData(133, 20, 1642)]
        [InlineData(96, 5, 395)]
        [InlineData(96, 20, 1192)]
        [InlineData(64, 20, 1037)]
        public void LotRevenue_IsAtOrBelowTheM4MeasuredRevenue(int first, int size, int measuredRevenue)
        {
            int revenue = 0;
            for (int q = 0; q < size; q++)
            {
                revenue += LivestockTrade.SellPriceAt(first, q);
            }
            Assert.True(revenue <= measuredRevenue, "model " + revenue + " > measured " + measuredRevenue);
        }

        // ---- travel days and margin ----

        [Fact]
        public void TravelDays_DistanceOverSpeedTimes24()
        {
            double days;
            Assert.True(LivestockTrade.TryTravelDays(150.0, 5.0, 0.0, out days));
            Assert.Equal(1.25, days, 9);
        }

        [Fact]
        public void TravelDays_SpeedZero_UsesTheFallback()
        {
            double days;
            Assert.True(LivestockTrade.TryTravelDays(120.0, 0.0, 5.0, out days));
            Assert.Equal(1.0, days, 9);
        }

        [Fact]
        public void TravelDays_NoSpeed_NoBuy()
        {
            double days;
            Assert.False(LivestockTrade.TryTravelDays(150.0, 0.0, 0.0, out days));
            Assert.False(LivestockTrade.TryTravelDays(150.0, -1.0, 0.0, out days));
        }

        [Fact]
        public void Margin_SubtractsCapitalCostPerDay()
        {
            // 120 / 100 - 1 = 20 %, minus 1 % x 2 days
            Assert.Equal(0.18, LivestockTrade.Margin(120, 0, 100, 2.0), 9);
        }

        [Fact]
        public void Margin_FallsWithQueuePosition()
        {
            double a = LivestockTrade.Margin(159, 0, 81, 1.0);
            double b = LivestockTrade.Margin(159, 5, 81, 1.0);
            double c = LivestockTrade.Margin(159, 10, 81, 1.0);
            Assert.True(a > b && b > c);
        }

        [Fact]
        public void Margin_ExactlyAtMinimumBuys_OneBelowSkips()
        {
            var atMin = LivestockTrade.Decide(10, 0, 100, new[] { Offer(110) }, 10);
            Assert.True(atMin.Buy);
            var below = LivestockTrade.Decide(10, 0, 100, new[] { Offer(109) }, 10);
            Assert.False(below.Buy);
            Assert.Equal(LivestockSkip.MarginBelowMinimum, below.Skip);
        }

        [Fact]
        public void Reference_IsSecondBest_OrTheOnlyOffer()
        {
            var best = Offer(200, 0, "Best");
            var second = Offer(150, 0, "Second");
            var third = Offer(110, 0, "Third");
            var d = LivestockTrade.Decide(10, 0, 100, new[] { third, best, second }, 10);
            Assert.True(d.Buy);
            Assert.Equal("Second", d.Offer.Town);
            Assert.Equal(0.5, d.Margin, 9);

            var only = LivestockTrade.Decide(10, 0, 100, new[] { best }, 10);
            Assert.Equal("Best", only.Offer.Town);
        }

        [Fact]
        public void Reference_SecondBestBelowMinimum_NoBuyEvenWithAGreatBest()
        {
            var d = LivestockTrade.Decide(10, 0, 100, new[] { Offer(300), Offer(105) }, 10);
            Assert.False(d.Buy);
            Assert.Equal(LivestockSkip.MarginBelowMinimum, d.Skip);
        }

        [Fact]
        public void NoOffers_NoBuy()
        {
            var d = LivestockTrade.Decide(10, 0, 100, new LivestockOffer[0], 10);
            Assert.False(d.Buy);
            Assert.Equal(LivestockSkip.NoOffer, d.Skip);
        }

        [Fact]
        public void NoRoom_NoBuy_HerdFull()
        {
            var d = LivestockTrade.Decide(0, 0, 100, new[] { Offer(500) }, 10);
            Assert.False(d.Buy);
            Assert.Equal(LivestockSkip.HerdFull, d.Skip);
        }

        [Fact]
        public void QueueAtMaxLot_NoBuy()
        {
            var offers = new[] { Offer(100000) };
            Assert.True(LivestockTrade.Decide(50, LivestockTrade.MaxLotUnits - 1, 100, offers, 10).Buy);
            var d = LivestockTrade.Decide(50, LivestockTrade.MaxLotUnits, 100, offers, 10);
            Assert.False(d.Buy);
            Assert.Equal(LivestockSkip.LotBeyondRange, d.Skip);
        }

        [Fact]
        public void BuyPriceZeroOrLess_NoBuy()
        {
            Assert.False(LivestockTrade.Decide(5, 0, 0, new[] { Offer(100) }, 10).Buy);
        }

        // ---- lot plan ----

        [Fact]
        public void PlanLot_StopsAtFirstUnitBelowMargin()
        {
            var plan = LivestockTrade.PlanLot(0, 81, 100, 100, 100000, new[] { Offer(159, 1.25) }, 10, 0, 0);
            Assert.False(plan.Skipped);
            Assert.Equal(6, plan.Units);   // the live gate stops after 7 (q 0..6); the 1 % buy impact per unit stops the plan one unit earlier
            var next = LivestockTrade.Decide(100, plan.Units, (int)Math.Round(81 * Math.Pow(1.01, plan.Units)), new[] { Offer(159, 1.25) }, 10);
            Assert.False(next.Buy);
        }

        [Fact]
        public void PlanLot_CappedByRoomStockGold()
        {
            var offers = new[] { Offer(1000) };
            Assert.Equal(3, LivestockTrade.PlanLot(0, 100, 3, 50, 100000, offers, 10, 0, 0).Units);
            Assert.Equal(4, LivestockTrade.PlanLot(0, 100, 50, 4, 100000, offers, 10, 0, 0).Units);
            Assert.Equal(2, LivestockTrade.PlanLot(0, 100, 50, 50, 250, offers, 10, 0, 0).Units);
            Assert.Equal(LivestockTrade.MaxLotUnits, LivestockTrade.PlanLot(0, 100, 99, 99, 1000000, offers, 10, 0, 0).Units);
        }

        [Fact]
        public void PlanLot_QueueShortensTheLot()
        {
            var offers = new[] { Offer(1000) };
            Assert.Equal(LivestockTrade.MaxLotUnits - 5, LivestockTrade.PlanLot(5, 100, 99, 99, 1000000, offers, 10, 0, 0).Units);
        }

        [Fact]
        public void PlanLot_BelowMinProfitFloor_Skips()
        {
            var offers = new[] { Offer(160) };   // 3 units sell for 160, 131, 117 against 100..102 = about 100 gold
            var ok = LivestockTrade.PlanLot(0, 100, 3, 3, 10000, offers, 10, 50, 0);
            Assert.False(ok.Skipped);
            var skip = LivestockTrade.PlanLot(0, 100, 3, 3, 10000, offers, 10, 500, 0);
            Assert.True(skip.Skipped);
            Assert.Equal(500, skip.Floor);
            Assert.True(skip.ExpectedProfit < 500);
            // the percent-of-gold floor counts too
            Assert.True(LivestockTrade.PlanLot(0, 100, 3, 3, 10000, offers, 10, 0, 10).Skipped);   // 10 % of 10000 = 1000
        }

        [Fact]
        public void PlanLot_BothFloorsZero_RuleOff()
        {
            var plan = LivestockTrade.PlanLot(0, 100, 3, 3, 10000, new[] { Offer(111) }, 10, 0, 0);
            Assert.False(plan.Skipped);
            Assert.Equal(0, plan.Floor);
            Assert.True(plan.Units >= 1);
        }

        [Fact]
        public void PlanLot_NoUnitPasses_ReportsTheUnitSkip()
        {
            var plan = LivestockTrade.PlanLot(0, 100, 5, 5, 10000, new[] { Offer(101) }, 10, 0, 0);
            Assert.True(plan.Skipped);
            Assert.Equal(0, plan.Units);
            Assert.Equal(LivestockSkip.MarginBelowMinimum, plan.Skip);
        }

        // ---- sell side ----

        [Fact]
        public void SellTrigger_AtMargin_Sells_OneBelowKeeps()
        {
            Assert.True(LivestockTrade.PriceAllowsSale(110, 100, 10, false));
            Assert.False(LivestockTrade.PriceAllowsSale(109, 100, 10, true));
        }

        [Fact]
        public void SellTrigger_NoRecord_UsesGenericRule()
        {
            Assert.True(LivestockTrade.PriceAllowsSale(50, 0, 10, true));
            Assert.False(LivestockTrade.PriceAllowsSale(500, 0, 10, false));
        }

        [Theory]
        [InlineData(5, 5, false)]
        [InlineData(6, 5, true)]
        [InlineData(0, 0, false)]
        [InlineData(1, 0, true)]
        public void MayLeaveForPrice_IsUnitExact(int livestockBefore, int keep, bool expected)
        {
            Assert.Equal(expected, LivestockTrade.MayLeaveForPrice(livestockBefore, keep));
        }

        [Theory]
        [InlineData(5, false, 30, 5)]
        [InlineData(5, true, 30, 30)]
        [InlineData(40, true, 30, 40)]
        public void KeepFloor_IsReserveOrHerdTarget(int reserve, bool buyLivestock, int target, int expected)
        {
            Assert.Equal(expected, LivestockTrade.KeepFloor(reserve, buyLivestock, target));
        }

        [Fact]
        public void WorkedExample_Cow81To159_Buys7Units()
        {
            // distance 150, speed 5 -> 1.25 days; unit q is bought while 159 * (1+q)^-0.28 >= 81 * 1.1125 (q=6: 92, q=7: 88)
            double days;
            Assert.True(LivestockTrade.TryTravelDays(150.0, 5.0, 0.0, out days));
            var offers = new List<LivestockOffer> { Offer(159, days, "Sanala") };
            int bought = 0;
            while (LivestockTrade.Decide(100, bought, 81, offers, 10).Buy)
            {
                bought++;
            }
            Assert.Equal(7, bought);
        }

        [Fact]
        public void Offers_BeyondMaxOfferDays_AreIgnored()
        {
            var far = new List<LivestockOffer> { Offer(300, LivestockTrade.MaxOfferDays + 0.1, "Far") };
            LivestockBuyDecision d = LivestockTrade.Decide(10, 0, 80, far, 10);
            Assert.False(d.Buy);
            Assert.Equal(LivestockSkip.NoOffer, d.Skip);
            Assert.Equal(LivestockSkip.NoOffer, LivestockTrade.PlanLot(0, 80, 10, 10, 10000, far, 10, 0, 0).Skip);
        }

        [Fact]
        public void Offers_AtMaxOfferDays_Count_AndAFarOneDoesNotBecomeTheReference()
        {
            var at = new List<LivestockOffer> { Offer(300, LivestockTrade.MaxOfferDays, "Edge") };
            Assert.True(LivestockTrade.Decide(10, 0, 80, at, 10).Buy);
            // the far offer would be the best one; ignored, the near one is the only (= reference) offer
            var mixed = new List<LivestockOffer> { Offer(900, 12.0, "Far"), Offer(100, 0.5, "Near") };
            LivestockBuyDecision d = LivestockTrade.Decide(10, 0, 80, mixed, 10);
            Assert.Equal("Near", d.Offer.Town);
        }

        [Fact]
        public void Sold_ReportsAClampAtZero()
        {
            var l = new HerdLedger(1, 1, 0);
            Assert.False(l.Sold(HerdKind.Livestock));
            Assert.True(l.Sold(HerdKind.Livestock));
            Assert.Equal(0, l.Livestock);
            Assert.False(l.Sold(HerdKind.Pack));
            Assert.True(l.Sold(HerdKind.Pack));
            Assert.Equal(0, l.Pack);
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(150.0, true)]
        [InlineData(-1.0, false)]
        [InlineData(double.NaN, false)]
        [InlineData(double.PositiveInfinity, false)]
        public void HasDistance_RejectsNaNNegativeAndInfinite(double distance, bool expected)
        {
            Assert.Equal(expected, LivestockTrade.HasDistance(distance));
        }

        [Fact]
        public void Livestock_IsNeverStashed()
        {
            Assert.False(LivestockTrade.MayStash(true));
            Assert.True(LivestockTrade.MayStash(false));
        }
    }
}
