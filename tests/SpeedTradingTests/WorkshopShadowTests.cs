using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>WorkshopShadow behind its narrow interfaces (T-0629 slice 1): day guard, switch-off, totals, ledger write-back.</summary>
    public class WorkshopShadowTests
    {
        private sealed class FakeSource : IWorkshopSource
        {
            public bool Enabled = true;
            public string Probe;
            public int Day = 100;
            public string TownId;
            public List<WorkshopSnapshot> Workshops = new List<WorkshopSnapshot>();
            public Exception ReadFails;
            public int Reads;
            public int Resets;

            public bool WorkshopsEnabled { get { return Enabled; } }
            public string ProbeWorkshops() { return Probe; }
            public int GetCampaignDay() { return Day; }
            public string GetCurrentTownId() { return TownId; }
            public void ResetWorkshopSession() { Resets++; }

            public IReadOnlyList<WorkshopSnapshot> ReadWorkshops()
            {
                Reads++;
                if (ReadFails != null)
                {
                    throw ReadFails;
                }
                return Workshops;
            }
        }

        private sealed class FakeLog : IWorkshopLog
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void ProofLine(string line) { Lines.Add(line); }
            public void Proof(string tag, string text) { Lines.Add("[" + tag + "] " + text); }
            public void Error(string where, Exception e) { Errors.Add(where + ": " + e.Message); }
            public void ErrorText(string text) { Errors.Add(text); }

            public IEnumerable<string> WorkshopLines { get { return Lines.Where(l => l.StartsWith("[workshop] ") && !l.Contains("management off")); } }
            public IEnumerable<string> DayLines { get { return Lines.Where(l => l.StartsWith("[workshops] day")); } }
        }

        private static WorkshopSnapshot Shop(string town, string tag, string type = "brewery", double net = 108.0, double share = 0.0)
        {
            return new WorkshopSnapshot
            {
                SettlementId = town,
                Tag = tag,
                TypeId = type,
                TypeName = "Brewery",
                TownName = "Town " + town,
                Capital = 20000,
                InitialCapital = 10000,
                DailyExpense = 100,
                CurrentShare = share,
                FreeWarehouseWeight = 6000,
                Outputs = new[] { new WorkshopOutput(10.0, 90.0, net, 1.0) }
            };
        }

        private static WorkshopShadow Make(FakeSource source, FakeLog log)
        {
            return new WorkshopShadow(source, log);
        }

        // --- day guard ---------------------------------------------------------

        [Fact]
        public void SameDayTwice_EvaluatesOnce()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.EvaluateDay(5000, 1000, true);
            shadow.EvaluateDay(5000, 1000, true);

            Assert.Single(log.WorkshopLines);
            Assert.Single(log.DayLines);
            Assert.Equal(1, source.Reads);
        }

        [Fact]
        public void NextDay_EvaluatesAgain()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.EvaluateDay(5000, 1000, true);
            source.Day = 101;
            shadow.EvaluateDay(5000, 1000, true);

            Assert.Equal(2, log.WorkshopLines.Count());
        }

        [Fact]
        public void EarlierDayAfterALoad_EvaluatesAnyway()
        {
            var source = new FakeSource { Day = 200, Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.EvaluateDay(5000, 1000, true);

            source.Day = 150;       // an earlier save was loaded
            shadow.EvaluateDay(5000, 1000, true);

            Assert.Equal(2, log.WorkshopLines.Count());
        }

        [Fact]
        public void ResetSession_ForgetsTheDayAndResetsTheSource()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.EvaluateDay(5000, 1000, true);

            shadow.ResetSession();
            shadow.EvaluateDay(5000, 1000, true);       // same day number, new campaign

            Assert.Equal(1, source.Resets);
            Assert.Equal(2, log.WorkshopLines.Count());
        }

        [Fact]
        public void SwitchedOffInMcm_NothingIsEvaluatedOrLogged()
        {
            var source = new FakeSource { Enabled = false, Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.EvaluateDay(5000, 1000, true);

            Assert.Empty(log.Lines);
            Assert.Equal(0, source.Reads);
        }

        // --- switch-off ----------------------------------------------------------

        [Fact]
        public void FailedProbe_SwitchesOffOnceForTheSession()
        {
            var source = new FakeSource { Probe = "boom", Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.EvaluateDay(5000, 1000, true);
            source.Day = 101;
            shadow.EvaluateDay(5000, 1000, true);
            shadow.RecordVisit();

            Assert.Equal(new[] { "[workshop] management off for this session (probe failed: boom)" }, log.Lines);
            Assert.Single(log.Errors);
            Assert.Equal(0, source.Reads);
        }

        [Fact]
        public void ThrowingRead_SwitchesOffOnceAndNeverThrows()
        {
            var source = new FakeSource { ReadFails = new InvalidOperationException("bad read"), Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.EvaluateDay(5000, 1000, true);
            source.Day = 101;
            shadow.EvaluateDay(5000, 1000, true);

            Assert.Equal(1, source.Reads);
            Assert.Single(log.Errors);
            Assert.Contains("daily evaluation", log.Errors[0]);
            Assert.Equal(new[] { "[workshop] management off for this session (daily evaluation)" }, log.Lines);
        }

        // --- the lines and totals -------------------------------------------------

        [Fact]
        public void DailyTotals_CountEvaluatedDifferNewChangesForeignAndProfit()
        {
            WorkshopSnapshot a = Shop("t1", "a");                       // stocking pays (A = +8 %), vanilla 0 %
            WorkshopSnapshot b = Shop("t2", "b", net: 100.0);           // break-even, stays at the vanilla 0 %
            WorkshopSnapshot c = Shop("t3", "c");
            c.Foreign = true;
            var source = new FakeSource { Workshops = { a, b, c }, TownId = "t1" };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.RecordVisit();
            source.TownId = "t2";
            shadow.RecordVisit();
            source.TownId = "t3";
            shadow.RecordVisit();

            shadow.EvaluateDay(5000, 1000, true);

            Assert.Equal(3, log.WorkshopLines.Count());
            string day = Assert.Single(log.DayLines);
            Assert.StartsWith("[workshops] day 100: 3 evaluated, ", day);
            Assert.EndsWith(", 1 foreign", day);
            Assert.Contains(" differ from vanilla, ", day);
            Assert.Contains(" new shadow changes, stock vs sell now +", day);
        }

        [Fact]
        public void DailyTotals_DifferAndNewAreCountedApart()
        {
            // Held 100 % since day 95 (state in the ledger), vanilla still 0 %: differs from vanilla, but nothing new today.
            WorkshopSnapshot a = Shop("t1", "a");
            var source = new FakeSource { Workshops = { a }, TownId = "t1", Day = 100 };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.RecordVisit();
            shadow.Ledger.SetWorkshop("t1", "a", new WorkshopState { AbarPermille = 200, LastEvalDay = 99, ShadowRhoPct = 100, LastChangeDay = 95, TypeId = "brewery" });

            shadow.EvaluateDay(5000, 1000, true);

            Assert.Contains("1 evaluated, 1 differ from vanilla, 0 new shadow changes, ", Assert.Single(log.DayLines));
        }

        [Fact]
        public void NoOwnedWorkshop_WritesNoTotalLine()
        {
            var source = new FakeSource();
            var log = new FakeLog();

            Make(source, log).EvaluateDay(5000, 1000, true);

            Assert.Empty(log.Lines);
        }

        [Fact]
        public void BandUnknown_IsMarkedUntilTheFloorIsKnown()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.EvaluateDay(0, 0, false);
            source.Day = 101;
            shadow.EvaluateDay(5000, 1000, true);

            string[] lines = log.WorkshopLines.ToArray();
            Assert.EndsWith(", band unknown, shadow", lines[0]);
            Assert.EndsWith(", shadow", lines[1]);
            Assert.DoesNotContain("band unknown", lines[1]);
        }

        [Fact]
        public void BandUnknown_TakesTheBandAsComfortable()
        {
            // Gold 0 against a floor of 1000 would be Short; unknown must not force the share to 0.
            var source = new FakeSource { Workshops = { Shop("t1", "a") }, TownId = "t1" };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.RecordVisit();

            shadow.EvaluateDay(0, 1000, false);

            Assert.Contains("target 100%", Assert.Single(log.WorkshopLines));
        }

        [Fact]
        public void SkippedTowns_ShowAsPartialInTheWorkshopLine()
        {
            WorkshopSnapshot a = Shop("t1", "a");
            a.SkippedTowns = 2;
            var source = new FakeSource { Workshops = { a, Shop("t2", "b") } };
            var log = new FakeLog();

            Make(source, log).EvaluateDay(5000, 1000, true);

            string[] lines = log.WorkshopLines.ToArray();
            Assert.Contains(", 2 partial, shadow", lines[0]);
            Assert.DoesNotContain("partial", lines[1]);
        }

        [Fact]
        public void NeverVisitedTown_IsForcedToZeroWithItsReason()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a", share: 0.5) } };
            var log = new FakeLog();

            Make(source, log).EvaluateDay(5000, 1000, true);

            Assert.Contains("target 0%", Assert.Single(log.WorkshopLines));
            Assert.Contains("reason NeverVisited: never visited", log.WorkshopLines.First());
        }

        // --- the ledger ----------------------------------------------------------

        [Fact]
        public void LedgerWriteBack_StoresStateAndTypeAndSurvivesARoundTrip()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a") }, TownId = "t1" };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.RecordVisit();

            shadow.EvaluateDay(5000, 1000, true);

            WorkshopState s = shadow.Ledger.GetWorkshop("t1", "a", "brewery");
            Assert.Equal("brewery", s.TypeId);
            Assert.Equal(100, s.LastEvalDay);
            Assert.Equal(100, s.ShadowRhoPct);
            Assert.Equal(100, s.LastChangeDay);
            Assert.Equal(80, s.AbarPermille);
            WorkshopState back = WorkshopLedger.Parse(shadow.Ledger.Serialize()).GetWorkshop("t1", "a", "brewery");
            Assert.Equal(s, back);
        }

        [Fact]
        public void TypeChange_StartsFromAFreshState()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a", type: "smithy") }, TownId = "t1" };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.RecordVisit();
            // The stored state belongs to a brewery: held 25 %, changed yesterday, Abar -30 %.
            shadow.Ledger.SetWorkshop("t1", "a", new WorkshopState { AbarPermille = -300, LastEvalDay = 99, ShadowRhoPct = 25, LastChangeDay = 99, TypeId = "brewery" });

            shadow.EvaluateDay(5000, 1000, true);

            WorkshopState s = shadow.Ledger.GetWorkshop("t1", "a", "smithy");
            Assert.Equal(80, s.AbarPermille);           // today's advantage alone, not an average with the old -300
            Assert.Equal(100, s.ShadowRhoPct);          // no hold from the old change
        }

        [Fact]
        public void EntriesOfWorkshopsNoLongerOwned_AreRemovedAtTheDailyEvaluation()
        {
            var source = new FakeSource { Workshops = { Shop("t1", "a") } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            shadow.Ledger.SetWorkshop("old", "sold", new WorkshopState { AbarPermille = 1, LastEvalDay = 1, ShadowRhoPct = 0, LastChangeDay = 1, TypeId = "brewery" });

            shadow.EvaluateDay(5000, 1000, true);

            Assert.Equal(1, shadow.Ledger.WorkshopCount);
            Assert.Equal(WorkshopState.Fresh, shadow.Ledger.GetWorkshop("old", "sold"));
        }

        [Fact]
        public void UnreadableWorkshop_KeepsItsEntryAndIsNotEvaluated()
        {
            var bad = new WorkshopSnapshot { SettlementId = "t9", Tag = "z", ReadFailed = true };
            var source = new FakeSource { Workshops = { Shop("t1", "a"), bad } };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);
            var kept = new WorkshopState { AbarPermille = 7, LastEvalDay = 50, ShadowRhoPct = 50, LastChangeDay = 40, TypeId = "smithy" };
            shadow.Ledger.SetWorkshop("t9", "z", kept);

            shadow.EvaluateDay(5000, 1000, true);

            Assert.Single(log.WorkshopLines);
            Assert.Contains("1 evaluated, ", Assert.Single(log.DayLines));
            Assert.Equal(kept, shadow.Ledger.GetWorkshop("t9", "z"));
        }

        // --- visits ------------------------------------------------------------

        [Fact]
        public void RecordVisit_WritesTheLedgerEvenWhileTheSwitchIsOff()
        {
            var source = new FakeSource { Enabled = false, TownId = "t1", Day = 40 };
            var log = new FakeLog();
            WorkshopShadow shadow = Make(source, log);

            shadow.RecordVisit();

            Assert.Equal(0, shadow.Ledger.DaysSinceVisit("t1", 40));
            Assert.Empty(log.Lines);
        }

        [Fact]
        public void RecordVisit_OutsideATownDoesNothing()
        {
            var source = new FakeSource { TownId = null };
            WorkshopShadow shadow = Make(source, new FakeLog());

            shadow.RecordVisit();

            Assert.Equal(0, shadow.Ledger.TownCount);
        }
    }
}
