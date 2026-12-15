
namespace AutoTrader
{
    public static class AutoTraderSpecialRules
    {
        // Capacity
        public static bool CheckBuyMaxCapacityRule(ILogicConnector logicConnector, int baseCapacity, int amount)
        {
            // Checks if we have the item too often
            var rosterWeight = logicConnector.GetItemWeight() * amount;
            AutoTraderHelpers.PrintDebugMessage("- weight in roster: " + rosterWeight.ToString());
            if (rosterWeight >= (float)baseCapacity * ((float)AutoTraderConfig.MaxCapacityValue / 100f))
            {
                return false;
            }
            return true;
        }

        // Cattle
        public static bool CheckBuyCattleCondition(ILogicConnector logicConnector)
        {
            return AutoTraderConfig.BuyLivestockValue && logicConnector.IsLivestock();
        }

        // Hardwood stock, governed by one target (SmeltHardwoodTargetValue) for both supply routes.

        /// <summary>
        /// The hardwood the party should hold: the configured floor, raised in proportion to the
        /// ore and ingots it carries, since those are what burn charcoal.
        /// </summary>
        public static int EffectiveHardwoodTarget(ILogicConnector logicConnector)
        {
            return Smithing.HardwoodTarget.Effective(
                AutoTraderConfig.SmeltHardwoodTargetValue,
                logicConnector.GetRefinableMaterialCount(),
                AutoTraderConfig.HardwoodPerMaterialPercentValue,
                AutoTraderConfig.HardwoodTargetMaxValue);
        }

    }
}
