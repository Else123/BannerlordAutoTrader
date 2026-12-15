using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AutoTrader.Report
{
    /// <summary>
    /// Turns a <see cref="TradeRunReport"/> into display data: formatted numbers, status per value, the three
    /// tab lists. Engine-free; the culture comes from the caller (the game layer passes the current one).
    /// </summary>
    public static class TradeReportPresenter
    {
        private const string Dash = "-";

        /// <summary>The empty state: no run in this save or session yet.</summary>
        public static TradeReportView PresentEmpty()
        {
            return new TradeReportView { IsEmpty = true };
        }

        /// <param name="runIndex">1-based position of the report in the history, newest first.</param>
        /// <param name="runCount">Number of reports in the history.</param>
        public static TradeReportView Present(TradeRunReport report, int runIndex, int runCount, CultureInfo culture)
        {
            if (report == null)
            {
                return PresentEmpty();
            }
            culture = culture ?? CultureInfo.InvariantCulture;

            bool anyProfit = report.Lines.Any(l => l.Action == ReportAction.Sold && l.Profit.HasValue);
            float capacity = report.Capacity;
            float ratio = capacity > 0f ? report.WeightAfter / capacity : 0f;

            var view = new TradeReportView
            {
                Aborted = report.Aborted,
                Town = report.Town,
                Day = report.Day,
                RunIndex = runIndex,
                RunCount = runCount,
                NetGold = Signed(report.NetGold, culture),
                RealisedProfit = anyProfit ? Signed(report.RealisedProfit, culture) : new ReportValue(Dash, ReportStatus.Neutral),
                CargoBeforeText = Whole(report.WeightBefore, culture),
                CargoAfterText = Whole(report.WeightAfter, culture),
                CapacityText = Whole(capacity, culture),
                CargoFillRatio = ratio,
                CargoBarFill = Math.Max(0f, Math.Min(1f, ratio)),
                CargoOverCapacity = report.WeightAfter > capacity,
                CashFloorText = report.CashFloor.HasValue ? ((long)report.CashFloor.Value).ToString("N0", culture) : Dash,
                GrainReserveText = report.GrainDays.HasValue && report.GrainTarget.HasValue
                    ? report.GrainDays.Value.ToString("N0", culture) + " / " + report.GrainTarget.Value.ToString("N0", culture) : Dash,
                SpeedBeforeText = report.SpeedBefore.ToString("N1", culture),
                SpeedAfterText = report.SpeedAfter.ToString("N1", culture),
                SpeedStatus = SpeedStatusOf(report.SpeedBefore, report.SpeedAfter),
                SpeedDeltaText = SpeedDelta(report.SpeedBefore, report.SpeedAfter, culture),
                Bought = Rows(report, ReportAction.Bought, culture),
                Sold = Rows(report, ReportAction.Sold, culture),
                Kept = Rows(report, ReportAction.Kept, culture).Concat(Rows(report, ReportAction.Stored, culture)).ToList()
            };
            return view;
        }

        /// <summary>"+1,240", "-45" or "0"; the sign is always ASCII, whatever the culture's negative sign.</summary>
        public static ReportValue Signed(int value, CultureInfo culture)
        {
            string digits = Math.Abs((long)value).ToString("N0", culture);
            if (value > 0)
            {
                return new ReportValue("+" + digits, ReportStatus.Positive);
            }
            if (value < 0)
            {
                return new ReportValue("-" + digits, ReportStatus.Negative);
            }
            return new ReportValue(digits, ReportStatus.Neutral);
        }

        private static string Whole(float value, CultureInfo culture)
        {
            return ((long)Math.Round(value, MidpointRounding.AwayFromZero)).ToString("N0", culture);
        }

        /// <summary>
        /// The speed change on the decimals the player reads ("+5.3", "-0.3", "0.0"), so the colour is never the only
        /// signal (rubric 6). The sign is always ASCII.
        /// </summary>
        public static string SpeedDelta(float before, float after, CultureInfo culture)
        {
            double delta = Math.Round(after, 1) - Math.Round(before, 1);
            delta = Math.Round(delta, 1);
            string digits = Math.Abs(delta).ToString("N1", culture);
            return delta > 0 ? "+" + digits : delta < 0 ? "-" + digits : digits;
        }

        private static ReportStatus SpeedStatusOf(float before, float after)
        {
            // Compare what the player reads: one decimal.
            float b = (float)Math.Round(before, 1);
            float a = (float)Math.Round(after, 1);
            return a > b ? ReportStatus.Positive : a < b ? ReportStatus.Negative : ReportStatus.Neutral;
        }

        private static List<ReportRowView> Rows(TradeRunReport report, ReportAction action, CultureInfo culture)
        {
            return report.Lines.Where(l => l.Action == action).Select(l => Row(l, culture)).ToList();
        }

        private static ReportRowView Row(ReportLine line, CultureInfo culture)
        {
            bool traded = line.Action == ReportAction.Bought || line.Action == ReportAction.Sold;
            bool sold = line.Action == ReportAction.Sold;
            ReportValue profit = sold && line.Profit.HasValue ? Signed(line.Profit.Value, culture) : new ReportValue(Dash, ReportStatus.Neutral);

            return new ReportRowView
            {
                ItemId = line.ItemId,
                ItemName = line.ItemName,
                Action = line.Action,
                QuantityText = line.Quantity > 0 ? line.Quantity.ToString("N0", culture) : Dash,
                UnitPriceText = traded ? line.UnitPrice.ToString("N0", culture) : Dash,
                TotalText = traded ? line.Total.ToString("N0", culture) : Dash,
                Profit = profit,
                ProfitUnknown = sold && !line.Profit.HasValue,
                ReasonKey = ReportTexts.ReasonText(line.Reason) ?? string.Empty,
                ReasonDetail = string.IsNullOrEmpty(line.ReasonDetail) ? null : line.ReasonDetail,
                NearbyList = NearbyList(line, culture)
            };
        }

        // "Town price", nearest town first (A4: no distance figure, there is no verified days formula).
        private static string NearbyList(ReportLine line, CultureInfo culture)
        {
            if (line.NearbyBest == null || line.NearbyBest.Count == 0)
            {
                return null;
            }
            return string.Join(", ", line.NearbyBest
                .OrderBy(n => n.Distance)
                .ThenByDescending(n => n.Price)
                .Select(n => n.TownName + " " + n.Price.ToString("N0", culture)));
        }
    }
}
