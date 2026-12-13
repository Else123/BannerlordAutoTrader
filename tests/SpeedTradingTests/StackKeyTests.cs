using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class StackKeyTests
    {
        [Fact]
        public void SameInput_GivesSameKey()
        {
            Assert.Equal(StackKey.Of("pottery", "fine", false), StackKey.Of("pottery", "fine", false));
            Assert.Equal(StackKey.Of("pottery", null, true), StackKey.Of("pottery", null, true));
        }

        [Fact]
        public void DifferentItem_GivesDifferentKey()
        {
            Assert.NotEqual(StackKey.Of("pottery", null, false), StackKey.Of("clay", null, false));
        }

        [Fact]
        public void DifferentModifier_GivesDifferentKey()
        {
            Assert.NotEqual(StackKey.Of("pottery", null, false), StackKey.Of("pottery", "fine", false));
            Assert.NotEqual(StackKey.Of("pottery", "fine", false), StackKey.Of("pottery", "masterwork", false));
        }

        [Fact]
        public void QuestFlag_GivesDifferentKey()
        {
            Assert.NotEqual(StackKey.Of("pottery", null, false), StackKey.Of("pottery", null, true));
            Assert.NotEqual(StackKey.Of("pottery", "fine", false), StackKey.Of("pottery", "fine", true));
        }

        [Fact]
        public void NullAndEmptyModifier_AreTheSame()
        {
            Assert.Equal(StackKey.Of("pottery", null, false), StackKey.Of("pottery", "", false));
            Assert.Equal(StackKey.Of("pottery", null, true), StackKey.Of("pottery", "", true));
        }

        // A plain concatenation would give "ab" + "c" == "a" + "bc"; the key must keep the parts apart
        // whatever characters the ids contain.
        [Theory]
        [InlineData("ab", "c", "a", "bc")]
        [InlineData("a:1", "", "a", "1")]
        [InlineData("a|b", null, "a", "b")]
        [InlineData("a10:", "x", "a", "0:x")]
        public void PartsThatConcatenateAlike_GiveDifferentKeys(string item1, string modifier1, string item2, string modifier2)
        {
            Assert.NotEqual(StackKey.Of(item1, modifier1, false), StackKey.Of(item2, modifier2, false));
        }

        [Fact]
        public void ModifierCannotImitateTheQuestFlag()
        {
            Assert.NotEqual(StackKey.Of("pottery", "1", false), StackKey.Of("pottery", null, true));
        }

        [Fact]
        public void NullItemId_Throws()
        {
            Assert.Throws<System.ArgumentNullException>(() => StackKey.Of(null, null, false));
        }
    }
}
