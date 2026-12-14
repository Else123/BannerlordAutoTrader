using AutoTrader.Report;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace AutoTrader.UI
{
    /// <summary>One table row of the trade report window; every cell is already formatted by the presenter.</summary>
    public sealed class TradeReportRowVM : ViewModel
    {
        private readonly ItemImageIdentifierVM _image;

        public TradeReportRowVM(ReportRowView row)
        {
            ItemName = row.ItemName ?? string.Empty;
            QuantityText = row.QuantityText;
            PriceText = row.UnitPriceText;
            TotalText = row.TotalText;
            ProfitText = row.Profit.Text;
            ProfitColor = TradeReportVM.ColorOf(row.Profit.Status);
            ReasonText = string.IsNullOrEmpty(row.ReasonKey) ? string.Empty : new TextObject(row.ReasonKey).ToString();

            // The icon is optional: an item that is no longer in the game just shows no picture.
            ItemObject item = string.IsNullOrEmpty(row.ItemId) ? null : MBObjectManager.Instance?.GetObject<ItemObject>(row.ItemId);
            _image = item != null ? new ItemImageIdentifierVM(item) : null;

            RowHint = new HintViewModel(RowHintText(row), null);
            ProfitUnknown = row.ProfitUnknown;
            ProfitHint = new HintViewModel(new TextObject(ReportTexts.HintNoProfit), null);
        }

        // Nearby prices first, then the detail (quest, town); without both the full reason, which the column may cut.
        private TextObject RowHintText(ReportRowView row)
        {
            string text = null;
            if (row.NearbyList != null)
            {
                text = new TextObject(ReportTexts.HintNearby)
                    .SetTextVariable("LIST", AutoTraderHelpers.TextSafe(row.NearbyList)).ToString();
            }
            if (row.ReasonDetail != null)
            {
                text = text == null ? row.ReasonDetail : text + "\n" + row.ReasonDetail;
            }
            if (text == null)
            {
                text = ReasonText;
            }
            return new TextObject(AutoTraderHelpers.TextSafe(text), null);
        }

        [DataSourceProperty]
        public ItemImageIdentifierVM ImageIdentifier { get { return _image; } }

        [DataSourceProperty]
        public bool HasImage { get { return _image != null; } }

        [DataSourceProperty]
        public string ItemName { get; }

        [DataSourceProperty]
        public string QuantityText { get; }

        [DataSourceProperty]
        public string PriceText { get; }

        [DataSourceProperty]
        public string TotalText { get; }

        [DataSourceProperty]
        public string ProfitText { get; }

        /// <summary>"#RRGGBBAA", always from <see cref="ReportColors"/>.</summary>
        [DataSourceProperty]
        public string ProfitColor { get; }

        [DataSourceProperty]
        public string ReasonText { get; }

        /// <summary>True for a sold row without a purchase record: only then the profit cell has its own hint.</summary>
        [DataSourceProperty]
        public bool ProfitUnknown { get; }

        [DataSourceProperty]
        public HintViewModel RowHint { get; }

        [DataSourceProperty]
        public HintViewModel ProfitHint { get; }

        public override void OnFinalize()
        {
            base.OnFinalize();
            _image?.OnFinalize();
        }
    }
}
