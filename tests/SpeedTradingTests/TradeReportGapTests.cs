using System.Globalization;
using System.Linq;
using AutoTrader.Report;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>Gap fillers for AC1/AC2/AC7 and decision A2/A5 of docs/SPEC-TRADE-REPORT-UI.md.</summary>
    public class TradeReportGapTests
    {
        private static TradeReportRecorder Begun()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Ortysia", 412, false, 10000, 400f, 5.6f);
            return recorder;
        }

        // AC1 / A5: kept and stored lines move no gold, so only sold and bought lines enter the totals.
        [Fact]
        public void Totals_MixedBuySellKeptStored_MatchTheLedger()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Sold, "v", "velvet", "Velvet", 200, ReportReason.ProfitTargetReached, 150);
            r.RecordUnit(ReportAction.Sold, "v", "velvet", "Velvet", 200, ReportReason.ProfitTargetReached, 150);
            r.RecordUnit(ReportAction.Bought, "h", "horse", "Horse", 140, ReportReason.PackAnimalForCargo);
            r.RecordKept("q", "iron", "Iron", ReportReason.QuestGoods, "Bring iron");
            r.RecordStored("s", "silk", "Silk", 3, ReportReason.MerchantOutOfGold);

            TradeRunReport report = r.Close(10000 + 400 - 140, 400f, 600f, 5.6f, false);

            Assert.Equal(260, report.NetGold);
            Assert.Equal(260, report.TradedGold);
            Assert.Equal(100, report.RealisedProfit);
            Assert.Equal(4, report.Lines.Count);
        }

        // AC2: a loss on one line reduces the realised profit of the run.
        [Fact]
        public void RealisedProfit_LossOffsetsGain()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Sold, "a", "velvet", "Velvet", 212, ReportReason.ProfitTargetReached, 160);
            r.RecordUnit(ReportAction.Sold, "b", "mule", "Mule", 128, ReportReason.SpareMount, 140);

            Assert.Equal(52 - 12, r.Close(10340, 400f, 600f, 5.6f, false).RealisedProfit);
        }

        // AC5 / D2: serialisation of more runs than the cap keeps the newest five, newest first.
        [Fact]
        public void Serialize_MoreThanFiveRuns_KeepsNewestFiveInOrder()
        {
            var history = new TradeReportHistory();
            for (int day = 1; day <= 8; day++)
            {
                var r = new TradeReportRecorder();
                r.Begin("Town" + day, day, false, 0, 0f, 0f);
                r.RecordUnit(ReportAction.Sold, "k", "velvet", "Velvet", 10, ReportReason.BetterPriceHere);
                history.Add(r.Close(10, 0f, 0f, 0f, false));
            }

            TradeReportHistory copy = TradeReportHistory.Deserialize(history.Serialize());

            Assert.Equal(new[] { 8, 7, 6, 5, 4 }, copy.Reports.Select(x => x.Day).ToArray());
            Assert.Equal("Town8", copy.Reports[0].Town);
        }

        // AC7 / formatting: rows and summary follow the culture (German thousands separator).
        [Fact]
        public void Presenter_GermanCulture_UsesDotThousandsInRowsAndSummary()
        {
            var r = Begun();
            for (int i = 0; i < 6; i++)
                r.RecordUnit(ReportAction.Sold, "v", "velvet", "Samt", 1212, ReportReason.ProfitTargetReached, 1000);
            TradeRunReport report = r.Close(10000 + 7272, 400f, 600f, 5.6f, false);

            TradeReportView v = TradeReportPresenter.Present(report, 1, 1, new CultureInfo("de-DE"));

            Assert.Equal("+7.272", v.NetGold.Text);
            Assert.Equal("+1.272", v.RealisedProfit.Text);
            ReportRowView row = v.Sold[0];
            Assert.Equal("1.212", row.UnitPriceText);
            Assert.Equal("7.272", row.TotalText);
            Assert.Equal("+1.272", row.Profit.Text);
        }
    }
}
