using System.Collections.Generic;

namespace AutoTrader.Report
{
    /// <summary>A formatted value with the status the view model maps to a rubric colour.</summary>
    public readonly struct ReportValue
    {
        public readonly string Text;
        public readonly ReportStatus Status;

        public ReportValue(string text, ReportStatus status)
        {
            Text = text;
            Status = status;
        }
    }

    /// <summary>One table row, every cell already formatted for the player.</summary>
    public sealed class ReportRowView
    {
        public string ItemId { get; internal set; }
        public string ItemName { get; internal set; }
        public ReportAction Action { get; internal set; }

        /// <summary>"-" where the action has no figure (Kept has no quantity, Kept and Stored no price).</summary>
        public string QuantityText { get; internal set; }
        public string UnitPriceText { get; internal set; }
        public string TotalText { get; internal set; }

        /// <summary>Signed profit, or "-" when vanilla had no purchase record or the row is not a sale.</summary>
        public ReportValue Profit { get; internal set; }

        /// <summary>True for a sold row without a known profit: the row shows the "No purchase record" hint.</summary>
        public bool ProfitUnknown { get; internal set; }

        /// <summary>Raw <c>{=key}English</c> reason text (see <see cref="ReportTexts"/>); empty without a reason.</summary>
        public string ReasonKey { get; internal set; }

        /// <summary>Quest title or town of the better market; null when none.</summary>
        public string ReasonDetail { get; internal set; }

        /// <summary>"Town 245, Town 230", nearest town first; null when no prices were read. The view model wraps it in <see cref="ReportTexts.HintNearby"/>.</summary>
        public string NearbyList { get; internal set; }
    }

    /// <summary>Everything the trade report window shows, for one run (or the empty state).</summary>
    public sealed class TradeReportView
    {
        public bool IsEmpty { get; internal set; }
        public bool Aborted { get; internal set; }

        public string Town { get; internal set; }
        public int Day { get; internal set; }

        /// <summary>1-based position of the shown run, newest first.</summary>
        public int RunIndex { get; internal set; }
        public int RunCount { get; internal set; }

        public ReportValue NetGold { get; internal set; }

        /// <summary>"-" (neutral) when no sold line has a known profit.</summary>
        public ReportValue RealisedProfit { get; internal set; }

        public string CargoBeforeText { get; internal set; }
        public string CargoAfterText { get; internal set; }
        public string CapacityText { get; internal set; }

        /// <summary>After / capacity, 0 without capacity; can exceed 1.</summary>
        public float CargoFillRatio { get; internal set; }

        /// <summary>Fill ratio limited to 0..1 for the bar widget.</summary>
        public float CargoBarFill { get; internal set; }

        /// <summary>The cargo after the run is above the capacity (vanilla brush Inventory.Encumbered.Font).</summary>
        public bool CargoOverCapacity { get; internal set; }

        /// <summary>The cash floor C, grouped; "-" for a run stored before it was recorded.</summary>
        public string CashFloorText { get; internal set; }

        /// <summary>"6 / 5": days the grain lasts after the run and the grain reserve; a dash when not recorded.</summary>
        public string GrainReserveText { get; internal set; }

        public string SpeedBeforeText { get; internal set; }
        public string SpeedAfterText { get; internal set; }
        public ReportStatus SpeedStatus { get; internal set; }
        /// <summary>Signed change on the shown decimals, e.g. "+5.3".</summary>
        public string SpeedDeltaText { get; internal set; }

        public IReadOnlyList<ReportRowView> Bought { get; internal set; } = new ReportRowView[0];
        public IReadOnlyList<ReportRowView> Sold { get; internal set; } = new ReportRowView[0];

        /// <summary>Kept lines first, then the stored ones (A: Stored has no tab of its own).</summary>
        public IReadOnlyList<ReportRowView> Kept { get; internal set; } = new ReportRowView[0];
    }
}
