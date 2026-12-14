using System.Collections.Generic;
using System.Linq;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class BuyRankingTests
    {
        private static BuyCandidate Item(string key, int price, float weight, float expectedSell,
            BuyPurpose purpose = BuyPurpose.None)
        {
            return new BuyCandidate(key, price, weight, expectedSell, purpose);
        }

        private static string[] Keys(List<BuyCandidate> list)
        {
            return list.Select(c => c.StackKey).ToArray();
        }

        [Fact]
        public void PurposeTiers_AlwaysFirst_InTierOrder()
        {
            var input = new List<BuyCandidate>
            {
                Item("resale", 10, 1f, 1000f),
                Item("smelt", 10, 1f, 11f, BuyPurpose.SmeltFodder),
                Item("wood", 10, 1f, 11f, BuyPurpose.Hardwood),
                Item("pack", 10, 0f, 11f, BuyPurpose.PackAnimal),
                Item("riding", 10, 0f, 11f, BuyPurpose.RidingMount)
            };

            var ordered = BuyRanking.Order(input, 1000f, 1000f);

            Assert.Equal(new[] { "riding", "pack", "wood", "smelt", "resale" }, Keys(ordered));
        }

        [Fact]
        public void HardwoodTier_BeforeProfitGoods()
        {
            var input = new List<BuyCandidate>
            {
                Item("silver", 5, 0.1f, 500f),
                Item("hardwood", 20, 1f, 21f, BuyPurpose.Hardwood)
            };

            var ordered = BuyRanking.Order(input, 1000f, 1000f);

            Assert.Equal("hardwood", ordered[0].StackKey);
        }

        [Fact]
        public void CapacityBound_PrefersProfitPerWeight()
        {
            // Plenty of gold: A earns 10 per weight, B earns 5 per weight (but 5 per gold vs 0.1).
            var a = Item("A", 100, 1f, 110f);
            var b = Item("B", 10, 10f, 60f);

            var ordered = BuyRanking.Order(new List<BuyCandidate> { b, a }, 1e9f, 100f);

            Assert.Equal(new[] { "A", "B" }, Keys(ordered));
        }

        [Fact]
        public void GoldBound_PrefersProfitPerGold()
        {
            var a = Item("A", 100, 1f, 110f);
            var b = Item("B", 10, 10f, 60f);

            var ordered = BuyRanking.Order(new List<BuyCandidate> { a, b }, 100f, 1e9f);

            Assert.Equal(new[] { "B", "A" }, Keys(ordered));
        }

        [Fact]
        public void Mixed_BalancesBoth()
        {
            // All three earn 5. X is cheap but heavy, Y light but dear, Z uses a bit of each.
            var x = Item("X", 1, 10f, 6f);
            var y = Item("Y", 10, 0.1f, 15f);
            var z = Item("Z", 4, 4f, 9f);

            var ordered = BuyRanking.Order(new List<BuyCandidate> { x, y, z }, 100f, 100f);

            Assert.Equal(new[] { "Z", "Y", "X" }, Keys(ordered));
        }

        [Fact]
        public void NegativeProfit_RanksLast()
        {
            var loss = Item("loss", 1, 0.01f, 0.5f);
            var small = Item("small", 1000, 50f, 1001f);

            var ordered = BuyRanking.Order(new List<BuyCandidate> { loss, small }, 1000f, 1000f);

            Assert.Equal(new[] { "small", "loss" }, Keys(ordered));
        }

        [Fact]
        public void EqualScores_KeepInputOrder()
        {
            var input = new List<BuyCandidate>();
            for (int i = 0; i < 50; i++)
            {
                input.Add(Item("k" + i, 10, 1f, 20f));
            }

            var ordered = BuyRanking.Order(input, 1000f, 1000f);

            Assert.Equal(Keys(input), Keys(ordered));
        }

        [Fact]
        public void ZeroPriceZeroWeight_NoDivideByZero()
        {
            var free = Item("free", 0, 0f, 5f);
            var nothing = Item("nothing", 0, 0f, 0f);
            var normal = Item("normal", 10, 1f, 20f);

            var ordered = BuyRanking.Order(new List<BuyCandidate> { normal, nothing, free }, 1000f, 1000f);

            Assert.Equal("free", ordered[0].StackKey);
            Assert.False(float.IsNaN(BuyRanking.Score(free, 1000f, 1000f)));
            Assert.False(float.IsInfinity(BuyRanking.Score(free, 1000f, 1000f)));
            Assert.Equal(0f, BuyRanking.Score(nothing, 1000f, 1000f));
            Assert.Equal(ScarceResource.None, BuyRanking.Dominant(free, 1000f, 1000f));
        }

        [Fact]
        public void NonPositiveBudget_KeepsInputOrder()
        {
            var input = new List<BuyCandidate>
            {
                Item("c", 10, 1f, 12f),
                Item("a", 10, 1f, 90f),
                Item("pack", 10, 0f, 11f, BuyPurpose.PackAnimal),
                Item("b", 10, 1f, 50f)
            };

            Assert.Equal(new[] { "pack", "c", "a", "b" }, Keys(BuyRanking.Order(input, 0f, 1000f)));
            Assert.Equal(new[] { "pack", "c", "a", "b" }, Keys(BuyRanking.Order(input, 1000f, -5f)));
            Assert.Equal(0f, BuyRanking.Score(input[0], 0f, 1000f));
            Assert.Equal(ScarceResource.None, BuyRanking.Dominant(input[0], 1000f, 0f));
        }

        [Fact]
        public void Dominant_NamesLargerShare()
        {
            var heavy = Item("heavy", 1, 50f, 10f);
            var dear = Item("dear", 500, 1f, 600f);

            Assert.Equal(ScarceResource.Capacity, BuyRanking.Dominant(heavy, 1000f, 100f));
            Assert.Equal(ScarceResource.Gold, BuyRanking.Dominant(dear, 1000f, 100f));
        }

        [Theory]
        [InlineData(0, BuyPurpose.SmeltFodder)]
        [InlineData(5, BuyPurpose.SmeltFodder)]
        [InlineData(10, BuyPurpose.None)]
        [InlineData(11, BuyPurpose.None)]
        public void SmeltFodder_OnlyWhileHardwoodBelowTarget(int hardwood, BuyPurpose expected)
        {
            Assert.Equal(expected, BuyRanking.PurposeFor(false, false, true, false, true, true, hardwood, 0, 10));
        }

        [Fact]
        public void Hardwood_OnlyWhileBelowTarget_AndMountsComeFirst()
        {
            Assert.Equal(BuyPurpose.Hardwood, BuyRanking.PurposeFor(false, false, false, true, true, true, 3, 0, 10));
            Assert.Equal(BuyPurpose.None, BuyRanking.PurposeFor(false, false, false, true, true, true, 10, 0, 10));
            Assert.Equal(BuyPurpose.None, BuyRanking.PurposeFor(false, false, false, true, true, false, 3, 0, 10));
            Assert.Equal(BuyPurpose.PackAnimal, BuyRanking.PurposeFor(true, true, true, false, true, true, 0, 0, 10));
            Assert.Equal(BuyPurpose.RidingMount, BuyRanking.PurposeFor(true, false, false, false, true, true, 0, 0, 10));
            Assert.Equal(BuyPurpose.None, BuyRanking.PurposeFor(false, false, true, false, false, true, 0, 0, 10));
        }

        [Theory]
        [InlineData(10, 0, BuyPurpose.SmeltFodder)]
        [InlineData(10, 39, BuyPurpose.SmeltFodder)]
        [InlineData(10, 40, BuyPurpose.None)]
        [InlineData(0, 60, BuyPurpose.None)]
        public void SmeltFodder_TierFollowsStockPlusCarriedYield_NotTheStockAlone(int stock, int carried,
            BuyPurpose expected)
        {
            // Weapons the party already carries for smelting cover part of the hardwood gap.
            Assert.Equal(expected, BuyRanking.PurposeFor(false, false, true, false, true, true, stock, carried, 50));
        }

        [Fact]
        public void Hardwood_TierAlsoCountsTheCarriedYield()
        {
            Assert.Equal(BuyPurpose.Hardwood, BuyRanking.PurposeFor(false, false, false, true, true, true, 10, 39, 50));
            Assert.Equal(BuyPurpose.None, BuyRanking.PurposeFor(false, false, false, true, true, true, 10, 40, 50));
        }

        [Fact]
        public void SkippedProfitable_SkipVerdict_NotCounted()
        {
            Assert.False(BuyRanking.CountsAsSkippedProfitable(0, 10f, BuyVerdict.Skip));
        }

        [Fact]
        public void SkippedProfitable_CheckPriceWithNothingBought_Counted()
        {
            Assert.True(BuyRanking.CountsAsSkippedProfitable(0, 10f, BuyVerdict.CheckPrice));
        }

        [Fact]
        public void SkippedProfitable_UnitsBought_NotCounted()
        {
            Assert.False(BuyRanking.CountsAsSkippedProfitable(2, 10f, BuyVerdict.CheckPrice));
        }

        [Fact]
        public void SkippedProfitable_NoProfit_NotCounted()
        {
            Assert.False(BuyRanking.CountsAsSkippedProfitable(0, 0f, BuyVerdict.CheckPrice));
            Assert.False(BuyRanking.CountsAsSkippedProfitable(0, -5f, BuyVerdict.CheckPrice));
        }
    }
}
