using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// T-0663: the grain reserve restock must not be blocked by the "use at most N % of the capacity" budget (MaxTotalCapacity,
    /// default 90). Figures are from the rig long run 20261216-155950-8474 (grain weight 10, KeepGrainDays 5).
    /// </summary>
    public class GrainReserveCapacityTests
    {
        private const float GrainWeight = 10f;

        // Myzea: 27 men eat 1.35/day, 5 grain = 3 days, the reserve needs ceil(5 x 1.35) = 7 units, so 2 are missing.
        // Weight 570 of 630 is over the 90 % budget (567), so the budget room is -3 and the old rule bought nothing.
        [Fact]
        public void GrainReserve_Myzea_FitsTheTwoMissingUnits_OverTheNinetyPercentBudget()
        {
            int missing = FoodReserve.ReserveUnits(5, 1.35) - 5;
            Assert.Equal(2, missing);

            float room = BuyGate.AvailableCapacity(630f, 570f, 90, ReportReason.GrainReserve);

            Assert.True(BuyGate.FitsCargo(missing * GrainWeight, room),
                "grain reserve: " + missing + " units x " + GrainWeight + " do not fit, room " + room);
        }

        // Amprela: 26 men eat 1.3/day, 7 units are needed, the run ended with 6 (4 of 5 days) at weight 780 of 870.
        [Fact]
        public void GrainReserve_Amprela_FitsTheLastUnit()
        {
            float room = BuyGate.AvailableCapacity(870f, 780f, 90, ReportReason.GrainReserve);

            Assert.True(BuyGate.FitsCargo(GrainWeight, room), "last grain unit does not fit, room " + room);
        }

        // The exact budgets of the two rig cases: resale keeps 90 %, the reserve gets the full capacity.
        [Theory]
        [InlineData(630f, 570f, -3f, 60f)]   // Myzea
        [InlineData(870f, 780f, 3f, 90f)]    // Amprela
        public void RigCases_ResaleRoomAndReserveRoom(float capacity, float weight, float resaleRoom, float reserveRoom)
        {
            Assert.Equal(resaleRoom, BuyGate.AvailableCapacity(capacity, weight, 90, ReportReason.ResaleProfit), 2);
            Assert.Equal(reserveRoom, BuyGate.AvailableCapacity(capacity, weight, 90, ReportReason.GrainReserve), 2);
            Assert.Equal(resaleRoom, BuyGate.AvailableCapacity(capacity, weight, 90, ReportReason.FoodStopgap), 2);
            Assert.Equal(resaleRoom, BuyGate.AvailableCapacity(capacity, weight, 90, ReportReason.FoodReserveRestock), 2);
        }

        [Fact]
        public void ResaleGoods_StillKeepTheNinetyPercentBudget()
        {
            float room = BuyGate.AvailableCapacity(630f, 570f, 90, ReportReason.ResaleProfit);

            Assert.Equal(-3f, room, 2);
            Assert.False(BuyGate.FitsCargo(GrainWeight, room));
        }

        [Fact]
        public void GrainReserve_NeverGoesBeyondTheFullCapacity()
        {
            Assert.False(BuyGate.FitsCargo(GrainWeight, BuyGate.AvailableCapacity(630f, 625f, 90, ReportReason.GrainReserve)));
        }

        // Reserve grain in the 90-100 % band (resale room -3) is outside the resale quota: 5 grain held x 10 = 50.
        [Fact]
        public void OverCargoQuota_Myzea_ReserveGrainIsExempt()
        {
            Assert.False(BuyGate.OverCargoQuota(630f, 570f, 90, 5 * GrainWeight));
        }

        [Fact]
        public void OverCargoQuota_RealOverload_CountsWhateverTheReserve()
        {
            Assert.True(BuyGate.OverCargoQuota(630f, 631f, 90, 70f));
        }

        // 90 % of 630 = 567: exactly on the line is not over, one unit above is.
        [Fact]
        public void OverCargoQuota_AtTheNinetyPercentLine()
        {
            Assert.False(BuyGate.OverCargoQuota(630f, 567f, 90, 0f));
            Assert.True(BuyGate.OverCargoQuota(630f, 568f, 90, 0f));
        }

        [Fact]
        public void OverCargoQuota_NegativeReserveWeight_IsTreatedAsZero()
        {
            Assert.Equal(BuyGate.OverCargoQuota(630f, 568f, 90, 0f), BuyGate.OverCargoQuota(630f, 568f, 90, -50f));
            Assert.True(BuyGate.OverCargoQuota(630f, 568f, 90, -50f));
        }

        [Fact]
        public void OverCargoQuota_WithoutReserveExemption_IsOver()
        {
            Assert.True(BuyGate.OverCargoQuota(630f, 600f, 90, 0f));
        }

        [Fact]
        public void OverCargoQuota_ResaleGoodsAloneAboveBudget_IsOverEvenWithReserve()
        {
            // 600 - 20 reserve = 580 of resale goods > 567.
            Assert.True(BuyGate.OverCargoQuota(630f, 600f, 90, 20f));
        }

        [Theory]
        [InlineData(ReportReason.GrainReserve, true)]
        [InlineData(ReportReason.FoodStopgap, false)]   // stopgap food is not reserve grain: keeps the resale budget
        [InlineData(ReportReason.FoodReserveRestock, false)]   // the total-food top-up is above the reserve: keeps the budget
        [InlineData(ReportReason.ResaleProfit, false)]
        public void OnlyTheReserveBuysUseTheFullCapacity(ReportReason reason, bool expected)
        {
            Assert.Equal(expected, BuyGate.UsesFullCapacity(reason));
        }
    }
}
