using System.Collections.Generic;
using AutoTrader.Report;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>Decision A8 of docs/SPEC-TRADE-REPORT-UI.md: a report is committed on Done, dropped on Cancel.</summary>
    public class PendingTradeReportTests
    {
        private static TradeRunReport RunWithOneLine(string town)
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin(town, 1, false, 1000, 10f, 5f);
            recorder.RecordUnit(ReportAction.Sold, "v", "velvet", "Velvet", 200, ReportReason.ProfitTargetReached, 150);
            return recorder.Close(1200, 9f, 100f, 5f, false);
        }

        private static TradeReportHistory HistoryWithOne()
        {
            var history = new TradeReportHistory();
            history.Add(RunWithOneLine("H"));
            return history;
        }

        [Fact]
        public void Display_NoPending_IsTheHistory()
        {
            var history = HistoryWithOne();
            var shown = PendingTradeReport.Display(history.Reports, null, false, out bool firstIsPending);
            Assert.False(firstIsPending);
            Assert.Single(shown);
        }

        [Fact]
        public void Display_PendingWithoutLines_IsTheHistory()
        {
            var history = HistoryWithOne();
            var empty = new TradeReportRecorder();
            empty.Begin("E", 1, false, 1000, 10f, 5f);
            var shown = PendingTradeReport.Display(history.Reports, empty.Close(1000, 10f, 100f, 5f, false), false, out bool firstIsPending);
            Assert.False(firstIsPending);
            Assert.Single(shown);
        }

        [Fact]
        public void Display_PendingWithLines_IsFirst()
        {
            var history = HistoryWithOne();
            TradeRunReport pending = RunWithOneLine("P");
            var shown = PendingTradeReport.Display(history.Reports, pending, false, out bool firstIsPending);
            Assert.True(firstIsPending);
            Assert.Equal(2, shown.Count);
            Assert.Same(pending, shown[0]);
            Assert.Single(history.Reports);
        }

        [Fact]
        public void Display_PendingAfterReset_IsLeftOut()
        {
            var history = HistoryWithOne();
            var shown = PendingTradeReport.Display(history.Reports, RunWithOneLine("P"), true, out bool firstIsPending);
            Assert.False(firstIsPending);
            Assert.Single(shown);
        }

        [Fact]
        public void Done_AddsTheReportOnce()
        {
            var history = new TradeReportHistory();
            var pending = new PendingTradeReport(history);
            int token = pending.Begin();
            pending.Hold(token, RunWithOneLine("A"));
            Assert.Empty(history.Reports);

            Assert.True(pending.Finish(token, true));
            Assert.Single(history.Reports);
            Assert.False(pending.HasPending);
        }

        [Fact]
        public void Cancel_AddsNothingAndLogsOneLine()
        {
            var history = new TradeReportHistory();
            var log = new List<string>();
            var pending = new PendingTradeReport(history, log.Add);
            int token = pending.Begin();
            pending.Hold(token, RunWithOneLine("A"));

            Assert.False(pending.Finish(token, false));
            Assert.Empty(history.Reports);
            Assert.Single(log);
        }

        [Fact]
        public void SecondRunBeforeDone_ReplacesThePendingReport()
        {
            var history = new TradeReportHistory();
            var pending = new PendingTradeReport(history);
            int first = pending.Begin();
            pending.Hold(first, RunWithOneLine("First"));
            int second = pending.Begin();
            pending.Hold(second, RunWithOneLine("Second"));

            // The old run's screen closing late changes nothing.
            Assert.False(pending.Finish(first, true));
            Assert.Empty(history.Reports);

            Assert.True(pending.Finish(second, true));
            Assert.Single(history.Reports);
            Assert.Equal("Second", history.Reports[0].Town);
        }

        [Fact]
        public void LateDuplicateDone_IsIgnored()
        {
            var history = new TradeReportHistory();
            var pending = new PendingTradeReport(history);
            int token = pending.Begin();
            pending.Hold(token, RunWithOneLine("A"));
            Assert.True(pending.Finish(token, true));

            Assert.False(pending.Finish(token, true));
            Assert.Single(history.Reports);
        }

        // W2: a Done with only warehouse moves has an empty transaction history but is still a Done.
        [Theory]
        [InlineData(false, 0, false)]
        [InlineData(true, 0, true)]
        [InlineData(false, 3, true)]
        public void WasBooked_CountsStoredUnits(bool inventoryBooked, int stored, bool expected)
        {
            Assert.Equal(expected, PendingTradeReport.WasBooked(inventoryBooked, stored, false));
        }

        // Reset after the run reverts its trades (vanilla clears the history and the debt); trades made by hand
        // afterwards and units kept in the stash must not keep the auto run's report.
        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 3)]
        [InlineData(true, 3)]
        [InlineData(false, 0)]
        public void WasBooked_ResetAfterRun_IsNeverBooked(bool inventoryBooked, int stored)
        {
            Assert.False(PendingTradeReport.WasBooked(inventoryBooked, stored, true));
        }

        [Fact]
        public void Finish_WithBookedHistoryButResetAfterRun_DiscardsTheReport()
        {
            var history = new TradeReportHistory();
            var pending = new PendingTradeReport(history);
            int token = pending.Begin();
            pending.Hold(token, RunWithOneLine("A"));

            // Manual trades after Reset make the inventory history non-empty: inventoryBooked is true.
            Assert.False(pending.Finish(token, PendingTradeReport.WasBooked(true, 0, true)));
            Assert.Empty(history.Reports);
        }

        [Fact]
        public void RunWithoutLines_IsNotCommitted()
        {
            var history = new TradeReportHistory();
            var pending = new PendingTradeReport(history);
            int token = pending.Begin();
            var recorder = new TradeReportRecorder();
            recorder.Begin("A", 1, false, 1000, 10f, 5f);
            pending.Hold(token, recorder.Close(1000, 10f, 100f, 5f, false));

            Assert.False(pending.Finish(token, true));
            Assert.Empty(history.Reports);
        }
    }
}
