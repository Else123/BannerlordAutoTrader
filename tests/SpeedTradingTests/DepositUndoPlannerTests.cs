using AutoTrader.Warehouse;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>T-0609: what a Reset takes back out of the stash for one recorded deposit.</summary>
    public class DepositUndoPlannerTests
    {
        [Fact]
        public void UnchangedSnapshot_ReturnsTheWholeDeposit()
        {
            UndoStep step = DepositUndoPlanner.Plan(true, 20, 27);
            Assert.Equal(20, step.Return);
            Assert.Equal(0, step.Kept);
            Assert.Equal(0, step.Shortfall);
        }

        [Fact]
        public void UnchangedSnapshot_ExactlyTheDepositInStash_EmptiesIt()
        {
            UndoStep step = DepositUndoPlanner.Plan(true, 20, 20);
            Assert.Equal(20, step.Return);
            Assert.Equal(0, step.Shortfall);
        }

        [Fact]
        public void UnchangedSnapshot_FewerInStashThanRecorded_ClampsAndReportsTheShortfall()
        {
            UndoStep step = DepositUndoPlanner.Plan(true, 20, 12);
            Assert.Equal(12, step.Return);
            Assert.Equal(8, step.Shortfall);
            Assert.Equal(0, step.Kept);
        }

        [Fact]
        public void UnchangedSnapshot_ElementMissingFromStash_ReturnsNothingAndReportsAll()
        {
            UndoStep step = DepositUndoPlanner.Plan(true, 20, DepositUndoPlanner.Missing);
            Assert.Equal(0, step.Return);
            Assert.Equal(20, step.Shortfall);
        }

        [Fact]
        public void UnchangedSnapshot_EmptyStashEntry_ReportsAll()
        {
            UndoStep step = DepositUndoPlanner.Plan(true, 5, 0);
            Assert.Equal(0, step.Return);
            Assert.Equal(5, step.Shortfall);
        }

        [Fact]
        public void ChangedSnapshot_KeepsTheDepositWhateverTheStashHolds()
        {
            UndoStep step = DepositUndoPlanner.Plan(false, 20, 27);
            Assert.Equal(0, step.Return);
            Assert.Equal(20, step.Kept);
            Assert.Equal(0, step.Shortfall);
            Assert.Equal(20, DepositUndoPlanner.Plan(false, 20, DepositUndoPlanner.Missing).Kept);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ZeroOrNegativeRecorded_DoesNothing(bool unchanged)
        {
            foreach (int recorded in new[] { 0, -4 })
            {
                UndoStep step = DepositUndoPlanner.Plan(unchanged, recorded, 10);
                Assert.Equal(0, step.Return);
                Assert.Equal(0, step.Kept);
                Assert.Equal(0, step.Shortfall);
            }
        }

        [Fact]
        public void MultipleEntries_AreDecidedOneByOneAgainstTheLiveStash()
        {
            // Two entries for the same stack: the stash holds 25; the first takes 20, the second finds 5 of 10.
            int stash = 25;
            int returned = 0;
            int shortfall = 0;
            foreach (int recorded in new[] { 20, 10 })
            {
                UndoStep step = DepositUndoPlanner.Plan(true, recorded, stash);
                stash -= step.Return;
                returned += step.Return;
                shortfall += step.Shortfall;
            }
            Assert.Equal(25, returned);
            Assert.Equal(5, shortfall);
            Assert.Equal(0, stash);
        }
    }
}
