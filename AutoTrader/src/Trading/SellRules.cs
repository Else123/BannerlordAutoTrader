namespace AutoTrader.Trading
{
    /// <summary>
    /// The two decisions of the sell path that sit between the gates and the market: is the
    /// loss-floor veto asked at all, and does the price trigger of the pricing modes release the
    /// sale. Engine-free so the wiring in AutoTraderLogic.CanSell can be unit tested.
    /// </summary>
    public static class SellRules
    {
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
        /// The price trigger. Rumours mode (<paramref name="simpleAi"/>): sell at 25 % over the
        /// purchase price (when one is known) or at more than 1.2 times the market average.
        /// Thresholds mode: price over average at least <paramref name="sellThresholdPercent"/> %.
        /// </summary>
        public static bool PriceAllowsSale(bool simpleAi, int price, float averagePrice, int averagePurchase,
            int sellThresholdPercent)
        {
            float priceFactor = (float)price / averagePrice;
            if (simpleAi)
            {
                bool profitTaking = averagePurchase > 0 && price >= averagePurchase * 1.25f;
                return profitTaking || priceFactor > 1.2f;
            }

            return priceFactor >= (float)sellThresholdPercent / 100.0f;
        }
    }
}
