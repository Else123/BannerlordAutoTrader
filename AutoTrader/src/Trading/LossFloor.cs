using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>What one town pays the player for the good on offer.</summary>
    public readonly struct MarketOffer
    {
        public readonly int SellPrice;
        public readonly float Distance;
        public readonly string TownName;

        public MarketOffer(int sellPrice, float distance, string townName)
        {
            SellPrice = sellPrice;
            Distance = distance;
            TownName = townName;
        }
    }

    public readonly struct LossFloorSettings
    {
        public readonly bool Enabled;
        public readonly int MarginPercent;
        public readonly int TransportPercentPer100Distance;

        public LossFloorSettings(bool enabled, int marginPercent, int transportPercentPer100Distance)
        {
            Enabled = enabled;
            MarginPercent = marginPercent;
            TransportPercentPer100Distance = transportPercentPer100Distance;
        }
    }

    /// <summary>A good the veto held back, and the town whose offer it is waiting for.</summary>
    public readonly struct HeldGood
    {
        public readonly string Name;
        public readonly string TownName;

        public HeldGood(string name, string townName)
        {
            Name = name;
            TownName = townName;
        }
    }

    public enum LossFloorVerdict
    {
        /// <summary>The option is off.</summary>
        Disabled,

        /// <summary>No purchase price is known (loot, production, quest rewards).</summary>
        NoBasis,

        /// <summary>The price here already covers the purchase price (plus margin).</summary>
        AboveFloor,

        /// <summary>The party is over its cargo quota; hauling the good on is the bigger problem.</summary>
        Overloaded,

        /// <summary>No known town pays the purchase price after transport; let the good go.</summary>
        NoBetterMarket,

        /// <summary>A nearby town pays at least the purchase price; do not sell here.</summary>
        Hold
    }

    /// <summary>
    /// A veto on top of the pricing modes: do not realise a loss that a known nearby market would
    /// avoid. It can only hold a sale back, never trigger one, and releases every stack for which no
    /// such market exists, so goods do not lie around forever.
    ///
    /// Engine-free on purpose: the connector hands plain prices and distances in.
    /// </summary>
    public static class LossFloor
    {
        private const int MaxListed = 4;

        /// <summary>
        /// Hold iff enabled, the purchase price is known, the price here is below
        /// <c>avgPurchase * (100 + margin) / 100</c>, the party is not over its cargo quota and some
        /// offer reaches that floor after the transport discount
        /// <c>price * max(0, 1 - transport / 100 * distance / 100)</c>.
        /// <paramref name="bestOffer"/> is the offer with the highest net price (default when there
        /// is none or the evaluation ended before offers were considered).
        /// </summary>
        public static LossFloorVerdict Evaluate(int priceHere, int avgPurchase, IReadOnlyList<MarketOffer> offers,
            bool overCargoQuota, in LossFloorSettings s, out MarketOffer bestOffer)
        {
            bestOffer = default(MarketOffer);

            if (!s.Enabled)
            {
                return LossFloorVerdict.Disabled;
            }
            if (avgPurchase <= 0)
            {
                return LossFloorVerdict.NoBasis;
            }

            double floor = avgPurchase * (100.0 + s.MarginPercent) / 100.0;
            if (priceHere >= floor)
            {
                return LossFloorVerdict.AboveFloor;
            }
            if (overCargoQuota)
            {
                return LossFloorVerdict.Overloaded;
            }
            if (offers == null || offers.Count == 0)
            {
                return LossFloorVerdict.NoBetterMarket;
            }

            double bestNet = double.MinValue;
            for (int i = 0; i < offers.Count; i++)
            {
                double net = NetPrice(offers[i], s);
                if (net > bestNet)
                {
                    bestNet = net;
                    bestOffer = offers[i];
                }
            }

            return bestNet >= floor ? LossFloorVerdict.Hold : LossFloorVerdict.NoBetterMarket;
        }

        private static double NetPrice(in MarketOffer offer, in LossFloorSettings s)
        {
            double factor = 1.0 - s.TransportPercentPer100Distance / 100.0 * offer.Distance / 100.0;
            return offer.SellPrice * (factor > 0.0 ? factor : 0.0);
        }

        /// <summary>
        /// One line naming the held goods and where they would sell better, at most four entries and
        /// then "and N more"; null when nothing was held.
        /// </summary>
        public static string DescribeHeld(IReadOnlyList<HeldGood> held)
        {
            return DescribeHeld(held, what => "Held for a better market: " + what, count => "and " + count + " more");
        }

        /// <summary>
        /// Same line with the wording supplied by the caller (the connector passes localized texts, this
        /// class stays free of the game's localization): <paramref name="headline"/> wraps the list,
        /// <paramref name="andMore"/> makes the "and N more" tail.
        /// </summary>
        public static string DescribeHeld(IReadOnlyList<HeldGood> held, Func<string, string> headline, Func<int, string> andMore)
        {
            if (held == null || held.Count == 0)
            {
                return null;
            }

            var parts = new List<string>();
            for (int i = 0; i < held.Count && i < MaxListed; i++)
            {
                parts.Add(held[i].Name + " (" + held[i].TownName + ")");
            }

            string what = string.Join(", ", parts.ToArray());
            if (held.Count > MaxListed)
            {
                what += " " + andMore(held.Count - MaxListed);
            }
            return headline(what);
        }
    }
}
