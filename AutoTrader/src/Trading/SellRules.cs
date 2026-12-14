using AutoTrader.Report;

namespace AutoTrader.Trading
{
    /// <summary>
    /// The two decisions of the sell path that sit between the gates and the market: is the
    /// loss-floor veto asked at all, and does the price trigger of the pricing modes release the
    /// sale. Engine-free so the wiring in AutoTraderLogic.CanSell can be unit tested.
    /// </summary>
    public static class SellRules
    {
        /// <summary>Default of the profit-taking setting: 25 % over the purchase price.</summary>
        public const int DefaultProfitTakingPercent = 125;

        /// <summary>
        /// True when <see cref="LossFloor"/> is asked about a sale the gates did not forbid: the
        /// option is on and the stack has a purchase record, and either the price logic decides
        /// (<c>CheckPrice</c>) or the gates released gear by the tier rule. Budgeted animal sales
        /// and other releases (food above the stack limit, cattle junk) serve speed and
        /// anti-hoarding, not profit, and are never vetoed.
        /// </summary>
        public static bool LossVetoApplies(SellVerdict verdict, SellBudget budget, bool isArmor, bool isWeapon,
            bool hasPurchaseRecord, bool optionOn)
        {
            if (!optionOn || !hasPurchaseRecord)
            {
                return false;
            }

            if (verdict == SellVerdict.CheckPrice)
            {
                return true;
            }

            return verdict == SellVerdict.Sell && budget == SellBudget.None && (isArmor || isWeapon);
        }

        /// <summary>
        /// The price trigger. Rumours mode (<paramref name="simpleAi"/>): sell at
        /// <paramref name="profitTakingPercent"/> % of the purchase price (when one is known) or at
        /// more than 1.2 times the market average.
        /// Thresholds mode: price over average at least <paramref name="sellThresholdPercent"/> %;
        /// the profit-taking percentage is ignored there.
        /// </summary>
        public static bool PriceAllowsSale(bool simpleAi, int price, float averagePrice, int averagePurchase,
            int sellThresholdPercent, int profitTakingPercent = DefaultProfitTakingPercent)
        {
            ReportReason ignored;
            return PriceAllowsSale(simpleAi, price, averagePrice, averagePurchase, sellThresholdPercent,
                profitTakingPercent, out ignored);
        }

        /// <summary>
        /// As above, with the trigger that released the sale as a report code: the profit-taking rule
        /// (<see cref="ReportReason.ProfitTargetReached"/>) or the market comparison
        /// (<see cref="ReportReason.BetterPriceHere"/>); None when the price does not allow the sale.
        /// </summary>
        public static bool PriceAllowsSale(bool simpleAi, int price, float averagePrice, int averagePurchase,
            int sellThresholdPercent, int profitTakingPercent, out ReportReason reason)
        {
            reason = ReportReason.None;
            float priceFactor = (float)price / averagePrice;
            if (simpleAi)
            {
                // Integer comparison: a float percentage such as 1.07f is not exact and would miss a price
                // that hits the threshold exactly.
                bool profitTaking = averagePurchase > 0 && (long)price * 100 >= (long)averagePurchase * profitTakingPercent;
                if (profitTaking)
                {
                    reason = ReportReason.ProfitTargetReached;
                    return true;
                }
                if (priceFactor > 1.2f)
                {
                    reason = ReportReason.BetterPriceHere;
                    return true;
                }
                return false;
            }

            if (priceFactor >= (float)sellThresholdPercent / 100.0f)
            {
                reason = ReportReason.BetterPriceHere;
                return true;
            }
            return false;
        }
    }
}
