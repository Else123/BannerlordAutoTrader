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

        /// <summary>The workshop type's StringId: a workshop of another type at the same town and tag is a new workshop.</summary>
        public string TypeId;

        /// <summary>The workshop type's display name, for the proof log.</summary>
        public string TypeName;

        public string TownName;

        public double Capital;

        /// <summary>The engine's InitialCapital of this workshop.</summary>
        public double InitialCapital;

        /// <summary>The engine's daily expense of a workshop.</summary>
        public double DailyExpense;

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

        /// <summary>Towns whose price could not be read for this workshop's N_c (the most over its outputs); 0 = complete.</summary>
        public int SkippedTowns;

        /// <summary>The workshop could not be read: only its key is set. It stays in the ledger but is not evaluated.</summary>
        public bool ReadFailed;
    }

    /// <summary>What <see cref="WorkshopShadow"/> needs from the game: plain values only (the connector implements it).</summary>
    public interface IWorkshopSource
    {
        /// <summary>The MCM switch "Manage my workshops".</summary>
        bool WorkshopsEnabled { get; }

        /// <summary>
        /// Guarded probe, once per session: the warehouse behaviour exists and its getters work on the first owned workshop.
        /// Null when it passes (also when no workshop is owned yet, then it is tried again later); else the failure text.
        /// </summary>
        string ProbeWorkshops();

        /// <summary>The campaign day.</summary>
        int GetCampaignDay();

        /// <summary>StringId of the town the main party trades in; null in a caravan trade or outside a town.</summary>
        string GetCurrentTownId();

        /// <summary>
        /// Plain values of every owned workshop. Throws on engine failures of the whole read; a single unreadable town price
        /// or workshop is skipped (<see cref="WorkshopSnapshot.SkippedTowns"/>, <see cref="WorkshopSnapshot.ReadFailed"/>).
        /// </summary>
        IReadOnlyList<WorkshopSnapshot> ReadWorkshops();

        /// <summary>Forgets what was cached from the campaign (a new campaign or a loaded save starts).</summary>
        void ResetWorkshopSession();
    }

    /// <summary>Where <see cref="WorkshopShadow"/> writes its proof lines and errors.</summary>
    public interface IWorkshopLog
    {
        void ProofLine(string line);

        void Proof(string tag, string text);

        void Error(string where, Exception e);

        void ErrorText(string text);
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
