using System.Collections.Generic;

namespace AutoTrader.Report
{
    /// <summary>A town that would buy the item, as shown in the row hint.</summary>
    public readonly struct NearbyPrice
    {
        public readonly string TownName;
        public readonly int Price;

        /// <summary>
        /// Distance as the market scan reports it (MarketOffer.Distance), not days: the mod has no
        /// distance-to-days conversion yet.
        /// </summary>
        public readonly float Distance;

        public NearbyPrice(string townName, int price, float distance)
        {
            TownName = townName;
            Price = price;
            Distance = distance;
        }
    }

    /// <summary>One item and action of a run, aggregated over its units.</summary>
    public sealed class ReportLine
    {
        public string ItemId { get; internal set; }
        public string ItemName { get; internal set; }
        public ReportAction Action { get; internal set; }
        public int Quantity { get; internal set; }

        /// <summary>Kept only: units of the stack held back when the rule applied. For the proof log; not shown, not stored in the history.</summary>
        public int KeptUnits { get; internal set; }

        /// <summary>Total gold of the units of this line (0 for Kept).</summary>
        public int Total { get; internal set; }

        /// <summary>Sold only: realised profit against vanilla's average purchase price; null without a record.</summary>
        public int? Profit { get; internal set; }

        public ReportReason Reason { get; internal set; }

        /// <summary>Quest title or the town of the better market; null when the reason needs none.</summary>
        public string ReasonDetail { get; internal set; }

        /// <summary>Best nearby sell prices (Sold and Kept lines), at most three; empty when not read.</summary>
        public IReadOnlyList<NearbyPrice> NearbyBest { get; internal set; } = new NearbyPrice[0];

        /// <summary>Average price of one unit in this run, rounded.</summary>
        public int UnitPrice
        {
            get { return Quantity > 0 ? (int)System.Math.Round((double)Total / Quantity) : 0; }
        }
    }

    /// <summary>What one "Automatically trade wares" run did.</summary>
    public sealed class TradeRunReport
    {
        public string Town { get; internal set; }

        /// <summary>Campaign day the run started on.</summary>
        public int Day { get; internal set; }

        /// <summary>Cargo was measured with the fleet figures (War Sails, at sea).</summary>
        public bool AtSea { get; internal set; }

        public int GoldBefore { get; internal set; }
        public int GoldAfter { get; internal set; }
        public float WeightBefore { get; internal set; }
        public float WeightAfter { get; internal set; }
        public float Capacity { get; internal set; }
        public float SpeedBefore { get; internal set; }
        public float SpeedAfter { get; internal set; }

        /// <summary>The cash floor C of the run (Trading.CashFloor); null for a report stored before it was recorded.</summary>
        public int? CashFloor { get; internal set; }

        /// <summary>Days the grain lasts after the run and the grain reserve R (SPEC-GRAIN-RESERVE.md); null for a report stored before it was recorded.</summary>
        public int? GrainDays { get; internal set; }
        public int? GrainTarget { get; internal set; }

        /// <summary>The run stopped on an error; the lines hold what was booked until then.</summary>
        public bool Aborted { get; internal set; }

        public List<ReportLine> Lines { get; } = new List<ReportLine>();

        public int NetGold
        {
            get { return GoldAfter - GoldBefore; }
        }

        /// <summary>Gold of all sold lines minus all bought lines; equals <see cref="NetGold"/> for a recorded run.</summary>
        public int TradedGold
        {
            get
            {
                int sum = 0;
                foreach (ReportLine line in Lines)
                {
                    if (line.Action == ReportAction.Sold)
                    {
                        sum += line.Total;
                    }
                    else if (line.Action == ReportAction.Bought)
                    {
                        sum -= line.Total;
                    }
                }
                return sum;
            }
        }

        /// <summary>Sum of the known profits of the sold lines.</summary>
        public int RealisedProfit
        {
            get
            {
                int sum = 0;
                foreach (ReportLine line in Lines)
                {
                    if (line.Action == ReportAction.Sold && line.Profit.HasValue)
                    {
                        sum += line.Profit.Value;
                    }
                }
                return sum;
            }
        }
    }
}
