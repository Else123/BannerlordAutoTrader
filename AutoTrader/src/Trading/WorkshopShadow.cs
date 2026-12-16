using System;
using System.Collections.Generic;
using AutoTrader.Diagnostics;

namespace AutoTrader.Trading
{
    /// <summary>
    /// Slice 1 of the workshop output share (T-0629, docs/SPEC-WORKSHOPS.md): per owned workshop and campaign day it
    /// asks the planner what AT would do and writes the proof log. SHADOW MODE: it only reads the game and never changes
    /// a workshop setting or moves an item. Any failure switches the feature off for the session; it never throws.
    /// </summary>
    public sealed class WorkshopShadow
    {
        private readonly ILogicConnector _connector;
        private bool _off;
        private int _lastEvalDay = WorkshopState.None;

        public WorkshopShadow(ILogicConnector connector)
        {
            _connector = connector;
            Ledger = new WorkshopLedger();
        }

        public WorkshopLedger Ledger { get; set; }

        /// <summary>
        /// The daily evaluation of every owned workshop. <paramref name="floorKnown"/> is false before the first AT run of the
        /// session: the band is then taken as Comfortable and the line says "band unknown".
        /// </summary>
        public void EvaluateDay(long gold, int cashFloor, bool floorKnown)
        {
            if (_off || !AutoTraderConfig.ManageWorkshopsValue)
            {
                return;
            }
            try
            {
                string probe = _connector.ProbeWorkshops();
                if (probe != null)
                {
                    SwitchOff("probe failed: " + probe, null);
                    return;
                }

                int today = _connector.GetCampaignDay();
                if (today == _lastEvalDay)
                {
                    return;
                }

                IReadOnlyList<WorkshopSnapshot> workshops = _connector.ReadWorkshops();
                CashBand band = floorKnown ? CashFloor.BandOf(gold, cashFloor) : CashBand.Comfortable;
                int evaluated = 0;
                int wouldChange = 0;
                int foreign = 0;
                double profit = 0.0;
                foreach (WorkshopSnapshot w in workshops)
                {
                    var input = new WorkshopPlanInput
                    {
                        Outputs = w.Outputs,
                        Capital = w.Capital,
                        DailyInputCost = w.DailyInputCost,
                        InputsFromWarehouse = w.InputsFromWarehouse,
                        VisitGapDays = Ledger.VisitGapDays(w.SettlementId),
                        FreeWarehouseWeight = w.FreeWarehouseWeight,
                        ForeignFaction = w.Foreign,
                        CurrentShare = w.CurrentShare,
                        Band = band,
                        DaysSinceVisit = Ledger.DaysSinceVisit(w.SettlementId, today),
                        Today = today,
                        State = Ledger.GetWorkshop(w.SettlementId, w.Tag)
                    };
                    WorkshopPlan plan = WorkshopPlanner.Plan(input);
                    Ledger.SetWorkshop(w.SettlementId, w.Tag, plan.NewState);

                    evaluated++;
                    wouldChange += plan.WouldChange ? 1 : 0;
                    foreign += w.Foreign ? 1 : 0;
                    profit += plan.ExpectedProfitPerDayVsSellNow;
                    AutoTraderHelpers.ProofLine(ProofLines.Workshop(w.TypeName, w.TownName, Pct(input.CurrentShare), Pct(plan.TargetShare),
                        Pct(plan.HeldShare), plan.Advantage, plan.Abar, plan.ExpectedProfitPerDayVsSellNow, plan.Reason.ToString(),
                        plan.ReasonText, !floorKnown));
                }

                _lastEvalDay = today;
                if (evaluated > 0)
                {
                    AutoTraderHelpers.ProofLine(ProofLines.WorkshopsDay(today, evaluated, wouldChange, profit, foreign));
                }
            }
            catch (Exception e)
            {
                SwitchOff("daily evaluation", e);
            }
        }

        /// <summary>Books AT's own trade run in the current town in the ledger (no workshop is evaluated).</summary>
        public void RecordVisit()
        {
            if (_off || !AutoTraderConfig.ManageWorkshopsValue)
            {
                return;
            }
            try
            {
                string town = _connector.GetCurrentTownId();
                if (town != null)
                {
                    Ledger.RecordVisit(town, _connector.GetCampaignDay());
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
            if (e != null)
            {
                AutoTraderHelpers.LogError("WorkshopShadow " + where, e);
            }
            else
            {
                AutoTraderHelpers.LogErrorText("WorkshopShadow " + where);
            }
            AutoTraderHelpers.Proof("workshop", "management off for this session (" + where + ")");
        }

        private static int Pct(double share)
        {
            return (int)Math.Round(share * 100.0);
        }
    }
}
