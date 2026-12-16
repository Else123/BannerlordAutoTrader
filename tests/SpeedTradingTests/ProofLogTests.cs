using System.Collections.Generic;
using AutoTrader.Diagnostics;
using AutoTrader.Report;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The engine-free pieces of the proof log (docs/SPEC-GRAIN-RESERVE.md, "Proof log").</summary>
    public class ProofLogTests
    {
        private static ReportLine Kept(string name, int quantity, ReportReason reason)
        {
            return new ReportLine { ItemName = name, Action = ReportAction.Kept, KeptUnits = quantity, Reason = reason };
        }

        [Fact]
        public void Transaction_FormatsAverageUnitPrice()
        {
            Assert.Equal("[buy] Grain x15 @6 reason=GrainReserve (gold 1000->910)",
                ProofLines.Transaction(true, "Grain", 15, 90, ReportReason.GrainReserve, 1000, 910));
            Assert.Equal("[sell] Wine x2 @53 reason=ProfitTargetReached (gold 10->116)",
                ProofLines.Transaction(false, "Wine", 2, 105, ReportReason.ProfitTargetReached, 10, 116));
        }

        [Fact]
        public void Transaction_WithDetail_AppendsAfterTheGoldFigures()
        {
            Assert.Equal("[buy] Cow x8 @84 reason=LivestockForTrade (gold 5000->4328) herd=14/20 margin=+23% to=Sanala days=1.3",
                ProofLines.Transaction(true, "Cow", 8, 672, ReportReason.LivestockForTrade, 5000, 4328,
                    "herd=14/20 margin=+23% to=Sanala days=1.3"));
            Assert.Equal("[sell] Cow x1 @10 reason=ProfitTargetReached (gold 1->11)",
                ProofLines.Transaction(false, "Cow", 1, 10, ReportReason.ProfitTargetReached, 1, 11, ""));
        }

        [Fact]
        public void Grouper_DetailOfTheLastUnitWins()
        {
            var lines = new List<string>();
            var grouper = new ProofTradeGrouper(lines.Add);
            grouper.Add(true, "Cow", 80, ReportReason.LivestockForTrade, 1000, 920, "herd=1/20");
            grouper.Add(true, "Cow", 82, ReportReason.LivestockForTrade, 920, 838, "herd=2/20");
            grouper.Flush();
            Assert.Equal(new[] { "[buy] Cow x2 @81 reason=LivestockForTrade (gold 1000->838) herd=2/20" }, lines);
        }

        [Fact]
        public void Grouper_WithoutDetail_FormatUnchanged()
        {
            var lines = new List<string>();
            var grouper = new ProofTradeGrouper(lines.Add);
            grouper.Add(true, "Grain", 5, ReportReason.GrainReserve, 100, 95);
            grouper.Flush();
            Assert.Equal(new[] { "[buy] Grain x1 @5 reason=GrainReserve (gold 100->95)" }, lines);
        }

        [Fact]
        public void Grouper_MergesConsecutiveUnits_AndSplitsOnChange()
        {
            var lines = new List<string>();
            var grouper = new ProofTradeGrouper(lines.Add);
            grouper.Add(true, "Grain", 5, ReportReason.GrainReserve, 100, 95);
            grouper.Add(true, "Grain", 7, ReportReason.GrainReserve, 95, 88);
            grouper.Add(true, "Grain", 6, ReportReason.ResaleProfit, 88, 82);   // other reason: new line
            grouper.Add(false, "Grain", 9, ReportReason.ResaleProfit, 82, 91);  // other direction: new line
            Assert.Equal(2, lines.Count);
            grouper.Flush();
            grouper.Flush();                                                     // nothing open: no extra line
            Assert.Equal(new[]
            {
                "[buy] Grain x2 @6 reason=GrainReserve (gold 100->88)",
                "[buy] Grain x1 @6 reason=ResaleProfit (gold 88->82)",
                "[sell] Grain x1 @9 reason=ResaleProfit (gold 82->91)"
            }, lines);
        }

        [Fact]
        public void Held_ListsKeptLinesOnly_AndCapsAtTen()
        {
            var lines = new List<ReportLine> { new ReportLine { ItemName = "Silk", Action = ReportAction.Sold, Quantity = 3 } };
            for (int i = 1; i <= 12; i++)
            {
                lines.Add(Kept("Item" + i, i, ReportReason.BetterMarketNearby));
            }
            string held = ProofLines.Held(lines);
            Assert.StartsWith("[held] Item1 x1 why=BetterMarketNearby; Item2 x2", held);
            Assert.Contains("Item10 x10 why=BetterMarketNearby; and 2 more", held);
            Assert.DoesNotContain("Item11", held);
            Assert.DoesNotContain("Silk", held);
        }

        [Fact]
        public void Held_PrintsTheUnitsKept_NotTheZeroQuantityOfAKeptLine()
        {
            // A kept report line has no quantity of its own (the report shows a dash); the held units travel separately.
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 1, false, 100, 10f, 5f);
            recorder.RecordKept("k1", "pottery", "Pottery", ReportReason.QuestGoods, "Quest", 15);
            recorder.RecordKept("k2", "grain", "Grain", ReportReason.FoodReserve, null, 20);
            TradeRunReport report = recorder.Close(100, 10f, 50f, 5f, false);
            Assert.Equal("[held] Pottery x15 why=QuestGoods; Grain x20 why=FoodReserve", ProofLines.Held(report.Lines));
            Assert.All(report.Lines, l => Assert.Equal(0, l.Quantity));
        }

        [Fact]
        public void Held_NothingKept_IsNull()
        {
            Assert.Null(ProofLines.Held(new[] { new ReportLine { ItemName = "Silk", Action = ReportAction.Bought } }));
        }

        [Fact]
        public void RunLines_ReadAsDocumented()
        {
            Assert.Equal("[run] start town=Epicrotea gold=4200 band=Comfortable C=900 grain=6/5d food=9d",
                ProofLines.RunStart("Epicrotea", 4200, "Comfortable", 900, 6, 5, 9));
            Assert.Equal("[run] start town=A gold=1 band=Short C=0 grain=-/5d food=-d", ProofLines.RunStart("A", 1, "Short", 0, int.MaxValue, 5, int.MaxValue));
            Assert.Equal("[run] end sold=12 bought=30 net=+180 gold 4200->4380 grain=6/5d food=9d", ProofLines.RunEnd(12, 30, 180, 4200, 4380, 6, 5, 9, false));
            Assert.Equal("[run] end sold=0 bought=1 net=-5 gold 10->5 grain=-/5d food=-d aborted",
                ProofLines.RunEnd(0, 1, -5, 10, 5, int.MaxValue, 5, int.MaxValue, true));
        }

        [Fact]
        public void SessionLine_NamesTheTwoSwitchesAsInMcm()
        {
            Assert.Equal("[session] AutoTrader 1.5.7+abc1234 game=v1.5.7 Proof log=on Debug logging=off",
                ProofLines.Session("1.5.7+abc1234", "v1.5.7", true, false));
            Assert.Equal("[session] AutoTrader 1.5.7+abc1234 game=v1.5.7 Proof log=off Debug logging=on",
                ProofLines.Session("1.5.7+abc1234", "v1.5.7", false, true));
        }

        [Fact]
        public void DayLine_ReadsAsDocumented()
        {
            Assert.Equal("[day] gold=4380 band=Comfortable C=900 food=9d runs=2 net=+180 forcedSales=0 stopgaps=1",
                ProofLines.Day(4380, "Comfortable", 900, 9, 2, 180, 0, 1));
        }

        [Fact]
        public void Error_IsOneLine_AndCut()
        {
            Assert.Equal("[error] Foo.Bar: InvalidOperationException: first second",
                ProofLines.Error("Foo.Bar", "InvalidOperationException", "first\r\n   second"));
            string line = ProofLines.Error("X.Y", "E", new string('a', 1000));
            Assert.EndsWith("...", line);
            Assert.True(line.Length < 360);
        }

        [Fact]
        public void Scrub_RemovesUserName_CaseInsensitive()
        {
            Assert.Equal("at C:\\Users\\<user>\\x and <user>", ProofLines.Scrub("at C:\\Users\\Arbeit\\x and ARBEIT", "Arbeit"));
            Assert.Equal("ab", ProofLines.Scrub("ab", "ab"));   // too short to be a safe match
            Assert.Equal("text", ProofLines.Scrub("text", null));
        }

        [Fact]
        public void Settings_SplitsIntoLines_NeverInsideASetting()
        {
            var values = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < 40; i++)
            {
                values.Add(new KeyValuePair<string, string>("Setting" + i, ProofLines.ValueText(i % 2 == 0)));
            }
            IList<string> lines = ProofLines.Settings(values);
            Assert.True(lines.Count > 1);
            foreach (string line in lines)
            {
                Assert.StartsWith("[settings] ", line);
                Assert.True(line.Length <= ProofLines.MaxSettingsLine + "[settings] ".Length);
            }
            Assert.Contains("Setting0=true Setting1=false", lines[0]);
            Assert.Contains("Setting39=false", lines[lines.Count - 1]);
            Assert.Empty(ProofLines.Settings(new KeyValuePair<string, string>[0]));
        }

        [Fact]
        public void ValueText_IsInvariant()
        {
            Assert.Equal("true", ProofLines.ValueText(true));
            Assert.Equal("1.5", ProofLines.ValueText(1.5));
            Assert.Equal("null", ProofLines.ValueText(null));
        }

        [Fact]
        public void LogSizeCap_SignalsOnceOverTheCap_AndResets()
        {
            var cap = new LogSizeCap(10);
            Assert.False(cap.Add("1234"));    // 6
            Assert.True(cap.Add("1234"));     // 12
            cap.Reset(0);
            Assert.False(cap.Add("1"));
        }
    }
}
