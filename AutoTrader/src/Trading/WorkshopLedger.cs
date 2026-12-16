using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AutoTrader.Trading
{
    /// <summary>What the workshop planner remembers about one workshop between runs (T-0629).</summary>
    public struct WorkshopState
    {
        /// <summary>"No day recorded" for the two day fields, and "no share recorded" for <see cref="ShadowRhoPct"/>.</summary>
        public const int None = -1;

        /// <summary>The smoothed advantage Abar in thousandths (-50 is -5 %).</summary>
        public int AbarPermille;

        /// <summary>The campaign day of the last evaluation, or <see cref="None"/>.</summary>
        public int LastEvalDay;

        /// <summary>The output share (0..100) AT would hold in shadow mode, or <see cref="None"/> before the first evaluation.</summary>
        public int ShadowRhoPct;

        /// <summary>The campaign day of the last (shadow) change of the share, or <see cref="None"/>.</summary>
        public int LastChangeDay;

        /// <summary>The StringId of the workshop type the state belongs to, or null (a type change makes the state void).</summary>
        public string TypeId;

        /// <summary>The state of a workshop AT has never evaluated.</summary>
        public static WorkshopState Fresh
        {
            get
            {
                return new WorkshopState { AbarPermille = 0, LastEvalDay = None, ShadowRhoPct = None, LastChangeDay = None };
            }
        }
    }

    /// <summary>What the ledger remembers about AT's visits to one town.</summary>
    public struct TownVisit
    {
        /// <summary>The campaign day of AT's last visit.</summary>
        public int LastVisitDay;

        /// <summary>V_T x 10: the smoothed number of days between visits, in tenths.</summary>
        public int GapTenths;

        public double GapDays
        {
            get { return GapTenths / 10.0; }
        }
    }

    /// <summary>
    /// The workshop ledger (T-0629): per workshop the planner state, per town the visit rhythm. It is saved as one plain
    /// string (ints and strings only, so removing the mod does not break a save), like the trade report history:
    /// every value is a token "length:text", the first token is the header <see cref="Header"/>.
    /// A null or empty string is a new ledger; an unknown header or damaged data gives an empty ledger and a
    /// <see cref="DroppedReason"/> the caller logs once. Never throws on bad data.
    /// </summary>
    public sealed class WorkshopLedger
    {
        public const string Header = "ATW1";   // per workshop: key, type id, Abar, last evaluation day, held share, last change day

        /// <summary>V_T before AT has seen two visits to a town.</summary>
        public const double DefaultVisitGapDays = 7.0;
        public const double MinVisitGapDays = 3.0;
        public const double MaxVisitGapDays = 30.0;

        /// <summary>Weight of the newest gap in the V_T average.</summary>
        public const double VisitGapAlpha = 0.3;

        private const int MaxCount = 100000;
        private const int MinGapTenths = 30;
        private const int MaxGapTenths = 300;

        private readonly Dictionary<string, WorkshopState> _workshops = new Dictionary<string, WorkshopState>(StringComparer.Ordinal);
        private readonly Dictionary<string, TownVisit> _towns = new Dictionary<string, TownVisit>(StringComparer.Ordinal);

        /// <summary>Set by <see cref="Parse"/> when stored data had to be dropped; null otherwise. Log it once.</summary>
        public string DroppedReason { get; private set; }

        public int WorkshopCount { get { return _workshops.Count; } }

        public int TownCount { get { return _towns.Count; } }

        /// <summary>The key of a workshop: <c>settlementStringId/workshopTag</c>.</summary>
        public static string WorkshopKey(string settlementStringId, string workshopTag)
        {
            return (settlementStringId ?? string.Empty) + "/" + (workshopTag ?? string.Empty);
        }

        /// <summary>The stored state of a workshop, or <see cref="WorkshopState.Fresh"/> when AT has none.</summary>
        public WorkshopState GetWorkshop(string settlementStringId, string workshopTag)
        {
            WorkshopState state;
            return _workshops.TryGetValue(WorkshopKey(settlementStringId, workshopTag), out state) ? state : WorkshopState.Fresh;
        }

        /// <summary>
        /// Like <see cref="GetWorkshop(string, string)"/>, but a stored state of another workshop type (the workshop at this
        /// town and tag changed hands or type) counts as none: <see cref="WorkshopState.Fresh"/>.
        /// </summary>
        public WorkshopState GetWorkshop(string settlementStringId, string workshopTag, string typeId)
        {
            WorkshopState state = GetWorkshop(settlementStringId, workshopTag);
            return string.Equals(state.TypeId, typeId, StringComparison.Ordinal) ? state : WorkshopState.Fresh;
        }

        public void SetWorkshop(string settlementStringId, string workshopTag, WorkshopState state)
        {
            _workshops[WorkshopKey(settlementStringId, workshopTag)] = state;
        }

        /// <summary>Drops a workshop (sold, lost or its type changed); false when there was none.</summary>
        public bool RemoveWorkshop(string settlementStringId, string workshopTag)
        {
            return _workshops.Remove(WorkshopKey(settlementStringId, workshopTag));
        }

        /// <summary>Drops every workshop whose key is not in <paramref name="ownedKeys"/> (<see cref="WorkshopKey"/>); returns how many.</summary>
        public int RemoveWorkshopsExcept(ISet<string> ownedKeys)
        {
            var gone = new List<string>();
            foreach (string key in _workshops.Keys)
            {
                if (ownedKeys == null || !ownedKeys.Contains(key))
                {
                    gone.Add(key);
                }
            }
            foreach (string key in gone)
            {
                _workshops.Remove(key);
            }
            return gone.Count;
        }

        /// <summary>V_T of a town in days: the stored average, or <see cref="DefaultVisitGapDays"/> without one.</summary>
        public double VisitGapDays(string settlementStringId)
        {
            TownVisit visit;
            return _towns.TryGetValue(settlementStringId ?? string.Empty, out visit) ? visit.GapDays : DefaultVisitGapDays;
        }

        /// <summary>Days since AT's last visit to the town at <paramref name="today"/>, or -1 when AT has not been there.</summary>
        public int DaysSinceVisit(string settlementStringId, int today)
        {
            TownVisit visit;
            if (!_towns.TryGetValue(settlementStringId ?? string.Empty, out visit))
            {
                return -1;
            }
            return Math.Max(0, today - visit.LastVisitDay);
        }

        /// <summary>
        /// Books a visit on campaign day <paramref name="day"/>. The first visit only records the day (V_T stays at the
        /// default). Later visits move V_T by <c>alpha x gap + (1 - alpha) x V_T</c>, clamped to 3..30 days.
        /// A second visit on the same day (or an earlier day) changes nothing.
        /// </summary>
        public void RecordVisit(string settlementStringId, int day)
        {
            string key = settlementStringId ?? string.Empty;
            TownVisit visit;
            if (!_towns.TryGetValue(key, out visit))
            {
                _towns[key] = new TownVisit { LastVisitDay = day, GapTenths = (int)Math.Round(DefaultVisitGapDays * 10.0) };
                return;
            }

            int gap = day - visit.LastVisitDay;
            if (gap <= 0)
            {
                return;
            }
            double gapDays = VisitGapAlpha * gap + (1.0 - VisitGapAlpha) * visit.GapDays;
            gapDays = Math.Min(MaxVisitGapDays, Math.Max(MinVisitGapDays, gapDays));
            _towns[key] = new TownVisit { LastVisitDay = day, GapTenths = (int)Math.Round(gapDays * 10.0) };
        }

        public string Serialize()
        {
            var sb = new StringBuilder();
            Put(sb, Header);

            var workshopKeys = new List<string>(_workshops.Keys);
            workshopKeys.Sort(StringComparer.Ordinal);
            Put(sb, workshopKeys.Count);
            foreach (string key in workshopKeys)
            {
                WorkshopState s = _workshops[key];
                Put(sb, key);
                Put(sb, s.TypeId);
                Put(sb, s.AbarPermille);
                Put(sb, s.LastEvalDay);
                Put(sb, s.ShadowRhoPct);
                Put(sb, s.LastChangeDay);
            }

            var townKeys = new List<string>(_towns.Keys);
            townKeys.Sort(StringComparer.Ordinal);
            Put(sb, townKeys.Count);
            foreach (string key in townKeys)
            {
                TownVisit t = _towns[key];
                Put(sb, key);
                Put(sb, t.LastVisitDay);
                Put(sb, t.GapTenths);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Reads a ledger written by <see cref="Serialize"/>. Null or empty data is a new ledger. An unknown header
        /// or damaged data gives an empty ledger with <see cref="DroppedReason"/> set. Never throws.
        /// </summary>
        public static WorkshopLedger Parse(string data)
        {
            if (string.IsNullOrEmpty(data))
            {
                return new WorkshopLedger();
            }

            try
            {
                var ledger = new WorkshopLedger();
                var reader = new Reader(data);
                if (reader.Next() != Header)
                {
                    return Dropped("unknown header");
                }

                int workshops = reader.NextCount();
                for (int i = 0; i < workshops; i++)
                {
                    string key = reader.Next();
                    string typeId = reader.Next();
                    var s = new WorkshopState
                    {
                        TypeId = typeId.Length > 0 ? typeId : null,
                        AbarPermille = reader.NextInt(),
                        LastEvalDay = reader.NextInt(),
                        ShadowRhoPct = reader.NextInt(),
                        LastChangeDay = reader.NextInt()
                    };
                    if (s.ShadowRhoPct < WorkshopState.None || s.ShadowRhoPct > 100)
                    {
                        throw new FormatException("Share out of range");
                    }
                    ledger._workshops.Add(key, s);
                }

                int towns = reader.NextCount();
                for (int i = 0; i < towns; i++)
                {
                    string key = reader.Next();
                    var t = new TownVisit { LastVisitDay = reader.NextInt(), GapTenths = reader.NextInt() };
                    if (t.GapTenths < MinGapTenths || t.GapTenths > MaxGapTenths)
                    {
                        throw new FormatException("Visit gap out of range");
                    }
                    ledger._towns.Add(key, t);
                }

                return reader.AtEnd ? ledger : Dropped("data after the last entry");
            }
            catch (FormatException e)
            {
                return Dropped(e.Message);
            }
            catch (OverflowException e)
            {
                return Dropped(e.Message);
            }
            catch (ArgumentException e)
            {
                return Dropped(e.Message);
            }
        }

        private static WorkshopLedger Dropped(string why)
        {
            return new WorkshopLedger { DroppedReason = "Workshop ledger: stored data could not be read and is dropped (" + why + ")" };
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
        }
    }
}
