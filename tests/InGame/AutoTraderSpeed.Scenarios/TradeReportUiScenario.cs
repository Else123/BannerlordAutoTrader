using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml;
using AutoTrader;
using AutoTrader.Report;
using AutoTrader.UI;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.trade-report-ui (docs/SPEC-TRADE-REPORT-UI.md, AC1-AC4, AC6-AC9, decisions A5 and A8): the trade
    /// report window in a real campaign. One town visit, five phases: (1) the empty state, opened the way the player
    /// does it (the "autotrader_town_report" menu option), with campaign time stopped and restored; (2) a Cancelled
    /// trade screen adds no history entry and opens no window (A8), and no window is open while the trade screen is
    /// up; (3) a Done trade screen adds one entry and opens the window by itself, whose figures are compared with the
    /// log summary line, the hero's gold, the party's cargo and speed, and whose view model rows, tabs and texts are
    /// compared with the report lines; (4) the same window in German (title text from the deployed XML); (5) closing
    /// through the Done command removes the layer, restores the time mode and leaves the town menu active.
    /// The report history is emptied for phase 1 and put back (same objects) at the end; MCM values, gold, items,
    /// purchase records, the town, the language and an open window are restored in finally. The campaign is never
    /// saved, so the save and load of the history (AC5) is not covered here. Screenshots are taken through
    /// <c>ctx.Screenshot(name)</c> when the harness has it (found by reflection), else only logged as skipped.
    /// </summary>
    public sealed class TradeReportUiScenario : IScenario
    {
        private const string TownOptionId = "autotrader_town";
        private const string ReportOptionId = "autotrader_town_report";
        private const int PlayerGold = 50000;
        private const string SurplusItemId = "pottery";
        private const int SurplusCount = 30;
        private const int FixedThresholdsIndex = 1;
        private const int BuyThreshold = 90;
        private const int SellThreshold = 0; // see TownTradeScenario: every good with a positive price factor is sold
        private const int SeededAveragePrice = 1; // a purchase record for the surplus, so its sold row has a profit

        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;

        // The window needs three stable frames after the trade screen is gone, plus a few for the layer to draw.
        private const int SettleTicks = 5;
        private const double OpenTimeoutSeconds = 10;
        private const double WindowTimeoutSeconds = 10;
        private const double LoadingTimeoutSeconds = 60;
        private const double FloatTolerance = 0.05;

        private const string CrashLogMarker = "Something terrible happened";
        private const string GermanId = "Deutsch";
        private const string TitleKey = "AutoTrader_Report_Title";
        private const string EnglishTitle = "Trade report"; // the English literal of ReportTexts.Title

        private static readonly Regex SummaryLine = new Regex(
            @"AutoTrader: sold (\d+), bought (\d+) items, net ([+-]?\d+) gold", RegexOptions.CultureInvariant);

        public string Id => "autotrader.trade-report-ui";

        private sealed class TradeRun
        {
            public bool Opened;
            public long LogOffset;
            public int GoldBefore;
        }

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            // The scenario can start while the campaign's loading window is still up (rig job 20261215-102453-7a19:
            // the first screenshot showed the loading screen). Test the window on the real map, like the player sees it.
            yield return ScenarioStep.Until(() => !TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive, LoadingTimeoutSeconds,
                "loading window gone");
            ctx.Check("setup.loading-done", !TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive, "loading window gone",
                TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive ? "still active" : "gone");

            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            if (settings == null)
            {
                yield break;
            }

            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");
            if (trade == null)
            {
                yield break;
            }

            // The history list itself (TradeBehavior hands out its own List as IReadOnlyList): it is emptied for the
            // empty state and refilled from this copy at the end.
            List<TradeRunReport> history = trade.TradeReports as List<TradeRunReport>;
            ctx.Check("setup.history-list", history != null, "TradeReports is the behavior's List<TradeRunReport>",
                history != null ? "ok" : trade.TradeReports.GetType().FullName);
            if (history == null)
            {
                yield break;
            }

            ItemObject surplus = MBObjectManager.Instance.GetObject<ItemObject>(SurplusItemId);
            ctx.Check("setup.surplus", surplus != null, SurplusItemId + " exists", surplus != null ? "ok" : "not found");
            if (surplus == null)
            {
                yield break;
            }

            string originalLanguage = MBTextManager.ActiveTextLanguage;
            bool germanInstalled = MBTextManager.LanguageExistsInCurrentConfiguration(GermanId, true);
            Dictionary<string, string> german = germanInstalled ? ReadGermanXml(ctx) : null;
            string germanTitle = null;
            bool germanReady = german != null && german.TryGetValue(TitleKey, out germanTitle) && !string.IsNullOrEmpty(germanTitle);
            ctx.Check("setup.german-ready", germanReady, "language '" + GermanId + "' registered and " + TitleKey + " in the deployed XML",
                germanReady ? "ok" : (germanInstalled ? "XML or key missing" : "language missing"));

            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            if (town == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            ctx.Log("trade town " + town.StringId + " (gold " + town.Town.Gold + ")");
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);
            List<TradeRunReport> savedHistory = new List<TradeRunReport>(history);

            int originalPricing = settings.PricingMode.SelectedIndex;
            int originalBuy = settings.BuyThreshold;
            int originalSell = settings.SellThreshold;
            bool originalDebug = settings.DebugMode;
            bool originalNoLoss = settings.NoLossSales;
            bool originalShowReport = settings.ShowTradeReport;
            int originalMinProfitGold = settings.MinResaleProfitGold;
            int originalMinProfitPercent = settings.MinResaleProfitPercent;
            bool languageChanged = false;
            try
            {
                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.BuyThreshold = BuyThreshold;
                settings.SellThreshold = SellThreshold;
                settings.DebugMode = true;
                settings.NoLossSales = false;
                settings.ShowTradeReport = true;
                // The minimum resale profit would skip small stacks; the report window is checked with bought rows.
                settings.MinResaleProfitGold = 0;
                settings.MinResaleProfitPercent = 0;
                AutoTraderMcmSettings.Apply();
                ctx.Check("setup.show-report", AutoTraderConfig.ShowTradeReport && AutoTraderConfig.SellThresholdValue == SellThreshold
                    && !AutoTraderConfig.SimpleTradingAI,
                    "ShowTradeReport on, fixed thresholds, sell threshold " + SellThreshold,
                    "show " + AutoTraderConfig.ShowTradeReport + ", " + (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds")
                    + ", sell " + AutoTraderConfig.SellThresholdValue);

                Hero.MainHero.ChangeHeroGold(PlayerGold - Hero.MainHero.Gold);
                MobileParty.MainParty.ItemRoster.AddToCounts(surplus, SurplusCount);

                // Vanilla purchase record for the surplus (restored by the backup), so its sold row carries a profit.
                string recordProblem;
                PurchaseRecords records = PurchaseRecords.Open(out recordProblem);
                if (records != null)
                {
                    records.Set(surplus, SeededAveragePrice, SurplusCount);
                }
                ctx.Check("setup.purchase-record", records != null, "purchase record of " + SurplusItemId + " seeded",
                    records != null ? "seeded, average " + SeededAveragePrice : recordProblem);

                // Earlier scenarios of the same suite run trades with Done; their report auto-opens on the map and
                // nobody closes it (rig job 20261215-095345-4e52). Start from a closed window and no pending request,
                // else Open() keeps the old view model and the time lock is restored to the earlier window's state.
                bool leftOpen = TradeReportScreen.IsOpen;
                TradeReportScreen.CancelRequest();
                if (leftOpen)
                {
                    TradeReportScreen.Close();
                    ctx.Log("closed a report window left open by an earlier scenario");
                }
                ctx.Check("setup.no-window", !TradeReportScreen.IsOpen && TradeReportScreen.ViewModel == null,
                    "no report window and no pending request before the test", (leftOpen ? "was open, " : "") + (TradeReportScreen.IsOpen ? "still open" : "closed"));

                history.Clear();
                ctx.Check("setup.history-empty", trade.TradeReports.Count == 0, "history emptied for the empty state",
                    trade.TradeReports.Count + " entries");

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                MenuContext menu;
                GameMenuOption tradeOption = FindOption(TownOptionId, out menu);
                ctx.Check("menu.option-present", tradeOption != null, TownOptionId + " in menu '" + CurrentMenuId() + "'",
                    tradeOption != null ? "ok" : "missing");
                GameMenuOption reportOption = FindOption(ReportOptionId, out menu);
                ctx.Check("menu.report-option-present", reportOption != null, ReportOptionId + " in menu '" + CurrentMenuId() + "'",
                    reportOption != null ? "ok" : "missing");
                if (reportOption == null)
                {
                    yield break;
                }

                // ---- 1. empty state, opened like the player does ----
                CampaignTimeControlMode modeBefore = Campaign.Current.TimeControlMode;
                bool lockBefore = Campaign.Current.TimeControlModeLock;
                ctx.Log("time control before opening: " + modeBefore + ", lock " + lockBefore);

                bool ran = OpenViaMenu(ctx, ReportOptionId);
                TradeReportVM vm = TradeReportScreen.ViewModel;
                ctx.Check("empty.opened", ran && TradeReportScreen.IsOpen && vm != null, "report window open after the menu option",
                    ran ? (TradeReportScreen.IsOpen ? "open, view model " + (vm != null ? "present" : "null") : "not open") : "option missing");
                if (vm == null)
                {
                    yield break;
                }

                string expectedEmpty = new TextObject(ReportTexts.EmptyState).ToString();
                ctx.Check("empty.state", vm.IsEmpty && !vm.HasRuns && vm.Rows.Count == 0 && !string.IsNullOrEmpty(vm.EmptyText)
                    && vm.EmptyText == expectedEmpty,
                    "empty state, 0 rows, text '" + Cut(expectedEmpty) + "'",
                    "IsEmpty " + vm.IsEmpty + ", rows " + vm.Rows.Count + ", text '" + Cut(vm.EmptyText) + "'");
                ctx.Check("empty.time-stopped", Campaign.Current.TimeControlMode == CampaignTimeControlMode.Stop,
                    "time control mode Stop while open", Campaign.Current.TimeControlMode.ToString());

                yield return ScenarioStep.Ticks(SettleTicks);
                foreach (ScenarioStep step in Screenshot(ctx, "trade-report-empty"))
                {
                    yield return step;
                }

                vm.ExecuteClose();
                yield return ScenarioStep.Ticks(2);
                ctx.Check("empty.closed", !TradeReportScreen.IsOpen && TradeReportScreen.ViewModel == null,
                    "layer and view model gone after the Done command", TradeReportScreen.IsOpen ? "still open" : "closed");
                ctx.Check("empty.time-restored", Campaign.Current.TimeControlMode == modeBefore && Campaign.Current.TimeControlModeLock == lockBefore,
                    "time mode " + modeBefore + ", lock " + lockBefore,
                    Campaign.Current.TimeControlMode + ", lock " + Campaign.Current.TimeControlModeLock);

                // ---- 2. Cancel (A8) ----
                int countBeforeCancel = trade.TradeReports.Count;
                TradeRun cancel = new TradeRun();
                foreach (ScenarioStep step in StartTrade(ctx, trade, "cancel", cancel))
                {
                    yield return step;
                }
                if (!cancel.Opened)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(ScreenTicks);
                ctx.Check("cancel.not-open-during-trade", !TradeReportScreen.IsOpen, "no report window while the trade screen is open",
                    TradeReportScreen.IsOpen ? "open" : "not open");

                foreach (ScenarioStep step in ScreenFixture.CloseInventory(true))
                {
                    yield return step;
                }
                bool cancelClosed = !ScreenFixture.IsInventoryOpen;
                ctx.Check("cancel.screen-closed", cancelClosed, "no inventory state", cancelClosed ? "closed" : "still open");
                if (!cancelClosed)
                {
                    yield break;
                }

                // Long enough for the three stable frames a window would need, plus the pop of the trade screen.
                yield return ScenarioStep.Ticks(ScreenTicks);
                bool discardLogged = ModLogFile.ReadSince(cancel.LogOffset).IndexOf("Trade report discarded", StringComparison.Ordinal) >= 0;
                ctx.Check("cancel.discarded", trade.TradeReports.Count == countBeforeCancel && discardLogged,
                    "history unchanged (" + countBeforeCancel + ") and log line \"Trade report discarded\"",
                    trade.TradeReports.Count + " entries, log line " + (discardLogged ? "found" : "missing"));
                ctx.Check("cancel.no-window", !TradeReportScreen.IsOpen, "no report window after Cancel",
                    TradeReportScreen.IsOpen ? "open" : "not open");

                // ---- 2b. Reset after the run, one unit bought by hand, then Done: the run was reverted ----
                int countBeforeReset = trade.TradeReports.Count;
                TradeRun reset = new TradeRun();
                foreach (ScenarioStep step in StartTrade(ctx, trade, "reset", reset))
                {
                    yield return step;
                }
                if (!reset.Opened)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(ScreenTicks);
                string manualBuy = ResetThenBuyOneByHand();
                ctx.Check("reset.manual-buy", manualBuy == null, "Reset, then one unit bought by hand (history not empty)",
                    manualBuy ?? "bought");
                yield return ScenarioStep.Ticks(2);

                foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
                {
                    yield return step;
                }
                bool resetClosed = !ScreenFixture.IsInventoryOpen;
                ctx.Check("reset.screen-closed", resetClosed, "no inventory state after Done", resetClosed ? "closed" : "still open");
                if (!resetClosed)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(ScreenTicks);
                bool resetDiscardLogged = ModLogFile.ReadSince(reset.LogOffset).IndexOf("Trade report discarded", StringComparison.Ordinal) >= 0;
                ctx.Check("reset.discarded", trade.TradeReports.Count == countBeforeReset && resetDiscardLogged,
                    "history unchanged (" + countBeforeReset + ") and log line \"Trade report discarded\"",
                    trade.TradeReports.Count + " entries, log line " + (resetDiscardLogged ? "found" : "missing"));
                ctx.Check("reset.no-window", !TradeReportScreen.IsOpen, "no report window after Reset and Done",
                    TradeReportScreen.IsOpen ? "open" : "not open");

                // ---- 3. Done: auto-open, figures against reality, view model ----
                int countBeforeDone = trade.TradeReports.Count;
                TradeRun done = new TradeRun();
                foreach (ScenarioStep step in StartTrade(ctx, trade, "done", done))
                {
                    yield return step;
                }
                if (!done.Opened)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(ScreenTicks);
                foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
                {
                    yield return step;
                }
                bool doneClosed = !ScreenFixture.IsInventoryOpen;
                ctx.Check("done.screen-closed", doneClosed, "no inventory state", doneClosed ? "closed" : "still open");
                if (!doneClosed)
                {
                    yield break;
                }

                Stopwatch windowWait = Stopwatch.StartNew();
                yield return ScenarioStep.Until(() => TradeReportScreen.IsOpen || windowWait.Elapsed.TotalSeconds >= WindowTimeoutSeconds,
                    WindowTimeoutSeconds + 5, "report window auto-opened after Done");
                bool autoOpened = TradeReportScreen.IsOpen;
                ctx.Check("done.auto-opened", autoOpened, "report window open by itself after Done", autoOpened ? "open" : "not open");
                int added = trade.TradeReports.Count - countBeforeDone;
                ctx.Check("done.history-added", added == 1, "history " + countBeforeDone + " -> " + (countBeforeDone + 1),
                    countBeforeDone + " -> " + trade.TradeReports.Count);
                if (!autoOpened && OpenViaMenu(ctx, ReportOptionId))
                {
                    ctx.Log("window opened through the menu option instead, to keep checking its content");
                }

                vm = TradeReportScreen.ViewModel;
                TradeRunReport newest = trade.TradeReports.Count > 0 ? trade.TradeReports[0] : null;
                if (newest != null)
                {
                    CheckReportAgainstReality(ctx, newest, done);
                }
                else
                {
                    ctx.Check("done.units-match-summary", false, "a report to compare", "history empty");
                }

                if (vm != null && newest != null)
                {
                    yield return ScenarioStep.Ticks(SettleTicks);

                    vm.ExecuteSelectSold();
                    var rowsSold = SnapshotRows(vm);
                    yield return ScenarioStep.Ticks(SettleTicks);
                    foreach (ScenarioStep step in Screenshot(ctx, "trade-report-filled"))
                    {
                        yield return step;
                    }

                    vm.ExecuteSelectBought();
                    var rowsBought = SnapshotRows(vm);
                    if (rowsBought.Count > 0)
                    {
                        yield return ScenarioStep.Ticks(SettleTicks);
                        foreach (ScenarioStep step in Screenshot(ctx, "trade-report-bought"))
                        {
                            yield return step;
                        }
                    }

                    vm.ExecuteSelectKept();
                    var rowsKept = SnapshotRows(vm);
                    if (rowsKept.Count > 0)
                    {
                        yield return ScenarioStep.Ticks(SettleTicks);
                        foreach (ScenarioStep step in Screenshot(ctx, "trade-report-kept"))
                        {
                            yield return step;
                        }
                    }

                    CheckViewModel(ctx, vm, newest, rowsBought, rowsSold, rowsKept);

                    vm.ExecuteClose();
                    yield return ScenarioStep.Ticks(2);
                    ctx.Check("close.auto-opened-layer-gone", !TradeReportScreen.IsOpen, "layer gone after the Done command (auto-opened window)",
                        TradeReportScreen.IsOpen ? "still open" : "closed");
                }
                else
                {
                    ctx.Check("ui.view-model", false, "view model of the open window and a report", vm == null ? "no window" : "no report");
                    TradeReportScreen.Close();
                }

                // ---- 4. German ----
                if (germanReady)
                {
                    languageChanged = MBTextManager.ChangeLanguage(GermanId);
                    ctx.Check("de.switched", languageChanged && MBTextManager.ActiveTextLanguage == GermanId,
                        "ChangeLanguage(Deutsch) true, active = Deutsch", languageChanged + ", active = " + MBTextManager.ActiveTextLanguage);
                    if (languageChanged)
                    {
                        bool deOpened = OpenViaMenu(ctx, ReportOptionId);
                        TradeReportVM deVm = TradeReportScreen.ViewModel;
                        ctx.Check("de.opened", deOpened && deVm != null, "report window open in German", deVm != null ? "open" : "not open");
                        if (deVm != null)
                        {
                            ctx.Check("de.title", deVm.TitleText == germanTitle && deVm.TitleText != EnglishTitle,
                                "German XML text '" + germanTitle + "'", "'" + deVm.TitleText + "'");
                            yield return ScenarioStep.Ticks(SettleTicks);
                            foreach (ScenarioStep step in Screenshot(ctx, "trade-report-filled-de"))
                            {
                                yield return step;
                            }

                            deVm.ExecuteClose();
                            yield return ScenarioStep.Ticks(2);
                            ctx.Check("de.closed", !TradeReportScreen.IsOpen, "German window closed", TradeReportScreen.IsOpen ? "still open" : "closed");
                        }

                        languageChanged = false;
                        bool restored = MBTextManager.ChangeLanguage(originalLanguage);
                        ctx.Check("restore.language", restored && MBTextManager.ActiveTextLanguage == originalLanguage,
                            "active language back to " + originalLanguage, restored + ", active = " + MBTextManager.ActiveTextLanguage);
                    }
                }

                // ---- 5. close checks with the time mode taken right before opening ----
                CampaignTimeControlMode modeBeforeClose = Campaign.Current.TimeControlMode;
                bool lockBeforeClose = Campaign.Current.TimeControlModeLock;
                bool closeOpened = OpenViaMenu(ctx, ReportOptionId);
                TradeReportVM closeVm = TradeReportScreen.ViewModel;
                ctx.Check("close.opened", closeOpened && closeVm != null && TradeReportScreen.IsOpen, "window open before the close checks",
                    TradeReportScreen.IsOpen ? "open" : "not open");
                if (closeVm != null)
                {
                    yield return ScenarioStep.Ticks(2);
                    closeVm.ExecuteClose();
                    yield return ScenarioStep.Ticks(2);
                }
                ctx.Check("close.layer-gone", !TradeReportScreen.IsOpen && TradeReportScreen.ViewModel == null, "layer and view model gone after the Done command",
                    TradeReportScreen.IsOpen ? "still open" : "closed");
                ctx.Check("close.time-restored", Campaign.Current.TimeControlMode == modeBeforeClose && Campaign.Current.TimeControlModeLock == lockBeforeClose,
                    "time mode " + modeBeforeClose + ", lock " + lockBeforeClose,
                    Campaign.Current.TimeControlMode + ", lock " + Campaign.Current.TimeControlModeLock);
                ctx.Check("close.menu-active", TownFixture.IsInTownMenu(), "game menu 'town' still current", "menu '" + CurrentMenuId() + "'");

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("town.left", outside, "no encounter, party outside any settlement", outside ? "outside" : "still in the town");
            }
            finally
            {
                TradeReportScreen.CancelRequest();
                TradeReportScreen.Close();

                if (languageChanged)
                {
                    bool restored = MBTextManager.ChangeLanguage(originalLanguage);
                    ctx.Check("restore.language", restored && MBTextManager.ActiveTextLanguage == originalLanguage,
                        "active language back to " + originalLanguage, restored + ", active = " + MBTextManager.ActiveTextLanguage);
                }

                settings.PricingMode.SelectedIndex = originalPricing;
                settings.BuyThreshold = originalBuy;
                settings.SellThreshold = originalSell;
                settings.DebugMode = originalDebug;
                settings.NoLossSales = originalNoLoss;
                settings.ShowTradeReport = originalShowReport;
                settings.MinResaleProfitGold = originalMinProfitGold;
                settings.MinResaleProfitPercent = originalMinProfitPercent;
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                backup.RestoreAndCheck(ctx);

                history.Clear();
                history.AddRange(savedHistory);
                bool same = history.Count == savedHistory.Count && history.Zip(savedHistory, ReferenceEquals).All(b => b);
                ctx.Check("restore.history", same, "report history as before (" + savedHistory.Count + " entries)", history.Count + " entries");
            }
        }

        // ---------------------------------------------------------------- phases

        // Runs the live "autotrader_town" option (else TradeBehavior directly) and waits for the trade screen.
        private static IEnumerable<ScenarioStep> StartTrade(IScenarioContext ctx, TradeBehavior trade, string prefix, TradeRun run)
        {
            MenuContext menu;
            GameMenuOption option = FindOption(TownOptionId, out menu);
            bool usable = option != null && option.GetConditionsHold(Game.Current, menu);
            if (!usable)
            {
                ctx.Check(prefix + ".option-usable", false, TownOptionId + " present and its condition holds", option == null ? "missing" : "condition false");
            }

            run.GoldBefore = Hero.MainHero.Gold;
            run.LogOffset = ModLogFile.Length();
            if (usable)
            {
                option.RunConsequence(menu);
            }
            else
            {
                trade.AutoTradeGoodsConsequence(null);
            }

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(run.LogOffset), OpenTimeoutSeconds,
                "inventory screen open or '" + CrashLogMarker + "' logged");
            bool crashed = HasCrashSince(run.LogOffset);
            ctx.Check(prefix + ".no-crash", !crashed, "no '" + CrashLogMarker + "'", crashed ? "found" : "none");
            run.Opened = ScreenFixture.IsInventoryOpen;
            ctx.Check(prefix + ".screen-opened", run.Opened, "inventory state active", run.Opened ? "open" : "not open");
        }

        // AC1, AC3, A5: the newest report against the log summary and the live party.
        private static void CheckReportAgainstReality(IScenarioContext ctx, TradeRunReport report, TradeRun run)
        {
            int sold = report.Lines.Where(l => l.Action == ReportAction.Sold).Sum(l => l.Quantity);
            int bought = report.Lines.Where(l => l.Action == ReportAction.Bought).Sum(l => l.Quantity);
            Match summary = SummaryLine.Matches(ModLogFile.ReadSince(run.LogOffset)).Cast<Match>().LastOrDefault();
            if (summary == null)
            {
                ctx.Check("done.units-match-summary", false, "summary line 'AutoTrader: sold N, bought M items' in the log since the run",
                    "none (report: sold " + sold + ", bought " + bought + ")");
            }
            else
            {
                int logSold = int.Parse(summary.Groups[1].Value);
                int logBought = int.Parse(summary.Groups[2].Value);
                ctx.Check("done.units-match-summary", sold == logSold && bought == logBought,
                    "report units = summary line (sold " + logSold + ", bought " + logBought + ")", "sold " + sold + ", bought " + bought);
            }

            int heroDelta = Hero.MainHero.Gold - run.GoldBefore;
            ctx.Check("done.net-gold-matches", report.NetGold == heroDelta && report.GoldBefore == run.GoldBefore,
                "NetGold = hero gold delta " + heroDelta + ", GoldBefore " + run.GoldBefore,
                "NetGold " + report.NetGold + ", GoldBefore " + report.GoldBefore + " (GoldAfter " + report.GoldAfter + ")");

            MobileParty party = MobileParty.MainParty;
            float weight = party.TotalWeightCarried;
            float capacity = party.InventoryCapacity;
            ctx.Check("done.cargo-matches", !report.AtSea && Math.Abs(report.WeightAfter - weight) <= FloatTolerance
                && Math.Abs(report.Capacity - capacity) <= FloatTolerance,
                "WeightAfter " + weight + " / capacity " + capacity + " (+-" + FloatTolerance + ", on land)",
                "WeightAfter " + report.WeightAfter + " / capacity " + report.Capacity + (report.AtSea ? " (AtSea)" : string.Empty));

            float speed = party.IsActive ? party.Speed : 0f;
            ctx.Check("done.speed-matches", Math.Abs(report.SpeedAfter - speed) <= FloatTolerance,
                "SpeedAfter = MainParty.Speed " + speed + " (+-" + FloatTolerance + ")", "SpeedAfter " + report.SpeedAfter);
        }

        private sealed class RowCopy
        {
            public string ItemName;
            public string Quantity;
            public string Reason;
            public string Profit;
            public bool ProfitUnknown;
        }

        private static List<RowCopy> SnapshotRows(TradeReportVM vm)
        {
            return vm.Rows.Select(r => new RowCopy
            {
                ItemName = r.ItemName,
                Quantity = r.QuantityText,
                Reason = r.ReasonText,
                Profit = r.ProfitText,
                ProfitUnknown = r.ProfitUnknown
            }).ToList();
        }

        // ui.*: title, tabs, rows of every tab against the report's lines, reasons, signed profit.
        private static void CheckViewModel(IScenarioContext ctx, TradeReportVM vm, TradeRunReport report,
            List<RowCopy> rowsBought, List<RowCopy> rowsSold, List<RowCopy> rowsKept)
        {
            ctx.Check("ui.title", !string.IsNullOrEmpty(vm.TitleText), "title text not empty", "'" + vm.TitleText + "'");
            ctx.Check("ui.has-runs", vm.HasRuns && !vm.IsEmpty, "view model shows a run, not the empty state", "HasRuns " + vm.HasRuns);

            List<ReportLine> bought = report.Lines.Where(l => l.Action == ReportAction.Bought).ToList();
            List<ReportLine> sold = report.Lines.Where(l => l.Action == ReportAction.Sold).ToList();
            List<ReportLine> kept = report.Lines.Where(l => l.Action == ReportAction.Kept)
                .Concat(report.Lines.Where(l => l.Action == ReportAction.Stored)).ToList();

            ctx.Check("ui.tab-counts", TabCount(vm.BoughtTabText) == bought.Count && TabCount(vm.SoldTabText) == sold.Count
                && TabCount(vm.KeptTabText) == kept.Count,
                "tab counts bought " + bought.Count + ", sold " + sold.Count + ", kept " + kept.Count,
                "'" + vm.BoughtTabText + "', '" + vm.SoldTabText + "', '" + vm.KeptTabText + "'");

            CheckRows(ctx, "ui.rows-bought", bought, rowsBought);
            CheckRows(ctx, "ui.rows-sold", sold, rowsSold);
            CheckRows(ctx, "ui.rows-kept", kept, rowsKept);

            var noReason = new List<string>();
            foreach (RowCopy row in rowsBought.Concat(rowsSold).Concat(rowsKept))
            {
                if (string.IsNullOrWhiteSpace(row.Reason))
                {
                    noReason.Add(row.ItemName);
                }
            }
            ctx.Check("ui.reasons", noReason.Count == 0, "every row has a reason text",
                noReason.Count == 0 ? rowsBought.Count + rowsSold.Count + rowsKept.Count + " rows ok" : "no reason: " + string.Join(", ", noReason));

            // Sold rows whose line has a purchase-record profit: signed text, not the "unknown" dash.
            var badProfit = new List<string>();
            int withProfit = 0;
            for (int i = 0; i < sold.Count && i < rowsSold.Count; i++)
            {
                if (!sold[i].Profit.HasValue)
                {
                    continue;
                }
                withProfit++;
                string text = rowsSold[i].Profit ?? string.Empty;
                bool signed = Regex.IsMatch(text, @"^[+-]\d") || text == "0";
                bool signMatches = sold[i].Profit.Value > 0 ? text.StartsWith("+") : sold[i].Profit.Value < 0 ? text.StartsWith("-") : text == "0";
                if (!signed || !signMatches || rowsSold[i].ProfitUnknown)
                {
                    badProfit.Add(rowsSold[i].ItemName + " '" + text + "' (line " + sold[i].Profit.Value + ")");
                }
            }
            ctx.Check("ui.sold-profit", withProfit > 0 && badProfit.Count == 0, "at least one sold row with a purchase record, all with a signed profit text",
                withProfit == 0 ? "no sold line has a profit (no purchase record)" : badProfit.Count == 0 ? withProfit + " rows ok" : string.Join("; ", badProfit));
        }

        private static void CheckRows(IScenarioContext ctx, string name, List<ReportLine> lines, List<RowCopy> rows)
        {
            var problems = new List<string>();
            if (rows.Count != lines.Count)
            {
                problems.Add("rows " + rows.Count + " <> lines " + lines.Count);
            }
            for (int i = 0; i < lines.Count && i < rows.Count; i++)
            {
                string expectedName = lines[i].ItemName ?? string.Empty;
                if (rows[i].ItemName != expectedName)
                {
                    problems.Add("row " + i + " '" + rows[i].ItemName + "' <> '" + expectedName + "'");
                }
                bool traded = lines[i].Action == ReportAction.Bought || lines[i].Action == ReportAction.Sold;
                if (traded && Regex.Replace(rows[i].Quantity ?? string.Empty, @"\D", string.Empty) != lines[i].Quantity.ToString())
                {
                    problems.Add("row " + i + " quantity '" + rows[i].Quantity + "' <> " + lines[i].Quantity);
                }
            }
            ctx.Check(name, problems.Count == 0, lines.Count + " rows equal to the report's lines (name, quantity)",
                problems.Count == 0 ? rows.Count + " rows ok" : string.Join("; ", problems));
        }

        // "Bought (3)" -> 3; -1 when the text holds no or several numbers.
        private static int TabCount(string text)
        {
            MatchCollection numbers = Regex.Matches(text ?? string.Empty, @"\d+");
            return numbers.Count == 1 ? int.Parse(numbers[0].Value) : -1;
        }

        // ---------------------------------------------------------------- helpers

        private static string CurrentMenuId()
        {
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            return menu == null || menu.GameMenu == null ? null : menu.GameMenu.StringId;
        }

        private static GameMenuOption FindOption(string id, out MenuContext menu)
        {
            menu = Campaign.Current.CurrentMenuContext;
            return menu == null || menu.GameMenu == null ? null : menu.GameMenu.MenuOptions.FirstOrDefault(o => o.IdString == id);
        }

        // The player path: the consequence of the live menu option.
        private static bool OpenViaMenu(IScenarioContext ctx, string optionId)
        {
            MenuContext menu;
            GameMenuOption option = FindOption(optionId, out menu);
            if (option == null)
            {
                ctx.Log("menu option " + optionId + " not found in '" + CurrentMenuId() + "'");
                return false;
            }

            option.RunConsequence(menu);
            return true;
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        private static string Cut(string text)
        {
            return text != null && text.Length > 60 ? text.Substring(0, 60) + "..." : text;
        }

        /// <summary>
        /// Presses Reset on the open trade screen like the player does, then buys one unit of the cheapest trade good of the
        /// town side by hand, so the transaction history is not empty at Done. Returns null on success, else the problem.
        /// </summary>
        private static string ResetThenBuyOneByHand()
        {
            try
            {
                InventoryLogic logic = InventoryScreenHelper.GetActiveInventoryState()?.InventoryLogic;
                if (logic == null)
                {
                    return "no inventory logic";
                }
                logic.Reset(false);
                if (logic.GetBoughtItems().Count > 0 || logic.GetSoldItems().Count > 0)
                {
                    return "transaction history not empty after Reset";
                }
                ItemRosterElement cheapest = logic.GetElementsInRoster(InventoryLogic.InventorySide.OtherInventory)
                    .Where(e => e.Amount > 0 && e.EquipmentElement.Item != null && e.EquipmentElement.Item.IsTradeGood
                        && e.EquipmentElement.Item.Value > 0)
                    .OrderBy(e => e.EquipmentElement.Item.Value)
                    .FirstOrDefault();
                if (cheapest.Amount <= 0)
                {
                    return "nothing to buy on the town side";
                }
                logic.AddTransferCommand(TransferCommand.Transfer(1, InventoryLogic.InventorySide.OtherInventory,
                    InventoryLogic.InventorySide.PlayerInventory, cheapest, EquipmentIndex.None, EquipmentIndex.None,
                    CharacterObject.PlayerCharacter));
                return logic.GetBoughtItems().Count > 0 ? null : "the manual buy of " + cheapest.EquipmentElement.Item.StringId + " was not booked";
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        /// <summary>
        /// ctx.Screenshot(name) once the harness has it. Looked up by reflection (the harness extension method, or a
        /// public instance method taking one string and returning IEnumerable of ScenarioStep) so this scenario compiles
        /// and passes against a harness without it; then only a log line says the shot was skipped. The harness itself
        /// records the screenshot checks.
        /// </summary>
        private static IEnumerable<ScenarioStep> Screenshot(IScenarioContext ctx, string name)
        {
            IEnumerable<ScenarioStep> steps = FindScreenshotSteps(ctx, name);
            if (steps == null)
            {
                yield break;
            }

            // yield cannot sit in a try block, so the enumeration steps by hand; a failing step only ends the shot.
            IEnumerator<ScenarioStep> enumerator = null;
            try
            {
                enumerator = steps.GetEnumerator();
            }
            catch (Exception e)
            {
                ctx.Log("screenshot " + name + " failed: " + e.GetType().Name + ": " + e.Message);
            }
            while (enumerator != null)
            {
                ScenarioStep current = null;
                try
                {
                    if (enumerator.MoveNext())
                    {
                        current = enumerator.Current;
                    }
                    else
                    {
                        enumerator.Dispose();
                        enumerator = null;
                    }
                }
                catch (Exception e)
                {
                    ctx.Log("screenshot " + name + " failed: " + e.GetType().Name + ": " + e.Message);
                    enumerator = null;
                }
                if (current != null)
                {
                    yield return current;
                }
            }
        }

        // Not an iterator, so the lookup may catch; a missing method or a failing call is only logged.
        private static IEnumerable<ScenarioStep> FindScreenshotSteps(IScenarioContext ctx, string name)
        {
            try
            {
                // The harness ships it as the extension method TestRig.Harness.Fixtures.ScreenshotExtensions.Screenshot
                // (this IScenarioContext, string); an instance method on the context is accepted as well.
                Type extensions = typeof(IScenarioContext).Assembly.GetType("TestRig.Harness.Fixtures.ScreenshotExtensions");
                MethodInfo extension = extensions?.GetMethod("Screenshot", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(IScenarioContext), typeof(string) }, null);
                if (extension != null && typeof(IEnumerable<ScenarioStep>).IsAssignableFrom(extension.ReturnType))
                {
                    return (IEnumerable<ScenarioStep>)extension.Invoke(null, new object[] { ctx, name });
                }

                MethodInfo method = ctx.GetType().GetMethod("Screenshot", BindingFlags.Public | BindingFlags.Instance, null,
                    new[] { typeof(string) }, null);
                if (method == null || !typeof(IEnumerable<ScenarioStep>).IsAssignableFrom(method.ReturnType))
                {
                    ctx.Log("screenshot skipped: harness without Screenshot");
                    return null;
                }

                return (IEnumerable<ScenarioStep>)method.Invoke(ctx, new object[] { name });
            }
            catch (Exception e)
            {
                ctx.Log("screenshot " + name + " failed: " + e.GetType().Name + ": " + (e.InnerException ?? e).Message);
                return null;
            }
        }

        // Module folder = three levels above AutoTrader.dll (<module>\bin\Win64_Shipping_Client\AutoTrader.dll), as LocalizationDeScenario.
        private static Dictionary<string, string> ReadGermanXml(IScenarioContext ctx)
        {
            try
            {
                string dll = typeof(AutoTraderMcmSettings).Assembly.Location;
                DirectoryInfo module = new FileInfo(dll).Directory.Parent.Parent;
                string path = Path.Combine(module.FullName, "ModuleData", "Languages", "DE", "std_autotrader_strings_de.xml");
                ctx.Log("German XML: " + path);
                if (!File.Exists(path))
                {
                    return null;
                }

                XmlDocument doc = new XmlDocument();
                doc.Load(path);
                var result = new Dictionary<string, string>();
                foreach (XmlNode node in doc.SelectNodes("//strings/string"))
                {
                    result[node.Attributes["id"].Value] = node.Attributes["text"].Value;
                }

                return result;
            }
            catch (Exception ex)
            {
                ctx.Log("reading the German XML failed: " + ex.Message);
                return null;
            }
        }
    }
}
