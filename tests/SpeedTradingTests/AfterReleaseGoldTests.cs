using AutoTraderSpeed.Scenarios;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// The in-game check early.b.gold-at-2c (EarlyGameScenario) reads the mod log through AfterReleaseGold. The rule it
    /// checks is SPEC-CASH-FLOOR rule 1 (the release stops at 2C) and V-neu1 (after a release every buy other than reserve
    /// food may spend only the gold above 2C). Positive cases are the logs of real rig runs; the negative cases must fail.
    /// </summary>
    public class AfterReleaseGoldTests
    {
        // Rig 20261216-164153-b455, variant B: the release just reaches 2C (664), then only the grain reserve buy.
        private const string ReserveOnlyLog =
            "[sell] Pottery x2 @250 reason=SoldToCoverWages (gold 166->666)\n" +
            "[floor] release stop gold=666 C=332 sold=2\n" +
            "[buy] Grain x2 @15 reason=GrainReserve (gold 666->636)\n";

        // Rig 20261216-170631-a3e0, variant B: after the release the grain reserve, then resale buys within the gold above 2C (660).
        // The first line (a resale buy before the release) is added to show that buys before the release stop do not count.
        private const string ResaleWithinBudgetLog =
            "[buy] Tools x6 @40 reason=ResaleProfit (gold 900->660)\n" +
            "[sell] Pottery x2 @329 reason=SoldToCoverWages (gold 165->822)\n" +
            "[floor] release stop gold=822 C=330 sold=2\n" +
            "[buy] Grain x2 @14 reason=GrainReserve (gold 822->794)\n" +
            "[buy] Grain x1 @14 reason=ResaleProfit (gold 794->780)\n" +
            "[buy] Beer x1 @118 reason=ResaleProfit (gold 780->662)\n";

        [Fact]
        public void ReserveFoodMayEndTheRunBelow2C()
        {
            AfterReleaseGold r = AfterReleaseGold.Read(ReserveOnlyLog, 332);
            Assert.Equal(666, r.StopGold);
            Assert.Equal(30, r.ReserveFood);
            Assert.Equal(0, r.OtherBuys);
            Assert.True(r.Holds(332, 636));
        }

        [Fact]
        public void ResaleBuysAbove2CAfterTheReleaseHold()
        {
            AfterReleaseGold r = AfterReleaseGold.Read(ResaleWithinBudgetLog, 330);
            Assert.Equal(822, r.StopGold);
            Assert.Equal(28, r.ReserveFood);
            Assert.Equal(2, r.OtherBuys);
            Assert.Empty(r.BelowTwoC);
            Assert.True(r.Holds(330, 662));
        }

        [Fact]
        public void ResaleBuyBelow2CAfterTheReleaseFails()
        {
            // The negative case: the beer buy leaves 650, below 2C (660), which V-neu1 forbids.
            string log = ResaleWithinBudgetLog.Replace("(gold 780->662)", "(gold 780->650)");
            AfterReleaseGold r = AfterReleaseGold.Read(log, 330);
            Assert.Single(r.BelowTwoC);
            Assert.False(r.Holds(330, 650));
        }

        [Fact]
        public void ReleaseStoppingBelow2CFails()
        {
            AfterReleaseGold r = AfterReleaseGold.Read("[floor] release stop gold=600 C=332 sold=2\n", 332);
            Assert.False(r.Holds(332, 600));
        }

        [Fact]
        public void NoReleaseStopLineFails()
        {
            AfterReleaseGold r = AfterReleaseGold.Read("[buy] Grain x2 @15 reason=GrainReserve (gold 700->670)\n", 332);
            Assert.Equal(-1, r.StopGold);
            Assert.False(r.Holds(332, 700));
        }

        [Fact]
        public void GoldMissingWithoutABuyLineFails()
        {
            // Gold after the run below 2C with no logged reserve food to explain it.
            AfterReleaseGold r = AfterReleaseGold.Read("[floor] release stop gold=700 C=332 sold=2\n", 332);
            Assert.False(r.Holds(332, 600));
        }
    }
}
