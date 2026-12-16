using System;
using System.Collections.Generic;
using AutoTrader.Diagnostics;

namespace AutoTrader.Trading
{
    /// <summary>
    /// Slice 1 of the workshop output share (T-0629, docs/SPEC-WORKSHOPS.md): per owned workshop and campaign day it
    /// asks the planner what AT would do and writes the proof log. SHADOW MODE: it only reads the game and never changes
    /// a workshop setting or moves an item. Any failure switches the feature off for the session; it never throws.
    /// Engine-free: the game comes in through <see cref="IWorkshopSource"/>, the log through <see cref="IWorkshopLog"/>.
    /// </summary>
    public sealed class WorkshopShadow
    {
        private readonly IWorkshopSource _source;
        private readonly IWorkshopLog _log;
        private bool _off;
        private int _lastEvalDay = WorkshopState.None;

        public WorkshopShadow(IWorkshopSource source, IWorkshopLog log)
        {
            _source = source;
            _log = log;
            Ledger = new WorkshopLedger();
        }

        public WorkshopLedger Ledger { get; set; }

        /// <summary>A new campaign or a loaded save starts: the day guard and what the source cached are forgotten.</summary>
        public void ResetSession()
        {
            _lastEvalDay = WorkshopState.None;
            try
            {
                _source.ResetWorkshopSession();
            }
            catch (Exception e)
            {
                SwitchOff("session reset", e);
            }
        }

        /// <summary>
        /// The daily evaluation of every owned workshop. <paramref name="floorKnown"/> is false before the first AT run of the
        /// session: the band is then taken as Comfortable and the line says "band unknown". A day before the last evaluated
        /// one (an earlier save was loaded) is evaluated again; only the same day twice is skipped.
        /// </summary>
        public void EvaluateDay(long gold, int cashFloor, bool floorKnown)
        {
            if (_off || !_source.WorkshopsEnabled)
            {
                return;
            }
            try
            {
                string probe = _source.ProbeWorkshops();
                if (probe != null)
                {
                    SwitchOff("probe failed: " + probe, null);
                    return;
                }

                int today = _source.GetCampaignDay();
                if (today == _lastEvalDay)
                {
                    return;
                }

                IReadOnlyList<WorkshopSnapshot> workshops = _source.ReadWorkshops();
                CashBand band = floorKnown ? CashFloor.BandOf(gold, cashFloor) : CashBand.Comfortable;
                int evaluated = 0;
                int differ = 0;
                int newChanges = 0;
                int foreign = 0;
                double profit = 0.0;
                var ownedKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (WorkshopSnapshot w in workshops)
                {
                    ownedKeys.Add(WorkshopLedger.WorkshopKey(w.SettlementId, w.Tag));
                    if (w.ReadFailed)
                    {
                        continue;
                    }

                    var input = new WorkshopPlanInput
                    {
                        Outputs = w.Outputs,
                        Capital = w.Capital,
                        InitialCapital = w.InitialCapital,
                        DailyExpense = w.DailyExpense,
                        DailyInputCost = w.DailyInputCost,
                        InputsFromWarehouse = w.InputsFromWarehouse,
                        VisitGapDays = Ledger.VisitGapDays(w.SettlementId),
                        FreeWarehouseWeight = w.FreeWarehouseWeight,
                        ForeignFaction = w.Foreign,
                        CurrentShare = w.CurrentShare,
                        Band = band,
                        DaysSinceVisit = Ledger.DaysSinceVisit(w.SettlementId, today),
                        Today = today,
                        State = Ledger.GetWorkshop(w.SettlementId, w.Tag, w.TypeId)
                    };
                    WorkshopPlan plan = WorkshopPlanner.Plan(input);
                    WorkshopState stored = plan.NewState;
                    stored.TypeId = w.TypeId;
                    Ledger.SetWorkshop(w.SettlementId, w.Tag, stored);

                    evaluated++;
                    differ += plan.WouldChange ? 1 : 0;
                    newChanges += plan.HeldChanged ? 1 : 0;
                    foreign += w.Foreign ? 1 : 0;
                    profit += plan.ExpectedProfitPerDayVsSellNow;
                    _log.ProofLine(ProofLines.Workshop(w.TypeName, w.TownName, Pct(input.CurrentShare), Pct(plan.TargetShare),
                        Pct(plan.HeldShare), plan.Advantage, plan.Abar, plan.ExpectedProfitPerDayVsSellNow, plan.Reason.ToString(),
                        plan.ReasonText, !floorKnown, w.SkippedTowns));
                }

                // A workshop that was sold, lost or is not in the list any more keeps no state.
                Ledger.RemoveWorkshopsExcept(ownedKeys);

                _lastEvalDay = today;
                if (evaluated > 0)
                {
                    _log.ProofLine(ProofLines.WorkshopsDay(today, evaluated, differ, newChanges, profit, foreign));
                }
            }
            catch (Exception e)
            {
                SwitchOff("daily evaluation", e);
            }
        }

        /// <summary>
        /// Books AT's own trade run in the current town in the ledger (no workshop is evaluated). It only writes the ledger,
        /// so it also runs while the MCM switch is off: the visit rhythm is then right when the switch goes on again.
        /// </summary>
        public void RecordVisit()
        {
            if (_off)
            {
                return;
            }
            try
            {
                string town = _source.GetCurrentTownId();
                if (town != null)
                {
                    Ledger.RecordVisit(town, _source.GetCampaignDay());
                }
            }
            catch (Exception e)
            {
                SwitchOff("visit record", e);
            }
        }

        // One error and one proof line for the whole session; afterwards nothing workshop-related runs.
        private void SwitchOff(string where, Exception e)
        {
            _off = true;
            try
            {
                if (e != null)
                {
                    _log.Error("WorkshopShadow " + where, e);
                }
                else
                {
                    _log.ErrorText("WorkshopShadow " + where);
                }
                _log.Proof("workshop", "management off for this session (" + where + ")");
            }
            catch (Exception)
            {
                // The log failing must not break the caller.
            }
        }

        private static int Pct(double share)
        {
            return (int)Math.Round(share * 100.0);
        }
    }
}
