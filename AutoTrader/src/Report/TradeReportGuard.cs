using System;

namespace AutoTrader.Report
{
    /// <summary>
    /// Runs every recorder call of a trade run so that the report can never change or abort the run:
    /// the first exception is logged once and reporting stays off for the rest of the run; nothing is
    /// ever rethrown. Engine-free; AutoTraderLogic passes AutoTraderHelpers.PrintDebugMessage as the log.
    /// </summary>
    public sealed class TradeReportGuard
    {
        private readonly Action<string> _log;

        public TradeReportGuard(Action<string> log)
        {
            _log = log ?? (_ => { });
        }

        /// <summary>True after a recorder call failed; the rest of the run is not reported.</summary>
        public bool Disabled { get; private set; }

        /// <summary>Re-enables reporting; called at the start of each run.</summary>
        public void Reset()
        {
            Disabled = false;
        }

        /// <summary>Runs the action unless reporting is off; returns false when it failed or was skipped.</summary>
        public bool Run(string what, Action action)
        {
            if (Disabled)
            {
                return false;
            }
            try
            {
                action();
                return true;
            }
            catch (Exception e)
            {
                Disable(what, e);
                return false;
            }
        }

        /// <summary>Runs the function unless reporting is off; the fallback stands in for a failed or skipped call.</summary>
        public T Run<T>(string what, Func<T> func, T fallback)
        {
            if (Disabled)
            {
                return fallback;
            }
            try
            {
                return func();
            }
            catch (Exception e)
            {
                Disable(what, e);
                return fallback;
            }
        }

        private void Disable(string what, Exception e)
        {
            Disabled = true;
            try
            {
                _log("ERROR: trade report off for the rest of this run (" + what + "): " + e);
            }
            catch (Exception)
            {
                // A failing log must not break the run either.
            }
        }
    }
}
