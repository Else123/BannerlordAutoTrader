using AutoTrader.Report;
using AutoTrader.Warehouse;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>T-0609: a Reset/Cancel of the trade screen takes back exactly this run's warehouse deposits, once.</summary>
    public class DepositLedgerTests
    {
        [Fact]
        public void Record_SumsTheUnits()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 20);
            ledger.Record("clay", 5);
            Assert.Equal(25, ledger.Units);
        }

        [Fact]
        public void Record_IgnoresZeroAndNegativeAmounts()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 0);
            ledger.Record("clay", -3);
            Assert.Equal(0, ledger.Units);
            Assert.Empty(ledger.TakeAll());
        }

        [Fact]
        public void TakeAll_ReturnsEveryDepositInOrder()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 20);
            ledger.Record("clay", 5);
            var taken = ledger.TakeAll();
            Assert.Equal(2, taken.Count);
            Assert.Equal("pottery", taken[0].Key);
            Assert.Equal(20, taken[0].Value);
            Assert.Equal("clay", taken[1].Key);
            Assert.Equal(5, taken[1].Value);
        }

        [Fact]
        public void TakeAll_UndoesOnlyOnce_SoASecondResetFindsNothing()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 20);
            Assert.Single(ledger.TakeAll());
            Assert.Equal(0, ledger.Units);
            Assert.Empty(ledger.TakeAll());
        }

        [Fact]
        public void Clear_ForgetsWithoutHandingOut()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 20);
            ledger.Clear();
            Assert.Equal(0, ledger.Units);
            Assert.Empty(ledger.TakeAll());
        }

        [Fact]
        public void RecordAfterAnUndo_StartsAFreshRun()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 20);
            ledger.TakeAll();
            ledger.Record("clay", 7);
            Assert.Equal(7, ledger.Units);
            Assert.Single(ledger.TakeAll());
        }

        [Fact]
        public void ReportStaysOut_WhenCancelUndoesEveryDeposit()
        {
            var ledger = new DepositLedger<string>();
            ledger.Record("pottery", 20);
            Assert.True(PendingTradeReport.WasBooked(false, ledger.Units, false));
            ledger.TakeAll();
            Assert.False(PendingTradeReport.WasBooked(false, ledger.Units, false));
        }
    }
}
