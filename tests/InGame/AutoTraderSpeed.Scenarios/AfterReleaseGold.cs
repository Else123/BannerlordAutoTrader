using System.Collections.Generic;
using System.Text.RegularExpressions;
using AutoTrader.Report;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// Reads one run's mod log for the gold rule around a cash-floor release (SPEC-CASH-FLOOR rule 1 and V-neu1): the release
    /// stops at 2C; after it reserve food may use the normal gold, every other buy only the gold above 2C. Engine-free, so the
    /// unit tests can feed it the logs of real rig runs and a case that must fail.
    /// </summary>
    internal sealed class AfterReleaseGold
    {
        private static readonly Regex ReleaseStopLine = new Regex(@"\[floor\] release stop gold=(\d+) C=(\d+)", RegexOptions.CultureInvariant);
        private static readonly Regex BuyProofLine = new Regex(@"\[buy\] (.+?) x\d+ @\d+ reason=(\w+) \(gold (\d+)->(\d+)\)", RegexOptions.CultureInvariant);

        /// <summary>The buy reasons that count as reserve food (CashFloor.IsFoodReserveBuy plus the food restock).</summary>
        public static readonly HashSet<string> ReserveFoodReasons = new HashSet<string>
        {
            nameof(ReportReason.GrainReserve), nameof(ReportReason.FoodStopgap), nameof(ReportReason.FoodReserveRestock)
        };

        /// <summary>Gold at the release stop; -1 when the log has no release stop line.</summary>
        public int StopGold { get; private set; } = -1;

        /// <summary>Gold spent on reserve food after the release stop.</summary>
        public int ReserveFood { get; private set; }

        /// <summary>Buys after the release stop other than reserve food.</summary>
        public int OtherBuys { get; private set; }

        /// <summary>Those other buys that left less than 2C gold ("item reason=.. gold left ..").</summary>
        public List<string> BelowTwoC { get; } = new List<string>();

        public static AfterReleaseGold Read(string log, int decisionFloor)
        {
            var result = new AfterReleaseGold();
            Match stop = ReleaseStopLine.Match(log ?? "");
            if (!stop.Success)
            {
                return result;
            }
            result.StopGold = int.Parse(stop.Groups[1].Value);
            int twoC = 2 * decisionFloor;
            foreach (Match buy in BuyProofLine.Matches(log, stop.Index + stop.Length))
            {
                int left = int.Parse(buy.Groups[4].Value);
                if (ReserveFoodReasons.Contains(buy.Groups[2].Value))
                {
                    result.ReserveFood += int.Parse(buy.Groups[3].Value) - left;
                    continue;
                }
                result.OtherBuys++;
                if (left < twoC)
                {
                    result.BelowTwoC.Add(buy.Groups[1].Value.Trim() + " reason=" + buy.Groups[2].Value + " gold left " + left);
                }
            }
            return result;
        }

        /// <summary>
        /// The release stopped at 2C or more, no other buy after it went below 2C, and the gold after the run plus the reserve
        /// food is at 2C or more.
        /// </summary>
        public bool Holds(int decisionFloor, int goldAfter)
        {
            int twoC = 2 * decisionFloor;
            return decisionFloor > 0 && StopGold >= twoC && BelowTwoC.Count == 0 && goldAfter + ReserveFood >= twoC;
        }
    }
}
