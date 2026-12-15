using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>Why a stack is bought other than for resale; a higher value is bought first.</summary>
    public enum BuyPurpose
    {
        None = 0,
        SmeltFodder = 1,
        Hardwood = 2,
        PackAnimal = 3,
        RidingMount = 4,

        /// <summary>Food while the cash floor puts it first (<see cref="CashFloor.FoodFirst"/>): above every other purpose.</summary>
        FoodFirst = 5
    }

    /// <summary>Which of the two budgets a purchase uses up the larger share of.</summary>
    public enum ScarceResource
    {
        None,
        Gold,
        Capacity
    }

    /// <summary>One stack on the merchant's shelf, as the buy ranking sees it.</summary>
    public readonly struct BuyCandidate
    {
        public readonly string StackKey;
        public readonly int Price;
        public readonly float Weight;
        public readonly float ExpectedSellPrice;
        public readonly BuyPurpose Purpose;

        /// <summary>The stack is grain: in the food-first tier it goes before every other food.</summary>
        public readonly bool IsGrain;

        public BuyCandidate(string stackKey, int price, float weight, float expectedSellPrice, BuyPurpose purpose,
            bool isGrain = false)
        {
            IsGrain = isGrain;
            StackKey = stackKey;
            Price = price;
            Weight = weight;
            ExpectedSellPrice = expectedSellPrice;
            Purpose = purpose;
        }

        public float Profit
        {
            get { return ExpectedSellPrice - Price; }
        }
    }

    /// <summary>
    /// The order in which a buy pass works through the merchant's goods.
    ///
    /// The first goods in the list get the gold and the cargo space, so the order only matters when
    /// one of them runs out within a pass. Purpose-driven buys (mounts, hardwood, smelt fodder) come
    /// first; resale goods follow by profit per share of the remaining budget. The ranking fixes the
    /// order only - whether and how many units are bought stays with the buy gates.
    /// </summary>
    public static class BuyRanking
    {
        /// <summary>
        /// The purpose tier of a merchant stack. Smelt fodder and direct hardwood both only count
        /// while the hardwood stock plus the yield of the carried weapons is below the effective
        /// target - the same figure the BuyGate compares; at the target the gate declines the
        /// weapons as fodder, so they must not jump ahead of resale goods either.
        /// <paramref name="isFoodFirst"/>: the stack is food and the cash floor puts food first.
        /// </summary>
        public static BuyPurpose PurposeFor(bool isHorse, bool isPackAnimal, bool isWeapon, bool isHardwood,
            bool buySmeltables, bool resupplyHardwood, int hardwoodCount, int carriedHardwoodYield,
            int hardwoodTarget, bool isFoodFirst = false)
        {
            if (isFoodFirst && !isHorse)
            {
                return BuyPurpose.FoodFirst;
            }

            if (isHorse)
            {
                return isPackAnimal ? BuyPurpose.PackAnimal : BuyPurpose.RidingMount;
            }

            bool belowTarget = hardwoodCount + carriedHardwoodYield < hardwoodTarget;
            if (buySmeltables && isWeapon && belowTarget)
            {
                return BuyPurpose.SmeltFodder;
            }
            if (resupplyHardwood && isHardwood && belowTarget)
            {
                return BuyPurpose.Hardwood;
            }
            return BuyPurpose.None;
        }

        /// <summary>
        /// Profit per unit divided by the share of the remaining gold and cargo space that unit
        /// uses. 0 when a budget is not positive (nothing is affordable then).
        /// </summary>
        public static float Score(in BuyCandidate c, float gold, float capacity)
        {
            if (gold <= 0f || capacity <= 0f)
            {
                return 0f;
            }

            float profit = c.Profit;
            float denominator = c.Price / gold + c.Weight / capacity;
            if (denominator <= 0f)
            {
                return profit > 0f ? float.MaxValue / 2f : profit;
            }

            return profit / denominator;
        }

        /// <summary>
        /// Whether a candidate counts as "skipped profitable" in the pass log: a profitable good that
        /// lost out to gold, cargo or price. Goods the buy rules reject outright (verdict Skip) are
        /// never bought by the mod and do not count.
        /// </summary>
        public static bool CountsAsSkippedProfitable(int boughtUnits, float profit, BuyVerdict firstVerdict)
        {
            return boughtUnits == 0 && profit > 0f && firstVerdict != BuyVerdict.Skip;
        }

        /// <summary>The budget this candidate uses the larger share of; None if it uses neither.</summary>
        public static ScarceResource Dominant(in BuyCandidate c, float gold, float capacity)
        {
            if (gold <= 0f || capacity <= 0f)
            {
                return ScarceResource.None;
            }

            float goldShare = c.Price / gold;
            float capacityShare = c.Weight / capacity;
            if (goldShare <= 0f && capacityShare <= 0f)
            {
                return ScarceResource.None;
            }

            return goldShare > capacityShare ? ScarceResource.Gold : ScarceResource.Capacity;
        }

        /// <summary>
        /// Purpose tiers first (food first, riding mount, pack animal, hardwood, smelt fodder), then score
        /// descending (within the food-first tier: grain first, then unit price ascending, then score). Equal keys keep the input order. Without a positive budget the resale
        /// goods keep the input order.
        /// </summary>
        public static List<BuyCandidate> Order(IEnumerable<BuyCandidate> candidates, float gold, float capacity)
        {
            var entries = new List<Entry>();
            bool budgetsPositive = gold > 0f && capacity > 0f;
            int index = 0;
            foreach (BuyCandidate c in candidates)
            {
                float score = budgetsPositive ? Score(in c, gold, capacity) : 0f;
                entries.Add(new Entry(c, score, index++));
            }

            entries.Sort(CompareEntries);

            var result = new List<BuyCandidate>(entries.Count);
            foreach (Entry e in entries)
            {
                result.Add(e.Candidate);
            }
            return result;
        }

        private static int CompareEntries(Entry a, Entry b)
        {
            int byPurpose = ((int)b.Candidate.Purpose).CompareTo((int)a.Candidate.Purpose);
            if (byPurpose != 0)
            {
                return byPurpose;
            }

            // Food-first: every food item is one food unit (ItemRoster.TotalFood, ilspy v1.5.7), so the
            // cheapest unit price is the cheapest food day; profit/share would buy beer before grain.
            if (a.Candidate.Purpose == BuyPurpose.FoodFirst)
            {
                // Grain is the reserve: it goes before every other food, whatever the price.
                if (a.Candidate.IsGrain != b.Candidate.IsGrain)
                {
                    return a.Candidate.IsGrain ? -1 : 1;
                }
                int byPrice = a.Candidate.Price.CompareTo(b.Candidate.Price);
                if (byPrice != 0)
                {
                    return byPrice;
                }
            }

            int byScore = b.Score.CompareTo(a.Score);
            return byScore != 0 ? byScore : a.Index.CompareTo(b.Index);
        }

        private readonly struct Entry
        {
            public readonly BuyCandidate Candidate;
            public readonly float Score;
            public readonly int Index;

            public Entry(BuyCandidate candidate, float score, int index)
            {
                Candidate = candidate;
                Score = score;
                Index = index;
            }
        }
    }
}
