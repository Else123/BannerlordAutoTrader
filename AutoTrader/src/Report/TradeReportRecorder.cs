using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrader.Report
{
    /// <summary>
    /// Collects the report of one trade run: aggregates the booked units per stack and action,
    /// notes the items a rule held back (once per stack) and closes the report at the end.
    /// Engine-free; AutoTraderLogic feeds it from ProcessTransaction and the keep decisions.
    /// </summary>
    public sealed class TradeReportRecorder
    {
        public const int MaxNearbyPrices = 3;

        private TradeRunReport _report;
        private readonly Dictionary<string, ReportLine> _lines = new Dictionary<string, ReportLine>();
        private readonly Dictionary<string, int> _purchasePrices = new Dictionary<string, int>();

        public bool IsRecording
        {
            get { return _report != null; }
        }

        /// <summary>True while a report is open and has at least one line (it would be kept in the history).</summary>
        public bool HasLines
        {
            get { return _report != null && _report.Lines.Count > 0; }
        }

        /// <summary>Notes the cash floor C the run worked with.</summary>
        public void SetCashFloor(int floor)
        {
            if (_report != null)
            {
                _report.CashFloor = floor;
            }
        }

        /// <summary>Notes the days the grain lasts at the end of the run and the grain reserve R.</summary>
        public void SetGrainReserve(int grainDays, int target)
        {
            if (_report != null)
            {
                _report.GrainDays = grainDays;
                _report.GrainTarget = target;
            }
        }

        /// <summary>Starts a new report; an unclosed earlier one is discarded.</summary>
        public void Begin(string town, int day, bool atSea, int goldBefore, float weightBefore, float speedBefore)
        {
            _lines.Clear();
            _purchasePrices.Clear();
            _report = new TradeRunReport
            {
                Town = town ?? string.Empty,
                Day = day,
                AtSea = atSea,
                GoldBefore = goldBefore,
                WeightBefore = weightBefore,
                SpeedBefore = speedBefore
            };
        }

        /// <summary>
        /// Books one bought or sold unit. <paramref name="averagePurchasePrice"/> is vanilla's average
        /// paid price of the stack (sold units only); 0 or less means no record, and the line's profit
        /// stays unknown.
        /// </summary>
        public void RecordUnit(ReportAction action, string stackKey, string itemId, string itemName, int unitPrice,
            ReportReason reason, int averagePurchasePrice = 0)
        {
            if (_report == null)
            {
                return;
            }
            if (action != ReportAction.Bought && action != ReportAction.Sold)
            {
                throw new ArgumentException("Only bought and sold units are booked", nameof(action));
            }

            ReportLine line = GetOrAddLine(action, stackKey, itemId, itemName, reason, null);
            line.Quantity++;
            line.Total += unitPrice;

            if (action == ReportAction.Sold)
            {
                string key = LineKey(action, stackKey);
                int purchase;
                if (!_purchasePrices.TryGetValue(key, out purchase))
                {
                    purchase = averagePurchasePrice;
                    _purchasePrices[key] = purchase;
                }
                line.Profit = purchase > 0 ? line.Total - purchase * line.Quantity : (int?)null;
            }
        }

        /// <summary>Books goods moved into the warehouse; they are no longer reported as kept.</summary>
        public void RecordStored(string stackKey, string itemId, string itemName, int quantity, ReportReason reason)
        {
            if (_report == null || quantity <= 0)
            {
                return;
            }

            ReportLine kept;
            string keptKey = LineKey(ReportAction.Kept, stackKey);
            if (_lines.TryGetValue(keptKey, out kept))
            {
                _lines.Remove(keptKey);
                _report.Lines.Remove(kept);
            }

            ReportLine line = GetOrAddLine(ReportAction.Stored, stackKey, itemId, itemName, reason, null);
            line.Quantity += quantity;
        }

        /// <summary>Drops the kept line of a stack that was sold out after all (the release pass sold what a rule had held).</summary>
        public void RemoveKept(string stackKey)
        {
            ReportLine kept;
            string keptKey = LineKey(ReportAction.Kept, stackKey);
            if (_report != null && _lines.TryGetValue(keptKey, out kept))
            {
                _lines.Remove(keptKey);
                _report.Lines.Remove(kept);
            }
        }

        /// <summary>
        /// Notes that a rule held this stack back. Only rule-based holds are reported
        /// (<see cref="ReportReasons.IsReportedKeep"/>), and only the first one per stack.
        /// </summary>
        /// <returns>True when a new kept line was added.</returns>
        public bool RecordKept(string stackKey, string itemId, string itemName, ReportReason reason, string detail, int keptUnits = 0)
        {
            if (_report == null || !ReportReasons.IsReportedKeep(reason))
            {
                return false;
            }
            if (_lines.ContainsKey(LineKey(ReportAction.Kept, stackKey)))
            {
                return false;
            }

            GetOrAddLine(ReportAction.Kept, stackKey, itemId, itemName, reason, detail).KeptUnits = keptUnits;
            return true;
        }

        /// <summary>True when the stack has a sold or kept line whose nearby prices were not read yet.</summary>
        public bool NeedsNearbyPrices(string stackKey)
        {
            return NeedsNearby(ReportAction.Sold, stackKey) || NeedsNearby(ReportAction.Kept, stackKey);
        }

        /// <summary>Attaches the best offers (highest price, then shortest distance) to the stack's sold and kept lines.</summary>
        public void SetNearbyPrices(string stackKey, IEnumerable<NearbyPrice> offers)
        {
            if (_report == null)
            {
                return;
            }

            NearbyPrice[] best = (offers ?? Enumerable.Empty<NearbyPrice>())
                .Where(o => o.Price > 0)
                .OrderByDescending(o => o.Price)
                .ThenBy(o => o.Distance)
                .Take(MaxNearbyPrices)
                .ToArray();

            ReportLine line;
            if (_lines.TryGetValue(LineKey(ReportAction.Sold, stackKey), out line))
            {
                line.NearbyBest = best;
            }
            if (_lines.TryGetValue(LineKey(ReportAction.Kept, stackKey), out line))
            {
                line.NearbyBest = best;
            }
        }

        /// <summary>Closes the report with the figures after the run; null when nothing was begun.</summary>
        public TradeRunReport Close(int goldAfter, float weightAfter, float capacity, float speedAfter, bool aborted)
        {
            TradeRunReport report = _report;
            if (report == null)
            {
                return null;
            }

            report.GoldAfter = goldAfter;
            report.WeightAfter = weightAfter;
            report.Capacity = capacity;
            report.SpeedAfter = speedAfter;
            report.Aborted = aborted;

            _report = null;
            _lines.Clear();
            _purchasePrices.Clear();
            return report;
        }

        private bool NeedsNearby(ReportAction action, string stackKey)
        {
            ReportLine line;
            return _report != null && _lines.TryGetValue(LineKey(action, stackKey), out line) && line.NearbyBest.Count == 0;
        }

        private ReportLine GetOrAddLine(ReportAction action, string stackKey, string itemId, string itemName,
            ReportReason reason, string detail)
        {
            // Bought units get one line per reason: one run can buy the same grain or fish for the grain reserve,
            // as a stopgap and as the food top-up, and the report must not book all of them under the first reason.
            string key = action == ReportAction.Bought
                ? LineKey(action, stackKey) + "|" + reason
                : LineKey(action, stackKey);
            ReportLine line;
            if (!_lines.TryGetValue(key, out line))
            {
                // Other lines: the first unit's reason names the line; later units of the same stack rarely differ.
                line = new ReportLine
                {
                    ItemId = itemId ?? string.Empty,
                    ItemName = itemName ?? string.Empty,
                    Action = action,
                    Reason = reason,
                    ReasonDetail = detail
                };
                _lines.Add(key, line);
                _report.Lines.Add(line);
            }
            return line;
        }

        private static string LineKey(ReportAction action, string stackKey)
        {
            return ((int)action).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + (stackKey ?? string.Empty);
        }
    }
}
