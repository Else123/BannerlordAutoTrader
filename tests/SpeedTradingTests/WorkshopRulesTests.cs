using System.Collections.Generic;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The engine-free workshop rules of T-0629 slice 1: paid productions, q_c, I and the representative item.</summary>
    public class WorkshopRulesTests
    {
        private static ProductionEntry E(string category, bool tradeGood, int count)
        {
            return new ProductionEntry(category, tradeGood, count);
        }

        private static ProductionPlain P(double speed, ProductionEntry[] inputs, ProductionEntry[] outputs)
        {
            return new ProductionPlain { Speed = speed, Inputs = inputs, Outputs = outputs };
        }

        private static double Units(ProductionTotals t, string id)
        {
            foreach (KeyValuePair<string, double> kv in t.OutputUnitsPerDay)
            {
                if (kv.Key == id)
                {
                    return kv.Value;
                }
            }
            return double.NaN;
        }

        private static double Payments(ProductionTotals t, string id)
        {
            foreach (KeyValuePair<string, double> kv in t.InputPaymentsPerDay)
            {
                if (kv.Key == id)
                {
                    return kv.Value;
                }
            }
            return double.NaN;
        }

        // --- paid productions, q_c and I -----------------------------------

        [Fact]
        public void PaidProduction_OutputIsSpeedTimesCount()
        {
            ProductionTotals t = WorkshopRules.Aggregate(new[] { P(2.0, new[] { E("grain", true, 3) }, new[] { E("beer", true, 2) }) });

            Assert.Equal(4.0, Units(t, "beer"));
        }

        [Fact]
        public void InputIsPaidOncePerCycle_NotPerCount()
        {
            ProductionTotals t = WorkshopRules.Aggregate(new[] { P(1.5, new[] { E("grain", true, 3) }, new[] { E("beer", true, 1) }) });

            Assert.Equal(1.5, Payments(t, "grain"));   // not 4.5
        }

        [Fact]
        public void SameCategoryInTwoProductions_AddsUp()
        {
            ProductionTotals t = WorkshopRules.Aggregate(new[]
            {
                P(1.0, new[] { E("grain", true, 1) }, new[] { E("beer", true, 1) }),
                P(0.5, new[] { E("grain", true, 2) }, new[] { E("beer", true, 4) })
            });

            Assert.Equal(3.0, Units(t, "beer"));
            Assert.Equal(1.5, Payments(t, "grain"));
        }

        [Fact]
        public void ProductionWithANonTradeGoodOutput_CountsNothing()
        {
            // Vanilla credits nothing and charges nothing there: neither the trade-good output nor the inputs count.
            ProductionTotals t = WorkshopRules.Aggregate(new[]
            {
                P(1.0, new[] { E("grain", true, 1) }, new[] { E("beer", true, 1), E("tool", false, 1) })
            });

            Assert.Empty(t.OutputUnitsPerDay);
            Assert.Empty(t.InputPaymentsPerDay);
        }

        [Fact]
        public void ProductionWithANonTradeGoodInput_CountsNothing()
        {
            ProductionTotals t = WorkshopRules.Aggregate(new[]
            {
                P(1.0, new[] { E("charcoal", false, 1) }, new[] { E("tools", true, 1) }),
                P(1.0, new[] { E("grain", true, 1) }, new[] { E("beer", true, 1) })
            });

            Assert.True(double.IsNaN(Units(t, "tools")));
            Assert.Equal(1.0, Units(t, "beer"));
            Assert.Single(t.InputPaymentsPerDay);
        }

        [Fact]
        public void UnknownCategory_MakesTheProductionUnpaid()
        {
            ProductionTotals t = WorkshopRules.Aggregate(new[] { P(1.0, new ProductionEntry[0], new[] { E(null, false, 1) }) });

            Assert.Empty(t.OutputUnitsPerDay);
        }

        [Fact]
        public void NothingToAggregate_GivesEmptyTotals()
        {
            Assert.Empty(WorkshopRules.Aggregate(null).OutputUnitsPerDay);
            Assert.Empty(WorkshopRules.Aggregate(new ProductionPlain[0]).InputPaymentsPerDay);
        }

        // --- the representative item -----------------------------------------

        private static ItemCandidate C(int value, string id, string culture = null, bool producible = true)
        {
            return new ItemCandidate(value, id, culture, producible);
        }

        [Fact]
        public void Representative_PrefersTheCheapestItemOfNoneNeutralOrTownCulture()
        {
            var items = new[]
            {
                C(10, "cheap_foreign", "vlandia"),
                C(40, "pricey_town", "sturgia"),
                C(30, "neutral", "neutral_culture"),
                C(20, "none")
            };

            Assert.Equal(3, WorkshopRules.PickRepresentative(items, "sturgia"));
            Assert.Equal(3, WorkshopRules.PickRepresentative(items, "empire"));
        }

        [Fact]
        public void Representative_TownCultureItemCanWin()
        {
            var items = new[] { C(25, "town", "sturgia"), C(30, "none") };

            Assert.Equal(0, WorkshopRules.PickRepresentative(items, "sturgia"));
            Assert.Equal(1, WorkshopRules.PickRepresentative(items, "empire"));
        }

        [Fact]
        public void Representative_FallsBackToTheCheapestWhenNoneIsPreferred()
        {
            var items = new[] { C(50, "a", "vlandia"), C(40, "b", "battania") };

            Assert.Equal(1, WorkshopRules.PickRepresentative(items, "sturgia"));
        }

        [Fact]
        public void Representative_SkipsItemsVanillaCannotProduce()
        {
            var items = new[] { C(5, "crafted", null, false), C(50, "ok", null), C(7, "mp", "neutral_culture", false) };

            Assert.Equal(1, WorkshopRules.PickRepresentative(items, null));
        }

        [Fact]
        public void Representative_NoProducibleItemGivesNone()
        {
            Assert.Equal(-1, WorkshopRules.PickRepresentative(new[] { C(5, "x", null, false) }, "sturgia"));
            Assert.Equal(-1, WorkshopRules.PickRepresentative(new ItemCandidate[0], "sturgia"));
            Assert.Equal(-1, WorkshopRules.PickRepresentative(null, "sturgia"));
        }

        [Fact]
        public void Representative_EqualValuesGoToTheLowerStringId()
        {
            var items = new[] { C(20, "b_item"), C(20, "a_item"), C(20, "c_item") };

            Assert.Equal(1, WorkshopRules.PickRepresentative(items, null));
        }
    }
}
