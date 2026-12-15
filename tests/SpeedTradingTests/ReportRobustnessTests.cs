using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader.Report;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>The report must never change or abort a trade run (W1-W3, V1, V2 of the review of the report slice).</summary>
    public class ReportRobustnessTests
    {
        // ---- TradeReportGuard ----

        [Fact]
        public void Guard_SwallowsTheExceptionLogsOnceAndSwitchesOff()
        {
            var log = new List<string>();
            var guard = new TradeReportGuard(log.Add);
            int calls = 0;

            bool first = guard.Run("nearby prices", () => { calls++; throw new NullReferenceException("no settlement"); });
            bool second = guard.Run("record unit", () => calls++);
            bool third = guard.Run("record unit", () => throw new InvalidOperationException("never reached"));

            Assert.False(first);
            Assert.False(second);
            Assert.False(third);
            Assert.Equal(1, calls);
            Assert.True(guard.Disabled);
            Assert.Single(log);
            Assert.Contains("nearby prices", log[0]);
        }

        [Fact]
        public void Guard_FunctionVariantReturnsTheFallbackWhenFailedOrOff()
        {
            var guard = new TradeReportGuard(null);

            Assert.Equal(7, guard.Run("ok", () => 7, -1));
            Assert.Equal(-1, guard.Run<int>("boom", () => throw new Exception("x"), -1));
            Assert.Equal(-1, guard.Run("after", () => 7, -1));
        }

        [Fact]
        public void Guard_ResetReenablesForTheNextRun()
        {
            var guard = new TradeReportGuard(_ => { });
            guard.Run("boom", () => throw new Exception("x"));
            Assert.True(guard.Disabled);

            guard.Reset();

            Assert.False(guard.Disabled);
            Assert.True(guard.Run("ok", () => { }));
        }

        [Fact]
        public void Guard_AFailingLogDoesNotEscape()
        {
            var guard = new TradeReportGuard(_ => throw new Exception("log failed"));
            Assert.False(guard.Run("boom", () => throw new Exception("x")));
            Assert.True(guard.Disabled);
        }

        // The wiring in AutoTraderLogic: a connector whose nearby scan throws must not stop the recorder from
        // being closed by the caller, and the run's own work (here: the counter) goes on.
        [Fact]
        public void Guard_AThrowingNearbyScanLeavesTheRunGoing()
        {
            var guard = new TradeReportGuard(_ => { });
            var recorder = new TradeReportRecorder();
            recorder.Begin("Ortysia", 1, false, 100, 10f, 5f);
            recorder.RecordUnit(ReportAction.Sold, "k", "velvet", "Velvet", 10, ReportReason.BetterPriceHere, 5);
            Func<IReadOnlyList<NearbyPrice>> scan = () => throw new NullReferenceException("Settlement.CurrentSettlement");
            int runSteps = 0;

            for (int i = 0; i < 3; i++)
            {
                guard.Run("nearby prices", () => recorder.SetNearbyPrices("k", scan()));
                runSteps++;
            }

            Assert.Equal(3, runSteps);
            Assert.True(guard.Disabled);
        }

        // ---- ReportCulture ----

        [Fact]
        public void Culture_EnglishCodesGiveEnglish_GermanCodesGiveGerman()
        {
            Assert.Equal("en", ReportCulture.FromIsoCodes(new[] { "en-GB", "en-US", "en", "eng" }).TwoLetterISOLanguageName);
            Assert.Equal("de", ReportCulture.FromIsoCodes(new[] { "de-DE", "de", "deu" }).TwoLetterISOLanguageName);
        }

        [Theory]
        [InlineData("English", "en")]
        [InlineData("Deutsch", "de")]
        [InlineData("Fran\u00e7ais", "fr")]
        [InlineData("Polski", "pl")]
        public void Culture_GameLanguageIdMapsToItsCulture(string languageId, string expected)
        {
            Assert.Equal(expected, ReportCulture.FromLanguageId(languageId).TwoLetterISOLanguageName);
        }

        [Fact]
        public void Culture_LatinAmericanSpanishIsLatinAmerican()
        {
            var culture = ReportCulture.FromLanguageId("Espa\u00f1ol (LA)");
            Assert.Equal("es-419", culture.Name);
            Assert.Equal("1,234", 1234.ToString("N0", culture));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Klingon (mod)")]
        public void Culture_UnknownGameLanguageIdIsInvariant(string languageId)
        {
            Assert.Same(System.Globalization.CultureInfo.InvariantCulture, ReportCulture.FromLanguageId(languageId));
        }

        [Fact]
        public void Culture_GermanFormatsThousandsWithADot()
        {
            var german = ReportCulture.FromIsoCodes(new[] { "de-DE" });
            Assert.Equal("1.234", 1234.ToString("N0", german));
        }

        [Fact]
        public void Culture_SkipsUnknownCodesAndFallsBackToInvariant()
        {
            Assert.Equal("de", ReportCulture.FromIsoCodes(new[] { "zzz-invalid", "", null, "de" }).TwoLetterISOLanguageName);
            Assert.Same(System.Globalization.CultureInfo.InvariantCulture, ReportCulture.FromIsoCodes(new[] { "not a culture!" }));
            Assert.Same(System.Globalization.CultureInfo.InvariantCulture, ReportCulture.FromIsoCodes(null));
            Assert.Same(System.Globalization.CultureInfo.InvariantCulture, ReportCulture.FromIsoCodes(new string[0]));
        }

        // ---- Serializer (V1, V2) ----

        private static TradeRunReport RunWith(string town, int day, float distance, string name)
        {
            var r = new TradeReportRecorder();
            r.Begin(town, day, false, 10, 1f, 2f);
            r.RecordUnit(ReportAction.Sold, "k:1", "item:id", name, 50, ReportReason.BetterPriceHere, 40);
            r.RecordKept("k:2", "iron", name, ReportReason.QuestGoods, "detail: with colon");
            r.SetNearbyPrices("k:1", new[] { new NearbyPrice("Var:cheg", 245, distance) });
            return r.Close(60, 1f, 2f, 3f, false);
        }

        [Theory]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NaN)]
        [InlineData(12.75f)]
        public void RoundTrip_OddDistancesAndColonsInNames(float distance)
        {
            var history = new TradeReportHistory();
            history.Add(RunWith("Town: A:B", 3, distance, "Sword: fine:steel"));

            TradeReportHistory copy = TradeReportHistory.Deserialize(history.Serialize());

            Assert.Single(copy.Reports);
            TradeRunReport r = copy.Reports[0];
            Assert.Equal("Town: A:B", r.Town);
            Assert.Equal("Sword: fine:steel", r.Lines[0].ItemName);
            Assert.Equal("item:id", r.Lines[0].ItemId);
            Assert.Equal("detail: with colon", r.Lines.Single(l => l.Action == ReportAction.Kept).ReasonDetail);
            NearbyPrice n = r.Lines[0].NearbyBest.Single();
            Assert.Equal("Var:cheg", n.TownName);
            Assert.Equal(distance, n.Distance);
        }

        [Fact]
        public void Deserialize_MoreThanFiveStoredRuns_KeepsTheNewestFiveInOrder()
        {
            // Stored newest first, as Serialize writes; fed directly so the history cap does not trim it first.
            var stored = Enumerable.Range(1, 8).Reverse().Select(d => RunWith("T" + d, d, 1f, "Sword")).ToList();

            TradeReportHistory copy = TradeReportHistory.Deserialize(TradeReportSerializer.Write(stored));

            Assert.Equal(new[] { 8, 7, 6, 5, 4 }, copy.Reports.Select(x => x.Day).ToArray());
        }

        [Fact]
        public void Deserialize_DamagedNonEmptyData_LogsOnce()
        {
            var log = new List<string>();
            string good = TradeReportSerializer.Write(new[] { RunWith("T", 1, 1f, "Sword") });

            Assert.Empty(TradeReportHistory.Deserialize("garbage", log.Add).Reports);
            Assert.Empty(TradeReportHistory.Deserialize(good.Substring(0, good.Length - 3), log.Add).Reports);
            Assert.Equal(2, log.Count);

            log.Clear();
            Assert.Empty(TradeReportHistory.Deserialize(null, log.Add).Reports);
            Assert.Empty(TradeReportHistory.Deserialize("", log.Add).Reports);
            Assert.Empty(TradeReportHistory.Deserialize(TradeReportSerializer.Write(new TradeRunReport[0]), log.Add).Reports);
            Assert.Empty(log);
        }
    }
}
