using AutoTrader.Diagnostics;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The engine-free helpers of the workshop shadow mode (T-0629 slice 1): proof lines and the transport factor.</summary>
    public class WorkshopShadowFormatTests
    {
        [Fact]
        public void Workshop_LineHasShareTargetHeldAdvantageAndShadowMarker()
        {
            Assert.Equal(
                "[workshop] Brewery (Sargot): share 0% -> target 50% (held 50%), A +8.2%, Abar +6.0%, stock vs sell now +12/day, "
                + "reason StockingPays: stocking pays after transport and risk, shadow",
                ProofLines.Workshop("Brewery", "Sargot", 0, 50, 50, 0.082, 0.06, 11.6, "StockingPays",
                    "stocking pays after transport and risk", false, 0));
        }

        [Fact]
        public void Workshop_PartialTownsComeBeforeBandUnknownAndShadow()
        {
            Assert.Equal(
                "[workshop] Brewery (Sargot): share 0% -> target 50% (held 50%), A +8.2%, Abar +6.0%, stock vs sell now +12/day, "
                + "reason StockingPays: stocking pays after transport and risk, 3 partial, shadow",
                ProofLines.Workshop("Brewery", "Sargot", 0, 50, 50, 0.082, 0.06, 11.6, "StockingPays",
                    "stocking pays after transport and risk", false, 3));
            Assert.EndsWith(", 1 partial, band unknown, shadow",
                ProofLines.Workshop("Brewery", "Sargot", 0, 50, 50, 0.082, 0.06, 11.6, "StockingPays", "t", true, 1));
        }

        [Fact]
        public void Workshop_NegativeValuesKeepTheirSign_AndBandUnknownComesBeforeShadow()
        {
            Assert.Equal(
                "[workshop] Smithy (Varcheg): share 25% -> target 0% (held 25%), A -12.5%, Abar -3.0%, stock vs sell now -7/day, "
                + "reason HoldActive: change postponed by the 7-day hold, band unknown, shadow",
                ProofLines.Workshop("Smithy", "Varcheg", 25, 0, 25, -0.125, -0.03, -7.0, "HoldActive",
                    "change postponed by the 7-day hold", true, 0));
        }

        [Fact]
        public void WorkshopsDay_SummarisesTheDay()
        {
            Assert.Equal("[workshops] day 412: 3 evaluated, 2 differ from vanilla, 1 new shadow changes, stock vs sell now +12/day, 0 foreign",
                ProofLines.WorkshopsDay(412, 3, 2, 1, 12.4, 0));
            Assert.Equal("[workshops] day 5: 1 evaluated, 0 differ from vanilla, 0 new shadow changes, stock vs sell now +0/day, 1 foreign",
                ProofLines.WorkshopsDay(5, 1, 0, 0, 0.0, 1));
        }

        [Fact]
        public void TransportFactor_CutsPerHundredDistance_AndNeverGoesNegative()
        {
            Assert.Equal(0.925, WorkshopMath.TransportFactor(5, 150), 6);
            Assert.Equal(1.0, WorkshopMath.TransportFactor(5, 0), 6);
            Assert.Equal(0.0, WorkshopMath.TransportFactor(50, 5000), 6);
        }

        [Fact]
        public void WorkedExample_EntersAt64NotAt63()
        {
            // K = 50, haircut 0.10, transport 0.925: break-even price 1.05 x 50 / (0.925 x 0.9) = 63.06 (T-0629 proposal, 3.1).
            double factor = WorkshopMath.TransportFactor(5, 150);
            Assert.Equal(63.06, 1.05 * 50 / (factor * 0.9), 2);
        }
    }
}
