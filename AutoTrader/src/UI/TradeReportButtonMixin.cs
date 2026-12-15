using System.Collections.Generic;
using AutoTrader.Report;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace AutoTrader.UI
{
    /// <summary>
    /// Data behind the "Trade report" button that <see cref="TradeReportButtonPatch"/> adds to the vanilla
    /// inventory screen. Extends <c>SPInventoryVM</c>; the prefab shows the button only while the screen is
    /// in trade mode (<c>IsTrading</c>, a vanilla property).
    /// </summary>
    [ViewModelMixin(handleDerived: true)]
    internal sealed class TradeReportButtonMixin : BaseViewModelMixin<SPInventoryVM>
    {
        public TradeReportButtonMixin(SPInventoryVM vm)
            : base(vm)
        {
        }

        [DataSourceProperty]
        public string AtReportButtonText
        {
            get { return new TextObject(ReportTexts.OpenButton).ToString(); }
        }

        /// <summary>Opens the trade report window on top of the trade screen (bound to the button).</summary>
        [DataSourceMethod]
        public void ExecuteAtOpenTradeReport()
        {
            AutoTraderHelpers.Proof("ui", "click open-report button");
            TradeBehavior trade = Campaign.Current?.GetCampaignBehavior<TradeBehavior>();
            if (trade == null)
            {
                // An empty window would claim "no trade yet"; say what is wrong instead.
                TradeReportScreen.ReportOpenFailed("no campaign or trade behavior");
                return;
            }

            bool firstIsPending;
            IReadOnlyList<TradeRunReport> shown = trade.ReportsForDisplay(out firstIsPending);
            TradeReportScreen.Open(shown, firstIsPending);
        }
    }
}
