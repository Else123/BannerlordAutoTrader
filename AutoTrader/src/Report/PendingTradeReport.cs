using System;

namespace AutoTrader.Report
{
    /// <summary>
    /// Holds the report of a run until the vanilla trade screen it staged its transfers in is closed (A8).
    /// Done adds it to the history, Cancel discards it. Every run takes a token from <see cref="Begin"/>;
    /// a second run before Done invalidates the first token, so a late or duplicate close of an older run
    /// (or a second close of the same run) changes nothing.
    /// </summary>
    public sealed class PendingTradeReport
    {
        private readonly TradeReportHistory _history;
        private readonly Action<string> _log;
        private int _token;
        private TradeRunReport _pending;

        public PendingTradeReport(TradeReportHistory history, Action<string> log = null)
        {
            _history = history ?? throw new ArgumentNullException("history");
            _log = log ?? (_ => { });
        }

        public bool HasPending
        {
            get { return _pending != null; }
        }

        /// <summary>Starts a run: drops any report still pending and returns the token of the new run.</summary>
        public int Begin()
        {
            _pending = null;
            return ++_token;
        }

        /// <summary>Keeps the closed report of the run <paramref name="token"/> until the trade screen closes. Null is ignored.</summary>
        public void Hold(int token, TradeRunReport report)
        {
            if (token == _token)
            {
                _pending = report;
            }
        }

        /// <summary>
        /// The trade screen of run <paramref name="token"/> closed. Booked (Done) adds the pending report to the
        /// history, not booked (Cancel) discards it. Returns true only when the history got a new entry.
        /// Ignored for a stale token or when nothing is pending.
        /// </summary>
        public bool Finish(int token, bool booked)
        {
            if (token != _token || _pending == null)
            {
                return false;
            }
            TradeRunReport report = _pending;
            _pending = null;
            if (!booked)
            {
                _log("Trade report discarded: the trade screen was cancelled");
                return false;
            }
            // History.Add ignores a report without lines; only a really added report counts.
            return _history.Add(report);
        }

        /// <summary>
        /// Done or Cancel as the report sees it: the inventory logic saw bookings, or the run stored units in the
        /// warehouse (those moves bypass InventoryLogic and are not reverted by Cancel).
        /// </summary>
        public static bool WasBooked(bool inventoryBooked, int storedUnits)
        {
            return inventoryBooked || storedUnits > 0;
        }
    }
}
