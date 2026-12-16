using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>
    /// One owned workshop as plain values (T-0629 slice 1): what the connector reads from the game and the
    /// planner needs. Engine-free.
    /// </summary>
    public sealed class WorkshopSnapshot
    {
        /// <summary>StringId of the workshop's settlement (half of the ledger key).</summary>
        public string SettlementId;

        /// <summary>The workshop tag (other half of the ledger key).</summary>
        public string Tag;

        /// <summary>The workshop type's display name, for the proof log.</summary>
        public string TypeName;

        public string TownName;

        public double Capital;

        /// <summary>The vanilla output share now, 0..1.</summary>
        public double CurrentShare;

        public bool InputsFromWarehouse;

        /// <summary>Free warehouse weight in the town, never below 0.</summary>
        public double FreeWarehouseWeight;

        /// <summary>The town's map faction is not the player clan's.</summary>
        public bool Foreign;

        /// <summary>I: daily market cost of the inputs of the paid productions.</summary>
        public double DailyInputCost;

        public IReadOnlyList<WorkshopOutput> Outputs = new WorkshopOutput[0];
    }

    /// <summary>Small engine-free formulas the connector uses for the workshop prices.</summary>
    public static class WorkshopMath
    {
        /// <summary>
        /// Share of a price that is left after hauling over <paramref name="distance"/> map units at
        /// <paramref name="percentPer100Distance"/> percent per 100 units: <c>max(0, 1 - t/100 x d/100)</c>.
        /// </summary>
        public static double TransportFactor(int percentPer100Distance, double distance)
        {
            return Math.Max(0.0, 1.0 - percentPer100Distance / 100.0 * distance / 100.0);
        }
    }
}
