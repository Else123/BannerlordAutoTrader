using System;
using System.Collections.Generic;
using AutoTrader.Report;

namespace AutoTrader.Trading
{
    /// <summary>Where the party's gold stands against its cash floor C.</summary>
    public enum CashBand
    {
        /// <summary>Gold is below C.</summary>
        Short,

        /// <summary>C or more, but below 2C: the hysteresis zone between the trigger and the stop.</summary>
        Recovering,

        /// <summary>2C or more.</summary>
        Comfortable
    }

    /// <summary>One held stack the release pass may sell, as the ordering sees it.</summary>
    public readonly struct ReleaseCandidate
    {
        public readonly string StackKey;

        /// <summary>What one unit fetches here.</summary>
        public readonly int UnitPrice;

        /// <summary>Average price paid per unit; 0 when there is no purchase record.</summary>
        public readonly int AveragePurchase;
        public readonly float UnitWeight;

        public ReleaseCandidate(string stackKey, int unitPrice, int averagePurchase, float unitWeight)
        {
            StackKey = stackKey;
            UnitPrice = unitPrice;
            AveragePurchase = averagePurchase;
            UnitWeight = unitWeight;
        }

        /// <summary><c>max(0, avgPurchase - price) / avgPurchase</c>; 0 without a purchase record.</summary>
        public double LossFraction
        {
            get
            {
                if (AveragePurchase <= 0)
                {
                    return 0.0;
                }
                return Math.Max(0, AveragePurchase - UnitPrice) / (double)AveragePurchase;
            }
        }

        /// <summary>Gold one unit frees per weight unit; weightless goods count as 0.01 so they do not divide by zero.</summary>
        public double PricePerWeight
        {
            get { return UnitPrice / Math.Max(UnitWeight, 0.01f); }
        }
    }

    /// <summary>
    /// Collects what the release pass sold, for the one chat line: units per good in the order they went,
    /// and the realised loss against the purchase records (SPEC-CASH-FLOOR.md).
    /// </summary>
    public sealed class ReleaseTally
    {
        private readonly List<string> _names = new List<string>();
        private readonly List<int> _units = new List<int>();

        public int TotalUnits { get; private set; }

        /// <summary>Sum of the positive per-unit losses (paid minus fetched); units sold above cost add nothing and do not offset the others.</summary>
        public long LossGold { get; private set; }

        public IReadOnlyList<string> Names { get { return _names; } }
        public IReadOnlyList<int> Units { get { return _units; } }

        public void Add(string name, int price, int averagePurchase)
        {
            int index = _names.IndexOf(name);
            if (index < 0)
            {
                _names.Add(name);
                _units.Add(1);
            }
            else
            {
                _units[index]++;
            }
            TotalUnits++;
            if (averagePurchase > price && averagePurchase > 0)
            {
                LossGold += averagePurchase - price;
            }
        }

        /// <summary>"15 Pottery, 3 Linen" (at most <paramref name="maxListed"/> goods, then <paramref name="andMore"/>).</summary>
        public string Describe(int maxListed, Func<int, string> andMore)
        {
            var parts = new List<string>();
            for (int i = 0; i < _names.Count && i < maxListed; i++)
            {
                parts.Add(_units[i] + " " + _names[i]);
            }
            string what = string.Join(", ", parts.ToArray());
            if (_names.Count > maxListed)
            {
                what += " " + andMore(_names.Count - maxListed);
            }
            return what;
        }
    }

    /// <summary>
    /// The cash floor (T-0628): the gold the party must not fall below, <c>C = W + F</c> with W the
    /// wage need and F the cost of the grain missing for the grain reserve (KeepGrainDays, SPEC-GRAIN-RESERVE.md). Decides the band
    /// the gold is in, which held goods are sold to climb out of Short and in which order, and when
    /// food outranks everything else. Engine-free; AutoTraderLogic feeds it the live figures.
    /// </summary>
    public static class CashFloor
    {
        /// <summary>Below this many food days food restock outranks every other purpose, whatever the gold.</summary>
        public const int UrgentFoodDays = 3;

        /// <summary>
        /// F: <c>max(0, keepGrainDays - grainDays) x dailyFoodUse x unitPrice</c>, rounded up, with the grain price
        /// of the market (the cheapest food price when it sells no grain, see <see cref="FoodReserve.ReservePrice"/>).
        /// <paramref name="dailyFoodUse"/> is the party's food items eaten per day (positive).
        /// </summary>
        public static int FoodNeed(int keepGrainDays, int grainDays, double dailyFoodUse, int unitPrice)
        {
            int missingDays = keepGrainDays - grainDays;
            if (missingDays <= 0 || dailyFoodUse <= 0.0 || unitPrice <= 0)
            {
                return 0;
            }
            return Clamp(Math.Ceiling(missingDays * dailyFoodUse * unitPrice));
        }

        /// <summary>C = W + F, never negative.</summary>
        public static int Compute(int wageNeed, int foodNeed)
        {
            return Clamp((double)Math.Max(0, wageNeed) + Math.Max(0, foodNeed));
        }

        public static CashBand BandOf(long gold, int floor)
        {
            if (gold < floor)
            {
                return CashBand.Short;
            }
            return gold < 2L * floor ? CashBand.Recovering : CashBand.Comfortable;
        }

        /// <summary>
        /// The release pass runs only when it is switched on and the gold is still Short. Gold the run itself
        /// spent on non-food buys counts as if it were still there (<paramref name="spentNonFoodThisRun"/>), so a run
        /// never sells held goods to make up for its own spending.
        /// </summary>
        public static bool ReleaseNeeded(bool enabled, long gold, long spentNonFoodThisRun, int floor)
        {
            return enabled && gold + Math.Max(0L, spentNonFoodThisRun) < floor;
        }

        /// <summary>
        /// After a release: gold a buy may spend on anything but the food reserve, only the
        /// gold above 2C, so the pass cannot spend the proceeds back down.
        /// </summary>
        public static long AfterReleaseBudget(long gold, int floor)
        {
            return Math.Max(0L, gold - 2L * floor);
        }

        /// <summary>
        /// Whether a buy is allowed after a release: the food reserve buy (grain, or the stopgap) while the grain
        /// lasts less than <paramref name="keepGrainDays"/> days is free (normal gold); everything else (resale,
        /// food beyond that, pack animals, livestock, ...) must fit into <see cref="AfterReleaseBudget"/>.
        /// </summary>
        public static bool AllowedAfterRelease(ReportReason reason, int grainDays, int keepGrainDays, long price, long gold, int floor)
        {
            if (IsFoodReserveBuy(reason) && grainDays < keepGrainDays)
            {
                return true;
            }
            return price <= AfterReleaseBudget(gold, floor);
        }

        /// <summary>A buy made for the food reserve (grain, the stopgap, or the pre-grain code kept for stored reports).</summary>
        public static bool IsFoodReserveBuy(ReportReason reason)
        {
            return reason == ReportReason.GrainReserve || reason == ReportReason.FoodStopgap
                || reason == ReportReason.FoodReserveRestock;
        }

        /// <summary>
        /// A held stack the release pass may sell: a plain trade good the normal pass did not sell. Animals,
        /// gear, filtered (locked, quest, already traded) and bought-this-run stacks are never released. Food is ordinary
        /// resale above the reserve and may go: the sell gate and the release loop's per-unit check
        /// (<see cref="FoodReserve.MayLeave"/>) keep the reserve floor. Only a "check price" verdict of the sell gate
        /// qualifies (smithing reserves and the like keep theirs).
        /// </summary>
        public static bool IsReleasable(bool filteredOrBoughtThisRun, int amount, bool isTradeGood, bool isHorse,
            bool isLivestock, bool isConsumable, SellVerdict verdict)
        {
            if (filteredOrBoughtThisRun || amount < 1)
            {
                return false;
            }
            if (isHorse || isLivestock || (!isTradeGood && !isConsumable))
            {
                return false;
            }
            return verdict == SellVerdict.CheckPrice;
        }

        /// <summary>The release pass keeps selling until gold reaches 2C.</summary>
        public static bool ReleaseGoalReached(long gold, int floor)
        {
            return gold >= 2L * floor;
        }

        /// <summary>
        /// Smallest relative loss first, ties by the higher price per weight first (frees the most gold
        /// per unit); equal keys keep the input order.
        /// </summary>
        public static List<ReleaseCandidate> ReleaseOrder(IEnumerable<ReleaseCandidate> candidates)
        {
            var indexed = new List<KeyValuePair<int, ReleaseCandidate>>();
            int index = 0;
            foreach (ReleaseCandidate c in candidates)
            {
                indexed.Add(new KeyValuePair<int, ReleaseCandidate>(index++, c));
            }
            indexed.Sort((a, b) =>
            {
                int byLoss = a.Value.LossFraction.CompareTo(b.Value.LossFraction);
                if (byLoss != 0)
                {
                    return byLoss;
                }
                int byWeight = b.Value.PricePerWeight.CompareTo(a.Value.PricePerWeight);
                return byWeight != 0 ? byWeight : a.Key.CompareTo(b.Key);
            });

            var result = new List<ReleaseCandidate>(indexed.Count);
            foreach (KeyValuePair<int, ReleaseCandidate> entry in indexed)
            {
                result.Add(entry.Value);
            }
            return result;
        }

        /// <summary>
        /// Food restock ranks first: always while all food together lasts less than <see cref="UrgentFoodDays"/>
        /// days (<paramref name="foodDays"/>), and below 2C while the grain lasts less than
        /// <paramref name="keepGrainDays"/> days (<paramref name="grainDays"/>). Only while the player lets the
        /// mod restock food (<paramref name="resupplyOn"/> = the Resupply switch, the one gating the food restock
        /// on main); with it off food is never first and the cash floor buys no food.
        /// </summary>
        public static bool FoodFirst(int foodDays, int grainDays, int keepGrainDays, long gold, int floor, bool resupplyOn)
        {
            return FoodFirst(foodDays, grainDays, keepGrainDays, BandOf(gold, floor), resupplyOn);
        }

        /// <summary>As above, with the band given (a run uses the band it started in, see <see cref="RunBand"/>).</summary>
        public static bool FoodFirst(int foodDays, int grainDays, int keepGrainDays, CashBand band, bool resupplyOn)
        {
            if (!resupplyOn)
            {
                return false;
            }
            if (foodDays < UrgentFoodDays)
            {
                return true;
            }
            return band != CashBand.Comfortable && grainDays < keepGrainDays;
        }

        /// <summary>
        /// The band the run's gates use: the band the run started in, or Short once the release pass ran
        /// (the run turned out Short), so the run's own spending cannot flip a Comfortable start.
        /// </summary>
        public static CashBand RunBand(CashBand startBand, bool releasePassRan)
        {
            return releasePassRan ? CashBand.Short : startBand;
        }

        /// <summary>
        /// Purchases made for convenience rather than need: hardwood restock, smelt fodder, riding mounts for
        /// speed. They wait until the gold is back at 2C. Pack animals (overload rule), livestock (herd and trade) and resale stay as they are.
        /// </summary>
        public static bool IsDiscretionary(ReportReason buyReason)
        {
            return buyReason == ReportReason.HardwoodForSmithing || buyReason == ReportReason.RidingMountForSpeed;
        }

        /// <summary>Discretionary buys are skipped in every band below Comfortable.</summary>
        public static bool SkipsDiscretionary(CashBand band)
        {
            return band != CashBand.Comfortable;
        }

        /// <summary>Whether a finished transaction adds to the run's non-food spending: a buy of anything not consumable food.</summary>
        public static bool CountsAsNonFoodSpend(bool isBuying, bool isConsumable)
        {
            return isBuying && !isConsumable;
        }

        /// <summary>
        /// Never deadlock, never starve: when the gold does not even cover the food need and nothing more can
        /// be released, only food is bought, from the gold there is (the wage reserve included). Never with the
        /// Resupply switch off (<paramref name="resupplyOn"/>): no food is restocked then, so blocking every other
        /// buy would starve the run; the release still runs, the buying stays as on main.
        /// </summary>
        public static bool FoodOnly(long gold, long spentNonFoodThisRun, int foodNeed, bool resupplyOn)
        {
            return resupplyOn && foodNeed > 0 && gold + Math.Max(0L, spentNonFoodThisRun) < foodNeed;
        }

        /// <summary>
        /// In food-only mode the wage reserve may be spent only on the food reserve buy while the grain lasts less than
        /// <paramref name="keepGrainDays"/> days; every other buy (also food found through the resale price path) is
        /// limited to the normal gold. Outside food-only mode the reserve is never spendable.
        /// </summary>
        public static bool WageReserveSpendable(bool foodOnly, ReportReason buyReason, int grainDays, int keepGrainDays)
        {
            return foodOnly && IsFoodReserveBuy(buyReason) && grainDays < keepGrainDays;
        }

        public enum ReleaseStop
        {
            /// <summary>Gold reached 2C.</summary>
            GoalReached,

            /// <summary>The stack is sold out.</summary>
            OutOfStock,

            /// <summary>The unit fetches nothing (price 0 or less): never sold.</summary>
            NoPrice,

            /// <summary>The merchant cannot pay the unit; the next candidate may still be sold.</summary>
            MerchantGold,

            /// <summary>The game refused the transfer.</summary>
            Refused
        }

        /// <summary>What the release loop did with one candidate stack.</summary>
        public readonly struct ReleaseOutcome
        {
            public readonly string StackKey;
            public readonly int UnitsSold;
            public readonly ReleaseStop Stop;

            public ReleaseOutcome(string stackKey, int unitsSold, ReleaseStop stop)
            {
                StackKey = stackKey;
                UnitsSold = unitsSold;
                Stop = stop;
            }
        }

        /// <summary>The live market the release loop works against (the trade screen in the game, a fake in tests).</summary>
        public interface IReleaseMarket
        {
            /// <summary>Makes the stack current; false when it is gone.</summary>
            bool Select(string stackKey);

            /// <summary>Units of the selected stack the party holds.</summary>
            int Amount { get; }

            /// <summary>What one more unit of the selected stack fetches right now.</summary>
            int UnitPrice { get; }

            /// <summary>The party's gold including the wage reserve.</summary>
            long Gold { get; }

            long MerchantGold { get; }

            /// <summary>Sells one unit at <paramref name="price"/>; false when the game refuses (nothing booked).</summary>
            bool SellUnit(string stackKey, int price);
        }

        /// <summary>
        /// The release loop: candidates in the given (already ordered) sequence, unit by unit, gold re-read after
        /// each unit. Stops everything at 2C; a stack stops on a price of 0 or less, on a merchant that cannot
        /// pay (the next candidate is still tried) or when it is sold out.
        /// </summary>
        public static List<ReleaseOutcome> RunRelease(IReleaseMarket market, IEnumerable<ReleaseCandidate> ordered, int floor)
        {
            var outcomes = new List<ReleaseOutcome>();
            foreach (ReleaseCandidate candidate in ordered)
            {
                if (ReleaseGoalReached(market.Gold, floor))
                {
                    break;
                }
                if (!market.Select(candidate.StackKey))
                {
                    continue;
                }

                int amount = market.Amount;
                int sold = 0;
                ReleaseStop stop;
                while (true)
                {
                    if (amount <= 0)
                    {
                        stop = ReleaseStop.OutOfStock;
                        break;
                    }
                    if (ReleaseGoalReached(market.Gold, floor))
                    {
                        stop = ReleaseStop.GoalReached;
                        break;
                    }
                    int price = market.UnitPrice;
                    if (price <= 0)
                    {
                        stop = ReleaseStop.NoPrice;
                        break;
                    }
                    if (price >= market.MerchantGold)
                    {
                        stop = ReleaseStop.MerchantGold;
                        break;
                    }
                    if (!market.SellUnit(candidate.StackKey, price))
                    {
                        stop = ReleaseStop.Refused;
                        break;
                    }
                    amount--;
                    sold++;
                }
                outcomes.Add(new ReleaseOutcome(candidate.StackKey, sold, stop));
                if (stop == ReleaseStop.GoalReached)
                {
                    break;
                }
            }
            return outcomes;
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
