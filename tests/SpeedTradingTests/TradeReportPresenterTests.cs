using System;
using System.Globalization;
using System.Linq;
using AutoTrader.Report;
using Xunit;

namespace SpeedTradingTests
{
    public class TradeReportPresenterTests
    {
        private static readonly CultureInfo En = new CultureInfo("en-US");

        private static TradeReportRecorder Begun(float before = 400f, float speed = 5.6f)
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Ortysia", 412, false, 10000, before, speed);
            return recorder;
        }

        private static TradeReportView Present(TradeRunReport report, int index = 1, int count = 1)
        {
            return TradeReportPresenter.Present(report, index, count, En);
        }

        // A run with a profitable sale, a sale without record, a purchase, a kept and a stored line.
        private static TradeRunReport SampleRun()
        {
            var r = Begun();
            for (int i = 0; i < 6; i++)
                r.RecordUnit(ReportAction.Sold, "v", "velvet", "Velvet", 212, ReportReason.ProfitTargetReached, 160);
            r.RecordUnit(ReportAction.Sold, "g", "grain", "Grain", 18, ReportReason.BetterPriceHere, 0);
            r.RecordUnit(ReportAction.Bought, "h", "horse", "Sumpter Horse", 140, ReportReason.PackAnimalForCargo);
            r.RecordKept("q", "iron", "Iron", ReportReason.QuestGoods, "Bring iron");
            r.RecordStored("s", "silk", "Silk", 3, ReportReason.MerchantOutOfGold);
            r.SetNearbyPrices("v", new[]
            {
                new NearbyPrice("Rhotae", 230, 20f),
                new NearbyPrice("Varcheg", 245, 12f),
                new NearbyPrice("Far", 300, 40f)
            });
            return r.Close(10000 + 1272 + 18 - 140, 538.4f, 600f, 5.3f, false);
        }

        // ---- Formatting ----

        [Theory]
        [InlineData(1240, "+1,240", ReportStatus.Positive)]
        [InlineData(-45, "-45", ReportStatus.Negative)]
        [InlineData(0, "0", ReportStatus.Neutral)]
        [InlineData(-1234567, "-1,234,567", ReportStatus.Negative)]
        public void Signed_UsesSeparatorsAndSigns(int value, string text, ReportStatus status)
        {
            ReportValue v = TradeReportPresenter.Signed(value, En);
            Assert.Equal(text, v.Text);
            Assert.Equal(status, v.Status);
        }

        [Fact]
        public void Signed_UsesAnAsciiMinusInAnyCulture()
        {
            // sv-SE writes the negative sign as U+2212.
            Assert.Equal("-45", TradeReportPresenter.Signed(-45, new CultureInfo("sv-SE")).Text);
        }

        [Fact]
        public void Signed_UsesTheCulturesSeparator()
        {
            Assert.Equal("+1.240", TradeReportPresenter.Signed(1240, new CultureInfo("de-DE")).Text);
        }

        [Theory]
        [InlineData(1.0f, 6.3f, "en-US", "+5.3")]
        [InlineData(1.0f, 6.3f, "de-DE", "+5,3")]
        [InlineData(5.64f, 5.61f, "en-US", "0.0")]
        [InlineData(6.0f, 4.5f, "sv-SE", "-1,5")]
        public void SpeedDelta_IsSignedOnTheShownDecimals(float before, float after, string culture, string expected)
        {
            Assert.Equal(expected, TradeReportPresenter.SpeedDelta(before, after, new CultureInfo(culture)));
        }

        [Fact]
        public void Summary_FormatsGoldCargoAndSpeed()
        {
            TradeReportView v = Present(SampleRun(), 2, 5);

            Assert.Equal("+1,150", v.NetGold.Text);
            Assert.Equal(ReportStatus.Positive, v.NetGold.Status);
            Assert.Equal("400", v.CargoBeforeText);
            Assert.Equal("538", v.CargoAfterText);
            Assert.Equal("600", v.CapacityText);
            Assert.Equal(538.4f / 600f, v.CargoFillRatio, 3);
            Assert.False(v.CargoOverCapacity);
            Assert.Equal("5.6", v.SpeedBeforeText);
            Assert.Equal("5.3", v.SpeedAfterText);
            Assert.Equal(ReportStatus.Negative, v.SpeedStatus);
            // Colour is never the only signal (rubric 6): the change carries its sign.
            Assert.Equal("-0.3", v.SpeedDeltaText);
            Assert.Equal("Ortysia", v.Town);
            Assert.Equal(412, v.Day);
            Assert.Equal(2, v.RunIndex);
            Assert.Equal(5, v.RunCount);
        }

        [Fact]
        public void Summary_RealisedProfitSumsOnlyKnownProfits()
        {
            // velvet: 6 x 212 - 6 x 160 = 312; grain has no record.
            ReportValue profit = Present(SampleRun()).RealisedProfit;
            Assert.Equal("+312", profit.Text);
            Assert.Equal(ReportStatus.Positive, profit.Status);
        }

        [Fact]
        public void Summary_RealisedProfitIsADashWithoutAnyKnownProfit()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Bought, "g", "grain", "Grain", 18, ReportReason.FoodReserveRestock);
            ReportValue profit = Present(r.Close(9982, 410f, 600f, 5.5f, false)).RealisedProfit;
            Assert.Equal("-", profit.Text);
            Assert.Equal(ReportStatus.Neutral, profit.Status);
        }

        [Fact]
        public void Cargo_OverCapacityIsFlaggedAndTheBarStaysFull()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Bought, "g", "grain", "Grain", 18, ReportReason.FoodReserveRestock);
            TradeReportView v = Present(r.Close(9982, 660f, 600f, 4.0f, false));

            Assert.True(v.CargoOverCapacity);
            Assert.Equal(1.1f, v.CargoFillRatio, 3);
            Assert.Equal(1f, v.CargoBarFill);
            Assert.Equal(ReportStatus.Negative, v.SpeedStatus);
        }

        [Fact]
        public void Cargo_WithoutCapacityHasNoRatio()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Bought, "g", "grain", "Grain", 18, ReportReason.FoodReserveRestock);
            TradeReportView v = Present(r.Close(9982, 0f, 0f, 5.6f, false));
            Assert.Equal(0f, v.CargoFillRatio);
            Assert.Equal(ReportStatus.Neutral, v.SpeedStatus);
        }

        // ---- Tabs ----

        [Fact]
        public void Tabs_HoldTheLinesOfTheirAction()
        {
            TradeReportView v = Present(SampleRun());

            Assert.Equal(new[] { "velvet", "grain" }, v.Sold.Select(x => x.ItemId).ToArray());
            Assert.Equal(new[] { "horse" }, v.Bought.Select(x => x.ItemId).ToArray());
            Assert.Equal(2, v.Kept.Count);
        }

        [Fact]
        public void KeptTab_ListsKeptThenStoredLines()
        {
            TradeReportView v = Present(SampleRun());

            Assert.Equal(new[] { ReportAction.Kept, ReportAction.Stored }, v.Kept.Select(x => x.Action).ToArray());
            ReportRowView stored = v.Kept[1];
            Assert.Equal("3", stored.QuantityText);
            Assert.Equal("-", stored.UnitPriceText);
            Assert.Equal("-", stored.TotalText);
            Assert.Equal("-", v.Kept[0].QuantityText);
        }

        [Fact]
        public void Rows_FormatQuantityPriceTotalAndProfit()
        {
            ReportRowView velvet = Present(SampleRun()).Sold[0];

            Assert.Equal("Velvet", velvet.ItemName);
            Assert.Equal("6", velvet.QuantityText);
            Assert.Equal("212", velvet.UnitPriceText);
            Assert.Equal("1,272", velvet.TotalText);
            Assert.Equal("+312", velvet.Profit.Text);
            Assert.Equal(ReportStatus.Positive, velvet.Profit.Status);
            Assert.False(velvet.ProfitUnknown);
        }

        [Fact]
        public void Rows_LossShowsAMinusSign()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Sold, "m", "mule", "Mule", 128, ReportReason.SpareMount, 140);
            ReportRowView row = Present(r.Close(10128, 400f, 600f, 5.6f, false)).Sold[0];
            Assert.Equal("-12", row.Profit.Text);
            Assert.Equal(ReportStatus.Negative, row.Profit.Status);
        }

        [Fact]
        public void Rows_SoldWithoutRecordShowADashAndTheHint()
        {
            ReportRowView grain = Present(SampleRun()).Sold[1];

            Assert.Equal("-", grain.Profit.Text);
            Assert.Equal(ReportStatus.Neutral, grain.Profit.Status);
            Assert.True(grain.ProfitUnknown);
        }

        [Fact]
        public void Rows_BoughtHasNoProfitAndNoHint()
        {
            ReportRowView horse = Present(SampleRun()).Bought[0];
            Assert.Equal("-", horse.Profit.Text);
            Assert.False(horse.ProfitUnknown);
        }

        [Fact]
        public void Rows_CarryReasonKeyAndDetail()
        {
            ReportRowView kept = Present(SampleRun()).Kept[0];
            Assert.Equal(ReportTexts.ReasonText(ReportReason.QuestGoods), kept.ReasonKey);
            Assert.Equal("Bring iron", kept.ReasonDetail);
            Assert.Null(Present(SampleRun()).Sold[0].ReasonDetail);
        }

        [Fact]
        public void Hint_NearbyPricesAreOrderedByDistanceWithoutADistanceFigure()
        {
            Assert.Equal("Varcheg 245, Rhotae 230, Far 300", Present(SampleRun()).Sold[0].NearbyList);
            Assert.Null(Present(SampleRun()).Sold[1].NearbyList);
        }

        // ---- Empty and aborted ----

        [Fact]
        public void EmptyState_ForNoReportAndExplicitly()
        {
            Assert.True(TradeReportPresenter.PresentEmpty().IsEmpty);
            TradeReportView none = TradeReportPresenter.Present(null, 0, 0, En);
            Assert.True(none.IsEmpty);
            Assert.Empty(none.Bought);
            Assert.False(Present(SampleRun()).IsEmpty);
        }

        [Fact]
        public void AbortedRun_IsMarkedAndKeepsItsLines()
        {
            var r = Begun();
            r.RecordUnit(ReportAction.Bought, "g", "grain", "Grain", 18, ReportReason.FoodReserveRestock);
            TradeReportView v = Present(r.Close(9982, 410f, 600f, 5.5f, true));
            Assert.True(v.Aborted);
            Assert.Single(v.Bought);
            Assert.False(Present(SampleRun()).Aborted);
        }

        [Fact]
        public void RunWithoutLines_HasEmptyTabsButNoCrash()
        {
            TradeReportView v = Present(Begun().Close(10000, 400f, 600f, 5.6f, true));
            Assert.Empty(v.Bought);
            Assert.Empty(v.Sold);
            Assert.Empty(v.Kept);
            Assert.Equal("0", v.NetGold.Text);
        }

        // ---- Wording ----

        [Fact]
        public void EveryReasonThatCanReachAReportLineHasWording()
        {
            var missing = Enum.GetValues(typeof(ReportReason)).Cast<ReportReason>()
                .Where(r => r != ReportReason.None)
                .Where(r => ReportReasons.IsReportedKeep(r) || !IsKeptOnlyUnreported(r))
                .Where(r => ReportTexts.ReasonText(r) == null)
                .ToArray();
            Assert.True(missing.Length == 0, "no wording for: " + string.Join(", ", missing));
        }

        // The reasons of the not-reported keeps never become a line (RecordKept drops them).
        private static bool IsKeptOnlyUnreported(ReportReason r)
        {
            switch (r)
            {
                case ReportReason.CategoryNotTraded:
                case ReportReason.GearAboveTierLimit:
                case ReportReason.PackAnimalsProtected:
                case ReportReason.MountTooValuable:
                case ReportReason.PriceTooLow:
                case ReportReason.OutOfStock:
                case ReportReason.AlreadyTraded:
                    return true;
                default:
                    return false;
            }
        }

        [Fact]
        public void ReasonKeysFollowTheNamingScheme()
        {
            foreach (ReportReason r in Enum.GetValues(typeof(ReportReason)))
            {
                string text = ReportTexts.ReasonText(r);
                if (text != null)
                    Assert.StartsWith("{=AutoTrader_Report_Reason_" + r + "}", text);
            }
            Assert.Null(ReportTexts.ReasonText(ReportReason.None));
        }

        [Fact]
        public void StatusColoursAreTheRubricValues()
        {
            Assert.Equal("#61BF55", ReportColors.For(ReportStatus.Positive));
            Assert.Equal("#F44242", ReportColors.For(ReportStatus.Negative));
            Assert.Equal("#F4E1C4", ReportColors.For(ReportStatus.Neutral));
        }
    }
}
