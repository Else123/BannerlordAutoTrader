using System;

namespace AutoTrader.Trading
{
    /// <summary>
    /// The grain reserve (T-0647, SPEC-GRAIN-RESERVE.md): food supply is based on grain, the cheapest
    /// food. These are the engine-free figures the buy and sell gates and the cash floor share.
    /// </summary>
    public static class FoodReserve
    {
        /// <summary>
        /// Days the grain alone lasts: <c>floor(grainUnits / dailyUse)</c>. With no daily use the party eats
        /// nothing, so the reserve is never short (<see cref="int.MaxValue"/>).
        /// </summary>
        public static int GrainDays(int grainUnits, double dailyFoodUse)
        {
            if (dailyFoodUse <= 0.0)
            {
                return int.MaxValue;
            }
            return Clamp(Math.Floor(Math.Max(0, grainUnits) / dailyFoodUse));
        }

        /// <summary>
        /// The most grain worth holding: the anti-hoarding cap, but never fewer units than the reserve target
        /// needs (<c>ceil(target x dailyUse)</c>), so the reserve is always reachable. The raise exists for the
        /// food restock only: with it off (<paramref name="restockOn"/>) the cap is <paramref name="keepGrainsMax"/> as on main.
        /// </summary>
        public static int GrainCap(int keepGrainsMax, int targetDays, double dailyFoodUse, bool restockOn = true)
        {
            if (!restockOn)
            {
                return keepGrainsMax;
            }
            double needed = targetDays <= 0 || dailyFoodUse <= 0.0 ? 0.0 : Math.Ceiling(targetDays * dailyFoodUse);
            return Math.Max(keepGrainsMax, Clamp(needed));
        }

        /// <summary>
        /// Whether other food may be bought as a stopgap: the food restock is on, the market sells no grain, and all
        /// food together lasts fewer than <paramref name="keepGrainDays"/> days. <paramref name="totalFoodDays"/> is
        /// read live each time, so the shortfall is recomputed after every unit (and after a sale in the same run).
        /// </summary>
        public static bool StopgapAllowed(bool restockOn, bool grainOnSale, int totalFoodDays, int keepGrainDays)
        {
            return restockOn && !grainOnSale && totalFoodDays < keepGrainDays;
        }

        /// <summary>
        /// Whether the total food is topped up to <paramref name="keepFoodDays"/>: the food restock is on, the gold is
        /// Comfortable (the run's band) and all food together lasts fewer days than that.
        /// </summary>
        public static bool TopUpWanted(bool restockOn, bool comfortable, int totalFoodDays, int keepFoodDays)
        {
            return restockOn && comfortable && totalFoodDays < keepFoodDays;
        }

        /// <summary>
        /// Units of food the grain reserve needs: <c>ceil(R x u)</c>. The reserve is unit-exact (a unit is checked
        /// after it is gone), so a party that eats less than one unit a day is not rounded down to "days".
        /// </summary>
        public static int ReserveUnits(int keepGrainDays, double dailyFoodUse)
        {
            return keepGrainDays <= 0 || dailyFoodUse <= 0.0 ? 0 : Clamp(Math.Ceiling(keepGrainDays * dailyFoodUse));
        }

        /// <summary>
        /// Whether one more unit of this food may leave the party (sale or release). The grain reserve is a floor
        /// measured after the unit is gone: grain only while <c>grainUnits - 1 &gt;= ceil(R x u)</c>. Other food only
        /// while the grain alone covers the reserve, or all food (<paramref name="totalFoodUnits"/> items, the game's
        /// <c>ItemRoster.TotalFood</c>) still covers it after the unit is gone. No daily use: nothing is eaten, free.
        /// </summary>
        public static bool MayLeave(bool isGrain, int grainUnits, int totalFoodUnits, int keepGrainDays, double dailyFoodUse)
        {
            return LeavableUnits(isGrain, 1, grainUnits, totalFoodUnits, dailyFoodUse, keepGrainDays) > 0;
        }

        /// <summary>
        /// How many units of a food stack (<paramref name="stackUnits"/>) may leave at once (warehouse deposit): the
        /// largest k for which every one of the k units passes <see cref="MayLeave"/> one after the other. Grain:
        /// <c>max(0, grainUnits - ceil(R x u))</c>. Other food: the whole stack while the grain covers the reserve,
        /// else <c>max(0, totalFoodUnits - ceil(R x u))</c>. Capped by the stack; no daily use = the whole stack.
        /// </summary>
        public static int LeavableUnits(bool isGrain, int stackUnits, int grainUnits, int totalFoodUnits, double dailyFoodUse,
            int keepGrainDays)
        {
            int stack = Math.Max(0, stackUnits);
            if (dailyFoodUse <= 0.0)
            {
                return stack;
            }
            long need = ReserveUnits(keepGrainDays, dailyFoodUse);
            long leavable;
            if (isGrain)
            {
                leavable = grainUnits - need;
            }
            else
            {
                leavable = grainUnits >= need ? stack : totalFoodUnits - need;
            }
            return (int)Math.Min(stack, Math.Max(0L, leavable));
        }

        /// <summary>
        /// Whether a food stack ranks in the food tier of the buy order: grain while the reserve or the top-up wants it
        /// (or food is first); other food only while the stopgap or the top-up without grain on sale allows it.
        /// Other food is never lifted by "food first" alone, it keeps the normal ranking.
        /// </summary>
        public static bool InFoodTier(bool isConsumable, bool isGrain, bool foodFirst, bool grainWanted, bool topUp,
            bool stopgapWanted, bool grainOnSale)
        {
            if (!isConsumable)
            {
                return false;
            }
            return isGrain ? foodFirst || grainWanted || topUp : stopgapWanted || (topUp && !grainOnSale);
        }

        /// <summary>The unit price F is figured with: the grain price, else the cheapest food on sale (0 = none).</summary>
        public static int ReservePrice(int grainPrice, int cheapestFoodPrice)
        {
            return grainPrice > 0 ? grainPrice : cheapestFoodPrice;
        }

        private static int Clamp(double value)
        {
            if (value >= int.MaxValue)
            {
                return int.MaxValue;
            }
            return value <= 0.0 ? 0 : (int)value;
        }
    }
}
