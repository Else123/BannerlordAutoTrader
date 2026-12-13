using System;

namespace AutoTrader.Trading
{
    /// <summary>
    /// The one buffer behind every damped budget (SPEC-BUDGET-DAMPING). A target the trader
    /// buys up to and another it sells down to would otherwise meet at the same number, so a
    /// small change in the party swaps goods back and forth and pays the merchant's spread each
    /// time. The band is derived from the run's snapshot; nothing is stored.
    /// </summary>
    public static class TradeBuffer
    {
        /// <summary>ceil(baseCount * percent / 100); 0 for non-positive inputs.</summary>
        public static int Band(int baseCount, int percent)
        {
            if (baseCount <= 0 || percent <= 0)
            {
                return 0;
            }
            return (int)Math.Ceiling(baseCount * (double)percent / 100.0);
        }
    }
}
