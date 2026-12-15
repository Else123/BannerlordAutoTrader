using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AutoTrader.Report
{
    /// <summary>The last few trade reports of a save, newest first (D2: five, saved with the game).</summary>
    public sealed class TradeReportHistory
    {
        public const int MaxReports = 5;

        private readonly List<TradeRunReport> _reports = new List<TradeRunReport>();

        /// <summary>Newest first.</summary>
        public IReadOnlyList<TradeRunReport> Reports
        {
            get { return _reports; }
        }

        /// <summary>
        /// Adds a closed report in front and drops the oldest beyond <see cref="MaxReports"/>. A run without
        /// lines is ignored, aborted or not (A2, A7): repeated clicks must not push real runs out, and an aborted
        /// run without lines has nothing to show (its chat message says it failed).
        /// </summary>
        /// <returns>True when the report was added.</returns>
        public bool Add(TradeRunReport report)
        {
            if (report == null || report.Lines.Count == 0)
            {
                return false;
            }
            _reports.Insert(0, report);
            if (_reports.Count > MaxReports)
            {
                _reports.RemoveRange(MaxReports, _reports.Count - MaxReports);
            }
            return true;
        }

        public string Serialize()
        {
            return TradeReportSerializer.Write(_reports);
        }

        /// <summary>Reads a history written by <see cref="Serialize"/>. Null, empty or damaged data gives an empty history; never throws.
        /// Non-empty data that yields nothing is reported to <paramref name="log"/> (a debug line; the data is not kept).</summary>
        public static TradeReportHistory Deserialize(string data, Action<string> log = null)
        {
            var history = new TradeReportHistory();
            List<TradeRunReport> reports = TradeReportSerializer.Read(data, log);
            // Oldest first, so the newest ends up in front.
            for (int i = Math.Min(reports.Count, MaxReports) - 1; i >= 0; i--)
            {
                history.Add(reports[i]);
            }
            return history;
        }
    }

    /// <summary>
    /// Writes reports into one plain string for the savegame (no saveable types, so removing the mod
    /// does not break a save). Every value is a token "length:text", so names may contain any
    /// character. Enums are stored by name, numbers in the invariant culture.
    /// </summary>
    public static class TradeReportSerializer
    {
        public const string Header = "ATR3";

        // The first format, without the cash floor of each report; still read.
        private const string HeaderV1 = "ATR1";

        // The second format, without the grain reserve figures of each report; still read.
        private const string HeaderV2 = "ATR2";

        // Guards against absurd counts in damaged data before anything is allocated.
        private const int MaxCount = 100000;

        public static string Write(IReadOnlyList<TradeRunReport> reports)
        {
            var sb = new StringBuilder();
            Put(sb, Header);
            Put(sb, reports.Count);
            foreach (TradeRunReport r in reports)
            {
                Put(sb, r.Town);
                Put(sb, r.Day);
                Put(sb, r.AtSea ? 1 : 0);
                Put(sb, r.GoldBefore);
                Put(sb, r.GoldAfter);
                Put(sb, r.WeightBefore);
                Put(sb, r.WeightAfter);
                Put(sb, r.Capacity);
                Put(sb, r.SpeedBefore);
                Put(sb, r.SpeedAfter);
                Put(sb, r.Aborted ? 1 : 0);
                Put(sb, r.CashFloor.HasValue ? r.CashFloor.Value.ToString(CultureInfo.InvariantCulture) : string.Empty);
                Put(sb, r.GrainDays.HasValue ? r.GrainDays.Value.ToString(CultureInfo.InvariantCulture) : string.Empty);
                Put(sb, r.GrainTarget.HasValue ? r.GrainTarget.Value.ToString(CultureInfo.InvariantCulture) : string.Empty);
                Put(sb, r.Lines.Count);
                foreach (ReportLine l in r.Lines)
                {
                    Put(sb, l.ItemId);
                    Put(sb, l.ItemName);
                    Put(sb, l.Action.ToString());
                    Put(sb, l.Quantity);
                    Put(sb, l.Total);
                    Put(sb, l.Profit.HasValue ? l.Profit.Value.ToString(CultureInfo.InvariantCulture) : string.Empty);
                    Put(sb, l.Reason.ToString());
                    Put(sb, l.ReasonDetail);
                    Put(sb, l.NearbyBest.Count);
                    foreach (NearbyPrice n in l.NearbyBest)
                    {
                        Put(sb, n.TownName);
                        Put(sb, n.Price);
                        Put(sb, n.Distance);
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>The reports in stored order; an empty list for null, empty, foreign or damaged data.</summary>
        public static List<TradeRunReport> Read(string data, Action<string> log = null)
        {
            if (string.IsNullOrEmpty(data))
            {
                return new List<TradeRunReport>();
            }

            try
            {
                var reader = new Reader(data);
                string header = reader.Next();
                if (header != Header && header != HeaderV1 && header != HeaderV2)
                {
                    Note(log, "unknown header");
                    return new List<TradeRunReport>();
                }

                int count = reader.NextCount();
                var reports = new List<TradeRunReport>();
                for (int i = 0; i < count; i++)
                {
                    var r = new TradeRunReport
                    {
                        Town = reader.Next(),
                        Day = reader.NextInt(),
                        AtSea = reader.NextInt() != 0,
                        GoldBefore = reader.NextInt(),
                        GoldAfter = reader.NextInt(),
                        WeightBefore = reader.NextFloat(),
                        WeightAfter = reader.NextFloat(),
                        Capacity = reader.NextFloat(),
                        SpeedBefore = reader.NextFloat(),
                        SpeedAfter = reader.NextFloat(),
                        Aborted = reader.NextInt() != 0
                    };
                    if (header != HeaderV1)
                    {
                        string floor = reader.Next();
                        r.CashFloor = floor.Length == 0 ? (int?)null : int.Parse(floor, CultureInfo.InvariantCulture);
                    }
                    if (header == Header)
                    {
                        string grainDays = reader.Next();
                        r.GrainDays = grainDays.Length == 0 ? (int?)null : int.Parse(grainDays, CultureInfo.InvariantCulture);
                        string grainTarget = reader.Next();
                        r.GrainTarget = grainTarget.Length == 0 ? (int?)null : int.Parse(grainTarget, CultureInfo.InvariantCulture);
                    }

                    int lineCount = reader.NextCount();
                    for (int j = 0; j < lineCount; j++)
                    {
                        r.Lines.Add(ReadLine(reader));
                    }
                    reports.Add(r);
                }

                if (!reader.AtEnd)
                {
                    Note(log, "data after the last report");
                    return new List<TradeRunReport>();
                }
                return reports;
            }
            catch (FormatException e)
            {
                Note(log, e.Message);
                return new List<TradeRunReport>();
            }
            catch (OverflowException e)
            {
                Note(log, e.Message);
                return new List<TradeRunReport>();
            }
            catch (ArgumentException e)
            {
                Note(log, e.Message);
                return new List<TradeRunReport>();
            }
        }

        private static void Note(Action<string> log, string why)
        {
            if (log != null)
            {
                log("Trade report history: stored data could not be read and is dropped (" + why + ")");
            }
        }

        private static ReportLine ReadLine(Reader reader)
        {
            var line = new ReportLine
            {
                ItemId = reader.Next(),
                ItemName = reader.Next()
            };

            ReportAction action;
            if (!Enum.TryParse(reader.Next(), false, out action) || !Enum.IsDefined(typeof(ReportAction), action))
            {
                throw new FormatException("Unknown report action");
            }
            line.Action = action;
            line.Quantity = reader.NextInt();
            line.Total = reader.NextInt();
            string profit = reader.Next();
            line.Profit = profit.Length == 0 ? (int?)null : int.Parse(profit, NumberStyles.Integer, CultureInfo.InvariantCulture);

            // A reason a later version added (or removed) is not worth losing the whole history over.
            ReportReason reason;
            line.Reason = Enum.TryParse(reader.Next(), false, out reason) && Enum.IsDefined(typeof(ReportReason), reason)
                ? reason
                : ReportReason.None;
            string detail = reader.Next();
            line.ReasonDetail = detail.Length == 0 ? null : detail;

            int nearbyCount = reader.NextCount();
            var nearby = new NearbyPrice[nearbyCount];
            for (int k = 0; k < nearbyCount; k++)
            {
                nearby[k] = new NearbyPrice(reader.Next(), reader.NextInt(), reader.NextFloat());
            }
            line.NearbyBest = nearby;
            return line;
        }

        private static void Put(StringBuilder sb, string value)
        {
            string v = value ?? string.Empty;
            sb.Append(v.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(v);
        }

        private static void Put(StringBuilder sb, int value)
        {
            Put(sb, value.ToString(CultureInfo.InvariantCulture));
        }

        private static void Put(StringBuilder sb, float value)
        {
            Put(sb, value.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>Reads "length:text" tokens; any malformed token throws <see cref="FormatException"/>.</summary>
        private sealed class Reader
        {
            private readonly string _data;
            private int _pos;

            public Reader(string data)
            {
                _data = data;
            }

            public bool AtEnd
            {
                get { return _pos == _data.Length; }
            }

            public string Next()
            {
                int colon = _data.IndexOf(':', _pos);
                if (colon <= _pos || colon - _pos > 9)
                {
                    throw new FormatException("Token length missing");
                }

                int length = 0;
                for (int i = _pos; i < colon; i++)
                {
                    char c = _data[i];
                    if (c < '0' || c > '9')
                    {
                        throw new FormatException("Token length is not a number");
                    }
                    length = length * 10 + (c - '0');
                }

                int start = colon + 1;
                if (length > _data.Length - start)
                {
                    throw new FormatException("Token runs past the end");
                }
                _pos = start + length;
                return _data.Substring(start, length);
            }

            public int NextInt()
            {
                return int.Parse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture);
            }

            public int NextCount()
            {
                int count = NextInt();
                if (count < 0 || count > MaxCount)
                {
                    throw new FormatException("Count out of range");
                }
                return count;
            }

            public float NextFloat()
            {
                return float.Parse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
