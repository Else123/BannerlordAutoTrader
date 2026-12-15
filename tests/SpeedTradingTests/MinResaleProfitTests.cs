using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class MinResaleProfitTests
    {
        // Ample cargo and gold unless a test narrows them; weight 0 = no cargo or share cap.
        private static MinProfitCheck Resale(int minGold = MinResaleProfit.DefaultMinGold, int minPercent = MinResaleProfit.DefaultMinPercent, float average = 12f, int price = 10,
            int amount = 20, int gold = 1000, float weight = 0f, float capacity = 10000f, int shareRoom = int.MaxValue,
            ReportReason reason = ReportReason.ResaleProfit)
        {
            return MinResaleProfit.Check(reason, minGold, minPercent, average, price, amount, gold, weight,
                capacity, shareRoom);
        }

        // The shipped defaults, as the player has them: no literals, so changing a default shows up here.
        private static MinProfitCheck AtShippedDefaults(float average, int price, int amount, int gold = 50000)
        {
            return MinResaleProfit.Check(ReportReason.ResaleProfit, MinResaleProfit.DefaultMinGold,
                MinResaleProfit.DefaultMinPercent, average, price, amount, gold, 0f, 10000f, int.MaxValue);
        }

        [Fact]
        public void ShippedDefaultFloorIsTheGoldTermAlone()
        {
            // A rich party (50k gold) still has the plain default floor: the percent term is off.
            Assert.Equal(MinResaleProfit.DefaultMinGold, AtShippedDefaults(12f, 6, 1).Floor);
            Assert.Equal(0, MinResaleProfit.DefaultMinPercent);
        }

        [Fact]
        public void ShippedDefault_SingleClayAtPlusSixIsSkipped()
        {
            // The player's log: one clay for 6 gold, expected profit +6 (average 12, price 6, one unit).
            MinProfitCheck c = AtShippedDefaults(12f, 6, 1);
            Assert.Equal(6, c.ExpectedProfit);
            Assert.True(c.Skip);
        }

        [Fact]
        public void ShippedDefault_ProfitOneBelowTheFloorIsSkipped()
        {
            MinProfitCheck c = AtShippedDefaults(MinResaleProfit.DefaultMinGold - 1 + 10, 10, 1);
            Assert.Equal(MinResaleProfit.DefaultMinGold - 1, c.ExpectedProfit);
            Assert.True(c.Skip);
        }

        [Fact]
        public void ShippedDefault_ProfitExactlyAtTheFloorBuys()
        {
            MinProfitCheck c = AtShippedDefaults(MinResaleProfit.DefaultMinGold + 10, 10, 1);
            Assert.Equal(MinResaleProfit.DefaultMinGold, c.ExpectedProfit);
            Assert.False(c.Skip);
        }

        [Fact]
        public void ShippedDefault_ProfitOneAboveTheFloorBuys()
        {
            MinProfitCheck c = AtShippedDefaults(MinResaleProfit.DefaultMinGold + 1 + 10, 10, 1);
            Assert.Equal(MinResaleProfit.DefaultMinGold + 1, c.ExpectedProfit);
            Assert.False(c.Skip);
        }

        [Fact]
        public void BelowFloorSkips()
        {
            // 20 units x 2 gold = 40 expected; floor 41.
            MinProfitCheck c = Resale(minGold: 41);
            Assert.True(c.Skip);
            Assert.Equal(40, c.ExpectedProfit);
            Assert.Equal(41, c.Floor);
        }

        [Fact]
        public void AtFloorBuys()
        {
            MinProfitCheck c = Resale(minGold: 40);
            Assert.False(c.Skip);
            Assert.Equal(40, c.ExpectedProfit);
        }

        [Fact]
        public void SingleCheapUnitIsSkippedByDefaultFloor()
        {
            // The reported case: one clay at 6 gold, a gap of a couple of gold.
            Assert.True(Resale(average: 8f, price: 6, amount: 1).Skip);
        }

        [Fact]
        public void PercentTermDominatesWithLotsOfGold()
        {
            // 1 % of 10000 = 100 beats the 25 gold term; 40 expected is below it.
            MinProfitCheck c = Resale(minGold: 25, minPercent: 1, gold: 10000);
            Assert.Equal(100, c.Floor);
            Assert.True(c.Skip);
        }

        [Fact]
        public void PercentFloorBoundaryIsExact()
        {
            // 1 % of 4000 = 40 exactly: 40 expected buys. 1 % of 4001 rounds up to 41: skips.
            Assert.False(Resale(minGold: 0, minPercent: 1, gold: 4000).Skip);
            Assert.True(Resale(minGold: 0, minPercent: 1, gold: 4001).Skip);
        }

        [Fact]
        public void GoldTermDominatesWithLittleGold()
        {
            Assert.Equal(25, Resale(minGold: 25, minPercent: 1, gold: 500).Floor);
        }

        [Fact]
        public void BothZeroDisablesTheRule()
        {
            MinProfitCheck c = Resale(minGold: 0, minPercent: 0, average: 10.5f, price: 10, amount: 1);
            Assert.False(c.Skip);
            Assert.Equal(0, c.Floor);
        }

        [Theory]
        [InlineData(ReportReason.PackAnimalForCargo)]
        [InlineData(ReportReason.RidingMountForSpeed)]
        [InlineData(ReportReason.LivestockForHerd)]
        [InlineData(ReportReason.HardwoodForSmithing)]
        [InlineData(ReportReason.FoodReserveRestock)]
        [InlineData(ReportReason.None)]
        public void OtherPurposesAreNeverSkipped(ReportReason reason)
        {
            Assert.False(Resale(minGold: 1000, minPercent: 10, average: 10f, price: 10, amount: 1, reason: reason).Skip);
        }

        [Fact]
        public void MerchantAmountCapsTheUnits()
        {
            // 3 units x 2 gold = 6.
            Assert.Equal(6, Resale(amount: 3, minGold: 1).ExpectedProfit);
        }

        [Fact]
        public void ShareRuleCapsTheUnits()
        {
            // Weight 2, base capacity 1000, share 15 % -> limit 150 -> 75 units, 70 owned -> room for 5.
            int room = MinResaleProfit.ShareRoomUnits(2f, 1000f, 15, 70);
            Assert.Equal(5, room);
            Assert.Equal(10, Resale(amount: 20, weight: 2f, shareRoom: room).ExpectedProfit);
        }

        [Fact]
        public void ShareRoomMatchesTheBuyRuleBoundary()
        {
            // The buy rule allows a unit while own x weight < limit: own 74 x 2 = 148 < 150 yes, 75 x 2 = 150 no.
            Assert.Equal(1, MinResaleProfit.ShareRoomUnits(2f, 1000f, 15, 74));
            Assert.Equal(0, MinResaleProfit.ShareRoomUnits(2f, 1000f, 15, 75));
            Assert.Equal(0, MinResaleProfit.ShareRoomUnits(2f, 1000f, 15, 90));
        }

        [Fact]
        public void WeightlessGoodsHaveNoShareCap()
        {
            Assert.Equal(int.MaxValue, MinResaleProfit.ShareRoomUnits(0f, 1000f, 15, 5));
        }

        [Fact]
        public void FreeCargoCapsTheUnits()
        {
            // 7 free capacity / weight 2 = 3 units x 2 gold = 6.
            Assert.Equal(6, Resale(amount: 20, weight: 2f, capacity: 7f).ExpectedProfit);
            Assert.Equal(0, Resale(amount: 20, weight: 2f, capacity: -3f).ExpectedProfit);
        }

        [Fact]
        public void AffordableGoldCapsTheUnits()
        {
            // 35 gold / 10 = 3 units x 2 gold = 6.
            Assert.Equal(6, Resale(amount: 20, gold: 35, minGold: 1).ExpectedProfit);
        }

        [Fact]
        public void NoGapMeansNoProfit()
        {
            Assert.Equal(0, Resale(average: 9.9f, price: 10).ExpectedProfit);
            Assert.True(Resale(average: 9.9f, price: 10).Skip);
        }

        [Fact]
        public void FractionalAverageRoundsDown()
        {
            // 11.9 counts as 11: gap 1 x 20 = 20.
            Assert.Equal(20, Resale(average: 11.9f).ExpectedProfit);
        }

        [Fact]
        public void PriceZeroHasNoGoldCap()
        {
            // Free goods: 12 per unit x 20 units, nothing to divide the gold by.
            Assert.Equal(20, MinResaleProfit.ExpectedUnits(20, 0, 5, 0f, 10000f, int.MaxValue));
            Assert.Equal(240, Resale(average: 12f, price: 0, gold: 5).ExpectedProfit);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void NonPositiveMerchantAmountGivesNoUnits(int amount)
        {
            Assert.Equal(0, MinResaleProfit.ExpectedUnits(amount, 10, 1000, 0f, 10000f, int.MaxValue));
            MinProfitCheck c = Resale(amount: amount);
            Assert.False(c.Skip);
            Assert.Equal(0, c.ExpectedProfit);
        }

        [Fact]
        public void UnitsZeroIsNotAFloorSkip()
        {
            // No gold for even one unit, no cargo room, no share room: other buy checks decide, not the floor.
            Assert.False(Resale(gold: 5).Skip);
            Assert.False(Resale(weight: 2f, capacity: 1f).Skip);
            Assert.False(Resale(shareRoom: 0).Skip);
            Assert.Equal(MinResaleProfit.DefaultMinGold, Resale(gold: 5).Floor);
        }

        [Fact]
        public void FloorDoesNotOverflowWithHugeGold()
        {
            // 2147483647 x 10 does not fit an int: ceil(21474836470 / 100) = 214748365.
            Assert.Equal(214748365L, MinResaleProfit.Floor(0, 10, int.MaxValue));
            Assert.Equal(214748365L, MinResaleProfit.Floor(25, 10, int.MaxValue));
        }

        [Fact]
        public void GoldCapIsTheBindingLimit()
        {
            // 35 gold / price 10 = 3 units although the merchant has 20 and nothing else limits.
            Assert.Equal(3, MinResaleProfit.ExpectedUnits(20, 10, 35, 0f, 10000f, int.MaxValue));
            Assert.Equal(6, Resale(amount: 20, gold: 35, minGold: 1).ExpectedProfit);
            // Four units' worth of gold lifts the cap: 40 / 10 = 4.
            Assert.Equal(8, Resale(amount: 20, gold: 40, minGold: 1).ExpectedProfit);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void NonFiniteAverageIsNoProfit(float average)
        {
            Assert.Equal(0, MinResaleProfit.ExpectedProfit(average, 10, 20));
            Assert.True(Resale(average: average).Skip);
        }

        [Fact]
        public void HugeAverageDoesNotOverflow()
        {
            Assert.Equal((long)(int.MaxValue - 10) * 20, MinResaleProfit.ExpectedProfit(float.MaxValue, 10, 20));
        }

        [Fact]
        public void LargeStackOfGoodMarginBuys()
        {
            Assert.False(Resale(average: 100f, price: 80, amount: 30, gold: 5000, minPercent: 1).Skip);
        }
    }
}
