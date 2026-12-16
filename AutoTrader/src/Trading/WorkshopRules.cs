using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>One input or output entry of a workshop production as plain values (category id, trade good flag, count).</summary>
    public readonly struct ProductionEntry
    {
        public readonly string CategoryId;
        public readonly bool IsTradeGood;
        public readonly int Count;

        public ProductionEntry(string categoryId, bool isTradeGood, int count)
        {
            CategoryId = categoryId;
            IsTradeGood = isTradeGood;
            Count = count;
        }
    }

    /// <summary>One production of a workshop type as plain values: cycles per day and its entries.</summary>
    public sealed class ProductionPlain
    {
        /// <summary>The effective conversion speed: production cycles per day.</summary>
        public double Speed;

        public IReadOnlyList<ProductionEntry> Inputs = new ProductionEntry[0];
        public IReadOnlyList<ProductionEntry> Outputs = new ProductionEntry[0];
    }

    /// <summary>The result of <see cref="WorkshopRules.Aggregate"/>, in the order the categories first appear.</summary>
    public sealed class ProductionTotals
    {
        /// <summary>q_c per output category id: units per day of the paid productions.</summary>
        public readonly List<KeyValuePair<string, double>> OutputUnitsPerDay = new List<KeyValuePair<string, double>>();

        /// <summary>Per input category id: how often per day its price is paid (the sum of the speeds; the count does not multiply).</summary>
        public readonly List<KeyValuePair<string, double>> InputPaymentsPerDay = new List<KeyValuePair<string, double>>();
    }

    /// <summary>One item of a category as plain values, for <see cref="WorkshopRules.PickRepresentative"/>.</summary>
    public readonly struct ItemCandidate
    {
        public readonly int Value;
        public readonly string StringId;

        /// <summary>The item's culture StringId; null for none.</summary>
        public readonly string CultureId;

        /// <summary>Vanilla IsProducable: not a multiplayer item, not NotMerchandise, not crafted by the player.</summary>
        public readonly bool IsProducible;

        public ItemCandidate(int value, string stringId, string cultureId, bool isProducible)
        {
            Value = value;
            StringId = stringId;
            CultureId = cultureId;
            IsProducible = isProducible;
        }
    }

    /// <summary>Engine-free workshop rules of T-0629 slice 1 that the connector feeds with plain values.</summary>
    public static class WorkshopRules
    {
        public const string NeutralCulture = "neutral_culture";

        /// <summary>
        /// q_c and the input payments of a workshop type. Only "paid" productions count: every input and output is a trade
        /// good (vanilla credits and charges nothing otherwise, WorkshopsCampaignBehavior ProduceAnOutputToTown/
        /// ConsumeInputFromTownMarket). Outputs give <c>speed x count</c> units per day; every input entry costs its price
        /// once per cycle whatever its count (vanilla charges one item price per entry).
        /// </summary>
        public static ProductionTotals Aggregate(IEnumerable<ProductionPlain> productions)
        {
            var totals = new ProductionTotals();
            if (productions == null)
            {
                return totals;
            }
            foreach (ProductionPlain p in productions)
            {
                if (p == null || !IsPaid(p))
                {
                    continue;
                }
                foreach (ProductionEntry o in p.Outputs)
                {
                    Add(totals.OutputUnitsPerDay, o.CategoryId, p.Speed * o.Count);
                }
                foreach (ProductionEntry i in p.Inputs)
                {
                    Add(totals.InputPaymentsPerDay, i.CategoryId, p.Speed);
                }
            }
            return totals;
        }

        private static bool IsPaid(ProductionPlain p)
        {
            foreach (ProductionEntry o in p.Outputs)
            {
                if (o.CategoryId == null || !o.IsTradeGood)
                {
                    return false;
                }
            }
            foreach (ProductionEntry i in p.Inputs)
            {
                if (i.CategoryId == null || !i.IsTradeGood)
                {
                    return false;
                }
            }
            return true;
        }

        private static void Add(List<KeyValuePair<string, double>> list, string id, double amount)
        {
            for (int k = 0; k < list.Count; k++)
            {
                if (string.Equals(list[k].Key, id, StringComparison.Ordinal))
                {
                    list[k] = new KeyValuePair<string, double>(id, list[k].Value + amount);
                    return;
                }
            }
            list.Add(new KeyValuePair<string, double>(id, amount));
        }

        /// <summary>
        /// The item a category stands for in a town: the cheapest producible item that vanilla would pick there (no culture,
        /// <see cref="NeutralCulture"/> or the town's culture), else the cheapest producible item of the category. Ties go to
        /// the lower StringId (ordinal). Returns the index into <paramref name="items"/>, or -1 when no item is producible.
        /// </summary>
        public static int PickRepresentative(IReadOnlyList<ItemCandidate> items, string townCultureId)
        {
            int cheapest = -1;
            int cheapestPreferred = -1;
            if (items == null)
            {
                return -1;
            }
            for (int k = 0; k < items.Count; k++)
            {
                ItemCandidate item = items[k];
                if (!item.IsProducible)
                {
                    continue;
                }
                if (IsCheaper(item, cheapest < 0 ? (ItemCandidate?)null : items[cheapest]))
                {
                    cheapest = k;
                }
                bool preferred = string.IsNullOrEmpty(item.CultureId) || item.CultureId == NeutralCulture
                    || (townCultureId != null && item.CultureId == townCultureId);
                if (preferred && IsCheaper(item, cheapestPreferred < 0 ? (ItemCandidate?)null : items[cheapestPreferred]))
                {
                    cheapestPreferred = k;
                }
            }
            return cheapestPreferred >= 0 ? cheapestPreferred : cheapest;
        }

        private static bool IsCheaper(ItemCandidate item, ItemCandidate? than)
        {
            return than == null || item.Value < than.Value.Value
                || (item.Value == than.Value.Value && string.CompareOrdinal(item.StringId, than.Value.StringId) < 0);
        }
    }
}
