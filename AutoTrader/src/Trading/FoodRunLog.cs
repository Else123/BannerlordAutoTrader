using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>
    /// What a run bought of food for the grain reserve (T-0647): units per stopgap item and the grain reserve units, collected
    /// for the one chat line about the grain reserve and the [day] stopgap count (SPEC-GRAIN-RESERVE.md). The log itself
    /// needs no food tally: [buy]/[sell] lines carry every unit with its reason.
    /// </summary>
    public sealed class FoodRunLog
    {
        private readonly List<string> _stopgapNames = new List<string>();
        private readonly List<int> _stopgapUnits = new List<int>();
        private int _grainReserveUnits;

        public int GrainReserveUnits { get { return _grainReserveUnits; } }

        public int StopgapUnits
        {
            get
            {
                int sum = 0;
                foreach (int u in _stopgapUnits)
                {
                    sum += u;
                }
                return sum;
            }
        }

        /// <summary>Whether the chat line is due: the grain reserve was bought or a stopgap happened.</summary>
        public bool HasChatNews { get { return _grainReserveUnits > 0 || StopgapUnits > 0; } }

        public void AddBought(string name, bool isGrainReserve, bool isStopgap)
        {
            if (isGrainReserve)
            {
                _grainReserveUnits++;
            }
            if (isStopgap)
            {
                int index = _stopgapNames.IndexOf(name);
                if (index < 0)
                {
                    _stopgapNames.Add(name);
                    _stopgapUnits.Add(1);
                }
                else
                {
                    _stopgapUnits[index]++;
                }
            }
        }

        /// <summary>"8 Fish, 2 Cheese": what the stopgap bought, for the chat line.</summary>
        public string DescribeStopgap()
        {
            var parts = new List<string>();
            for (int i = 0; i < _stopgapNames.Count; i++)
            {
                parts.Add(_stopgapUnits[i] + " " + _stopgapNames[i]);
            }
            return string.Join(", ", parts.ToArray());
        }
    }
}
