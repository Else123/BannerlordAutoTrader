using System.Collections.Generic;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class LossFloorTests
    {
        private static LossFloorSettings Settings(bool enabled = true, int margin = 0, int transport = 5)
        {
            return new LossFloorSettings(enabled, margin, transport);
        }

        private static MarketOffer Offer(int price, float distance = 0f, string town = "Town")
        {
            return new MarketOffer(price, distance, town);
        }

        private static LossFloorVerdict Run(int here, int paid, MarketOffer[] offers, bool overQuota = false,
            LossFloorSettings? settings = null)
        {
            MarketOffer best;
            return LossFloor.Evaluate(here, paid, offers, overQuota, settings ?? Settings(), out best);
        }

        [Fact]
        public void Hold_WhenNearbyMarketCoversCost()
        {
            // Paid 100, worth 80 here, a town 100 away pays 130 (net 123.5 after 5 %).
            Assert.Equal(LossFloorVerdict.Hold, Run(80, 100, new[] { Offer(130, 100f) }));
        }

        [Fact]
        public void NoBetterMarket_WhenTransportEatsMargin()
        {
            // 104 at distance 100 nets 98.8, below the paid 100.
            Assert.Equal(LossFloorVerdict.NoBetterMarket, Run(80, 100, new[] { Offer(104, 100f) }));
        }

        [Fact]
        public void Overloaded_NeverHolds()
        {
            Assert.Equal(LossFloorVerdict.Overloaded, Run(80, 100, new[] { Offer(130, 10f) }, overQuota: true));
        }

        [Fact]
        public void NoBasis_WhenAveragePurchaseIsZero()
        {
            Assert.Equal(LossFloorVerdict.NoBasis, Run(80, 0, new[] { Offer(130, 10f) }));
        }

        [Fact]
        public void AboveFloor_WhenPriceHereCoversCost()
        {
            Assert.Equal(LossFloorVerdict.AboveFloor, Run(100, 100, new[] { Offer(500, 0f) }));
            Assert.Equal(LossFloorVerdict.AboveFloor, Run(150, 100, new[] { Offer(500, 0f) }));
        }

        [Fact]
        public void NoBetterMarket_WhenOffersEmpty()
        {
            Assert.Equal(LossFloorVerdict.NoBetterMarket, Run(80, 100, new MarketOffer[0]));
            Assert.Equal(LossFloorVerdict.NoBetterMarket, Run(80, 100, null));
        }

        [Fact]
        public void Margin_RaisesFloor()
        {
            // Price here 110 covers the paid 100 ...
            Assert.Equal(LossFloorVerdict.AboveFloor, Run(110, 100, new[] { Offer(200, 0f) }));
            // ... but not 100 + 25 %, and a town paying 130 does.
            Assert.Equal(LossFloorVerdict.Hold, Run(110, 100, new[] { Offer(130, 0f) }, settings: Settings(margin: 25)));
            // A town paying only 120 does not reach the raised floor.
            Assert.Equal(LossFloorVerdict.NoBetterMarket, Run(110, 100, new[] { Offer(120, 0f) }, settings: Settings(margin: 25)));
        }

        [Fact]
        public void TransportDiscount_ScalesWithDistance()
        {
            MarketOffer[] near = { Offer(110, 100f) };   // net 104.5
            MarketOffer[] far = { Offer(110, 300f) };    // net 93.5
            Assert.Equal(LossFloorVerdict.Hold, Run(80, 100, near));
            Assert.Equal(LossFloorVerdict.NoBetterMarket, Run(80, 100, far));
            // No transport cost at all: distance does not matter.
            Assert.Equal(LossFloorVerdict.Hold, Run(80, 100, far, settings: Settings(transport: 0)));
        }

        [Fact]
        public void TransportDiscount_NeverGoesNegative()
        {
            // 50 % per 100 over distance 500 would be a negative factor; it floors at zero.
            Assert.Equal(LossFloorVerdict.NoBetterMarket, Run(80, 100, new[] { Offer(1000, 500f) }, settings: Settings(transport: 50)));
        }

        [Fact]
        public void Disabled_NeverHolds()
        {
            Assert.Equal(LossFloorVerdict.Disabled, Run(80, 100, new[] { Offer(130, 10f) }, settings: Settings(enabled: false)));
        }

        [Fact]
        public void BestOffer_IsHighestNetOffer()
        {
            // The expensive-but-far town loses to the cheaper one next door once transport is counted.
            MarketOffer[] offers = { Offer(140, 400f, "Far"), Offer(125, 20f, "Near"), Offer(90, 0f, "Poor") };
            MarketOffer best;
            LossFloorVerdict verdict = LossFloor.Evaluate(80, 100, offers, false, Settings(), out best);
            Assert.Equal(LossFloorVerdict.Hold, verdict);
            Assert.Equal("Near", best.TownName);
            Assert.Equal(125, best.SellPrice);
            Assert.Equal(20f, best.Distance);
        }

        [Fact]
        public void DescribeHeld_NamesGoodsAndTowns()
        {
            var held = new List<HeldGood> { new HeldGood("Wool", "Sargot"), new HeldGood("Iron", "Epicrotea") };
            Assert.Equal("Held for a better market: Wool (Sargot), Iron (Epicrotea)", LossFloor.DescribeHeld(held));
        }

        [Fact]
        public void DescribeHeld_CapsAtFourAndCountsTheRest()
        {
            var held = new List<HeldGood>();
            for (int i = 1; i <= 6; i++)
                held.Add(new HeldGood("G" + i, "T" + i));
            Assert.Equal("Held for a better market: G1 (T1), G2 (T2), G3 (T3), G4 (T4) and 2 more", LossFloor.DescribeHeld(held));
        }

        [Fact]
        public void DescribeHeld_ReturnsNullWhenNothingHeld()
        {
            Assert.Null(LossFloor.DescribeHeld(new List<HeldGood>()));
            Assert.Null(LossFloor.DescribeHeld(null));
        }
    }
}
