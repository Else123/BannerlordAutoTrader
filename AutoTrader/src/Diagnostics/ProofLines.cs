using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AutoTrader.Report;

namespace AutoTrader.Diagnostics
{
    /// <summary>
    /// Formats the lines of the proof log (docs/SPEC-GRAIN-RESERVE.md, "Proof log"): compact, one per decision,
    /// "[tag] text". Engine-free, so the formats are unit-tested. English only; numbers are plain invariant integers.
    /// </summary>
    public static class ProofLines
    {
        /// <summary>The longest text of an error line; longer messages are cut.</summary>
        public const int MaxErrorText = 300;

        /// <summary>The longest line of the settings dump; longer dumps continue on a new "[settings]" line.</summary>
        public const int MaxSettingsLine = 220;

        /// <summary>How many held stacks one [held] line names before "and N more".</summary>
        public const int HeldCap = 10;

        public static string Tagged(string tag, string text)
        {
            return "[" + tag + "] " + text;
        }

        /// <summary>"[buy] Grain x15 @6 reason=GrainReserve (gold 1000->910)"; the price is the average of the units.</summary>
        /// <summary>An optional trailing <paramref name="detail"/> (livestock: herd, margin) follows the gold figures.</summary>
        public static string Transaction(bool buying, string item, int quantity, long totalGold, ReportReason reason,
            long goldBefore, long goldAfter, string detail = null)
        {
            return Tagged(buying ? "buy" : "sell", item + " x" + quantity + " @" + AveragePrice(totalGold, quantity)
                + " reason=" + reason + " (gold " + goldBefore + "->" + goldAfter + ")"
                + (string.IsNullOrEmpty(detail) ? "" : " " + detail));
        }

        public static long AveragePrice(long totalGold, int quantity)
        {
            return quantity <= 0 ? 0 : (long)Math.Round(totalGold / (double)quantity, MidpointRounding.AwayFromZero);
        }

        // int.MaxValue stands for "the party eats nothing".
        public static string Days(int days)
        {
            return days == int.MaxValue ? "-" : days.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"[session] AutoTrader 1.5.7+abc1234 game=v1.5.7.125802 Proof log=on Debug logging=off" (the MCM names of the two switches).</summary>
        public static string Session(string modVersion, string gameVersion, bool proofLog, bool debugLogging)
        {
            return Tagged("session", "AutoTrader " + modVersion + " game=" + gameVersion
                + " Proof log=" + (proofLog ? "on" : "off") + " Debug logging=" + (debugLogging ? "on" : "off"));
        }

        /// <summary>"[run] start town=Epicrotea gold=4200 band=Comfortable C=900 grain=6/5d food=9d"</summary>
        public static string RunStart(string town, long gold, string band, int cashFloor, int grainDays, int grainTarget, int foodDays)
        {
            return Tagged("run", "start town=" + town + " gold=" + gold + " band=" + band + " C=" + cashFloor
                + " grain=" + Days(grainDays) + "/" + Days(grainTarget) + "d food=" + Days(foodDays) + "d");
        }

        /// <summary>
        /// "[run] end sold=12 bought=30 net=+180 gold 4200->4380 grain=6/5d food=9d", " aborted" appended for a failed run.
        /// The food figures are the state after the run (the start line has the state before).
        /// </summary>
        public static string RunEnd(int unitsSold, int unitsBought, long net, long goldBefore, long goldAfter, int grainDays, int grainReserve,
            int foodDays, bool aborted)
        {
            return Tagged("run", "end sold=" + unitsSold + " bought=" + unitsBought + " net=" + (net >= 0 ? "+" : "") + net
                + " gold " + goldBefore + "->" + goldAfter + " grain=" + Days(grainDays) + "/" + Days(grainReserve) + "d food=" + Days(foodDays) + "d"
                + (aborted ? " aborted" : ""));
        }

        /// <summary>
        /// "[held] Silk x4 why=BetterMarketNearby; Wine x2 why=BelowPurchasePrice; and 3 more" from the kept lines of a report
        /// (other lines are ignored); null when nothing was kept.
        /// </summary>
        public static string Held(IEnumerable<ReportLine> lines)
        {
            var parts = new List<string>();
            int total = 0;
            foreach (ReportLine line in lines)
            {
                if (line.Action != ReportAction.Kept)
                {
                    continue;
                }
                total++;
                if (parts.Count < HeldCap)
                {
                    parts.Add(line.ItemName + " x" + line.KeptUnits + " why=" + line.Reason);
                }
            }
            if (total == 0)
            {
                return null;
            }
            string text = string.Join("; ", parts.ToArray());
            if (total > parts.Count)
            {
                text += "; and " + (total - parts.Count) + " more";
            }
            return Tagged("held", text);
        }

        /// <summary>"[day] gold=4380 band=Comfortable C=900 food=9d runs=2 net=+180 forcedSales=0 stopgaps=0" (state at the day's end, totals of its runs)</summary>
        public static string Day(long gold, string band, int cashFloor, int foodDays,
            int runs, long net, int forcedSales, int stopgaps)
        {
            return Tagged("day", "gold=" + gold + " band=" + band + " C=" + cashFloor
                + " food=" + Days(foodDays) + "d runs=" + runs + " net=" + (net >= 0 ? "+" : "") + net
                + " forcedSales=" + forcedSales + " stopgaps=" + stopgaps);
        }

        /// <summary>
        /// "[workshop] Brewery (Sargot): share 0% -> target 50% (held 50%), A +8.2%, Abar +6.0%, stock vs sell now +12/day, reason StockingPays: stocking pays after transport and risk, shadow"
        /// (T-0629 slice 1, docs/SPEC-WORKSHOPS.md): one line per owned workshop and campaign day. "shadow" = AT changed nothing.
        /// <paramref name="partialTowns"/> above 0 adds ", N partial" (N towns whose price could not be read were left out of the
        /// best price elsewhere), <paramref name="bandUnknown"/> adds ", band unknown" (no AT run yet, the band is taken as
        /// Comfortable); both stand before ", shadow", in this order: "..., reason R: text, 2 partial, band unknown, shadow".
        /// </summary>
        public static string Workshop(string type, string town, int currentPct, int targetPct, int heldPct, double advantage, double abar,
            double profitPerDay, string reason, string reasonText, bool bandUnknown, int partialTowns)
        {
            return Tagged("workshop", type + " (" + town + "): share " + currentPct + "% -> target " + targetPct + "% (held " + heldPct + "%), A "
                + SignedPercent(advantage) + ", Abar " + SignedPercent(abar) + ", stock vs sell now " + SignedWhole(profitPerDay)
                + "/day, reason " + reason + ": " + reasonText + (partialTowns > 0 ? ", " + partialTowns + " partial" : "")
                + (bandUnknown ? ", band unknown" : "") + ", shadow");
        }

        /// <summary>
        /// "[workshops] day 412: 3 evaluated, 1 differ from vanilla, 1 new shadow changes, stock vs sell now +12/day, 0 foreign": once per
        /// daily tick with at least one evaluated workshop. "differ from vanilla" = the target share differs from the vanilla share now
        /// and the hold allows it; "new shadow changes" = the share AT holds in shadow mode changed today.
        /// </summary>
        public static string WorkshopsDay(int day, int evaluated, int differFromVanilla, int newShadowChanges, double profitPerDay, int foreign)
        {
            return Tagged("workshops", "day " + day + ": " + evaluated + " evaluated, " + differFromVanilla + " differ from vanilla, "
                + newShadowChanges + " new shadow changes, stock vs sell now " + SignedWhole(profitPerDay) + "/day, " + foreign + " foreign");
        }

        /// <summary>A fraction as a signed percent with one decimal: 0.082 gives "+8.2%".</summary>
        public static string SignedPercent(double fraction)
        {
            double pct = Math.Round(fraction * 100.0, 1, MidpointRounding.AwayFromZero);
            return (pct >= 0 ? "+" : "-") + Math.Abs(pct).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>A number rounded to a whole value with an explicit sign: 11.6 gives "+12", -0.2 gives "+0".</summary>
        public static string SignedWhole(double value)
        {
            long n = (long)Math.Round(value, MidpointRounding.AwayFromZero);
            return (n >= 0 ? "+" : "-") + Math.Abs(n).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"[error] AutoTraderLogic.ReportFoodRun: InvalidOperationException: message" - one line, cut after 300 characters.</summary>
        public static string Error(string where, string exceptionType, string message)
        {
            string text = Flatten(message);
            if (text.Length > MaxErrorText)
            {
                text = text.Substring(0, MaxErrorText) + "...";
            }
            return Tagged("error", where + ": " + exceptionType + ": " + text);
        }

        /// <summary>Line breaks and runs of blanks become single spaces.</summary>
        public static string Flatten(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            var sb = new StringBuilder(text.Length);
            bool lastBlank = false;
            foreach (char c in text)
            {
                bool blank = char.IsWhiteSpace(c);
                if (blank)
                {
                    if (!lastBlank)
                    {
                        sb.Append(' ');
                    }
                }
                else
                {
                    sb.Append(c);
                }
                lastBlank = blank;
            }
            return sb.ToString().Trim();
        }

        /// <summary>Replaces the OS user name in a text by "&lt;user&gt;" (case-insensitive); names under 3 characters are left alone.</summary>
        public static string Scrub(string text, string userName)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(userName) || userName.Length < 3)
            {
                return text;
            }
            var sb = new StringBuilder();
            int pos = 0;
            while (true)
            {
                int hit = text.IndexOf(userName, pos, StringComparison.OrdinalIgnoreCase);
                if (hit < 0)
                {
                    sb.Append(text, pos, text.Length - pos);
                    return sb.ToString();
                }
                sb.Append(text, pos, hit - pos).Append("<user>");
                pos = hit + userName.Length;
            }
        }

        /// <summary>
        /// The settings dump: "[settings] name=value name=value ...", split into several lines of at most
        /// <see cref="MaxSettingsLine"/> characters (a setting is never split).
        /// </summary>
        public static IList<string> Settings(IEnumerable<KeyValuePair<string, string>> values)
        {
            var lines = new List<string>();
            var current = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in values)
            {
                string entry = pair.Key + "=" + pair.Value;
                if (current.Length > 0 && current.Length + 1 + entry.Length > MaxSettingsLine)
                {
                    lines.Add(Tagged("settings", current.ToString()));
                    current.Clear();
                }
                if (current.Length > 0)
                {
                    current.Append(' ');
                }
                current.Append(entry);
            }
            if (current.Length > 0)
            {
                lines.Add(Tagged("settings", current.ToString()));
            }
            return lines;
        }

        /// <summary>Settings value as text: booleans lower case, everything else invariant.</summary>
        public static string ValueText(object value)
        {
            if (value == null)
            {
                return "null";
            }
            if (value is bool)
            {
                return (bool)value ? "true" : "false";
            }
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Merges consecutive units of the same item, direction and reason into one proof line, so a 40-unit buy is one
    /// line. A different unit (or <see cref="Flush"/>) closes the open group.
    /// </summary>
    public sealed class ProofTradeGrouper
    {
        private readonly Action<string> _write;
        private bool _open;
        private bool _buying;
        private string _item;
        private ReportReason _reason;
        private int _quantity;
        private long _total;
        private long _goldBefore;
        private long _goldAfter;
        private string _detail;

        public ProofTradeGrouper(Action<string> write)
        {
            _write = write;
        }

        public void Add(bool buying, string item, int price, ReportReason reason, long goldBefore, long goldAfter,
            string detail = null)
        {
            if (_open && (_buying != buying || _item != item || _reason != reason))
            {
                Flush();
            }
            if (!_open)
            {
                _open = true;
                _buying = buying;
                _item = item;
                _reason = reason;
                _quantity = 0;
                _total = 0;
                _goldBefore = goldBefore;
            }
            _quantity++;
            _total += price;
            _goldAfter = goldAfter;
            _detail = detail;
        }

        public void Flush()
        {
            if (!_open)
            {
                return;
            }
            _open = false;
            _write(ProofLines.Transaction(_buying, _item, _quantity, _total, _reason, _goldBefore, _goldAfter, _detail));
        }
    }

    /// <summary>Decides when the log file has grown too big: the caller rotates it, then calls <see cref="Reset"/>.</summary>
    public sealed class LogSizeCap
    {
        private readonly long _maxBytes;
        private long _bytes;

        public LogSizeCap(long maxBytes)
        {
            _maxBytes = maxBytes;
        }

        public long Bytes { get { return _bytes; } }

        /// <summary>Counts a written line (plus its line break); true when the file is over the cap now.</summary>
        public bool Add(string line)
        {
            _bytes += (line == null ? 0 : line.Length) + 2;
            return _bytes > _maxBytes;
        }

        public void Reset(long bytesOfNewFile)
        {
            _bytes = bytesOfNewFile;
        }
    }
}
