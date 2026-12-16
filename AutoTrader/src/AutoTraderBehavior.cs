using Helpers;
using AutoTrader.Menu;
using AutoTrader.Report;
using AutoTrader.Trading;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace AutoTrader
{
    public class TradeBehavior : CampaignBehaviorBase
    {
        // Savegame key of the trade report history (one plain string, see Report.TradeReportSerializer).
        private const string TradeReportsKey = "AutoTraderSpeed_TradeReports";
        // Savegame key of the workshop ledger (one plain string, see Trading.WorkshopLedger).
        private const string WorkshopsKey = "AutoTraderSpeed_Workshops";

        private AutoTraderLogic _autoTraderLogic;

        // Created with the behavior, so a new or loaded campaign never sees another campaign's reports.
        private TradeReportHistory _reportHistory = new TradeReportHistory();
        private PendingTradeReport _pendingReport;

        /// <summary>The last trade reports of this campaign, newest first.</summary>
        public IReadOnlyList<TradeRunReport> TradeReports
        {
            get { return _reportHistory.Reports; }
        }

        /// <summary>
        /// What the report window shows when the player asks for it: the history, with the run that still waits for
        /// Done in the open trade screen put in front (<paramref name="firstIsPending"/>). The pending run is not in
        /// <see cref="TradeReports"/>: Cancel discards it, Done adds it.
        /// </summary>
        public IReadOnlyList<TradeRunReport> ReportsForDisplay(out bool firstIsPending)
        {
            return PendingTradeReport.Display(_reportHistory.Reports, _pendingReport.Pending,
                _autoTraderLogic.WasTradeScreenReset(), out firstIsPending);
        }

        public TradeBehavior(AutoTraderLogic autoTraderLogic)
        {
            _autoTraderLogic = autoTraderLogic;
            // The logic lives for the whole session: a new campaign must not see the previous campaign's ledger.
            _autoTraderLogic.WorkshopLedger = new WorkshopLedger();
            _autoTraderLogic.ResetWorkshopSession();
            _pendingReport = new PendingTradeReport(_reportHistory, AutoTraderHelpers.PrintDebugMessage);
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, new Action<CampaignGameStarter>(this.OnGameLoaded));
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, new Action(this.OnDailyTick));
            // The menu options are added from AutoTraderSubModule.OnAfterGameInitializationFinished, see AddMenuOptions.
        }

        public override void SyncData(IDataStore dataStore)
        {
            string data = dataStore.IsSaving ? _reportHistory.Serialize() : null;
            dataStore.SyncData(TradeReportsKey, ref data);
            if (dataStore.IsLoading)
            {
                // Saves from before the report, or damaged data, load as an empty history.
                _reportHistory = TradeReportHistory.Deserialize(data, AutoTraderHelpers.LogErrorText);
                _pendingReport = new PendingTradeReport(_reportHistory, AutoTraderHelpers.PrintDebugMessage);
            }

            string workshops = dataStore.IsSaving ? _autoTraderLogic.WorkshopLedger.Serialize() : null;
            dataStore.SyncData(WorkshopsKey, ref workshops);
            if (dataStore.IsLoading)
            {
                // Saves from before the workshops, or damaged data, load as an empty ledger.
                WorkshopLedger ledger = WorkshopLedger.Parse(workshops);
                if (ledger.DroppedReason != null)
                {
                    AutoTraderHelpers.LogErrorText(ledger.DroppedReason);
                }
                _autoTraderLogic.WorkshopLedger = ledger;
            }
        }

        // "[day]": once per in-game day, only when a run happened since the last one.
        private void OnDailyTick()
        {
            try
            {
                AutoTraderHelpers.ProofLine(_autoTraderLogic.TakeDailyProofLine());
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("TradeBehavior.OnDailyTick", e);
            }

            // Workshop output share, shadow mode (never throws on its own; this guard covers the MCM refresh).
            try
            {
                _autoTraderLogic.EvaluateWorkshopsDaily();
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("TradeBehavior.OnDailyTick workshops", e);
            }
        }

        public void AutoTradeGoodsConsequence(MenuCallbackArgs args)
        {
            AutoTraderHelpers.Proof("ui", "click menu option autotrade (" + (args?.MenuContext?.GameMenu?.StringId ?? "?") + ")");
            RunAndReport(false);
        }

        // A8: the report stays pending while the trade screen is open (its transfers are only staged). Done adds
        // it to the history, Cancel drops it. A run that opened no trade screen commits at once (A7 still drops
        // runs without lines). Only a menu run that really added a report opens the window (A2, A6), and only
        // after the trade screen is gone (TradeReportScreen.Tick).
        private void RunAndReport(bool isCaravan)
        {
            int token = _pendingReport.Begin();
            AutoTrader.UI.TradeReportScreen.CancelRequest();
            TradeRunReport report = _autoTraderLogic.PerformAutoTrade(isCaravan, booked =>
            {
                if (_pendingReport.Finish(token, booked))
                {
                    RequestAutoOpen(isCaravan);
                }
            });
            _pendingReport.Hold(token, report);
            if (!_autoTraderLogic.TradeScreenOpened && _pendingReport.Finish(token, true))
            {
                RequestAutoOpen(isCaravan);
            }
        }

        private void RequestAutoOpen(bool isCaravan)
        {
            if (!isCaravan && AutoTraderConfig.ShowTradeReport)
            {
                AutoTraderHelpers.Proof("ui", "report auto-open requested");
                AutoTrader.UI.TradeReportScreen.RequestOpen(_reportHistory.Reports);
            }
        }


        private void OnGameLoaded(CampaignGameStarter campaignGameStarter)
        {
            if (campaignGameStarter != null)
                this.AddDialogAndGameMenus(campaignGameStarter);
        }

        private bool AutoTradeGoodsCondition(MenuCallbackArgs args)
        {
            bool shouldBeDisabled;
            TextObject disabledText;
            bool canPlayerDo = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(Settlement.CurrentSettlement, SettlementAccessModel.SettlementAction.Trade, out shouldBeDisabled, out disabledText);
            args.optionLeaveType = GameMenuOption.LeaveType.Trade;
            return MenuHelper.SetOptionProperties(args, canPlayerDo, shouldBeDisabled, disabledText);
        }

        private bool AutoTradeGoodsVillageCondition(MenuCallbackArgs args)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.Trade;
            return MenuHelper.SetOptionProperties(args, true, false, new TextObject("", null));
        }

        private bool AutoTradeGoodsCaravanCondition()
        {
            return true;
        }

        private void AutoTradeGoodsCaravanConsequence()
        {
            AutoTraderHelpers.Proof("ui", "click caravan dialog autotrade");
            RunAndReport(true);
            PlayerEncounter.LeaveEncounter = true;
        }

        private void AddDialogAndGameMenus(CampaignGameStarter campaignGameStarter)
        {
            if (campaignGameStarter != null)
            {
                // Caravan
                campaignGameStarter.AddPlayerLine("caravan_buy_products", "caravan_talk",
                    "close_window", "{=AutoTrader_Menu_CaravanOption}I'd like to inspect your wares. (Autotrade)", 
                    new ConversationSentence.OnConditionDelegate(this.AutoTradeGoodsCaravanCondition),
                    new ConversationSentence.OnConsequenceDelegate(this.AutoTradeGoodsCaravanConsequence), 100, null, null);
            }
        }

        /// <summary>
        /// Adds the AutoTrader option to the town, village, port and naval story port menus, each right
        /// behind vanilla's "trade" option (looked up, not a fixed index: an index is a raw List.Insert into
        /// whatever the menu holds at that moment). Menus that are not built yet are skipped, e.g. the
        /// port menus without the NavalDLC.
        /// Must run after every OnAfterSessionLaunched listener has built its menus (NavalDLC builds
        /// "port_menu" there, and mods listening on that event run in reverse load order). Campaign calls
        /// GameManager.OnAfterGameInitializationFinished once per game, right after OnSessionStart, which
        /// invokes both session events, so AutoTraderSubModule calls this from that hook.
        /// </summary>
        public void AddMenuOptions(CampaignGameStarter campaignGameStarter)
        {
            AddMenuOption(campaignGameStarter, MenuOptionAnchors.Town, this.AutoTradeGoodsCondition);
            AddMenuOption(campaignGameStarter, MenuOptionAnchors.Village, this.AutoTradeGoodsVillageCondition);
            AddMenuOption(campaignGameStarter, MenuOptionAnchors.NavalVirtualPort, this.AutoTradeNavalCampaignCondition);
            AddMenuOption(campaignGameStarter, MenuOptionAnchors.Port, this.AutoTradeNavalCampaignCondition);
        }

        private void AddMenuOption(CampaignGameStarter campaignGameStarter, MenuOptionAnchor anchor, GameMenuOption.OnConditionDelegate condition)
        {
            // GetPresumedGameMenu would create an empty placeholder for a menu nobody built; don't.
            GameMenu menu = Campaign.Current.GameMenuManager.GetGameMenu(anchor.MenuId);
            if (menu == null || !menu.IsReady)
            {
                return;
            }

            // If the anchor is missing the option goes in front of the menu's leave option (an index of -1
            // would append behind it), or at the end if that is missing too.
            int index = MenuPlacement.IndexAfter(menu.MenuOptions.Select(option => option.IdString), anchor.AnchorOptionId, anchor.FallbackBeforeOptionId);
            campaignGameStarter.AddGameMenuOption(anchor.MenuId, anchor.OptionId, new TextObject("{=AutoTrader_Menu_TradeOption}Automatically trade wares", null).ToString(),
                condition, new GameMenuOption.OnConsequenceDelegate(this.AutoTradeGoodsConsequence), false, index, false);
        }

        private bool AutoTradeNavalCampaignCondition(MenuCallbackArgs args)
        {
            Settlement currentSettlement = Settlement.CurrentSettlement;
            if (currentSettlement == null || currentSettlement.IsUnderSiege)
            {
                return false;
            }

            bool shouldBeDisabled;
            TextObject disabledText;
            bool canPlayerDo = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(Settlement.CurrentSettlement, SettlementAccessModel.SettlementAction.Trade, out shouldBeDisabled, out disabledText);
            args.optionLeaveType = GameMenuOption.LeaveType.Trade;
            return MenuHelper.SetOptionProperties(args, canPlayerDo, shouldBeDisabled, disabledText);
        }

    }
}
