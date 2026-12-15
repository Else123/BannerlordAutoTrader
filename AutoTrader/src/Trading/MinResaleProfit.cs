using System;
using AutoTrader.Report;

namespace AutoTrader.Trading
{
    /// <summary>What the minimum-profit rule decided about one stack, with the figures behind it.</summary>
    public readonly struct MinProfitCheck
    {
        /// <summary>The stack is not worth the trade report and the gold: do not buy it.</summary>
        public readonly bool Skip;

        /// <summary>Estimated profit of the whole stack in gold; 0 when the rule did not apply.</summary>
        public readonly long ExpectedProfit;

        /// <summary>The floor the estimate was compared with; 0 when the rule did not apply.</summary>
        public readonly long Floor;

        public MinProfitCheck(bool skip, long expectedProfit, long floor)
        {
            Skip = skip;
            ExpectedProfit = expectedProfit;
            Floor = floor;
        }
    }

    /// <summary>
    /// Whether a resale stack is worth buying at all.
    ///
    /// The price rules only ask "is this unit cheap enough"; they accept a stack of one clay for six
    /// gold that earns nothing and leaves a trade report to click away. This rule asks once per stack
    /// how much the whole stack would earn and skips it below a floor.
    ///
    /// Estimate (integer arithmetic only, so the boundary is exact):
    ///   profit per unit = floor(average price) - current buy price, at least 0
    ///   units           = min(merchant amount, room under the per-good share rule, free cargo
    ///                     capacity / unit weight, available gold / buy price)
    ///   expected profit = profit per unit x units
    ///   floor           = max(MinGold, ceil(available gold x MinPercent / 100))
    /// The stack is skipped when expected profit &lt; floor. Both settings 0 switch the rule off.
    /// The price is the current one and is not raised per unit, so the estimate is a simple upper
    /// bound of what the price rules will let through; the share room follows the idea of
    /// <c>AutoTraderSpecialRules.CheckBuyMaxCapacityRule</c> but is an upper bound: it can only be too high
    /// (fewer skips), for example for animals on land. The estimate can also be off by one unit from what the
    /// pass really buys: the cargo capacity is a float and the pass buys only while price &lt; gold. A stack that yields no unit at all (units 0) is not a floor skip: the
    /// other buy checks already decide such a stack.
    /// Only the plain resale purpose is checked; every purpose-driven buy (mounts, pack animals,
    /// livestock, hardwood, smelt fodder, food, quest goods) is never skipped here.
    /// </summary>
    public static class MinResaleProfit
    {
        /// <summary>Shipped default of "Minimum resale profit (gold)".</summary>
        public const int DefaultMinGold = 25;

        /// <summary>Shipped default of "Minimum resale profit (% of gold)"; 0 = off, so the default floor is <see cref="DefaultMinGold"/>.</summary>
        public const int DefaultMinPercent = 0;

        /// <summary>The smallest profit a stack must promise; 0 when the rule is off.</summary>
        public static long Floor(int minGold, int minPercent, int availableGold)
        {
            long gold = Math.Max(0, minGold);
            long percent = Math.Max(0, minPercent);
            long gold100 = Math.Max(0, (long)availableGold) * percent;
            long fromPercent = (gold100 + 99) / 100;
            return Math.Max(gold, fromPercent);
        }

        /// <summary>
        /// How many more units the per-good share rule lets in: the roster weight of the good must stay
        /// below baseCapacity x maxSharePercent / 100 before each unit is bought. Unlimited for goods that
        /// weigh nothing.
        /// </summary>
        public static int ShareRoomUnits(float unitWeight, float baseCapacity, int maxSharePercent, int ownAmount)
        {
            if (unitWeight <= 0f)
            {
                return int.MaxValue;
            }
            double limit = baseCapacity * (maxSharePercent / 100.0);
            double units = Math.Ceiling(limit / unitWeight) - ownAmount;
            return units <= 0 ? 0 : (int)Math.Min(units, int.MaxValue);
        }

        /// <summary>The units a pass could realistically buy of the stack; see the class remarks.</summary>
        public static int ExpectedUnits(int merchantAmount, int price, int availableGold, float unitWeight,
            float availableCapacity, int shareRoomUnits)
        {
            long units = Math.Max(0, merchantAmount);
            units = Math.Min(units, Math.Max(0, shareRoomUnits));
            if (price > 0)
            {
                units = Math.Min(units, Math.Max(0, availableGold) / price);
            }
            if (unitWeight > 0f)
            {
                units = Math.Min(units, availableCapacity <= 0f ? 0L : (long)Math.Floor(availableCapacity / unitWeight));
            }
            return (int)units;
        }

        /// <summary>Profit of <paramref name="units"/> units bought at <paramref name="price"/>, sold at the average.</summary>
        public static long ExpectedProfit(float averagePrice, int price, int units)
        {
            if (float.IsNaN(averagePrice) || float.IsInfinity(averagePrice))
            {
                return 0;
            }
            long perUnit = (long)Math.Min(Math.Floor((double)averagePrice), int.MaxValue) - price;
            return perUnit <= 0 ? 0 : perUnit * Math.Max(0, units);
        }

        /// <summary>The whole decision for one stack; <paramref name="reason"/> is the purpose booked for the buy.</summary>
        public static MinProfitCheck Check(ReportReason reason, int minGold, int minPercent, float averagePrice,
            int price, int merchantAmount, int availableGold, float unitWeight, float availableCapacity,
            int shareRoomUnits)
        {
            if (reason != ReportReason.ResaleProfit)
            {
                return new MinProfitCheck(false, 0, 0);
            }
            long floor = Floor(minGold, minPercent, availableGold);
            if (floor <= 0)
            {
                return new MinProfitCheck(false, 0, 0);
            }
            int units = ExpectedUnits(merchantAmount, price, availableGold, unitWeight, availableCapacity, shareRoomUnits);
            if (units <= 0)
            {
                return new MinProfitCheck(false, 0, floor);
            }
            long profit = ExpectedProfit(averagePrice, price, units);
            return new MinProfitCheck(profit < floor, profit, floor);
        }
    }
}
