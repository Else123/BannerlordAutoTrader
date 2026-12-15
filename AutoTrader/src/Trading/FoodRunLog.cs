using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>
    /// What a run did with food (T-0647): units and gold per food item bought and sold, collected for the one
    /// compact log line and for the one chat line about the grain reserve (SPEC-GRAIN-RESERVE.md).
    /// </summary>
    public sealed class FoodRunLog
    {
        private sealed class Tally
        {
            public readonly List<string> Names = new List<string>();
            public readonly List<int> Units = new List<int>();
            public readonly List<long> Gold = new List<long>();

            public void Add(string name, int price)
            {
                int index = Names.IndexOf(name);
                if (index < 0)
                {
                    Names.Add(name);
                    Units.Add(1);
                    Gold.Add(price);
                }
                else
                {
                    Units[index]++;
                    Gold[index] += price;
                }
            }

            /// <summary>"Grain 15@6, Fish 2@11" (units at the average unit price).</summary>
            public string Describe(bool withPrice)
            {
                var parts = new List<string>();
                for (int i = 0; i < Names.Count; i++)
                {
                    parts.Add(withPrice
                        ? Names[i] + " " + Units[i] + "@" + (int)Math.Round(Gold[i] / (double)Units[i], MidpointRounding.AwayFromZero)
                        : Units[i] + " " + Names[i]);
                }
                return string.Join(", ", parts.ToArray());
            }

            public int Total
            {
                get
                {
                    int sum = 0;
                    foreach (int u in Units)
                    {
                        sum += u;
                    }
                    return sum;
                }
            }
        }

        private readonly Tally _bought = new Tally();
        private readonly Tally _sold = new Tally();
        private readonly Tally _stopgap = new Tally();
        private int _grainReserveUnits;

        public int GrainReserveUnits { get { return _grainReserveUnits; } }
        public int StopgapUnits { get { return _stopgap.Total; } }

        /// <summary>Whether the chat line is due: the grain reserve was bought or a stopgap happened.</summary>
        public bool HasChatNews { get { return _grainReserveUnits > 0 || _stopgap.Total > 0; }  }

        public void AddBought(string name, int price, bool isGrainReserve, bool isStopgap)
        {
            _bought.Add(name, price);
            if (isGrainReserve)
            {
                _grainReserveUnits++;
            }
            if (isStopgap)
            {
                _stopgap.Add(name, price);
            }
        }

        public void AddSold(string name, int price)
        {
            _sold.Add(name, price);
        }

        /// <summary>"8 Fish, 2 Cheese": what the stopgap bought, for the chat line.</summary>
        public string DescribeStopgap()
        {
            return _stopgap.Describe(false);
        }

        /// <summary>
        /// The text of the one compact [food] proof line: "bought Grain 15@6, Fish 2@11; sold Beer 4@52; kept Grain 30, Cheese 3;
        /// grain 6/5 days, total 9 days". Empty groups read "none".
        /// </summary>
        public string DescribeRun(IEnumerable<KeyValuePair<string, int>> held, int grainDays, int target, int totalDays)
        {
            var kept = new List<string>();
            foreach (KeyValuePair<string, int> h in held)
            {
                if (h.Value > 0)
                {
                    kept.Add(h.Key + " " + h.Value);
                }
            }
            return "bought " + OrNone(_bought.Describe(true)) + "; sold " + OrNone(_sold.Describe(true))
                + "; kept " + OrNone(string.Join(", ", kept.ToArray()))
                + "; grain " + DaysText(grainDays) + "/" + target + " days, total " + DaysText(totalDays) + " days";
        }

        private static string OrNone(string text)
        {
            return text.Length == 0 ? "none" : text;
        }

        // int.MaxValue stands for "the party eats nothing".
        private static string DaysText(int days)
        {
            return days == int.MaxValue ? "-" : days.ToString();
        }
    }
}
