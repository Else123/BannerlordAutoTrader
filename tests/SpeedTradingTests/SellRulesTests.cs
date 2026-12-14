using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class SellRulesTests
    {
        // ---- AC8 / AC4 / AC9: does the loss-floor veto apply to this sale? ----

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void Veto_AppliesToArmorAndWeaponReleasedByTierRule(bool isArmor, bool isWeapon)
        {
            Assert.True(SellRules.LossVetoApplies(SellVerdict.Sell, SellBudget.None, isArmor, isWeapon, true, true));
        }

        [Fact]
        public void Veto_NotForOtherGoodsReleasedWithoutPriceCheck()
        {
            // Food above the stack limit, livestock junk and the like: Sell verdict, no gear.
            Assert.False(SellRules.LossVetoApplies(SellVerdict.Sell, SellBudget.None, false, false, true, true));
        }

        [Theory]
        [InlineData(SellBudget.RegularMount)]
        [InlineData(SellBudget.WarMount)]
        [InlineData(SellBudget.NobleMount)]
        [InlineData(SellBudget.PackAnimal)]
        [InlineData(SellBudget.Livestock)]
        public void Veto_NeverForBudgetedAnimalSales(SellBudget budget)
        {
            Assert.False(SellRules.LossVetoApplies(SellVerdict.Sell, budget, true, true, true, true));
            Assert.False(SellRules.LossVetoApplies(SellVerdict.Sell, budget, false, false, true, true));
        }

        [Fact]
        public void Veto_AppliesOnPricePathForAnyGood()
        {
            Assert.True(SellRules.LossVetoApplies(SellVerdict.CheckPrice, SellBudget.None, false, false, true, true));
            Assert.True(SellRules.LossVetoApplies(SellVerdict.CheckPrice, SellBudget.None, true, false, true, true));
        }

        [Fact]
        public void Veto_NeverWhenKept()
        {
            Assert.False(SellRules.LossVetoApplies(SellVerdict.Keep, SellBudget.None, true, false, true, true));
        }

        [Fact]
        public void Veto_NotWithoutPurchaseRecord()
        {
            Assert.False(SellRules.LossVetoApplies(SellVerdict.CheckPrice, SellBudget.None, false, false, false, true));
            Assert.False(SellRules.LossVetoApplies(SellVerdict.Sell, SellBudget.None, true, false, false, true));
        }

        [Fact]
        public void Veto_NotWhenOptionOff()
        {
            Assert.False(SellRules.LossVetoApplies(SellVerdict.CheckPrice, SellBudget.None, false, false, true, false));
            Assert.False(SellRules.LossVetoApplies(SellVerdict.Sell, SellBudget.None, true, false, true, false));
        }

        // ---- AC5 / AC6 / AC7: the price trigger of the pricing modes ----

        [Fact]
        public void Rumours_ProfitTaking_SellsAt125PercentOfPaid()
        {
            // Market average equals the price, so only the record can release it.
            Assert.True(SellRules.PriceAllowsSale(true, 125, 125f, 100, 0));
            Assert.True(SellRules.PriceAllowsSale(true, 200, 200f, 100, 0));
            Assert.False(SellRules.PriceAllowsSale(true, 124, 124f, 100, 0));
        }

        [Fact]
        public void Rumours_ProfitTakingPercent_SetsThePurchaseTrigger()
        {
            // Market average equals the price, so only the record can release it.
            Assert.True(SellRules.PriceAllowsSale(true, 110, 110f, 100, 0, 110));
            Assert.False(SellRules.PriceAllowsSale(true, 109, 109f, 100, 0, 110));
            Assert.True(SellRules.PriceAllowsSale(true, 150, 150f, 100, 0, 150));
            Assert.False(SellRules.PriceAllowsSale(true, 149, 149f, 100, 0, 150));
        }

        [Fact]
        public void Rumours_ProfitTakingPercent_ExactHitSells()
        {
            // 1.07f is not exact in float; the threshold must still be reached by price 107 (review W2).
            Assert.True(SellRules.PriceAllowsSale(true, 107, 107f, 100, 0, 107));
            Assert.False(SellRules.PriceAllowsSale(true, 106, 106f, 100, 0, 107));
        }

        [Fact]
        public void Thresholds_IgnoresProfitTakingPercent()
        {
            Assert.False(SellRules.PriceAllowsSale(false, 105, 100f, 100, 110, 101));
            Assert.True(SellRules.PriceAllowsSale(false, 110, 100f, 500, 110, 200));
        }

        [Fact]
        public void Rumours_BelowProfitTaking_StillSellsOnGoodMarketPrice()
        {
            // AC6: not blocked forever; 1.2 over the average releases it.
            Assert.True(SellRules.PriceAllowsSale(true, 110, 90f, 100, 0));
            Assert.False(SellRules.PriceAllowsSale(true, 108, 90f, 100, 0));
        }

        [Fact]
        public void Rumours_WithoutRecord_UsesAverageOnly()
        {
            Assert.False(SellRules.PriceAllowsSale(true, 200, 200f, 0, 0));
            Assert.True(SellRules.PriceAllowsSale(true, 121, 100f, 0, 0));
            Assert.False(SellRules.PriceAllowsSale(true, 120, 100f, 0, 0));
        }

        [Fact]
        public void Thresholds_ComparesToAverageOnly()
        {
            Assert.True(SellRules.PriceAllowsSale(false, 110, 100f, 500, 110));
            Assert.False(SellRules.PriceAllowsSale(false, 109, 100f, 500, 110));
            Assert.True(SellRules.PriceAllowsSale(false, 110, 100f, 0, 110));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Trigger_IsMonotonicInPrice_SoBetterMarketAlsoSells(bool simpleAi)
        {
            // A stack held here for a town paying q >= p is sold there whenever the trigger says
            // "sell" at p, given the same average (the average is location dependent in the game).
            int[] paids = { 0, 40, 100, 333 };
            float[] averages = { 30f, 100f, 250f };
            int[] thresholds = { 0, 100, 110, 150 };
            foreach (int paid in paids)
            {
                foreach (float avg in averages)
                {
                    foreach (int thr in thresholds)
                    {
                        bool previous = false;
                        for (int price = 1; price <= 800; price++)
                        {
                            bool sells = SellRules.PriceAllowsSale(simpleAi, price, avg, paid, thr);
                            Assert.True(sells || !previous,
                                "trigger turned off again at price " + price + " paid=" + paid + " avg=" + avg + " thr=" + thr);
                            previous = sells;
                        }
                    }
                }
            }
        }
    }
}
