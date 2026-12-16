using System.Linq;
using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class TradeReportTests
    {
        private static TradeReportRecorder Begun()
        {
            var recorder = new TradeReportRecorder();
            recorder.Begin("Ortysia", 412, false, 10000, 400f, 5.6f);
            return recorder;
        }

        // ---- AC1: one line per item and action, quantity, average price, total ----

        [Fact]
        public void Recorder_AggregatesUnitsPerStackAndAction()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 210, ReportReason.ProfitTargetReached, 160);
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 214, ReportReason.ProfitTargetReached, 160);
            recorder.RecordUnit(ReportAction.Bought, "k2", "grain", "Grain", 18, ReportReason.FoodReserveRestock);
            recorder.RecordUnit(ReportAction.Bought, "k2", "grain", "Grain", 19, ReportReason.FoodReserveRestock);
            recorder.RecordUnit(ReportAction.Bought, "k2", "grain", "Grain", 20, ReportReason.FoodReserveRestock);

            TradeRunReport report = recorder.Close(10000 + 424 - 57, 410f, 600f, 5.5f, false);

            Assert.Equal(2, report.Lines.Count);
            ReportLine sold = report.Lines[0];
            Assert.Equal(ReportAction.Sold, sold.Action);
            Assert.Equal(2, sold.Quantity);
            Assert.Equal(424, sold.Total);
            Assert.Equal(212, sold.UnitPrice);
            Assert.Equal(ReportReason.ProfitTargetReached, sold.Reason);
            ReportLine bought = report.Lines[1];
            Assert.Equal(3, bought.Quantity);
            Assert.Equal(57, bought.Total);
            Assert.Equal(19, bought.UnitPrice);
            Assert.Null(bought.Profit);
        }

        [Fact]
        public void Recorder_SameItemBoughtAndSold_GivesTwoLines()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Bought, "k1", "horse", "Horse", 100, ReportReason.RidingMountForSpeed);
            recorder.RecordUnit(ReportAction.Sold, "k1", "horse", "Horse", 90, ReportReason.SpareMount);

            TradeRunReport report = recorder.Close(9990, 400f, 600f, 5.6f, false);

            Assert.Equal(2, report.Lines.Count);
        }

        [Fact]
        public void Recorder_SameItemBoughtForTwoReasons_GivesOneLinePerReason()
        {
            var recorder = Begun();
            for (int i = 0; i < 6; i++)
            {
                recorder.RecordUnit(ReportAction.Bought, "k1", "fish", "Fish", 14, ReportReason.FoodStopgap);
            }
            for (int i = 0; i < 9; i++)
            {
                recorder.RecordUnit(ReportAction.Bought, "k1", "fish", "Fish", 14, ReportReason.FoodReserveRestock);
            }

            TradeRunReport report = recorder.Close(9790, 400f, 600f, 5.6f, false);

            Assert.Equal(2, report.Lines.Count);
            Assert.Equal(6, report.Lines.Single(l => l.Reason == ReportReason.FoodStopgap).Quantity);
            Assert.Equal(9, report.Lines.Single(l => l.Reason == ReportReason.FoodReserveRestock).Quantity);
        }

        [Fact]
        public void Report_TradedGoldEqualsNetGold()
        {
            var recorder = Begun();
            int ledger = 0;
            int[] sells = { 212, 212, 140 };
            int[] buys = { 18, 18, 75 };
            foreach (int p in sells)
            {
                recorder.RecordUnit(ReportAction.Sold, "s" + p, "id", "Item", p, ReportReason.BetterPriceHere);
                ledger += p;
            }
            foreach (int p in buys)
            {
                recorder.RecordUnit(ReportAction.Bought, "b" + p, "id", "Item", p, ReportReason.ResaleProfit);
                ledger -= p;
            }

            TradeRunReport report = recorder.Close(10000 + ledger, 400f, 600f, 5.6f, false);

            Assert.Equal(ledger, report.NetGold);
            Assert.Equal(report.NetGold, report.TradedGold);
            Assert.Equal(10000, report.GoldBefore);
        }

        // ---- AC2: realised profit ----

        [Fact]
        public void Profit_IsTotalMinusPurchasePriceTimesQuantity()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.ProfitTargetReached, 160);
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.ProfitTargetReached, 160);
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 200, ReportReason.ProfitTargetReached, 160);

            TradeRunReport report = recorder.Close(10624, 400f, 600f, 5.6f, false);

            Assert.Equal(624 - 3 * 160, report.Lines[0].Profit);
            Assert.Equal(624 - 3 * 160, report.RealisedProfit);
        }

        [Fact]
        public void Profit_LossIsNegative()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "mule", "Sumpter Horse", 140, ReportReason.SpareMount, 152);

            Assert.Equal(-12, recorder.Close(10140, 400f, 600f, 5.6f, false).Lines[0].Profit);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void Profit_NullWithoutPurchaseRecord(int purchase)
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "grain", "Grain", 18, ReportReason.BetterPriceHere, purchase);

            TradeRunReport report = recorder.Close(10018, 400f, 600f, 5.6f, false);

            Assert.Null(report.Lines[0].Profit);
            Assert.Equal(0, report.RealisedProfit);
        }

        // ---- D5 a: kept lines only for rule-based holds, once per stack ----

        [Theory]
        [InlineData(ReportReason.BetterMarketNearby)]
        [InlineData(ReportReason.BelowPurchasePrice)]
        [InlineData(ReportReason.QuestGoods)]
        [InlineData(ReportReason.FoodReserve)]
        [InlineData(ReportReason.NeededForUpgradesOrSpeed)]
        [InlineData(ReportReason.NeededForCargo)]
        [InlineData(ReportReason.NeededForHerd)]
        [InlineData(ReportReason.Locked)]
        [InlineData(ReportReason.PlayerCrafted)]
        public void Kept_RecordedForRuleBasedHolds(ReportReason reason)
        {
            var recorder = Begun();

            Assert.True(recorder.RecordKept("k1", "id", "Item", reason, null));
            Assert.Single(recorder.Close(10000, 400f, 600f, 5.6f, false).Lines);
        }

        [Theory]
        [InlineData(ReportReason.CategoryNotTraded)]
        [InlineData(ReportReason.OutOfStock)]
        [InlineData(ReportReason.AlreadyTraded)]
        [InlineData(ReportReason.PriceTooLow)]
        [InlineData(ReportReason.GearAboveTierLimit)]
        [InlineData(ReportReason.None)]
        public void Kept_NotRecordedForSettingsOrMarketOutcomes(ReportReason reason)
        {
            var recorder = Begun();

            Assert.False(recorder.RecordKept("k1", "id", "Item", reason, null));
            Assert.Empty(recorder.Close(10000, 400f, 600f, 5.6f, false).Lines);
        }

        [Fact]
        public void Kept_OncePerStack_FirstReasonWins()
        {
            var recorder = Begun();
            recorder.RecordKept("k1", "velvet", "Velvet", ReportReason.BetterMarketNearby, "Varcheg");

            Assert.False(recorder.RecordKept("k1", "velvet", "Velvet", ReportReason.BelowPurchasePrice, null));
            TradeRunReport report = recorder.Close(10000, 400f, 600f, 5.6f, false);
            Assert.Single(report.Lines);
            Assert.Equal(ReportReason.BetterMarketNearby, report.Lines[0].Reason);
            Assert.Equal("Varcheg", report.Lines[0].ReasonDetail);
            Assert.Equal(0, report.Lines[0].Total);
        }

        [Fact]
        public void Stored_ReplacesTheKeptLineOfTheStack()
        {
            var recorder = Begun();
            recorder.RecordKept("k1", "velvet", "Velvet", ReportReason.BelowPurchasePrice, null);
            recorder.RecordStored("k1", "velvet", "Velvet", 4, ReportReason.OverCargoQuota);

            TradeRunReport report = recorder.Close(10000, 380f, 600f, 5.7f, false);

            Assert.Single(report.Lines);
            Assert.Equal(ReportAction.Stored, report.Lines[0].Action);
            Assert.Equal(4, report.Lines[0].Quantity);
            Assert.Equal(0, report.TradedGold);
        }

        // ---- D3 b: best three nearby prices ----

        [Fact]
        public void Nearby_BestThreeByPriceThenDistance_OnSoldAndKeptLines()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.BetterPriceHere);
            recorder.RecordKept("k1", "velvet", "Velvet", ReportReason.BelowPurchasePrice, null);
            Assert.True(recorder.NeedsNearbyPrices("k1"));

            recorder.SetNearbyPrices("k1", new[]
            {
                new NearbyPrice("A", 200, 10f), new NearbyPrice("B", 245, 30f), new NearbyPrice("C", 230, 5f),
                new NearbyPrice("D", 245, 12f), new NearbyPrice("E", 0, 1f)
            });

            Assert.False(recorder.NeedsNearbyPrices("k1"));
            TradeRunReport report = recorder.Close(10212, 400f, 600f, 5.6f, false);
            foreach (ReportLine line in report.Lines)
            {
                Assert.Equal(new[] { "D", "B", "C" }, line.NearbyBest.Select(n => n.TownName).ToArray());
            }
        }

        [Fact]
        public void Nearby_NotNeededForBoughtOrUnknownStacks()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Bought, "k1", "grain", "Grain", 18, ReportReason.ResaleProfit);

            Assert.False(recorder.NeedsNearbyPrices("k1"));
            Assert.False(recorder.NeedsNearbyPrices("unknown"));
        }

        // ---- Aborted run ----

        [Fact]
        public void Close_AbortedRunKeepsWhatWasBooked()
        {
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.BetterPriceHere);

            TradeRunReport report = recorder.Close(10212, 400f, 600f, 5.6f, true);

            Assert.True(report.Aborted);
            Assert.Single(report.Lines);
            Assert.False(recorder.IsRecording);
        }

        [Fact]
        public void Recorder_IgnoresBookingsOutsideARun()
        {
            var recorder = new TradeReportRecorder();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.BetterPriceHere);

            Assert.Null(recorder.Close(0, 0f, 0f, 0f, false));
        }

        [Fact]
        public void Recorder_NextRunStartsEmpty()
        {
            var recorder = Begun();
            recorder.RecordKept("k1", "velvet", "Velvet", ReportReason.Locked, null);
            recorder.Close(10000, 400f, 600f, 5.6f, false);

            recorder.Begin("Varcheg", 413, true, 10000, 400f, 5.6f);
            TradeRunReport second = recorder.Close(10000, 400f, 600f, 5.6f, false);

            Assert.Empty(second.Lines);
            Assert.True(second.AtSea);
        }

        // ---- D2 b: history of five, newest first ----

        [Fact]
        public void History_KeepsTheLastFiveNewestFirst()
        {
            var history = new TradeReportHistory();
            for (int day = 1; day <= 7; day++)
            {
                var recorder = new TradeReportRecorder();
                recorder.Begin("Town", day, false, 0, 0f, 0f);
                recorder.RecordUnit(ReportAction.Sold, "k", "velvet", "Velvet", 10, ReportReason.BetterPriceHere);
                history.Add(recorder.Close(0, 0f, 0f, 0f, false));
            }
            history.Add(null);

            Assert.Equal(new[] { 7, 6, 5, 4, 3 }, history.Reports.Select(r => r.Day).ToArray());
        }

        // ---- A2: empty runs stay out of the history ----

        [Fact]
        public void History_IgnoresARunWithoutLinesEvenWhenAborted_ButKeepsAnAbortedOneWithLines()
        {
            var history = new TradeReportHistory();
            var recorder = Begun();
            history.Add(recorder.Close(10000, 400f, 600f, 5.6f, false));
            Assert.Empty(history.Reports);

            recorder = Begun();
            history.Add(recorder.Close(10000, 400f, 600f, 5.6f, true));
            Assert.Empty(history.Reports);

            recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "sword", "Sword", 100, ReportReason.ResaleProfit, 80);
            history.Add(recorder.Close(10100, 400f, 600f, 5.6f, true));
            Assert.Single(history.Reports);
            Assert.True(history.Reports[0].Aborted);
        }

        // ---- A1: smithing reserves are reported as kept ----

        [Theory]
        [InlineData(ReportReason.SmeltFodder)]
        [InlineData(ReportReason.HardwoodReserve)]
        public void Recorder_ReportsSmithingReservesAsKept(ReportReason reason)
        {
            var recorder = Begun();
            Assert.True(recorder.RecordKept("k1", "sword", "Sword", reason, null));
            Assert.Single(recorder.Close(10000, 400f, 600f, 5.6f, false).Lines);
        }

        // ---- Persistence ----

        [Fact]
        public void LivestockForTrade_RoundTripsThroughTheHistory()
        {
            var history = new TradeReportHistory();
            var recorder = new TradeReportRecorder();
            recorder.Begin("Town", 5, false, 1000, 10f, 5f);
            recorder.RecordUnit(ReportAction.Bought, "k1", "cow", "Cow", 80, ReportReason.LivestockForTrade);
            history.Add(recorder.Close(920, 10f, 100f, 5f, false));

            TradeReportHistory copy = TradeReportHistory.Deserialize(history.Serialize());

            Assert.Equal(ReportReason.LivestockForTrade, copy.Reports[0].Lines[0].Reason);
            Assert.Equal("{=AutoTrader_Report_Reason_LivestockForTrade}Livestock for resale",
                ReportTexts.ReasonText(ReportReason.LivestockForTrade));
        }

        [Fact]
        public void Serialize_RoundTripKeepsEverything()
        {
            var history = new TradeReportHistory();
            var recorder = new TradeReportRecorder();
            recorder.Begin("Ort:ysia \"Port\" | 12:3", 412, true, 10000, 412.5f, 5.6f);
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Samt 'fein' äöü 丝 🐎", 212, ReportReason.ProfitTargetReached, 160);
            recorder.RecordKept("k2", "grain", "Grain\nwith newline", ReportReason.QuestGoods, "Quest: \"Bring 5:3|x\"");
            recorder.SetNearbyPrices("k1", new[] { new NearbyPrice("Var:cheg", 245, 12.75f) });
            recorder.RecordStored("k3", "", "", 2, ReportReason.MerchantOutOfGold);
            history.Add(recorder.Close(10212, 538.25f, 600f, 5.3f, true));
            recorder.Begin("", 1, false, 0, 0f, 0f);
            recorder.RecordUnit(ReportAction.Bought, "k", "grain", "Grain", 10, ReportReason.FoodReserveRestock);
            history.Add(recorder.Close(-10, 0f, 0f, 0f, false));

            TradeReportHistory copy = TradeReportHistory.Deserialize(history.Serialize());

            Assert.Equal(2, copy.Reports.Count);
            Assert.Equal(1, copy.Reports[0].Day);
            TradeRunReport r = copy.Reports[1];
            TradeRunReport o = history.Reports[1];
            Assert.Equal(o.Town, r.Town);
            Assert.Equal(412, r.Day);
            Assert.True(r.AtSea);
            Assert.True(r.Aborted);
            Assert.Equal(10000, r.GoldBefore);
            Assert.Equal(10212, r.GoldAfter);
            Assert.Equal(412.5f, r.WeightBefore);
            Assert.Equal(538.25f, r.WeightAfter);
            Assert.Equal(600f, r.Capacity);
            Assert.Equal(5.6f, r.SpeedBefore);
            Assert.Equal(5.3f, r.SpeedAfter);
            Assert.Equal(o.Lines.Count, r.Lines.Count);
            for (int i = 0; i < o.Lines.Count; i++)
            {
                Assert.Equal(o.Lines[i].ItemId, r.Lines[i].ItemId);
                Assert.Equal(o.Lines[i].ItemName, r.Lines[i].ItemName);
                Assert.Equal(o.Lines[i].Action, r.Lines[i].Action);
                Assert.Equal(o.Lines[i].Quantity, r.Lines[i].Quantity);
                Assert.Equal(o.Lines[i].Total, r.Lines[i].Total);
                Assert.Equal(o.Lines[i].Profit, r.Lines[i].Profit);
                Assert.Equal(o.Lines[i].Reason, r.Lines[i].Reason);
                Assert.Equal(o.Lines[i].ReasonDetail, r.Lines[i].ReasonDetail);
                Assert.Equal(o.Lines[i].NearbyBest.ToArray(), r.Lines[i].NearbyBest.ToArray());
            }
            Assert.Equal(52, r.Lines[0].Profit);
            Assert.Null(r.Lines[1].Profit);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("4:ATR1")]
        [InlineData("4:ATR11:1")]
        [InlineData("4:ATR99:999999999")]
        [InlineData("4:ATR12:-1")]
        [InlineData("4:XXXX1:0")]
        [InlineData("4:ATR11:0trailing")]
        [InlineData("4:ATR11:1500:x")]
        [InlineData("99999999999:x")]
        public void Deserialize_GarbageGivesEmptyHistory(string data)
        {
            Assert.Empty(TradeReportHistory.Deserialize(data).Reports);
        }

        [Fact]
        public void Deserialize_TruncatedDataGivesEmptyHistory()
        {
            var history = new TradeReportHistory();
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.BetterPriceHere, 160);
            history.Add(recorder.Close(10212, 400f, 600f, 5.6f, false));
            string data = history.Serialize();

            for (int cut = 0; cut < data.Length; cut++)
            {
                Assert.Empty(TradeReportHistory.Deserialize(data.Substring(0, cut)).Reports);
            }
        }

        [Fact]
        public void Deserialize_UnknownReasonFallsBackToNone()
        {
            var history = new TradeReportHistory();
            var recorder = Begun();
            recorder.RecordUnit(ReportAction.Sold, "k1", "velvet", "Velvet", 212, ReportReason.BetterPriceHere);
            history.Add(recorder.Close(10212, 400f, 600f, 5.6f, false));
            string data = history.Serialize().Replace("15:BetterPriceHere", "12:FutureReason");

            TradeReportHistory copy = TradeReportHistory.Deserialize(data);

            Assert.Equal(ReportReason.None, copy.Reports[0].Lines[0].Reason);
        }

        // ---- Reason codes next to the existing strings ----

        [Fact]
        public void SellRules_PriceReason_ProfitTargetOrBetterPriceHere()
        {
            ReportReason reason;
            Assert.True(SellRules.PriceAllowsSale(true, 125, 100f, 100, 0, 125, out reason));
            Assert.Equal(ReportReason.ProfitTargetReached, reason);
            Assert.True(SellRules.PriceAllowsSale(true, 130, 100f, 0, 0, 125, out reason));
            Assert.Equal(ReportReason.BetterPriceHere, reason);
            Assert.True(SellRules.PriceAllowsSale(false, 110, 100f, 200, 110, 125, out reason));
            Assert.Equal(ReportReason.BetterPriceHere, reason);
            Assert.False(SellRules.PriceAllowsSale(false, 100, 100f, 0, 110, 125, out reason));
            Assert.Equal(ReportReason.None, reason);
        }

        [Fact]
        public void ItemFilter_CodesNextToReasons()
        {
            var s = new FilterSettings(false, true, true, false, true, false, true, true, true);
            string reason;
            ReportReason code;

            Assert.True(ItemFilter.IsFiltered(new FilterItem(5, true, false, false, false, false, false, false, true, false), s, false, out reason, out code));
            Assert.Equal("locked in the inventory", reason);
            Assert.Equal(ReportReason.Locked, code);

            Assert.True(ItemFilter.IsFiltered(new FilterItem(5, false, false, false, false, false, false, false, true, false, "Bring grain"), s, false, out reason, out code));
            Assert.Equal(ReportReason.QuestGoods, code);

            Assert.True(ItemFilter.IsFiltered(new FilterItem(5, false, false, false, false, true, false, false, false, false), s, false, out reason, out code));
            Assert.Equal("armor not traded", reason);
            Assert.Equal(ReportReason.CategoryNotTraded, code);

            Assert.False(ItemFilter.IsFiltered(new FilterItem(5, false, false, false, false, false, false, false, true, false), s, false, out reason, out code));
            Assert.Equal(ReportReason.None, code);
        }

        [Fact]
        public void Gates_CarryCodes()
        {
            var sell = new SellSettings(3, true, false, 0, 0, 0, true, false, 0, 10, 3, 1.0, 50, 50, false);
            var horse = new ItemView(100, 1, 1, false, false, false, 0, false, true, false, false, false, false, false, false);
            Assert.Equal(ReportReason.SpareMount, SellGate.Evaluate(horse, sell, new SellBudgets(1, 0, 0, 0, 0)).Code);
            Assert.Equal(ReportReason.NeededForUpgradesOrSpeed, SellGate.Evaluate(horse, sell, new SellBudgets(0, 0, 0, 0, 0)).Code);

            var buy = new BuySettings(true, true, false, false, false, false, 0, 0, 0, 0, true, 1, 1, 5, 14, false, 1.0, true, 50, 50);
            Assert.Equal(ReportReason.RidingMountForSpeed, BuyGate.Evaluate(horse, buy, new BuyBudgets(1, 0), 0).Code);
            Assert.Equal(ReportReason.None, BuyGate.Evaluate(horse, buy, new BuyBudgets(0, 0), 0).Code);
        }

        [Theory]
        [InlineData("imperial_sword", null, false)]
        [InlineData("a:b|c", "fine", true)]
        [InlineData("", "", false)]
        public void StackKey_ItemIdOfReadsTheItemBack(string itemId, string modifier, bool quest)
        {
            Assert.Equal(itemId, StackKey.ItemIdOf(StackKey.Of(itemId, modifier, quest)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("x:abc")]
        [InlineData("9:abc")]
        [InlineData(":abc")]
        public void StackKey_ItemIdOfMalformedIsNull(string key)
        {
            Assert.Null(StackKey.ItemIdOf(key));
        }
    }
}
