using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>Why the planner decided as it did, one code per decision (T-0629).</summary>
    public enum WorkshopReason
    {
        /// <summary>The workshop makes no trade-good output (or the town credits nothing): the share is left alone.</summary>
        NoTradeGoodOutput,

        /// <summary>Stocking beats a town sale after transport and risk.</summary>
        StockingPays,

        /// <summary>A town sale beats stocking after transport and risk.</summary>
        SellingPays,

        /// <summary>The advantage is inside the dead band: the state is kept.</summary>
        KeepInBand,

        /// <summary>The 7-day hold since the last change postpones the change.</summary>
        HoldActive,

        /// <summary>The party's cash is below the floor: stocking is off.</summary>
        CashShort,

        /// <summary>The cash is below twice the floor: the share is not raised.</summary>
        CashRecovering,

        /// <summary>AT has not been in the town for more than twice the visit gap: nobody collects the stock.</summary>
        Stale,

        /// <summary>AT has never been in the town (no visit in the ledger): nobody collects the stock.</summary>
        NeverVisited,

        /// <summary>The workshop's capital would fall too low to carry the market inputs until the next visit.</summary>
        CapitalGuard,

        /// <summary>The warehouse has too little free room until the next visit.</summary>
        WarehouseRoom
    }

    /// <summary>One trade-good output category of a workshop.</summary>
    public readonly struct WorkshopOutput
    {
        /// <summary>q_c: units produced per day.</summary>
        public readonly double UnitsPerDay;

        /// <summary>K_c: what the town credits the workshop per unit, already capped at 1000 by the caller.</summary>
        public readonly double Credit;

        /// <summary>N_c: the best net price elsewhere after transport; 0 when there is none.</summary>
        public readonly double BestNetElsewhere;

        /// <summary>Weight of one unit.</summary>
        public readonly double UnitWeight;

        public WorkshopOutput(double unitsPerDay, double credit, double bestNetElsewhere, double unitWeight)
        {
            UnitsPerDay = unitsPerDay;
            Credit = credit;
            BestNetElsewhere = bestNetElsewhere;
            UnitWeight = unitWeight;
        }
    }

    /// <summary>Everything the planner needs for one workshop, plain values read by the connector.</summary>
    public struct WorkshopPlanInput
    {
        public IReadOnlyList<WorkshopOutput> Outputs;

        /// <summary>The workshop's capital.</summary>
        public double Capital;

        /// <summary>I: the daily market cost of the inputs of paid productions.</summary>
        public double DailyInputCost;

        /// <summary>The workshop's InitialCapital as the engine reports it (<see cref="WorkshopPlanner.DefaultInitialCapital"/> in tests).</summary>
        public double InitialCapital;

        /// <summary>The engine's daily expense of a workshop (<see cref="WorkshopPlanner.DefaultDailyExpense"/> in tests).</summary>
        public double DailyExpense;

        /// <summary>The workshop takes its inputs from the warehouse (then the capital guard does not apply).</summary>
        public bool InputsFromWarehouse;

        /// <summary>V_T: expected days between AT's visits to the town.</summary>
        public double VisitGapDays;

        /// <summary>F_T: free warehouse weight in the town.</summary>
        public double FreeWarehouseWeight;

        /// <summary>The town's map faction is not the player's: the risk haircut rises.</summary>
        public bool ForeignFaction;

        /// <summary>The vanilla output share now, 0..1.</summary>
        public double CurrentShare;

        public CashBand Band;

        /// <summary>Days since AT's last visit to the town; negative when AT has never been there (forced 0, <see cref="WorkshopReason.NeverVisited"/>).</summary>
        public int DaysSinceVisit;

        /// <summary>The campaign day.</summary>
        public int Today;

        public WorkshopState State;
    }

    /// <summary>The planner's decision for one workshop.</summary>
    public struct WorkshopPlan
    {
        /// <summary>A: the advantage of stocking over a town sale today.</summary>
        public double Advantage;

        /// <summary>Abar: the smoothed advantage (thousandths precision).</summary>
        public double Abar;

        /// <summary>The target output share (0, 0.25, 0.5, 0.75, 1) before the hold. With nothing to decide, the current share.</summary>
        public double TargetShare;

        /// <summary>The share the planner holds after this evaluation: the target, or the previous held share when the hold postpones the change.</summary>
        public double HeldShare;

        /// <summary>The target differs from the vanilla share now.</summary>
        public bool DiffersFromCurrent;

        /// <summary>The hold allows moving to the target (always true when the held share already is the target, or the change is forced).</summary>
        public bool HoldAllows;

        /// <summary>Shadow mode: AT would change the vanilla share now (<see cref="DiffersFromCurrent"/> and <see cref="HoldAllows"/>).</summary>
        public bool WouldChange;

        /// <summary>The held (shadow) share changed in this evaluation: it moved to the target, the hold did not postpone it.</summary>
        public bool HeldChanged;

        /// <summary>The change skips the hold: Short cash, stale, or the capital guard lowering the share.</summary>
        public bool Forced;

        public WorkshopReason Reason;

        /// <summary>
        /// Expected profit per day of stocking at <see cref="TargetShare"/> against selling everything to the town now:
        /// <c>sum q_c x share x (N_c x (1 - h) - K_c)</c>. Negative when stocking would cost.
        /// </summary>
        public double ExpectedProfitPerDayVsSellNow;

        /// <summary>The state to store for the workshop.</summary>
        public WorkshopState NewState;

        public string ReasonText
        {
            get { return WorkshopPlanner.Describe(Reason); }
        }
    }

    /// <summary>
    /// The workshop output share (T-0629, sections 3.1, 3.3 and 5 of the proposal): decides how much of a workshop's
    /// trade-good output AT would stock in the town's warehouse instead of selling it to the town. Slice 1 runs it in
    /// shadow mode only. Engine-free; the connector feeds it plain values.
    /// </summary>
    public static class WorkshopPlanner
    {
        /// <summary>h: the risk haircut on the price elsewhere (war loss, idle stock, AT's own sales lowering the price).</summary>
        public const double RiskHaircut = 0.10;

        /// <summary>Added to h when the town belongs to another faction than the player's.</summary>
        public const double ForeignFactionHaircut = 0.10;

        /// <summary>Half width of the dead band around break-even (+-5 %).</summary>
        public const double Band = 0.05;

        /// <summary>Weight of today's advantage in the daily average.</summary>
        public const double Alpha = 0.3;

        /// <summary>Days a share stays after a change before an unforced change is allowed.</summary>
        public const int HoldDays = 7;

        /// <summary>The share moves in steps of a quarter, as in the clan screen.</summary>
        public const double ShareStep = 0.25;

        /// <summary>A default InitialCapital for tests; the connector passes the engine's value.</summary>
        public const double DefaultInitialCapital = 10000.0;

        /// <summary>A default daily expense for tests; the connector passes the engine's value.</summary>
        public const double DefaultDailyExpense = 100.0;

        /// <summary>AT's last visit is stale after this many visit gaps.</summary>
        public const double StaleGaps = 2.0;

        private const int EnterPermille = 50;
        private const int LeavePermille = -50;

        public static WorkshopPlan Plan(WorkshopPlanInput input)
        {
            WorkshopState state = input.State;
            double haircut = RiskHaircut + (input.ForeignFaction ? ForeignFactionHaircut : 0.0);

            double baseline = 0.0;      // sum q K: what the town credits at share 0
            double gain = 0.0;          // sum q (N (1 - h) - K)
            double weightPerDay = 0.0;  // sum q weight
            if (input.Outputs != null)
            {
                foreach (WorkshopOutput o in input.Outputs)
                {
                    baseline += o.UnitsPerDay * o.Credit;
                    gain += o.UnitsPerDay * (o.BestNetElsewhere * (1.0 - haircut) - o.Credit);
                    weightPerDay += o.UnitsPerDay * o.UnitWeight;
                }
            }

            int currentPct = ToPct(input.CurrentShare);
            if (baseline <= 0.0)
            {
                return new WorkshopPlan
                {
                    TargetShare = currentPct / 100.0,
                    HeldShare = currentPct / 100.0,
                    HoldAllows = true,
                    Reason = WorkshopReason.NoTradeGoodOutput,
                    NewState = state
                };
            }

            double advantage = gain / baseline;

            // The average moves at most once per campaign day; the first evaluation takes today's value.
            int abarPermille;
            if (state.LastEvalDay == WorkshopState.None)
            {
                abarPermille = (int)Math.Round(advantage * 1000.0);
            }
            else if (state.LastEvalDay == input.Today)
            {
                abarPermille = state.AbarPermille;
            }
            else
            {
                abarPermille = (int)Math.Round((Alpha * advantage + (1.0 - Alpha) * state.AbarPermille / 1000.0) * 1000.0);
            }

            int heldPct = state.ShadowRhoPct >= 0 ? state.ShadowRhoPct : currentPct;
            double held = heldPct / 100.0;
            bool stocking = abarPermille >= EnterPermille ? true : abarPermille <= LeavePermille ? false : heldPct > 0;

            double visitGap = input.VisitGapDays;
            double expenses = input.DailyInputCost + input.DailyExpense;
            double rhoCap = 1.0;
            if (!input.InputsFromWarehouse && input.Capital < input.InitialCapital + visitGap * expenses)
            {
                rhoCap = Math.Max(0.0, 1.0 - expenses / baseline);
            }
            double need = visitGap * weightPerDay;
            double rhoFit = need > 0.0 ? Math.Max(0.0, input.FreeWarehouseWeight / need) : 1.0;
            double rhoBand = input.Band == CashBand.Comfortable ? 1.0 : input.Band == CashBand.Recovering ? held : 0.0;

            bool neverVisited = input.DaysSinceVisit < 0;
            bool stale = !neverVisited && input.DaysSinceVisit > StaleGaps * visitGap;
            bool forced = false;
            double wanted;
            WorkshopReason reason;
            if (input.Band == CashBand.Short)
            {
                wanted = 0.0;
                forced = true;
                reason = WorkshopReason.CashShort;
            }
            else if (neverVisited || stale)
            {
                wanted = 0.0;
                forced = true;
                reason = neverVisited ? WorkshopReason.NeverVisited : WorkshopReason.Stale;
            }
            else if (!stocking)
            {
                wanted = 0.0;
                reason = abarPermille <= LeavePermille ? WorkshopReason.SellingPays : WorkshopReason.KeepInBand;
            }
            else
            {
                double limit = Math.Min(1.0, Math.Min(rhoCap, Math.Min(rhoFit, rhoBand)));
                wanted = FloorToStep(limit);
                if (limit >= 1.0)
                {
                    reason = abarPermille >= EnterPermille ? WorkshopReason.StockingPays : WorkshopReason.KeepInBand;
                }
                else if (rhoCap <= rhoFit && rhoCap <= rhoBand)
                {
                    reason = WorkshopReason.CapitalGuard;
                    forced = wanted < held;
                }
                else if (rhoFit <= rhoBand)
                {
                    reason = WorkshopReason.WarehouseRoom;
                }
                else
                {
                    reason = WorkshopReason.CashRecovering;
                }
            }

            int wantedPct = ToPct(wanted);
            bool changes = wantedPct != heldPct;
            bool holdAllows = !changes || forced || state.LastChangeDay == WorkshopState.None
                || input.Today - state.LastChangeDay >= HoldDays;
            if (changes && !holdAllows)
            {
                reason = WorkshopReason.HoldActive;
            }

            bool moves = changes && holdAllows;
            int newHeldPct = moves ? wantedPct : heldPct;
            double target = wantedPct / 100.0;
            return new WorkshopPlan
            {
                Advantage = advantage,
                Abar = abarPermille / 1000.0,
                TargetShare = target,
                HeldShare = newHeldPct / 100.0,
                DiffersFromCurrent = wantedPct != currentPct,
                HoldAllows = holdAllows,
                WouldChange = wantedPct != currentPct && holdAllows,
                HeldChanged = moves,
                Forced = forced,
                Reason = reason,
                ExpectedProfitPerDayVsSellNow = target * gain,
                NewState = new WorkshopState
                {
                    AbarPermille = abarPermille,
                    LastEvalDay = input.Today,
                    ShadowRhoPct = newHeldPct,
                    LastChangeDay = moves ? input.Today : state.LastChangeDay
                }
            };
        }

        /// <summary>Rounds down to a multiple of <see cref="ShareStep"/> (a tiny tolerance keeps 0.75 from becoming 0.5).</summary>
        public static double FloorToStep(double share)
        {
            return Math.Floor(share / ShareStep + 1e-9) * ShareStep;
        }

        /// <summary>A short English text for the debug log and the report.</summary>
        public static string Describe(WorkshopReason reason)
        {
            switch (reason)
            {
                case WorkshopReason.NoTradeGoodOutput:
                    return "no trade-good output";
                case WorkshopReason.StockingPays:
                    return "stocking pays after transport and risk";
                case WorkshopReason.SellingPays:
                    return "selling to the town pays more";
                case WorkshopReason.KeepInBand:
                    return "within the dead band, state kept";
                case WorkshopReason.HoldActive:
                    return "change postponed by the 7-day hold";
                case WorkshopReason.CashShort:
                    return "cash below the floor";
                case WorkshopReason.CashRecovering:
                    return "cash below twice the floor, share not raised";
                case WorkshopReason.Stale:
                    return "no visit for too long, nobody collects the stock";
                case WorkshopReason.NeverVisited:
                    return "never visited";
                case WorkshopReason.CapitalGuard:
                    return "workshop capital too low to stock more";
                case WorkshopReason.WarehouseRoom:
                    return "not enough free warehouse room";
                default:
                    return reason.ToString();
            }
        }

        private static int ToPct(double share)
        {
            return (int)Math.Round(Math.Min(1.0, Math.Max(0.0, share)) * 100.0);
        }
    }
}
