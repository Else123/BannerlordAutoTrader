using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class TradeBufferTests
    {
        [Theory]
        [InlineData(41, 10, 5)]  // 4.1 rounds up
        [InlineData(50, 10, 5)]  // exact
        [InlineData(1, 10, 1)]   // a tiny base still gets one unit of slack
        [InlineData(150, 10, 15)]
        public void Band_RoundsUp(int baseCount, int percent, int expected)
        {
            Assert.Equal(expected, TradeBuffer.Band(baseCount, percent));
        }

        [Fact]
        public void Band_ZeroPercent_IsZero()
        {
            Assert.Equal(0, TradeBuffer.Band(100, 0));
        }

        [Theory]
        [InlineData(0, 10)]
        [InlineData(-5, 10)]
        [InlineData(100, -10)]
        public void Band_NonPositiveBase_IsZero(int baseCount, int percent)
        {
            Assert.Equal(0, TradeBuffer.Band(baseCount, percent));
        }
    }
}
