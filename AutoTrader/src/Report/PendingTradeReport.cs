using System;
using System.Collections.Generic;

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

        /// <summary>The report of the run that waits for Done or Cancel, or null (shown provisionally by the report window).</summary>
        public TradeRunReport Pending
        {
            get { return _pending; }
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
                _log("Trade report discarded: the trade screen was cancelled or reset");
                return false;
            }
            // History.Add ignores a report without lines; only a really added report counts.
            return _history.Add(report);
        }

        /// <summary>
        /// What the report window lists: the history, with the run still staged in the open trade screen put in front
        /// (<paramref name="firstIsPending"/>). Left out when it has no lines or when the trade screen was reset since
        /// the run staged it: Done would discard it.
        /// </summary>
        public static IReadOnlyList<TradeRunReport> Display(IReadOnlyList<TradeRunReport> history, TradeRunReport pending,
            bool resetSinceStage, out bool firstIsPending)
        {
            // A reset run is discarded on Done (WasBooked), so listing it as "applied with Done" would be untrue.
            firstIsPending = pending != null && pending.Lines.Count > 0 && !resetSinceStage;
            if (!firstIsPending)
            {
                return history;
            }

            List<TradeRunReport> shown = new List<TradeRunReport>(history.Count + 1);
            shown.Add(pending);
            shown.AddRange(history);
            return shown;
        }

        /// <summary>
        /// Done or Cancel as the report sees it: the inventory logic saw bookings, or the run stored units in the
        /// warehouse (those moves bypass InventoryLogic, so a Done with only warehouse moves has an empty history).
        /// A Reset of the trade screen after the run (the Reset button, or Cancel, which resets first) reverts its
        /// trades: vanilla clears the history and the debt. The report is then never booked, even if the player
        /// traded by hand afterwards and pressed Done, and even if some stored units could not be taken back out
        /// of the stash (a slaughter or donation re-snapshots the roster): its gold and sales figures no longer hold.
        /// </summary>
        public static bool WasBooked(bool inventoryBooked, int storedUnits, bool resetAfterRun)
        {
            return !resetAfterRun && (inventoryBooked || storedUnits > 0);
        }
    }
}
