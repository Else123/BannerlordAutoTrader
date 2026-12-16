using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The workshop ledger string (ATW1) of T-0629.</summary>
    public class WorkshopLedgerTests
    {
        [Fact]
        public void RoundTrip_KeepsWorkshopsAndTowns()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("town_S1", "brewery", new WorkshopState { AbarPermille = -73, LastEvalDay = 120, ShadowRhoPct = 50, LastChangeDay = 111 });
            ledger.SetWorkshop("town_S1", "smithy", WorkshopState.Fresh);
            ledger.RecordVisit("town_S1", 100);
            ledger.RecordVisit("town_S1", 112);
            ledger.RecordVisit("town_A2", 90);

            WorkshopLedger back = WorkshopLedger.Parse(ledger.Serialize());

            Assert.Null(back.DroppedReason);
            Assert.Equal(2, back.WorkshopCount);
            Assert.Equal(2, back.TownCount);
            WorkshopState brewery = back.GetWorkshop("town_S1", "brewery");
            Assert.Equal(-73, brewery.AbarPermille);
            Assert.Equal(120, brewery.LastEvalDay);
            Assert.Equal(50, brewery.ShadowRhoPct);
            Assert.Equal(111, brewery.LastChangeDay);
            Assert.Equal(WorkshopState.Fresh, back.GetWorkshop("town_S1", "smithy"));
            Assert.Equal(ledger.VisitGapDays("town_S1"), back.VisitGapDays("town_S1"));
            Assert.Equal(12, back.DaysSinceVisit("town_S1", 124));
            Assert.Equal(34, back.DaysSinceVisit("town_A2", 124));
            Assert.Equal(ledger.Serialize(), back.Serialize());
        }

        [Fact]
        public void RoundTrip_SurvivesSeparatorsInNames()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("a/b:c", "t/1:2", new WorkshopState { AbarPermille = 5, LastEvalDay = 1, ShadowRhoPct = 0, LastChangeDay = 1 });

            WorkshopLedger back = WorkshopLedger.Parse(ledger.Serialize());

            Assert.Equal(5, back.GetWorkshop("a/b:c", "t/1:2").AbarPermille);
        }

        [Fact]
        public void KeyIsSettlementSlashTag()
        {
            Assert.Equal("town_S1/brewery", WorkshopLedger.WorkshopKey("town_S1", "brewery"));
        }

        [Fact]
        public void Serialize_StartsWithTheHeader()
        {
            Assert.StartsWith("4:ATW1", new WorkshopLedger().Serialize());
        }

        [Fact]
        public void RoundTrip_KeepsTheWorkshopType()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("town_S1", "brewery", new WorkshopState { AbarPermille = 5, LastEvalDay = 1, ShadowRhoPct = 25, LastChangeDay = 1, TypeId = "brewery" });
            ledger.SetWorkshop("town_S1", "untyped", WorkshopState.Fresh);

            WorkshopLedger back = WorkshopLedger.Parse(ledger.Serialize());

            Assert.Null(back.DroppedReason);
            Assert.Equal("brewery", back.GetWorkshop("town_S1", "brewery").TypeId);
            Assert.Null(back.GetWorkshop("town_S1", "untyped").TypeId);
            Assert.Equal(WorkshopState.Fresh, back.GetWorkshop("town_S1", "untyped"));
        }

        [Fact]
        public void TypeChange_ResetsTheWorkshopToFresh()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("town_S1", "w1", new WorkshopState { AbarPermille = 80, LastEvalDay = 9, ShadowRhoPct = 75, LastChangeDay = 3, TypeId = "brewery" });

            Assert.Equal(75, ledger.GetWorkshop("town_S1", "w1", "brewery").ShadowRhoPct);
            Assert.Equal(WorkshopState.Fresh, ledger.GetWorkshop("town_S1", "w1", "smithy"));
            Assert.Equal(WorkshopState.Fresh, ledger.GetWorkshop("town_S1", "other", "brewery"));
        }

        [Fact]
        public void RemoveWorkshopsExcept_DropsTheOnesNoLongerOwned()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("a", "1", WorkshopState.Fresh);
            ledger.SetWorkshop("b", "2", WorkshopState.Fresh);
            ledger.SetWorkshop("c", "3", WorkshopState.Fresh);

            int removed = ledger.RemoveWorkshopsExcept(new System.Collections.Generic.HashSet<string> { WorkshopLedger.WorkshopKey("b", "2") });

            Assert.Equal(2, removed);
            Assert.Equal(1, ledger.WorkshopCount);
        }

        [Fact]
        public void UnknownWorkshop_IsFresh()
        {
            WorkshopState s = new WorkshopLedger().GetWorkshop("x", "y");

            Assert.Equal(WorkshopState.Fresh, s);
            Assert.Equal(-1, s.LastEvalDay);
            Assert.Equal(-1, s.ShadowRhoPct);
        }

        [Fact]
        public void RemoveWorkshop_DropsTheEntry()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("a", "b", new WorkshopState { AbarPermille = 9, LastEvalDay = 1, ShadowRhoPct = 25, LastChangeDay = 1 });

            Assert.True(ledger.RemoveWorkshop("a", "b"));
            Assert.False(ledger.RemoveWorkshop("a", "b"));
            Assert.Equal(WorkshopState.Fresh, ledger.GetWorkshop("a", "b"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void NullOrEmpty_IsANewLedgerWithoutAMessage(string data)
        {
            WorkshopLedger ledger = WorkshopLedger.Parse(data);

            Assert.Null(ledger.DroppedReason);
            Assert.Equal(0, ledger.WorkshopCount);
        }

        [Fact]
        public void UnknownHeader_GivesAnEmptyLedgerAndAMessage()
        {
            WorkshopLedger ledger = WorkshopLedger.Parse("4:ATW9" + "1:0" + "1:0");

            Assert.Equal(0, ledger.WorkshopCount);
            Assert.Equal(0, ledger.TownCount);
            Assert.Contains("unknown header", ledger.DroppedReason);
        }

        [Theory]
        [InlineData("garbage")]
        [InlineData("4:ATW1")]                              // nothing after the header
        [InlineData("4:ATW11:1")]                           // a workshop is announced, none follows
        [InlineData("4:ATW11:19:town_S1/b1:0")]             // workshop cut short after the key and the first value
        [InlineData("4:ATW11:19:xxx")]                      // token runs past the end
        [InlineData("4:ATW11:01:01:0")]                     // data after the last entry
        [InlineData("4:ATW12:-1")]                          // negative count
        [InlineData("4:ATW11:11:k0:1:01:13:2001:11:0")]     // share 200 is not valid (key k, no type, abar 0, day 1, share 200, day 1)
        [InlineData("4:ATW11:01:11:t1:11:5")]               // visit gap of 0.5 days is below the minimum
        public void Corrupt_GivesAnEmptyLedgerAndAMessage(string data)
        {
            WorkshopLedger ledger = WorkshopLedger.Parse(data);

            Assert.Equal(0, ledger.WorkshopCount);
            Assert.Equal(0, ledger.TownCount);
            Assert.NotNull(ledger.DroppedReason);
        }

        [Fact]
        public void Truncated_GivesAnEmptyLedgerAndAMessage()
        {
            var ledger = new WorkshopLedger();
            ledger.SetWorkshop("town_S1", "brewery", new WorkshopState { AbarPermille = 10, LastEvalDay = 2, ShadowRhoPct = 25, LastChangeDay = 2 });
            ledger.RecordVisit("town_S1", 3);
            string whole = ledger.Serialize();

            WorkshopLedger back = WorkshopLedger.Parse(whole.Substring(0, whole.Length - 3));

            Assert.Equal(0, back.WorkshopCount);
            Assert.NotNull(back.DroppedReason);
        }

        [Fact]
        public void DuplicateKeys_AreCorrupt()
        {
            string entry = "1:k0:1:01:11:01:1";   // key, no type, abar 0, eval day 1, share 0, change day 1
            WorkshopLedger ledger = WorkshopLedger.Parse("4:ATW1" + "1:2" + entry + entry + "1:0");

            Assert.Equal(0, ledger.WorkshopCount);
            Assert.NotNull(ledger.DroppedReason);
        }

        // --- V_T -------------------------------------------------------------

        [Fact]
        public void UnknownTown_HasTheDefaultGapAndNoVisit()
        {
            var ledger = new WorkshopLedger();

            Assert.Equal(7.0, ledger.VisitGapDays("town_S1"));
            Assert.Equal(-1, ledger.DaysSinceVisit("town_S1", 50));
        }

        [Fact]
        public void FirstVisit_RecordsTheDayAndKeepsTheDefaultGap()
        {
            var ledger = new WorkshopLedger();
            ledger.RecordVisit("town_S1", 40);

            Assert.Equal(7.0, ledger.VisitGapDays("town_S1"));
            Assert.Equal(5, ledger.DaysSinceVisit("town_S1", 45));
        }

        [Fact]
        public void NextVisit_MovesTheGapByAlpha()
        {
            var ledger = new WorkshopLedger();
            ledger.RecordVisit("town_S1", 40);
            ledger.RecordVisit("town_S1", 50);    // gap 10: 0.3 x 10 + 0.7 x 7 = 7.9

            Assert.Equal(7.9, ledger.VisitGapDays("town_S1"), 9);
            Assert.Equal(0, ledger.DaysSinceVisit("town_S1", 50));
        }

        [Fact]
        public void SameDayVisit_ChangesNothing()
        {
            var ledger = new WorkshopLedger();
            ledger.RecordVisit("town_S1", 40);
            ledger.RecordVisit("town_S1", 50);
            ledger.RecordVisit("town_S1", 50);

            Assert.Equal(7.9, ledger.VisitGapDays("town_S1"), 9);
        }

        [Fact]
        public void Gap_IsClampedTo30AndTo3Days()
        {
            var slow = new WorkshopLedger();
            int day = 0;
            slow.RecordVisit("t", day);
            for (int i = 0; i < 20; i++)
            {
                day += 200;
                slow.RecordVisit("t", day);
            }
            Assert.Equal(30.0, slow.VisitGapDays("t"));

            var fast = new WorkshopLedger();
            day = 0;
            fast.RecordVisit("t", day);
            for (int i = 0; i < 30; i++)
            {
                day += 1;
                fast.RecordVisit("t", day);
            }
            Assert.Equal(3.0, fast.VisitGapDays("t"));
        }

        [Fact]
        public void GapIsStoredInTenths_AndSurvivesTheRoundTrip()
        {
            var ledger = new WorkshopLedger();
            ledger.RecordVisit("t", 0);
            ledger.RecordVisit("t", 10);

            Assert.Equal(7.9, WorkshopLedger.Parse(ledger.Serialize()).VisitGapDays("t"), 9);
        }
    }
}
