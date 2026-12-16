using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml;
using AutoTrader;
using AutoTrader.Menu;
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
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.trade-report-ui (docs/SPEC-TRADE-REPORT-UI.md, AC1-AC4, AC6-AC9, decisions A5 and A8; docs/SPEC-REPORT-ON-DEMAND.md):
    /// the trade report window in a real campaign. One town visit, five phases: (1) the town menu holds no report
    /// option any more; (2) a Cancelled trade screen adds no history entry and opens no window (A8); in that trade
    /// screen the injected "Trade report" button (its command, as the click runs it) opens the empty state on top of
    /// it, with campaign time stopped and restored, and closing it returns to the trade screen with its input layer
    /// focused; (3) a Done trade screen adds one entry and does NOT open the window by itself (default off), its
    /// figures are compared with the log summary line, the hero's gold, the party's cargo and speed; the next trade
    /// screen's button opens the window, whose view model rows, tabs and texts are compared with the report lines;
    /// (4) the same window in German (title text from the deployed XML); (5) closing through the Done command removes
    /// the layer, restores the time mode and leaves the town menu active.
    /// The report history is emptied for phase 1 and put back (same objects) at the end; MCM values, gold, items,
    /// purchase records, the town, the language and an open window are restored in finally. The campaign is never
    /// saved, so the save and load of the history (AC5) is not covered here. Screenshots are taken through
    /// <c>ctx.Screenshot(name)</c> when the harness has it (found by reflection), else only logged as skipped.
    /// </summary>
    public sealed class TradeReportUiScenario : IScenario
    {
        private const string TownOptionId = "autotrader_town";
        private const string ReportOptionId = "autotrader_town_report"; // the menu option of earlier versions, now gone
        private const string ButtonCommand = "ExecuteAtOpenTradeReport";
        private const string ButtonTextProperty = "AtReportButtonText";
        private const string InventoryLayerName = "InventoryScreen";
        private const string ButtonWidgetId = "AutoTraderSpeedReportButton";

        // The town menu fades in over about a second of frames; wait well past it before the menu screenshot.
        private const int MenuFadeTicks = 180;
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
            bool originalShowReport = settings.OpenTradeReportAfterRun;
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
                // The default is off: the report opens only on demand. A fresh settings object is the shipped default.
                bool defaultOff = !new AutoTraderMcmSettings().OpenTradeReportAfterRun;
                settings.OpenTradeReportAfterRun = false;
                // The minimum resale profit would skip small stacks; the report window is checked with bought rows.
                settings.MinResaleProfitGold = 0;
                settings.MinResaleProfitPercent = 0;
                AutoTraderMcmSettings.Apply();
                ctx.Check("setup.default-off", defaultOff && !AutoTraderConfig.ShowTradeReport && AutoTraderConfig.SellThresholdValue == SellThreshold
                    && !AutoTraderConfig.SimpleTradingAI,
                    "OpenTradeReportAfterRun off by default, fixed thresholds, sell threshold " + SellThreshold,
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
                // ---- 1. the town menu holds only the trade option ----
                GameMenuOption reportOption = FindOption(ReportOptionId, out menu);
                ctx.Check("menu.report-option-absent", reportOption == null, ReportOptionId + " not in menu '" + CurrentMenuId() + "'",
                    reportOption == null ? "absent" : "present");
                CheckOneAutoTraderOptionPerMenu(ctx);
                // The menu fades in; a shot right after entering was cut off mid-animation (rig job 20261215-131031-a6d2).
                yield return ScenarioStep.Ticks(MenuFadeTicks);
                foreach (ScenarioStep step in Screenshot(ctx, "town-menu-after"))
                {
                    yield return step;
                }

                // ---- 2a. a plain trade screen (no run staged): the button beside a mount and a capacity warning, empty report ----
                PhaseState plain = new PhaseState();
                foreach (ScenarioStep step in PlainTradeScreenPhase(ctx, town, surplus, plain))
                {
                    yield return step;
                }
                if (!plain.Ok)
                {
                    yield break;
                }

                // ---- 2. Cancel (A8), the pending run shown on demand ----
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

                // The run's chat line points to the button, not to the removed menu entry.
                CheckChatLine(ctx, cancel);

                // The run is staged in the trade screen, not in the history: the button shows it first, with the note.
                bool firstIsPending;
                IReadOnlyList<TradeRunReport> shown = trade.ReportsForDisplay(out firstIsPending);
                TradeRunReport pendingReport = firstIsPending ? shown[0] : null;
                ctx.Check("pending.in-display-list", pendingReport != null && trade.TradeReports.Count == countBeforeCancel,
                    "the staged run first in the display list, not in the history (" + countBeforeCancel + " entries)",
                    (pendingReport != null ? "run with " + pendingReport.Lines.Count + " lines" : "no pending run") + ", history " + trade.TradeReports.Count);

                bool pendingClicked = ClickReportCommand(ctx);
                TradeReportVM pendingVm = TradeReportScreen.ViewModel;
                ctx.Check("pending.opened", pendingClicked && TradeReportScreen.IsOpen && pendingVm != null,
                    "report window open after the button command while the run is pending", TradeReportScreen.IsOpen ? "open" : "not open");
                if (pendingVm != null && pendingReport != null)
                {
                    yield return ScenarioStep.Ticks(SettleTicks);
                    pendingVm.ExecuteSelectSold();
                    List<RowCopy> pendingSold = SnapshotRows(pendingVm);
                    List<ReportLine> soldLines = pendingReport.Lines.Where(l => l.Action == ReportAction.Sold).ToList();
                    ctx.Check("pending.has-rows", pendingVm.HasRuns && pendingSold.Count > 0, "the sold tab lists the run's goods (rows > 0)",
                        "HasRuns " + pendingVm.HasRuns + ", rows " + pendingSold.Count);
                    CheckRows(ctx, "pending.listed", soldLines, pendingSold);
                    string expectedNote = new TextObject(ReportTexts.PendingNote).ToString();
                    ctx.Check("pending.note-shown", pendingVm.IsPendingShown && pendingVm.PendingText == expectedNote,
                        "note '" + Cut(expectedNote) + "' shown for the first run", "shown " + pendingVm.IsPendingShown + ", text '" + Cut(pendingVm.PendingText) + "'");
                    ctx.Check("pending.not-in-history", trade.TradeReports.Count == countBeforeCancel, "history still " + countBeforeCancel + " entries",
                        trade.TradeReports.Count + " entries");
                    yield return ScenarioStep.Ticks(SettleTicks);
                    foreach (ScenarioStep step in Screenshot(ctx, "trade-report-from-button"))
                    {
                        yield return step;
                    }
                }
                TradeReportScreen.Close();
                yield return ScenarioStep.Ticks(2);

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

                // The reset run is discarded on Done, so the button must not offer it as "applied with Done".
                bool resetFirstIsPending;
                IReadOnlyList<TradeRunReport> resetShown = trade.ReportsForDisplay(out resetFirstIsPending);
                ctx.Check("pending.reset-hidden", !resetFirstIsPending && resetShown.Count == trade.TradeReports.Count,
                    "no pending first entry in the display list after Reset (list = history, " + trade.TradeReports.Count + " entries)",
                    "firstIsPending " + resetFirstIsPending + ", list " + resetShown.Count + " entries");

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

                // Default off: the run adds its entry but no window opens by itself (long enough for the three stable
                // frames the old auto-open needed, plus the pop of the trade screen).
                yield return ScenarioStep.Ticks(ScreenTicks);
                ctx.Check("done.not-auto-opened", !TradeReportScreen.IsOpen, "no report window after Done (default off)",
                    TradeReportScreen.IsOpen ? "open" : "not open");
                int added = trade.TradeReports.Count - countBeforeDone;
                ctx.Check("done.history-added", added == 1, "history " + countBeforeDone + " -> " + (countBeforeDone + 1),
                    countBeforeDone + " -> " + trade.TradeReports.Count);

                TradeRunReport newest = trade.TradeReports.Count > 0 ? trade.TradeReports[0] : null;
                if (newest != null)
                {
                    CheckReportAgainstReality(ctx, newest, done);
                }
                else
                {
                    ctx.Check("done.units-match-summary", false, "a report to compare", "history empty");
                }

                // The filled report is opened on demand from a plain trade screen (no run staged, so the Done run is
                // the first entry); cancelled afterwards.
                TradeRun view = new TradeRun();
                foreach (ScenarioStep step in OpenPlainTradeScreen(ctx, town, "view", view))
                {
                    yield return step;
                }
                if (!view.Opened)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(ScreenTicks);
                bool viewClicked = ClickReportCommand(ctx);
                TradeReportVM vm = TradeReportScreen.ViewModel;
                ctx.Check("done.opened-from-button", viewClicked && TradeReportScreen.IsOpen && vm != null,
                    "report window open after the button command", TradeReportScreen.IsOpen ? "open" : "not open");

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

                    CheckElementsInsidePanel(ctx);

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
                    ctx.Check("close.button-layer-gone", !TradeReportScreen.IsOpen, "layer gone after the Done command (window opened from the button)",
                        TradeReportScreen.IsOpen ? "still open" : "closed");
                }
                else
                {
                    ctx.Check("ui.view-model", false, "view model of the open window and a report", vm == null ? "no window" : "no report");
                    TradeReportScreen.Close();
                }

                foreach (ScenarioStep step in ScreenFixture.CloseInventory(true))
                {
                    yield return step;
                }
                bool viewClosed = !ScreenFixture.IsInventoryOpen;
                ctx.Check("view.screen-closed", viewClosed, "no inventory state", viewClosed ? "closed" : "still open");
                if (!viewClosed)
                {
                    yield break;
                }
                yield return ScenarioStep.Ticks(ScreenTicks);

                // ---- 4. German ----
                if (germanReady)
                {
                    languageChanged = MBTextManager.ChangeLanguage(GermanId);
                    ctx.Check("de.switched", languageChanged && MBTextManager.ActiveTextLanguage == GermanId,
                        "ChangeLanguage(Deutsch) true, active = Deutsch", languageChanged + ", active = " + MBTextManager.ActiveTextLanguage);
                    if (languageChanged)
                    {
                        bool deOpened = OpenOnMap(trade);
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

                        // The new elements in German: a trade screen opened under German with a staged run (button, pending note).
                        TradeRun deRun = new TradeRun();
                        foreach (ScenarioStep step in StartTrade(ctx, trade, "de-run", deRun))
                        {
                            yield return step;
                        }
                        if (deRun.Opened)
                        {
                            yield return ScenarioStep.Ticks(ScreenTicks);
                            foreach (ScenarioStep step in Screenshot(ctx, "trade-screen-button-de"))
                            {
                                yield return step;
                            }

                            bool deClicked = ClickReportCommand(ctx);
                            TradeReportVM dePending = TradeReportScreen.ViewModel;
                            ctx.Check("de.pending-opened", deClicked && TradeReportScreen.IsOpen && dePending != null,
                                "report window open from the button in German while the run is pending", TradeReportScreen.IsOpen ? "open" : "not open");
                            if (dePending != null)
                            {
                                yield return ScenarioStep.Ticks(SettleTicks);
                                ctx.Check("de.pending-note", dePending.IsPendingShown && !string.IsNullOrEmpty(dePending.PendingText)
                                    && !dePending.PendingText.StartsWith("Applied", StringComparison.Ordinal),
                                    "pending note shown in German", "shown " + dePending.IsPendingShown + ", text '" + Cut(dePending.PendingText) + "'");
                                foreach (ScenarioStep step in Screenshot(ctx, "trade-report-from-button-de"))
                                {
                                    yield return step;
                                }
                            }
                            TradeReportScreen.Close();
                            yield return ScenarioStep.Ticks(2);
                            foreach (ScenarioStep step in ScreenFixture.CloseInventory(true))
                            {
                                yield return step;
                            }
                            bool deRunClosed = !ScreenFixture.IsInventoryOpen;
                            ctx.Check("de.run-screen-closed", deRunClosed, "no inventory state after Cancel", deRunClosed ? "closed" : "still open");
                            if (!deRunClosed)
                            {
                                yield break;
                            }
                            yield return ScenarioStep.Ticks(ScreenTicks);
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
                bool closeOpened = OpenOnMap(trade);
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
                settings.OpenTradeReportAfterRun = originalShowReport;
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

        private sealed class PhaseState
        {
            public bool Ok;
        }

        private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        // The click command of the injected button: what Command.Click of the Gauntlet widget runs, ViewModel.ExecuteCommand
        // on the inventory view model. Used where the widget itself is not the subject of the check.
        private static bool ClickReportCommand(IScenarioContext ctx)
        {
            try
            {
                ViewModel inventoryVm = FindInventoryViewModel();
                if (inventoryVm == null)
                {
                    ctx.Log("no inventory view model on the top screen '" + (ScreenManager.TopScreen == null ? "none" : ScreenManager.TopScreen.GetType().Name) + "'");
                    return false;
                }

                inventoryVm.ExecuteCommand(ButtonCommand, new object[0]);
                return true;
            }
            catch (Exception e)
            {
                ctx.Log("report button command failed: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        private static string ReadButtonText()
        {
            ViewModel inventoryVm = FindInventoryViewModel();
            return inventoryVm == null ? null : inventoryVm.GetPropertyValue(ButtonTextProperty) as string;
        }

        // The real widget: HandleClick of the ButtonWidget in the inventory layer's widget tree, the method a mouse
        // release calls (it runs the click handlers and fires the "Click" event the prefab's Command.Click listens to).
        // The harness has no mouse input, so this is as close to a click as a scenario gets.
        private static bool ClickReportWidget(IScenarioContext ctx)
        {
            try
            {
                object button = FindWidgets(InventoryRoot(), ButtonWidgetId).FirstOrDefault();
                if (button == null)
                {
                    ctx.Log("widget " + ButtonWidgetId + " not found, nothing to click");
                    return false;
                }

                MethodInfo click = button.GetType().GetMethod("HandleClick", AnyMember);
                if (click == null)
                {
                    ctx.Log("widget " + ButtonWidgetId + " (" + button.GetType().Name + ") has no HandleClick");
                    return false;
                }

                click.Invoke(button, null);
                return true;
            }
            catch (Exception e)
            {
                ctx.Log("report button widget click failed: " + e.GetType().Name + ": " + (e.InnerException ?? e).Message);
                return false;
            }
        }

        // Root widget of the inventory layer (GauntletInventoryScreen._gauntletLayer.UIContext.Root), by reflection.
        private static object InventoryRoot()
        {
            ScreenBase screen = ScreenManager.TopScreen;
            FieldInfo layerField = screen == null ? null : screen.GetType().GetFields(AnyMember).FirstOrDefault(f => f.FieldType.Name == "GauntletLayer");
            object layer = layerField == null ? null : layerField.GetValue(screen);
            if (layer == null)
            {
                return null;
            }

            PropertyInfo contextProperty = layer.GetType().GetProperty("UIContext", AnyMember);
            object context = contextProperty == null ? null : contextProperty.GetValue(layer);
            PropertyInfo rootProperty = context == null ? null : context.GetType().GetProperty("Root", AnyMember);
            return rootProperty == null ? null : rootProperty.GetValue(context);
        }

        private static List<object> FindWidgets(object root, string id)
        {
            var found = new List<object>();
            if (root == null)
            {
                return found;
            }

            var stack = new Stack<object>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                object widget = stack.Pop();
                Type type = widget.GetType();
                PropertyInfo idProperty = type.GetProperty("Id", AnyMember);
                if (idProperty != null && (idProperty.GetValue(widget) as string) == id)
                {
                    found.Add(widget);
                }

                PropertyInfo childrenProperty = type.GetProperty("Children", AnyMember);
                System.Collections.IEnumerable children = childrenProperty == null ? null : childrenProperty.GetValue(widget) as System.Collections.IEnumerable;
                if (children != null)
                {
                    foreach (object child in children)
                    {
                        if (child != null)
                        {
                            stack.Push(child);
                        }
                    }
                }
            }

            return found;
        }

        // Visible with its whole parent chain (Widget.IsRecursivelyVisible), else its own flag.
        private static bool IsShown(object widget)
        {
            MethodInfo recursive = widget.GetType().GetMethod("IsRecursivelyVisible", AnyMember);
            if (recursive != null)
            {
                return (bool)recursive.Invoke(widget, null);
            }

            PropertyInfo own = widget.GetType().GetProperty("IsVisible", AnyMember);
            return own != null && (bool)own.GetValue(widget);
        }

        private static float Coordinate(object vector, string name)
        {
            Type type = vector.GetType();
            FieldInfo field = type.GetField(name, AnyMember);
            object value = field != null ? field.GetValue(vector) : type.GetProperty(name, AnyMember).GetValue(vector);
            return Convert.ToSingle(value);
        }

        // Global position and size of a laid-out widget, in pixels.
        private static bool TryRect(object widget, out float x, out float y, out float width, out float height)
        {
            x = y = width = height = 0f;
            PropertyInfo position = widget.GetType().GetProperty("GlobalPosition", AnyMember);
            PropertyInfo size = widget.GetType().GetProperty("Size", AnyMember);
            if (position == null || size == null)
            {
                return false;
            }

            object p = position.GetValue(widget);
            object s = size.GetValue(widget);
            x = Coordinate(p, "X");
            y = Coordinate(p, "Y");
            width = Coordinate(s, "X");
            height = Coordinate(s, "Y");
            return width > 0f && height > 0f;
        }

        // ---- ui.elements-inside-panel (T-0683) ----

        private const string ReportLayerName = "AutoTraderSpeedTradeReport"; // GauntletLayer name in TradeReportScreen.Open
        private const string PanelWidgetId = "PopupContainer";               // the popup in AutoTraderSpeedTradeReport.xml
        private const float InsideTolerance = 1f;
        private const int MaxOffendersLogged = 20;

        // Root widget of the report's own layer. TradeReportScreen keeps the layer in a private static; the layer is also on the
        // top screen's layer list under its name, which needs no reflection on the mod's private state.
        private static object ReportRoot()
        {
            ScreenBase screen = ScreenManager.TopScreen;
            if (screen == null)
            {
                return null;
            }

            foreach (ScreenLayer layer in screen.Layers)
            {
                if (layer != null && layer.Name == ReportLayerName)
                {
                    PropertyInfo contextProperty = layer.GetType().GetProperty("UIContext", AnyMember);
                    object context = contextProperty == null ? null : contextProperty.GetValue(layer);
                    PropertyInfo rootProperty = context == null ? null : context.GetType().GetProperty("Root", AnyMember);
                    return rootProperty == null ? null : rootProperty.GetValue(context);
                }
            }

            return null;
        }

        // Whether the widget clips its children to its own rectangle (Widget.ClipContents, e.g. the viewport of a scrollable panel).
        private static bool ClipsChildren(object widget)
        {
            PropertyInfo clip = widget.GetType().GetProperty("ClipContents", AnyMember);
            return clip != null && clip.PropertyType == typeof(bool) && (bool)clip.GetValue(widget);
        }

        /// <summary>
        /// ui.elements-inside-panel: every visible widget below the popup (<c>PopupContainer</c>) lies inside the popup's global
        /// rectangle, 1 px tolerance. Positions and sizes are Widget.GlobalPosition and Widget.Size in pixels at the rig's resolution.
        /// A widget inside a clipping ancestor (ClipContents, e.g. the scrolled rows) counts with the part that is not clipped; a
        /// widget fully clipped away or without area is skipped, as is a subtree that is not visible. The 32:9 proof comes later,
        /// through a rig resolution switch (T-0684); this check is then run at that resolution as well.
        /// </summary>
        private static void CheckElementsInsidePanel(IScenarioContext ctx)
        {
            object root = ReportRoot();
            object panel = root == null ? null : FindWidgets(root, PanelWidgetId).FirstOrDefault();
            float px, py, pw, ph;
            if (panel == null || !TryRect(panel, out px, out py, out pw, out ph))
            {
                ctx.Check("ui.elements-inside-panel", false, "widget " + PanelWidgetId + " in the report layer with a laid-out rectangle",
                    root == null ? "report layer or its root not found" : panel == null ? "panel widget not found" : "panel has no size");
                return;
            }

            var offenders = new List<string>();
            int[] counted = { 0 };
            var clips = new List<float[]>();
            CollectOutside(panel, clips, px, py, pw, ph, offenders, counted);
            ctx.Log("report panel " + PanelWidgetId + " (" + (int)px + "," + (int)py + " " + (int)pw + "x" + (int)ph + "): " + counted[0]
                + " visible widget(s) checked, " + offenders.Count + " outside");
            foreach (string offender in offenders.Take(MaxOffendersLogged))
            {
                ctx.Log("outside the panel: " + offender);
            }

            ctx.Check("ui.elements-inside-panel", counted[0] > 0 && offenders.Count == 0,
                "every visible widget below " + PanelWidgetId + " inside its rectangle (" + InsideTolerance + " px tolerance)",
                counted[0] + " checked, " + (offenders.Count == 0 ? "none outside" : offenders.Count + " outside, first: " + offenders[0]));
        }

        private static void CollectOutside(object parent, List<float[]> clips, float px, float py, float pw, float ph, List<string> offenders, int[] counted)
        {
            PropertyInfo childrenProperty = parent.GetType().GetProperty("Children", AnyMember);
            System.Collections.IEnumerable children = childrenProperty == null ? null : childrenProperty.GetValue(parent) as System.Collections.IEnumerable;
            if (children == null)
            {
                return;
            }

            foreach (object child in children)
            {
                if (child == null || !IsShown(child))
                {
                    continue;
                }

                float x, y, w, h;
                bool hasArea = TryRect(child, out x, out y, out w, out h);
                float left = x, top = y, right = x + w, bottom = y + h;
                if (hasArea)
                {
                    foreach (float[] clip in clips)
                    {
                        left = Math.Max(left, clip[0]);
                        top = Math.Max(top, clip[1]);
                        right = Math.Min(right, clip[2]);
                        bottom = Math.Min(bottom, clip[3]);
                    }

                    if (right <= left || bottom <= top)
                    {
                        continue; // clipped away completely: not on screen, and so are its children
                    }

                    counted[0]++;
                    if (left < px - InsideTolerance || top < py - InsideTolerance
                        || right > px + pw + InsideTolerance || bottom > py + ph + InsideTolerance)
                    {
                        PropertyInfo id = child.GetType().GetProperty("Id", AnyMember);
                        offenders.Add(child.GetType().Name + " '" + (id == null ? null : id.GetValue(child) as string) + "' " + Describe(child)
                            + (clips.Count > 0 ? ", visible part (" + (int)left + "," + (int)top + " " + (int)(right - left) + "x" + (int)(bottom - top) + ")" : string.Empty)
                            + " vs panel (" + (int)px + "," + (int)py + " " + (int)pw + "x" + (int)ph + ")");
                    }
                }

                bool clipsChildren = hasArea && ClipsChildren(child);
                if (clipsChildren)
                {
                    clips.Add(new[] { left, top, right, bottom });
                }

                CollectOutside(child, clips, px, py, pw, ph, offenders, counted);
                if (clipsChildren)
                {
                    clips.RemoveAt(clips.Count - 1);
                }
            }
        }

        private static bool Overlaps(object a, object b)
        {
            float ax, ay, aw, ah, bx, by, bw, bh;
            if (!TryRect(a, out ax, out ay, out aw, out ah) || !TryRect(b, out bx, out by, out bw, out bh))
            {
                return false;
            }

            return ax < bx + bw && bx < ax + aw && ay < by + bh && by < ay + ah;
        }

        private static string Describe(object widget)
        {
            float x, y, w, h;
            return TryRect(widget, out x, out y, out w, out h)
                ? "(" + (int)x + "," + (int)y + " " + (int)w + "x" + (int)h + ")"
                : "(no size)";
        }

        // Opens a vanilla trade screen with the town without running AutoTrader, so no run is staged.
        private static IEnumerable<ScenarioStep> OpenPlainTradeScreen(IScenarioContext ctx, Settlement town, string prefix, TradeRun run)
        {
            run.LogOffset = ModLogFile.Length();
            InventoryScreenHelper.OpenScreenAsTrade(town.ItemRoster, town.Town, InventoryScreenHelper.InventoryCategoryType.None, null);
            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(run.LogOffset), OpenTimeoutSeconds,
                "inventory screen open or '" + CrashLogMarker + "' logged");
            run.Opened = ScreenFixture.IsInventoryOpen;
            ctx.Check(prefix + ".screen-opened", run.Opened, "plain trade screen open", run.Opened ? "open" : "not open");
        }

        /// <summary>
        /// A plain trade screen (no run staged) with a hero who has a mount and a party over its capacity, so the vanilla
        /// swap button and a capacity warning are both on screen next to the injected button. Checks the widget exists and
        /// overlaps neither of them, takes <c>trade-screen-button</c>, clicks the real widget, checks the empty report on top,
        /// a second open, and the way back to the trade screen. The mount and the extra weight are put back in finally.
        /// </summary>
        private static IEnumerable<ScenarioStep> PlainTradeScreenPhase(IScenarioContext ctx, Settlement town, ItemObject surplus, PhaseState state)
        {
            Equipment equipment = Hero.MainHero.BattleEquipment;
            EquipmentElement originalMount = equipment[EquipmentIndex.Horse];
            bool mountSeeded = false;
            int seededWeight = 0;
            try
            {
                if (originalMount.IsEmpty)
                {
                    ItemObject horse = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                        .FirstOrDefault(i => i.ItemType == ItemObject.ItemTypeEnum.Horse && i.IsMountable);
                    if (horse != null)
                    {
                        equipment[EquipmentIndex.Horse] = new EquipmentElement(horse);
                        mountSeeded = true;
                    }
                }

                MobileParty party = MobileParty.MainParty;
                float room = party.InventoryCapacity - party.TotalWeightCarried;
                seededWeight = (int)Math.Ceiling(Math.Max(0f, room) / Math.Max(0.01f, surplus.Weight)) + 100;
                party.ItemRoster.AddToCounts(surplus, seededWeight);
                ctx.Log("seeded " + seededWeight + " x " + SurplusItemId + " (capacity " + party.InventoryCapacity + ", carried " + party.TotalWeightCarried
                    + "), mount " + (mountSeeded ? "seeded" : originalMount.IsEmpty ? "none available" : "already equipped"));

                TradeRun plain = new TradeRun();
                foreach (ScenarioStep step in OpenPlainTradeScreen(ctx, town, "plain", plain))
                {
                    yield return step;
                }
                if (!plain.Opened)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(ScreenTicks);

                // The widget exists in the vanilla inventory movie (the prefab patch applied) and is shown in trade mode.
                object button = FindWidgets(InventoryRoot(), ButtonWidgetId).FirstOrDefault();
                bool present = button != null && IsShown(button);
                ctx.Check("button.widget-present", present, "widget " + ButtonWidgetId + " in the inventory layer's tree and visible",
                    button == null ? "not found (prefab patch not applied?)" : (present ? "visible " + Describe(button) : "found but hidden"));

                ViewModel inventoryVm = FindInventoryViewModel();
                object isTrading = inventoryVm == null ? null : inventoryVm.GetPropertyValue("IsTrading");
                ctx.Check("button.trade-mode", isTrading is bool && (bool)isTrading, "IsTrading true on the inventory view model",
                    "IsTrading " + (isTrading ?? "n/a"));
                string expectedButton = new TextObject(ReportTexts.OpenButton).ToString();
                string buttonText = ReadButtonText();
                ctx.Check("button.text", buttonText == expectedButton, "button text '" + expectedButton + "' from the mixin", "'" + buttonText + "'");

                // Nothing the button must not cover: vanilla swap button (mount) and the capacity warning, both shown.
                object root = InventoryRoot();
                List<object> swaps = FindWidgets(root, "SwapPlacesButtonWidget").Where(IsShown).ToList();
                List<object> warnings = FindWidgets(root, "EncumberedWarningBoxWidget").Where(IsShown).ToList();
                ctx.Check("button.neighbours-visible", swaps.Count > 0 && warnings.Count > 0,
                    "swap button and at least one capacity warning shown next to the new button",
                    "swap " + swaps.Count + (swaps.Count > 0 ? " " + Describe(swaps[0]) : "") + ", warnings " + warnings.Count
                    + (warnings.Count > 0 ? " " + Describe(warnings[0]) : ""));
                List<object> overlapping = button == null ? new List<object>() : swaps.Concat(warnings).Where(w => Overlaps(button, w)).ToList();
                ctx.Check("button.no-overlap", button != null && overlapping.Count == 0,
                    "the button overlaps neither the swap button nor a warning",
                    button == null ? "no button" : overlapping.Count == 0 ? "no overlap" : overlapping.Count + " overlapping widget(s)");

                foreach (ScenarioStep step in Screenshot(ctx, "trade-screen-button"))
                {
                    yield return step;
                }

                // Click the real widget; the report opens on top of the trade screen.
                CampaignTimeControlMode modeBefore = Campaign.Current.TimeControlMode;
                bool lockBefore = Campaign.Current.TimeControlModeLock;
                bool widgetClicked = ClickReportWidget(ctx);
                bool opened = widgetClicked && TradeReportScreen.IsOpen;
                ctx.Check("button.widget-click", opened, "HandleClick of the real widget opens the report",
                    widgetClicked ? (TradeReportScreen.IsOpen ? "open" : "clicked, no window") : "no click possible");
                if (!TradeReportScreen.IsOpen)
                {
                    ClickReportCommand(ctx); // keep checking the window itself
                }

                TradeReportVM vm = TradeReportScreen.ViewModel;
                ctx.Check("empty.opened", TradeReportScreen.IsOpen && vm != null && ScreenFixture.IsInventoryOpen,
                    "report window open on top of the trade screen", TradeReportScreen.IsOpen ? "open, view model " + (vm != null ? "present" : "null") : "not open");
                if (vm == null)
                {
                    yield break;
                }

                // A second click on an open report changes nothing.
                ClickReportCommand(ctx);
                ctx.Check("button.double-open", ReferenceEquals(TradeReportScreen.ViewModel, vm) && TradeReportScreen.IsOpen,
                    "the same view model after a second click", ReferenceEquals(TradeReportScreen.ViewModel, vm) ? "same instance" : "replaced");

                string expectedEmpty = new TextObject(ReportTexts.EmptyState).ToString();
                ctx.Check("empty.state", vm.IsEmpty && !vm.HasRuns && vm.Rows.Count == 0 && !string.IsNullOrEmpty(vm.EmptyText)
                    && vm.EmptyText == expectedEmpty && !vm.IsPendingShown,
                    "empty state, 0 rows, no pending note, text '" + Cut(expectedEmpty) + "'",
                    "IsEmpty " + vm.IsEmpty + ", rows " + vm.Rows.Count + ", pending " + vm.IsPendingShown + ", text '" + Cut(vm.EmptyText) + "'");
                ctx.Check("empty.time-stopped", Campaign.Current.TimeControlMode == CampaignTimeControlMode.Stop,
                    "time control mode Stop while open", Campaign.Current.TimeControlMode.ToString());

                yield return ScenarioStep.Ticks(SettleTicks);
                foreach (ScenarioStep step in Screenshot(ctx, "trade-report-empty"))
                {
                    yield return step;
                }

                // X and Done run the same command. Esc is handled by TradeReportScreen.Tick and is not simulated here.
                vm.ExecuteClose();
                yield return ScenarioStep.Ticks(2);
                ctx.Check("empty.closed", !TradeReportScreen.IsOpen && TradeReportScreen.ViewModel == null,
                    "layer and view model gone after the Done command", TradeReportScreen.IsOpen ? "still open" : "closed");
                ctx.Check("empty.time-restored", Campaign.Current.TimeControlMode == modeBefore && Campaign.Current.TimeControlModeLock == lockBefore,
                    "time mode " + modeBefore + ", lock " + lockBefore,
                    Campaign.Current.TimeControlMode + ", lock " + Campaign.Current.TimeControlModeLock);
                ScreenLayer focused = ScreenManager.FocusedLayer;
                ctx.Check("empty.trade-screen-active", ScreenFixture.IsInventoryOpen && focused != null && focused.Name == InventoryLayerName,
                    "trade screen still the active state, its '" + InventoryLayerName + "' layer focused",
                    "inventory " + ScreenFixture.IsInventoryOpen + ", focused layer " + (focused == null ? "none" : "'" + focused.Name + "'"));

                foreach (ScenarioStep step in ScreenFixture.CloseInventory(true))
                {
                    yield return step;
                }
                state.Ok = !ScreenFixture.IsInventoryOpen;
                ctx.Check("plain.screen-closed", state.Ok, "no inventory state", state.Ok ? "closed" : "still open");
            }
            finally
            {
                if (seededWeight > 0)
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(surplus, -seededWeight);
                }
                if (mountSeeded)
                {
                    equipment[EquipmentIndex.Horse] = originalMount;
                }
            }
        }

        // F-S: each menu AutoTrader adds to holds exactly one option of its own (the trade option); the report option is gone.
        private static void CheckOneAutoTraderOptionPerMenu(IScenarioContext ctx)
        {
            foreach (MenuOptionAnchor anchor in MenuOptionAnchors.All)
            {
                GameMenu gameMenu = Campaign.Current.GameMenuManager.GetGameMenu(anchor.MenuId);
                if (gameMenu == null || !gameMenu.IsReady)
                {
                    ctx.Log("menu " + anchor.MenuId + " not built (no such DLC), skipped");
                    continue;
                }

                // The mod's option ids start with "autotrade" (autotrader_town, autotrade_port, ...).
                List<string> own = gameMenu.MenuOptions.Select(o => o.IdString)
                    .Where(id => id != null && id.StartsWith("autotrade", StringComparison.OrdinalIgnoreCase)).ToList();
                ctx.Check("menu.one-option-" + anchor.MenuId, own.Count == 1 && own[0] == anchor.OptionId,
                    "menu '" + anchor.MenuId + "' holds exactly one 'autotrade*' option, " + anchor.OptionId,
                    own.Count + ": " + string.Join(", ", own));
            }
        }

        // The run's summary line, as printed (PrintMessage also writes it to the mod log), ends with the pointer to the button.
        private static void CheckChatLine(IScenarioContext ctx, TradeRun run)
        {
            string log = ModLogFile.ReadSince(run.LogOffset);
            string suffix = new TextObject(ReportTexts.ChatSuffix).ToString();
            string label = new TextObject(ReportTexts.OpenButton).ToString();
            Match summary = SummaryLine.Matches(log).Cast<Match>().LastOrDefault();
            string line = null;
            if (summary != null)
            {
                int end = log.IndexOf('\n', summary.Index);
                line = log.Substring(summary.Index, (end < 0 ? log.Length : end) - summary.Index).TrimEnd('\r');
            }

            bool ok = line != null && line.EndsWith(suffix, StringComparison.Ordinal) && suffix.Contains(label)
                && line.IndexOf("menu", StringComparison.OrdinalIgnoreCase) < 0 && !line.Contains("Details: " + label + ".");
            ctx.Check("chat.points-to-button", ok, "summary line ends with '" + suffix + "' (names '" + label + "', no menu, not the old 'Details: " + label + ".')",
                line == null ? "no summary line in the log since the run" : "'" + Cut(line.Length > 60 ? line.Substring(line.Length - 60) : line) + "'");
        }

        // The SPInventoryVM of the open trade screen (a private field of the Gauntlet screen, found by its type name).
        private static ViewModel FindInventoryViewModel()
        {
            ScreenBase screen = ScreenManager.TopScreen;
            if (screen == null)
            {
                return null;
            }

            FieldInfo field = screen.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .FirstOrDefault(x => x.FieldType.Name == "SPInventoryVM");
            return field == null ? null : field.GetValue(screen) as ViewModel;
        }

        // Opens the window on the map screen (no trade screen involved), as the German and close checks need.
        private static bool OpenOnMap(TradeBehavior trade)
        {
            TradeReportScreen.Open(trade.TradeReports);
            return TradeReportScreen.IsOpen;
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
