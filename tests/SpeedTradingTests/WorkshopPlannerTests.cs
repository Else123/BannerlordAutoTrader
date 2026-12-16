using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The workshop output share rules of T-0629 (sections 3.1, 3.3 and 5), shadow mode.</summary>
    public class WorkshopPlannerTests
    {
        // One output of q=10 per day at K=90. N is set per test; with h = 0.10 the break-even is N = 100.
        private const double Q = 10.0;
        private const double K = 90.0;

        private static WorkshopPlanInput Input(double net, double credit = K, double units = Q)
        {
            return new WorkshopPlanInput
            {
                Outputs = new[] { new WorkshopOutput(units, credit, net, 1.0) },
                Capital = 20000,
                DailyInputCost = 0,
                InitialCapital = WorkshopPlanner.DefaultInitialCapital,
                DailyExpense = WorkshopPlanner.DefaultDailyExpense,
                InputsFromWarehouse = false,
                VisitGapDays = 7,
                FreeWarehouseWeight = 6000,
                ForeignFaction = false,
                CurrentShare = 0.0,
                Band = CashBand.Comfortable,
                DaysSinceVisit = 1,
                Today = 10,
                State = WorkshopState.Fresh
            };
        }

        /// <summary>The net price elsewhere that gives the advantage <paramref name="a"/> against credit K at h = 0.10.</summary>
        private static double NetFor(double a, double credit = K)
        {
            return (1.0 + a) * credit / 0.9;
        }

        private static WorkshopState State(int abarPermille, int lastEval, int shadowPct, int lastChange)
        {
            return new WorkshopState { AbarPermille = abarPermille, LastEvalDay = lastEval, ShadowRhoPct = shadowPct, LastChangeDay = lastChange };
        }

        // --- break-even and the band ---------------------------------------

        [Fact]
        public void BreakEven_AdvantageIsZeroAndNothingIsStocked()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(Input(100.0));

            Assert.Equal(0.0, plan.Advantage, 9);
            Assert.Equal(0.0, plan.TargetShare);
            Assert.Equal(WorkshopReason.KeepInBand, plan.Reason);
            Assert.False(plan.WouldChange);
        }

        [Fact]
        public void EntersAtPlusFivePercent()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(Input(NetFor(0.05)));

            Assert.Equal(0.05, plan.Abar, 9);
            Assert.Equal(1.0, plan.TargetShare);
            Assert.Equal(WorkshopReason.StockingPays, plan.Reason);
            Assert.True(plan.WouldChange);
        }

        [Fact]
        public void StaysOutJustBelowPlusFivePercent()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(Input(NetFor(0.04)));

            Assert.Equal(0.0, plan.TargetShare);
            Assert.Equal(WorkshopReason.KeepInBand, plan.Reason);
        }

        [Fact]
        public void LeavesAtMinusFivePercent()
        {
            WorkshopPlanInput input = Input(NetFor(-0.05));
            input.CurrentShare = 1.0;
            input.State = State(-50, 9, 100, 0);

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.0, plan.TargetShare);
            Assert.Equal(WorkshopReason.SellingPays, plan.Reason);
            Assert.True(plan.WouldChange);
        }

        [Fact]
        public void KeepsStockingBetweenTheBandEdges()
        {
            WorkshopPlanInput input = Input(NetFor(-0.04));
            input.CurrentShare = 1.0;
            input.State = State(-40, 9, 100, 0);

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(1.0, plan.TargetShare);
            Assert.Equal(WorkshopReason.KeepInBand, plan.Reason);
            Assert.False(plan.WouldChange);
        }

        [Fact]
        public void KeepsSellingBetweenTheBandEdges()
        {
            WorkshopPlanInput input = Input(NetFor(0.04));
            input.State = State(40, 9, 0, 0);

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.0, plan.TargetShare);
            Assert.False(plan.WouldChange);
        }

        // --- the worked example of 3.1 -------------------------------------

        // K = 50 (base 47), X is 150 away: transport factor 0.925, h = 0.10. Entering needs
        // 1.05 x 50 / (0.925 x 0.9) = 63.06 at X, a base price roughly 40 % above the town's 47.
        // The proposal rounds this to "63"; with whole-gold prices 63 falls just short (+4.9 %), 64 enters.
        [Theory]
        [InlineData(61, false)]
        [InlineData(63, false)]
        [InlineData(64, true)]
        public void WorkedExample_EntersOnlyAtAbout40PercentPriceGap(int partySellPriceAtX, bool enters)
        {
            double net = partySellPriceAtX * 0.925;

            WorkshopPlan plan = WorkshopPlanner.Plan(Input(net, credit: 50.0));

            Assert.Equal(enters ? 1.0 : 0.0, plan.TargetShare);
        }

        [Fact]
        public void WorkedExample_PriceOf63IsJustUnderTheEntryThreshold()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(Input(63 * 0.925, credit: 50.0));

            Assert.InRange(plan.Advantage, 0.048, 0.0499);
        }

        [Fact]
        public void ForeignFaction_RaisesTheHaircutByTenPercent()
        {
            WorkshopPlanInput own = Input(NetFor(0.06));
            WorkshopPlanInput foreign = own;
            foreign.ForeignFaction = true;

            Assert.Equal(1.0, WorkshopPlanner.Plan(own).TargetShare);
            WorkshopPlan plan = WorkshopPlanner.Plan(foreign);
            Assert.Equal(0.0, plan.TargetShare);
            Assert.True(plan.Advantage < 0.0);
        }

        [Fact]
        public void CappedCredit_LetsAGoodNearTheCapEnterThatWouldNotUncapped()
        {
            // The town's real ask is 1300; the credit is capped at 1000. Elsewhere the net price is 1200.
            WorkshopPlan capped = WorkshopPlanner.Plan(Input(1200.0, credit: 1000.0));
            WorkshopPlan uncapped = WorkshopPlanner.Plan(Input(1200.0, credit: 1300.0));

            Assert.Equal(1.0, capped.TargetShare);
            Assert.Equal(0.0, uncapped.TargetShare);
        }

        // --- smoothing ------------------------------------------------------

        [Fact]
        public void FirstEvaluation_SetsAbarToToday()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(Input(NetFor(0.08)));

            Assert.Equal(0.08, plan.Abar, 9);
            Assert.Equal(80, plan.NewState.AbarPermille);
            Assert.Equal(10, plan.NewState.LastEvalDay);
        }

        [Fact]
        public void LaterDay_MovesAbarByAlpha()
        {
            WorkshopPlanInput input = Input(NetFor(0.10));
            input.State = State(0, 9, 0, WorkshopState.None);

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.03, plan.Abar, 9);
        }

        [Fact]
        public void SameDaySecondEvaluation_DoesNotMoveAbar()
        {
            WorkshopPlanInput first = Input(NetFor(0.20));
            first.State = State(10, 9, 0, WorkshopState.None);
            WorkshopPlan afterFirst = WorkshopPlanner.Plan(first);

            WorkshopPlanInput second = Input(NetFor(1.00));
            second.State = afterFirst.NewState;
            WorkshopPlan afterSecond = WorkshopPlanner.Plan(second);

            Assert.Equal(afterFirst.NewState.AbarPermille, afterSecond.NewState.AbarPermille);
            Assert.Equal(0.067, afterSecond.Abar, 9);
        }

        [Fact]
        public void SwingAroundTheBand_NeverFlipsWhileStocking()
        {
            double[] swing = { 0.08, -0.02, 0.08, -0.02, 0.08, -0.02, 0.08, -0.02, 0.08, -0.02 };
            WorkshopState state = WorkshopState.Fresh;
            for (int i = 0; i < swing.Length; i++)
            {
                WorkshopPlanInput input = Input(NetFor(swing[i]));
                input.Today = 1 + i;
                input.CurrentShare = i == 0 ? 0.0 : 1.0;
                input.State = state;
                WorkshopPlan plan = WorkshopPlanner.Plan(input);

                Assert.Equal(1.0, plan.TargetShare);
                state = plan.NewState;
            }
        }

        [Fact]
        public void SwingAroundTheBand_NeverFlipsWhileSelling()
        {
            double[] swing = { -0.02, 0.08, -0.02, 0.08, -0.02, 0.08, -0.02, 0.08, -0.02, 0.08 };
            WorkshopState state = WorkshopState.Fresh;
            for (int i = 0; i < swing.Length; i++)
            {
                WorkshopPlanInput input = Input(NetFor(swing[i]));
                input.Today = 1 + i;
                input.State = state;
                WorkshopPlan plan = WorkshopPlanner.Plan(input);

                Assert.Equal(0.0, plan.TargetShare);
                Assert.Equal(0, plan.NewState.ShadowRhoPct);
                state = plan.NewState;
            }
        }

        // --- hold -----------------------------------------------------------

        // Stocking since day 0; the advantage has turned very negative.
        private static WorkshopPlanInput LeavingOnDay(int day)
        {
            WorkshopPlanInput input = Input(0.0);
            input.Today = day;
            input.CurrentShare = 1.0;
            input.State = State(-200, day - 1, 100, 0);
            return input;
        }

        [Fact]
        public void Hold_BlocksTheChangeOnDay3()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(LeavingOnDay(3));

            Assert.False(plan.HoldAllows);
            Assert.False(plan.WouldChange);
            Assert.Equal(WorkshopReason.HoldActive, plan.Reason);
            Assert.Equal(0.0, plan.TargetShare);
            Assert.Equal(1.0, plan.HeldShare);
            Assert.Equal(100, plan.NewState.ShadowRhoPct);
            Assert.Equal(0, plan.NewState.LastChangeDay);
        }

        [Fact]
        public void Hold_AllowsTheChangeOnDay7AndRestartsTheHold()
        {
            WorkshopPlan plan = WorkshopPlanner.Plan(LeavingOnDay(7));

            Assert.True(plan.HoldAllows);
            Assert.True(plan.WouldChange);
            Assert.Equal(0.0, plan.HeldShare);
            Assert.Equal(7, plan.NewState.LastChangeDay);
        }

        [Fact]
        public void Short_ForcesZeroOnDay1DespiteTheHold()
        {
            WorkshopPlanInput input = Input(NetFor(0.50));
            input.Today = 1;
            input.CurrentShare = 1.0;
            input.Band = CashBand.Short;
            input.State = State(500, 0, 100, 0);

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.0, plan.TargetShare);
            Assert.True(plan.Forced);
            Assert.True(plan.HoldAllows);
            Assert.True(plan.WouldChange);
            Assert.Equal(WorkshopReason.CashShort, plan.Reason);
            Assert.Equal(0, plan.NewState.ShadowRhoPct);
            Assert.Equal(1, plan.NewState.LastChangeDay);
        }

        // --- stocking level -------------------------------------------------

        [Theory]
        [InlineData(42.0, 0.5)]    // fit 0.60
        [InlineData(51.0, 0.5)]    // fit 0.73
        [InlineData(52.5, 0.75)]   // fit 0.75 exactly
        [InlineData(10.0, 0.0)]    // fit 0.14
        [InlineData(70.0, 1.0)]    // fit 1.00
        [InlineData(500.0, 1.0)]   // more than enough room
        public void WarehouseFit_IsRoundedDownToAQuarter(double freeWeight, double expected)
        {
            // Needs 7 days x 10 units x weight 1 = 70.
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.FreeWarehouseWeight = freeWeight;

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(expected, plan.TargetShare);
            if (expected < 1.0)
            {
                Assert.Equal(WorkshopReason.WarehouseRoom, plan.Reason);
            }
        }

        [Fact]
        public void CapitalGuard_LimitsTheShareWhileInputsComeFromTheMarket()
        {
            // Needs 10000 + 7 x (50 + 100) = 11050; the workshop has 8000. R = 900: 1 - 150/900 = 0.83 -> 0.75.
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.Capital = 8000;
            input.DailyInputCost = 50;

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.75, plan.TargetShare);
            Assert.Equal(WorkshopReason.CapitalGuard, plan.Reason);
        }

        [Fact]
        public void CapitalGuard_DoesNotApplyWhileInputsComeFromTheWarehouse()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.Capital = 8000;
            input.DailyInputCost = 50;
            input.InputsFromWarehouse = true;

            Assert.Equal(1.0, WorkshopPlanner.Plan(input).TargetShare);
        }

        [Fact]
        public void CapitalGuard_AllowsFullShareWithEnoughCapital()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.Capital = 11050;
            input.DailyInputCost = 50;

            Assert.Equal(1.0, WorkshopPlanner.Plan(input).TargetShare);
        }

        [Fact]
        public void CapitalGuard_LowersAHeldShareAtOnceDespiteTheHold()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.Capital = 8000;
            input.DailyInputCost = 50;
            input.CurrentShare = 1.0;
            input.State = State(200, 9, 100, 9);

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.True(plan.Forced);
            Assert.Equal(0.75, plan.HeldShare);
            Assert.Equal(WorkshopReason.CapitalGuard, plan.Reason);
        }

        [Fact]
        public void CapitalGuard_CanGoToZeroWhenExpensesExceedTheCredit()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.Capital = 5000;
            input.DailyInputCost = 900;

            Assert.Equal(0.0, WorkshopPlanner.Plan(input).TargetShare);
        }

        [Fact]
        public void Stale_ForcesZeroAfterMoreThanTwoVisitGaps()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.CurrentShare = 0.5;
            input.State = State(200, 9, 50, 0);
            input.DaysSinceVisit = 15;      // more than 2 x 7

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.0, plan.TargetShare);
            Assert.True(plan.Forced);
            Assert.Equal(WorkshopReason.Stale, plan.Reason);
        }

        [Fact]
        public void Stale_DoesNotApplyAtExactlyTwoVisitGaps()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.DaysSinceVisit = 14;
            Assert.Equal(1.0, WorkshopPlanner.Plan(input).TargetShare);
        }

        [Fact]
        public void NeverVisitedTown_CountsAsStale_ForcedZeroWithItsOwnReason()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            input.CurrentShare = 0.5;
            input.State = State(200, 9, 50, 9);     // changed yesterday: the hold would postpone an unforced change
            input.DaysSinceVisit = -1;

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.0, plan.TargetShare);
            Assert.True(plan.Forced);
            Assert.True(plan.HeldChanged);
            Assert.Equal(WorkshopReason.NeverVisited, plan.Reason);
            Assert.Equal("never visited", plan.ReasonText);
        }

        [Fact]
        public void CapitalGuard_UsesTheEnginesInitialCapitalAndExpense()
        {
            // Capital 20000 passes at the defaults (10000 + 7 x 100); with an engine initial capital of 19900 it does not.
            WorkshopPlanInput input = Input(NetFor(0.20));
            Assert.Equal(1.0, WorkshopPlanner.Plan(input).TargetShare);

            input.InitialCapital = 19900.0;
            WorkshopPlan guarded = WorkshopPlanner.Plan(input);
            Assert.True(guarded.TargetShare < 1.0);
            Assert.Equal(WorkshopReason.CapitalGuard, guarded.Reason);

            input.InitialCapital = WorkshopPlanner.DefaultInitialCapital;
            input.DailyExpense = 2000.0;        // 10000 + 7 x 2000 = 24000 > 20000
            Assert.Equal(WorkshopReason.CapitalGuard, WorkshopPlanner.Plan(input).Reason);
        }

        [Fact]
        public void HeldChanged_IsTrueOnlyWhenTheHeldShareMoves()
        {
            WorkshopPlanInput input = Input(NetFor(0.20));
            Assert.True(WorkshopPlanner.Plan(input).HeldChanged);           // fresh, 0% held -> 100%

            input.State = State(200, 9, 100, 5);
            input.CurrentShare = 0.0;
            WorkshopPlan holding = WorkshopPlanner.Plan(input);
            Assert.True(holding.WouldChange);                               // differs from vanilla ...
            Assert.False(holding.HeldChanged);                              // ... but nothing new in the shadow
        }

        [Fact]
        public void Recovering_NeverRaisesTheShare()
        {
            WorkshopPlanInput fromZero = Input(NetFor(0.20));
            fromZero.Band = CashBand.Recovering;
            WorkshopPlan stays = WorkshopPlanner.Plan(fromZero);
            Assert.Equal(0.0, stays.TargetShare);
            Assert.Equal(WorkshopReason.CashRecovering, stays.Reason);

            WorkshopPlanInput fromHalf = Input(NetFor(0.20));
            fromHalf.Band = CashBand.Recovering;
            fromHalf.CurrentShare = 0.5;
            fromHalf.State = State(200, 9, 50, 0);
            Assert.Equal(0.5, WorkshopPlanner.Plan(fromHalf).TargetShare);
        }

        [Fact]
        public void Recovering_StillLowersTheShareWhenTheAdvantageTurns()
        {
            WorkshopPlanInput input = Input(0.0);
            input.Band = CashBand.Recovering;
            input.CurrentShare = 0.5;
            input.State = State(-200, 9, 50, 0);

            Assert.Equal(0.0, WorkshopPlanner.Plan(input).TargetShare);
        }

        // --- output of the plan --------------------------------------------

        [Fact]
        public void ExpectedProfit_IsTheStockingGainAtTheTargetShare()
        {
            // N = 120: 0.9 x 120 - 90 = 18 per unit, 10 units per day.
            Assert.Equal(180.0, WorkshopPlanner.Plan(Input(120.0)).ExpectedProfitPerDayVsSellNow, 6);

            WorkshopPlanInput half = Input(120.0);
            half.FreeWarehouseWeight = 35;     // fit 0.5
            Assert.Equal(90.0, WorkshopPlanner.Plan(half).ExpectedProfitPerDayVsSellNow, 6);
        }

        [Fact]
        public void ExpectedProfit_IsZeroAtShareZero()
        {
            Assert.Equal(0.0, WorkshopPlanner.Plan(Input(50.0)).ExpectedProfitPerDayVsSellNow);
        }

        [Fact]
        public void NoTradeGoodOutput_KeepsTheCurrentShare()
        {
            WorkshopPlanInput input = Input(120.0, credit: 0.0);
            input.CurrentShare = 0.5;

            WorkshopPlan plan = WorkshopPlanner.Plan(input);

            Assert.Equal(0.5, plan.TargetShare);
            Assert.False(plan.WouldChange);
            Assert.Equal(WorkshopReason.NoTradeGoodOutput, plan.Reason);
            Assert.Equal("no trade-good output", plan.ReasonText);
            Assert.Equal(WorkshopState.Fresh, plan.NewState);
        }

        [Fact]
        public void NoOutputs_KeepsTheCurrentShare()
        {
            WorkshopPlanInput input = Input(0.0);
            input.Outputs = new WorkshopOutput[0];
            input.CurrentShare = 0.25;

            Assert.Equal(0.25, WorkshopPlanner.Plan(input).TargetShare);
        }

        [Fact]
        public void Advantage_IsWeightedOverAllOutputs()
        {
            WorkshopPlanInput input = Input(0.0);
            input.Outputs = new[]
            {
                new WorkshopOutput(10, 90, 120, 1),   // +18 x 10 = +180
                new WorkshopOutput(10, 110, 0, 1)     // -110 x 10 = -1100 (nowhere better)
            };

            // (180 - 1100) / (900 + 1100)
            Assert.Equal(-0.46, WorkshopPlanner.Plan(input).Advantage, 9);
        }

        [Fact]
        public void EveryReason_HasAText()
        {
            foreach (WorkshopReason reason in System.Enum.GetValues(typeof(WorkshopReason)))
            {
                Assert.False(string.IsNullOrEmpty(WorkshopPlanner.Describe(reason)));
                Assert.NotEqual(reason.ToString(), WorkshopPlanner.Describe(reason));
            }
        }
    }
}
