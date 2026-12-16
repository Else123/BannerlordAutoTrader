using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using AutoTrader.Diagnostics;
using AutoTrader.Report;
using AutoTrader.SpeedTrading;
using AutoTrader.Trading;

[assembly: InternalsVisibleTo("AutoTraderTests")]
namespace AutoTrader
{
    public class AutoTraderLogic
    {
        public bool IsTradingActive { get; set; }

        /// <summary>True when the open trade screen was reset after the run staged its trades (the run is then discarded on Done).</summary>
        public bool WasTradeScreenReset()
        {
            return _logicConnector.WasTradeScreenReset();
        }

        private readonly ILogicConnector _logicConnector;

        private float _availableInventoryCapacity;
        // Room for the grain reserve buys: the full capacity, not the MaxTotalCapacity share.
        private float _fullInventoryCapacity;
        // Resale cargo is over the capacity budget, judged without the protected reserve grain (T-0663).
        private bool _overCargoQuota;
        private int _availablePlayerGold;
        private int _availableMerchantGold;

        private List<string> _soldItems;
        private List<string> _boughtItems;

        // Speed-aware mount trading: per-run, per-category mount budgets
        // (see ComputeMountBudgets / SpeedTrading.PartySpeedAdvisor).
        private int _buyRegularBudget;
        private int _buyPackBudget;
        private int _sellRegularBudget;
        private int _sellWarBudget;
        private int _sellNobleBudget;
        private int _sellPackBudget;
        private int _sellLivestockBudget;
        private int _buyLivestockBudget;

        // Livestock as a trade good (docs/SPEC-LIVESTOCK-TRADE.md): the run-local herd, the party size it is capped by,
        // the animals kept for the herd, and the per-stack destination offers (prices do not move during a run).
        private HerdLedger _herdLedger = new HerdLedger(0, 0, 0);
        private int _herdMen;
        private int _livestockKeep;
        private bool _tradeLivestockRun;
        private string _pendingTradeDetail;
        private readonly Dictionary<string, LivestockOfferSet> _livestockOffers = new Dictionary<string, LivestockOfferSet>();
        // Stacks whose first trade unit was already planned this run (a stack can leave the herd path mid-stack).
        private readonly HashSet<string> _livestockPlannedStacks = new HashSet<string>();

        private sealed class LivestockOfferSet
        {
            public readonly List<LivestockOffer> Offers = new List<LivestockOffer>();
            public bool NoSpeed;
            public bool NoDistance;
        }

        // Whether this run's weight and capacity really are the fleet's (set in ComputeMountBudgets).
        // The setting alone is not enough: without ships or War Sails the connector falls back to the
        // land figures, and then the land animal rules apply as well.
        private bool _fleetFiguresActive;

        // Budget class of the unit CanBuy/CanSell just approved. It is only spent once the game
        // accepted the transfer (ProcessTransaction); each Can* call overwrites it, so a
        // rejected or unapproved unit never leaks into the next one.
        private BuyBudget _pendingBuyBudget;
        // Hardwood yield of the smelt fodder unit CanBuy just approved; booked with its budget.
        private int _pendingFodderYield;
        // Hardwood the carried weapons would smelt into: read once per buy pass, then raised by
        // every fodder unit the pass buys, because buying a weapon does not change the stock.
        private int _carriedHardwoodYield;
        // Verdict of the latest BuyGate evaluation in CanBuy; BuyProcess reads it after the first call per candidate.
        private BuyVerdict _lastBuyVerdict = BuyVerdict.CheckPrice;
        private SellBudget _pendingSellBudget;

        // Stack keys of items that only failed to sell because the merchant ran out of gold -
        // exactly what the warehouse is for.
        private List<string> _goldBlockedStacks;

        // Stack keys of items the trader was willing to sell but the local price was too poor for.
        // When the party is over its cargo quota these may go to the warehouse instead of being
        // hauled on; they are goods we already decided to part with, so consigning them at home is safe.
        private List<string> _priceBlockedStacks;

        // Goods the loss-floor veto held back this run (one entry per stack), for the on-screen note.
        private List<HeldGood> _heldGoods;
        private List<string> _heldStacks;

        // Post-trade summary counters (units transacted this run).
        private int _unitsBought;
        private int _unitsSold;
        private int _mountsBought;
        private int _mountsSold;
        private int _storedUnits;

        // Trade report of the running run (Report.TradeReportRecorder): fed where units are booked
        // (ProcessTransaction), where the sell pass holds goods back, and by the warehouse.
        private readonly TradeReportRecorder _report = new TradeReportRecorder();
        // Every recorder call goes through this: a failing report switches itself off, never the run.
        // Set when the optional nearby-price scan failed; the rest of the run skips it (the report stays on).
        private bool _nearbyScanFailed;
        private readonly TradeReportGuard _reportGuard = new TradeReportGuard(AutoTraderHelpers.LogErrorText);
        // Report reason and purchase record of the unit CanBuy/CanSell just approved; booked with it.
        private ReportReason _pendingReason;
        private int _pendingPurchasePrice;
        // Name of the stack the sell pass is looking at, for kept lines (read once, as logged).
        private string _currentSellItemName;
        // Cargo figures of the latest UpdateAvailableInventoryCapacity, the same source the trade logic uses.
        private float _lastWeight;
        private float _lastCapacity;

        // Cash floor of the running run (Trading.CashFloor, SPEC-CASH-FLOOR.md): C = W + F, computed once
        // at the start. _wageNeed is the part of the gold the buy budget already holds back.
        private int _wageNeed;
        private int _foodNeed;
        private int _cashFloor;
        // True once an AT run of this session has computed the cash floor (the workshop shadow band needs one).
        private bool _cashFloorKnown;
        // Workshop output share, shadow mode (T-0629 slice 1).
        private readonly WorkshopShadow _workshops;
        private bool _workshopDailyFailureLogged;
        // Gold below the food need with nothing left to release: only food is bought, from all the gold there is.
        private bool _foodOnly;
        private ReleaseTally _releaseTally = new ReleaseTally();
        // Band at the start of the run (after C was first computed). The discretionary gate, the food-first rank
        // and the settings override read it, so the run's own spending cannot flip them; Short rules after a release.
        private CashBand _startBand;
        private bool _releasePassRan;
        // Gold this run spent on every buy except food (resale, purpose buys, pack animals, livestock): it counts as
        // still there for the release trigger and the food-only decision, so the run never sells held goods to repay its own spending.
        private long _spentThisRunNonFood;
        // Set per CanBuy: the wage reserve may be spent on this buy (food-only mode, food restock).
        private bool _useWageReserve;
        // Grain reserve (Trading.FoodReserve, SPEC-GRAIN-RESERVE.md): food the party eats per day (read once per run),
        // whether the merchant has grain on sale (re-read after each grain stack). The stopgap shortfall is never
        // stored: it is figured from the live total food days each time.
        private double _dailyFoodUse;
        // Reading the daily food use threw this run: all food stays on the sell side, in the release and in the warehouse
        // (fail-closed). A real use of 0 is not a failure.
        private bool _foodUseUnknown;
        private bool _grainOnSale;
        private FoodRunLog _foodLog = new FoodRunLog();

        // Proof log (docs/SPEC-GRAIN-RESERVE.md, "Proof log"): consecutive units of one item become one [buy]/[sell] line.
        private readonly ProofTradeGrouper _proofTrades = new ProofTradeGrouper(AutoTraderHelpers.ProofLine);
        private int _runInitialGold;
        private int _runStartAvailable;
        private bool _runAborted;
        private int _runForcedSales;
        // What happened since the last [day] line.
        private int _dayRuns;
        private long _dayNet;
        private int _dayForcedSales;
        private int _dayStopgaps;

        public AutoTraderLogic(ILogicConnector logicConnector)
        {
            AutoTraderHelpers.PrintDebugMessage("####### AutoTrader Initialization #######");
            _logicConnector = logicConnector;
            _workshops = new WorkshopShadow(logicConnector, new WorkshopLog());
        }

        public void OnApplicationTick()
        {
            _logicConnector.TickInventoryDisplayRefresh();
        }

        /// <summary>True when the last run left a trade screen open (its transfers are staged until Done or Cancel).</summary>
        public bool TradeScreenOpened { get; private set; }

        /// <param name="onTradeClosed">Runs when the player closes the trade screen of this run: true = Done, false = Cancel.</param>
        /// <returns>The report of this run (also for a failed run, flagged as aborted).</returns>
        public TradeRunReport PerformAutoTrade(bool isCaravan = false, Action<bool> onTradeClosed = null)
        {
            TradeRunReport report = RunAutoTrade(isCaravan, onTradeClosed);
            ProofRunEnd(report);
            return report;
        }

        private TradeRunReport RunAutoTrade(bool isCaravan, Action<bool> onTradeClosed)
        {
            TradeScreenOpened = false;
            AutoTraderHelpers.PrintDebugMessage("####### Performing AutoTrade #######");
            _logicConnector.IsCaravan = isCaravan;
            AutoTraderHelpers.PrintDebugMessage(" - isCaravan: " + isCaravan);
            int initialGold = _logicConnector.GetInitialGold();
            int troopWage = _logicConnector.GetTroopWage();
            _wageNeed = AutoTraderConfig.KeepWagesValue * troopWage;
            _availablePlayerGold = initialGold - _wageNeed;
            _foodNeed = 0;
            _cashFloor = _wageNeed;
            // The workshop band needs a floor computed by THIS run: unknown again until ComputeCashFloor succeeds.
            _cashFloorKnown = false;
            _foodOnly = false;
            _releaseTally = new ReleaseTally();
            _startBand = CashBand.Comfortable;
            _releasePassRan = false;
            _spentThisRunNonFood = 0;
            _useWageReserve = false;
            _dailyFoodUse = 0.0;
            _foodUseUnknown = false;
            _grainOnSale = false;
            _foodLog = new FoodRunLog();
            _runInitialGold = initialGold;
            _runStartAvailable = _availablePlayerGold;
            _runAborted = false;
            _runForcedSales = 0;
            AutoTraderHelpers.PrintDebugMessage(" - availablePlayerGold: " + _availablePlayerGold.ToString());

            _soldItems = new List<string>();
            _boughtItems = new List<string>();
            _goldBlockedStacks = new List<string>();
            _priceBlockedStacks = new List<string>();
            _heldGoods = new List<HeldGood>();
            _heldStacks = new List<string>();
            _unitsBought = 0;
            _unitsSold = 0;
            _mountsBought = 0;
            _mountsSold = 0;
            _storedUnits = 0;
            int startAvailableGold = _availablePlayerGold;
            _availableMerchantGold = _logicConnector.GetMerchantGold();
            UpdateAvailableInventoryCapacity();
            AutoTraderMcmSettings.Apply();
            LogEffectiveSettings();
            ComputeMountBudgets();
            _reportGuard.Reset();
            _nearbyScanFailed = false;
            float weightBefore = _lastWeight;
            _reportGuard.Run("begin", () => _report.Begin(_logicConnector.GetTradePlaceName(), _logicConnector.GetCampaignDay(),
                _fleetFiguresActive, initialGold, weightBefore, _logicConnector.GetPartySpeed()));
            bool aborted = false;
            // Warehouse moves bypass InventoryLogic, so the history does not show them (W2). Reset/Cancel takes them
            // back out of the stash, so the units still stored are read when the screen closes, not when the run ends.
            // A Reset after the run reverts it even if the player then trades by hand and presses Done.
            Action<bool> tradeClosed = inventoryBooked => onTradeClosed?.Invoke(
                PendingTradeReport.WasBooked(inventoryBooked, _logicConnector.GetDepositedUnits(), _logicConnector.WasTradeScreenReset()));

            // Set trading state
            IsTradingActive = true;
            try
            {
                if (!_logicConnector.InitInventory(tradeClosed))
                {
                    AutoTraderHelpers.PrintDebugMessage("Failed to initialize the inventory!");
                    aborted = true;
                    return CloseReport(initialGold, startAvailableGold, aborted);
                }

                TradeScreenOpened = true;
                ComputeCashFloor();
                // The reserve grain is only known once the daily food use is read above; without a buy before the
                // first sale the flag would still be the one from the run start, judged without the reserve.
                _overCargoQuota = BuyGate.OverCargoQuota(_lastCapacity, _lastWeight, AutoTraderConfig.UseInventorySpaceValue,
                    ReserveGrainWeight());
                ProofRunStart();
                AutoTraderHelpers.PrintDebugMessage("##### Restocking #####");
                BuyProcess(RestockFilter);
                BuyProcess(BuyFilter);
                Sell();
                ReleaseHeldGoods();
                BuyProcess(BuyFilter);
                DepositUnsoldGoods();
                _workshops.RecordVisit();
                _proofTrades.Flush();
                if (_storedUnits > 0)
                {
                    AutoTraderHelpers.Proof("store", "units=" + _storedUnits + " (merchant out of gold)");
                }
                _logicConnector.BeginInventoryDisplayRefresh();
                PrintTradeSummary(_availablePlayerGold - startAvailableGold);
                ReportFoodRun();
                string heldNote = LossFloor.DescribeHeld(_heldGoods,
                    what => new TextObject("{=AutoTrader_Msg_HeldForMarket}Held for a better market: {WHAT}")
                        .SetTextVariable("WHAT", AutoTraderHelpers.TextSafe(what)).ToString(),
                    AutoTraderHelpers.AndMore);
                if (heldNote != null)
                {
                    AutoTraderHelpers.PrintMessage(heldNote);
                }
                string questNote = _logicConnector.GetQuestKeptNote();
                if (questNote != null)
                {
                    AutoTraderHelpers.PrintMessage(questNote);
                }
            } catch ( Exception e)
            {
                aborted = true;
                AutoTraderHelpers.LogError("AutoTraderLogic.PerformAutoTrade", e);
                AutoTraderHelpers.PrintMessage(new TextObject("{=AutoTrader_Msg_RunFailed}My Lord! Something terrible happened to our autotraders! The last we heard of them is:").ToString()
                    + "\n" + e.ToString());
            } finally
            {
                // Unset trading state
                IsTradingActive = false;
                _logicConnector.ReleaseRunCaches();
            }
            return CloseReport(initialGold, startAvailableGold, aborted);
        }

        // Closes the run's report. Gold after is the run's own ledger (the figure the chat summary
        // shows), so the report's lines add up to its net gold. Cargo is read again only when the
        // warehouse took goods after the last booking; otherwise the latest figures still hold.
        private TradeRunReport CloseReport(int initialGold, int startAvailableGold, bool aborted)
        {
            _runAborted = aborted;
            // A report that switched itself off mid-run is dropped whole rather than shown incomplete.
            return _reportGuard.Run("close", () =>
            {
                float weightAfter = _lastWeight;
                float capacity = _lastCapacity;
                if (_storedUnits > 0)
                {
                    weightAfter = _logicConnector.GetCurrentWeight();
                    capacity = _logicConnector.GetInventoryCapacity();
                }
                return _report.Close(initialGold + (_availablePlayerGold - startAvailableGold), weightAfter, capacity,
                    _logicConnector.GetPartySpeed(), aborted);
            }, (TradeRunReport)null);
        }

        // Weight of the grain the reserve protects: min(grain held, reserve units) x unit weight. 0 when the reserve is not
        // active (restock off) or the daily food use is unknown, which keeps the plain quota.
        private float ReserveGrainWeight()
        {
            if (!AutoTraderConfig.ResupplyValue || _foodUseUnknown)
            {
                return 0f;
            }
            int units = Math.Min(_logicConnector.GetGrainCount(),
                FoodReserve.ReserveUnits(AutoTraderConfig.KeepGrainDaysValue, _dailyFoodUse));
            return units * _logicConnector.GetGrainUnitWeight();
        }

        private void UpdateAvailableInventoryCapacity()
        {
            float currentWeight = _logicConnector.GetCurrentWeight();
            float inventoryCapacity = _logicConnector.GetInventoryCapacity();
           
            _availableInventoryCapacity = BuyGate.AvailableCapacity(inventoryCapacity, currentWeight,
                AutoTraderConfig.UseInventorySpaceValue, ReportReason.ResaleProfit);
            _fullInventoryCapacity = BuyGate.AvailableCapacity(inventoryCapacity, currentWeight,
                AutoTraderConfig.UseInventorySpaceValue, ReportReason.GrainReserve);
            _overCargoQuota = BuyGate.OverCargoQuota(inventoryCapacity, currentWeight, AutoTraderConfig.UseInventorySpaceValue,
                ReserveGrainWeight());
            _lastWeight = currentWeight;
            _lastCapacity = inventoryCapacity;
            AutoTraderHelpers.PrintDebugMessage(" - actual availableInventoryCapacity: " + _availableInventoryCapacity.ToString());

            // Catch some cases where the user got a wrong configuration.
            if (AutoTraderConfig.UseMaxFleetCapacityValue && MobileParty.MainParty.Ships.Count <= 0)
            {
                AutoTraderHelpers.PrintMessage(new TextObject(
                    "{=AutoTrader_Msg_NoFleet}My Lord! Your traders are at a loss, you specifically asked them to load the wares on our ships but we have no fleet! " +
                    "I instructed to load them on our carts but you may want to rethink your orders.").ToString()
                );
            }
        }

        // Records what was actually configured for this run, so a log can be read on its own
        // without also needing the settings file.
        private void LogEffectiveSettings()
        {
            AutoTraderHelpers.PrintDebugMessage(" - [config] pricing=" + (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds")
                + " buy/sell=" + AutoTraderConfig.BuyThresholdValue + "/" + AutoTraderConfig.SellThresholdValue
                + " scan=" + (AutoTraderConfig.UseWeightedValue ? "all" : "radius " + AutoTraderConfig.SearchRadiusValue)
                + " capacity=" + AutoTraderConfig.UseInventorySpaceValue + "% perGood=" + AutoTraderConfig.MaxCapacityValue + "%"
                + " fleet=" + AutoTraderConfig.UseMaxFleetCapacityValue);
            AutoTraderHelpers.PrintDebugMessage(" - [config] mounts=" + AutoTraderConfig.SpeedAwareMountsValue
                + " reserveUpgrades=" + AutoTraderConfig.ReserveUpgradeMountsValue
                + " keepAbove=" + AutoTraderConfig.KeepMountsAboveValueValue
                + " sellNoble=" + AutoTraderConfig.SellNobleMountsValue
                + " buyPack=" + AutoTraderConfig.BuyHorsesValue
                + " packHerd=" + AutoTraderConfig.ManagePackAnimalHerdValue
                + " protectPack=" + AutoTraderConfig.ProtectPackAnimalsValue
                + " livestockHerd=" + AutoTraderConfig.ManageLivestockHerdValue
                + " livestockReserve=" + AutoTraderConfig.KeepLivestockReserveValue);
            AutoTraderHelpers.PrintDebugMessage(" - [config] hardwood buy=" + AutoTraderConfig.ResupplyHardwoodValue
                + " smelt=" + AutoTraderConfig.BuySmeltablesForHardwoodValue
                + " targetMin=" + AutoTraderConfig.SmeltHardwoodTargetValue
                + " perMaterial=" + AutoTraderConfig.HardwoodPerMaterialPercentValue + "%"
                + " effective=" + AutoTraderSpecialRules.EffectiveHardwoodTarget(_logicConnector)
                + " | warehouse=" + AutoTraderConfig.WarehouseModeValue
                + " share=" + AutoTraderConfig.ConsignmentSharePercentValue + "%");
        }

        // The party's gold as the cash floor sees it: what the owner holds, the wage reserve included
        // (_availablePlayerGold is the budget after that reserve).
        private long CurrentGold()
        {
            return (long)_availablePlayerGold + _wageNeed;
        }

        // Gold the buy side may spend: the wage reserve is off limits, except for food when nothing else is left.
        private int BuyGold()
        {
            return _useWageReserve ? _availablePlayerGold + _wageNeed : _availablePlayerGold;
        }

        // The gold the ranking sees: the whole gold in food-only mode, as the food restock may spend it.
        private int RankGold()
        {
            return _foodOnly ? _availablePlayerGold + _wageNeed : _availablePlayerGold;
        }

        // After a release every buy except food up to MinFoodDays may spend only gold above 2C (CashFloor.AllowedAfterRelease).
        private bool SkipByReleaseBudget(ReportReason reason, int price)
        {
            if (!_releasePassRan
                || CashFloor.AllowedAfterRelease(reason, GrainDaysNow(), AutoTraderConfig.KeepGrainDaysValue, price, CurrentGold(), _cashFloor))
            {
                return false;
            }
            AutoTraderHelpers.PrintDebugMessage(" - [buy] Skip: cash floor, after the release only gold above 2C is spent on " + reason + " (gold="
                + CurrentGold() + " C=" + _cashFloor + ")");
            _lastBuyVerdict = BuyVerdict.Skip;
            return true;
        }

        private CashBand RunBand()
        {
            return CashFloor.RunBand(_startBand, _releasePassRan);
        }

        // Days the grain alone lasts at the party's daily food use (FoodReserve.GrainDays).
        private int GrainDaysNow()
        {
            return FoodReserve.GrainDays(_logicConnector.GetGrainCount(), _dailyFoodUse);
        }

        // Food-first (CashFloor.FoodFirst) with the figures of this moment.
        private bool FoodFirstNow(int foodDays, int grainDays)
        {
            return CashFloor.FoodFirst(foodDays, grainDays, AutoTraderConfig.KeepGrainDaysValue, RunBand(), AutoTraderConfig.ResupplyValue);
        }

        // The total food top-up (KeepFoodDays) is due: restock on, the run's band Comfortable, total food short of the target.
        private bool TopUpNow(int foodDays)
        {
            return FoodReserve.TopUpWanted(AutoTraderConfig.ResupplyValue, RunBand() == CashBand.Comfortable, foodDays,
                AutoTraderConfig.KeepFoodDaysValue);
        }

        // Whether the merchant has grain on sale right now (read per buy pass and after each grain stack).
        private void RefreshGrainOnSale()
        {
            _grainOnSale = _logicConnector.GetGrainPrice() > 0;
        }

        // C = W + F once the trade screen is open (F needs the merchant's food prices) and again right before the
        // release decision (the food bought since then lowers F). A failure leaves F at 0 (C = W) on the first read,
        // and the previous figures later; it never stops the run.
        // "[run] start ..." once the cash floor and the food figures of this run are known.
        private void ProofRunStart()
        {
            try
            {
                int foodDays = _logicConnector.GetFoodDaysRemaining();
                int grainDays = GrainDaysNow();
                AutoTraderHelpers.ProofLine(ProofLines.RunStart(_logicConnector.GetTradePlaceName(), CurrentGold(), _startBand.ToString(),
                    _cashFloor, grainDays, AutoTraderConfig.KeepGrainDaysValue, foodDays));
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("AutoTraderLogic.ProofRunStart", e);
            }
        }

        // "[held] ..." (what the run kept and why) and "[run] end ..."; the day counters take the run.
        private void ProofRunEnd(TradeRunReport report)
        {
            try
            {
                _proofTrades.Flush();
                if (report != null)
                {
                    AutoTraderHelpers.ProofLine(ProofLines.Held(report.Lines));
                }
                long net = _availablePlayerGold - _runStartAvailable;
                int grainDays = int.MaxValue;
                int foodDays = int.MaxValue;
                try
                {
                    grainDays = GrainDaysNow();
                    foodDays = _logicConnector.GetFoodDaysRemaining();
                }
                catch (Exception e)
                {
                    // A failed run may leave no readable party state; the line still has to come out.
                    AutoTraderHelpers.LogError("AutoTraderLogic.ProofRunEnd food figures", e);
                }
                AutoTraderHelpers.ProofLine(ProofLines.RunEnd(_unitsSold, _unitsBought, net, _runInitialGold, _runInitialGold + net,
                    grainDays, AutoTraderConfig.KeepGrainDaysValue, foodDays, _runAborted));
                _dayRuns++;
                _dayNet += net;
                _dayForcedSales += _runForcedSales;
                _dayStopgaps += _foodLog.StopgapUnits;
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("AutoTraderLogic.ProofRunEnd", e);
            }
        }

        /// <summary>
        /// The "[day] ..." line for the day that just ended, or null when no run happened since the last one (nothing changed).
        /// Resets the day counters.
        /// </summary>
        public string TakeDailyProofLine()
        {
            if (_dayRuns == 0)
            {
                return null;
            }
            long gold = Hero.MainHero.Gold;
            string line = ProofLines.Day(gold, CashFloor.BandOf(gold, _cashFloor).ToString(), _cashFloor,
                MobileParty.MainParty.GetNumDaysForFoodToLast(), _dayRuns, _dayNet, _dayForcedSales, _dayStopgaps);
            _dayRuns = 0;
            _dayNet = 0;
            _dayForcedSales = 0;
            _dayStopgaps = 0;
            return line;
        }

        /// <summary>The workshop ledger (saved with the campaign by TradeBehavior).</summary>
        public WorkshopLedger WorkshopLedger
        {
            get { return _workshops.Ledger; }
            set { _workshops.Ledger = value ?? new WorkshopLedger(); }
        }

        /// <summary>
        /// A new campaign or a loaded save starts (TradeBehavior constructor): forgets what this session learned from the
        /// previous campaign (workshop day guard, cached items, the cash floor of the last run).
        /// </summary>
        public void ResetWorkshopSession()
        {
            _cashFloorKnown = false;
            _cashFloor = 0;
            _workshops.ResetSession();
        }

        /// <summary>
        /// Shadow mode of the workshop output share, once per campaign day: plans every owned workshop and writes the proof
        /// lines; changes nothing in the game. Never throws: a failure (also in the MCM refresh or the gold read) is logged
        /// once per session and the daily evaluation is skipped.
        /// </summary>
        public void EvaluateWorkshopsDaily()
        {
            try
            {
                // A switch changed in MCM since the last run counts from the next day on.
                AutoTraderMcmSettings.Apply();
                if (!AutoTraderConfig.ManageWorkshopsValue)
                {
                    return;
                }
                _workshops.EvaluateDay(Hero.MainHero.Gold, _cashFloor, _cashFloorKnown);
            }
            catch (Exception e)
            {
                if (!_workshopDailyFailureLogged)
                {
                    _workshopDailyFailureLogged = true;
                    AutoTraderHelpers.LogError("AutoTraderLogic.EvaluateWorkshopsDaily", e);
                }
            }
        }

        private void ComputeCashFloor()
        {
            _cashFloorKnown = RefreshCashFloor(true);
            _startBand = CashFloor.BandOf(CurrentGold(), _cashFloor);
            int floor = _cashFloor;
            _reportGuard.Run("cash floor", () => _report.SetCashFloor(floor));
        }

        // False when the food need could not be read and the floor fell back to the wage need.
        private bool RefreshCashFloor(bool initial)
        {
            try
            {
                int foodDays = _logicConnector.GetFoodDaysRemaining();
                if (initial)
                {
                    try
                    {
                        _dailyFoodUse = _logicConnector.GetDailyFoodUse();
                    }
                    catch (Exception e)
                    {
                        _dailyFoodUse = 0.0;
                        _foodUseUnknown = true;
                        AutoTraderHelpers.LogError("AutoTraderLogic.GetDailyFoodUse", e);
                    }
                    if (_dailyFoodUse <= 0.0)
                    {
                        AutoTraderHelpers.Proof("food", "daily food use unknown - grain reserve skipped this run");
                    }
                }
                int grainDays = GrainDaysNow();
                int reservePrice = FoodReserve.ReservePrice(_logicConnector.GetGrainPrice(), _logicConnector.GetCheapestFoodPrice());
                _foodNeed = CashFloor.FoodNeed(AutoTraderConfig.KeepGrainDaysValue, grainDays, _dailyFoodUse, reservePrice);
                _cashFloor = CashFloor.Compute(_wageNeed, _foodNeed);
                AutoTraderHelpers.PrintDebugMessage("cash floor: " + (initial ? "start" : "recomputed") + " W=" + _wageNeed + " F=" + _foodNeed
                    + " C=" + _cashFloor + " band=" + CashFloor.BandOf(CurrentGold(), _cashFloor) + " gold=" + CurrentGold() + " foodDays=" + foodDays
                    + " grainDays=" + grainDays + " grainPrice=" + reservePrice);
                return true;
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("AutoTraderLogic.RefreshCashFloor", e);
                if (initial)
                {
                    _foodNeed = 0;
                    _cashFloor = _wageNeed;
                }
                AutoTraderHelpers.PrintDebugMessage("cash floor: food need could not be read, using C=" + _cashFloor + ": " + e.ToString());
                return false;
            }
        }

        // After the normal sell pass: when the gold is still below C, sell held goods until it reaches 2C
        // (rule 1 of SPEC-CASH-FLOOR.md), then decide whether only food may be bought (rule 3).
        private void ReleaseHeldGoods()
        {
            AutoTraderHelpers.PrintDebugMessage("##### Cash floor check #####");
            RefreshCashFloor(false);
            int decisionFloor = _cashFloor;
            _reportGuard.Run("cash floor", () => _report.SetCashFloor(decisionFloor));
            long gold = CurrentGold();
            AutoTraderHelpers.PrintDebugMessage("cash floor: after the sell pass gold=" + gold + " spentNonFood=" + _spentThisRunNonFood + " C=" + _cashFloor
                + " band=" + CashFloor.BandOf(gold, _cashFloor) + " startBand=" + _startBand);
            if (CashFloor.ReleaseNeeded(AutoTraderConfig.SellHeldGoodsWhenShortValue, gold, _spentThisRunNonFood, _cashFloor))
            {
                _releasePassRan = true;
                _proofTrades.Flush();
                AutoTraderHelpers.Proof("floor", "release start gold=" + gold + " C=" + _cashFloor + " target=" + (2L * _cashFloor));
                int released = ReleasePass();
                _proofTrades.Flush();
                AutoTraderHelpers.Proof("floor", "release stop gold=" + CurrentGold() + " C=" + _cashFloor + " sold=" + released);
                ReportReleased();
            }

            _foodOnly = CashFloor.FoodOnly(CurrentGold(), _spentThisRunNonFood, _foodNeed, AutoTraderConfig.ResupplyValue);
            if (_foodOnly)
            {
                _proofTrades.Flush();
                AutoTraderHelpers.Proof("floor", "food-only gold=" + CurrentGold() + " F=" + _foodNeed + " (nothing more to release)");
            }
        }

        // Sells held trade goods in CashFloor.ReleaseOrder, unit by unit, until the gold reaches 2C or nothing is left.
        private int ReleasePass()
        {
            int unitsSold = 0;
            AutoTraderHelpers.PrintDebugMessage("##### Releasing held goods #####");
            _logicConnector.IsBuying = false;
            var candidates = new List<ReleaseCandidate>();
            foreach (string stackKey in _logicConnector.GetPlayerItemRosterKeys())
            {
                if (!_logicConnector.SetCurrentElementByKey(stackKey) || !IsReleasable())
                {
                    continue;
                }
                candidates.Add(new ReleaseCandidate(stackKey, _logicConnector.GetCostOfRosterElement(),
                    _logicConnector.GetAveragePurchasePrice(), _logicConnector.GetItemWeight()));
            }

            var market = new ReleaseMarket(this);
            foreach (CashFloor.ReleaseOutcome outcome in CashFloor.RunRelease(market, CashFloor.ReleaseOrder(candidates), _cashFloor))
            {
                AutoTraderHelpers.PrintDebugMessage("cash floor: " + outcome.StackKey + " sold " + outcome.UnitsSold + " stop=" + outcome.Stop);
                unitsSold += outcome.UnitsSold;
                // A stack sold out is no longer held back for a better market.
                if (outcome.Stop == CashFloor.ReleaseStop.OutOfStock)
                {
                    string soldOutKey = outcome.StackKey;
                    _reportGuard.Run("drop kept", () => _report.RemoveKept(soldOutKey));
                    int held = _heldStacks.IndexOf(soldOutKey);
                    if (held >= 0)
                    {
                        _heldStacks.RemoveAt(held);
                        _heldGoods.RemoveAt(held);
                    }
                }
            }
            return unitsSold;
        }

        // The release loop's view of the trade screen. The merchant's gold is checked without noting the stack as
        // gold-blocked, so released goods are never deposited into the stash for lack of merchant gold.
        private sealed class ReleaseMarket : CashFloor.IReleaseMarket
        {
            private readonly AutoTraderLogic _logic;
            private string _name;
            private int _averagePurchase;

            public ReleaseMarket(AutoTraderLogic logic)
            {
                _logic = logic;
            }

            public bool Select(string stackKey)
            {
                if (!_logic._logicConnector.SetCurrentElementByKey(stackKey))
                {
                    return false;
                }
                _name = _logic._logicConnector.GetItemName();
                _averagePurchase = _logic._logicConnector.GetAveragePurchasePrice();
                return true;
            }

            public int Amount { get { return _logic._logicConnector.GetItemAmount(); } }

            public int UnitPrice { get { return _logic._logicConnector.GetCostOfRosterElement(); } }

            public long Gold { get { return _logic.CurrentGold(); } }

            public long MerchantGold { get { return _logic._availableMerchantGold; } }

            public bool SellUnit(string stackKey, int price)
            {
                _logic._pendingSellBudget = SellBudget.None;
                _logic._pendingReason = ReportReason.SoldToCoverWages;
                _logic._pendingPurchasePrice = _averagePurchase;
                if (!_logic.ReserveAllowsRelease())
                {
                    return false;
                }
                if (!_logic.ProcessTransaction(price))
                {
                    return false;
                }
                _logic._releaseTally.Add(_name, price, _averagePurchase);
                AutoTraderHelpers.PrintDebugMessage("cash floor: forced sale " + _name + " price=" + price + " paid=" + _averagePurchase
                    + " gold=" + _logic.CurrentGold() + " C=" + _logic._cashFloor);
                return true;
            }
        }

        // A held stack the release pass may sell: a plain trade good the normal pass did not sell. Grain (the reserve),
        // animals, gear, locked/quest/already traded stacks and smithing reserves are never released.
        private bool IsReleasable()
        {
            bool filtered = _logicConnector.IsItemFiltered(_boughtItems);
            int amount = _logicConnector.GetItemAmount();
            ItemView view = BuildItemView(_logicConnector.GetCostOfRosterElement(), amount);
            SellDecision decision = SellGate.Evaluate(view, BuildSellSettings(),
                new SellBudgets(_sellRegularBudget, _sellWarBudget, _sellNobleBudget, _sellPackBudget, _sellLivestockBudget));
            return CashFloor.IsReleasable(filtered, amount, _logicConnector.IsItemTradeGood(), _logicConnector.IsHorse(),
                _logicConnector.IsLivestock(), _logicConnector.IsConsumable(), decision.Verdict);
        }

        // Per unit of the release loop: the food reserve is never undercut (FoodReserve.MayLeave, figures read live).
        private bool ReserveAllowsRelease()
        {
            if (!_logicConnector.IsConsumable())
            {
                return true;
            }
            bool may = !_foodUseUnknown && FoodReserve.MayLeave(_logicConnector.IsItemGrain(), _logicConnector.GetGrainCount(),
                _logicConnector.GetFoodUnits(), AutoTraderConfig.KeepGrainDaysValue, _dailyFoodUse);
            if (!may)
            {
                AutoTraderHelpers.PrintDebugMessage("cash floor: not releasing food below the reserve");
            }
            return may;
        }

        // The one extra chat line of a run that released goods: what went and what it cost.
        private void ReportReleased()
        {
            if (_releaseTally.TotalUnits == 0)
            {
                return;
            }
            string what = AutoTraderHelpers.TextSafe(_releaseTally.Describe(4, AutoTraderHelpers.AndMore));
            long loss = _releaseTally.LossGold;
            TextObject line = loss > 0
                ? new TextObject("{=AutoTrader_Msg_SoldToCoverWages}Sold {WHAT} to cover wages (-{LOSS} loss).")
                    .SetTextVariable("WHAT", what).SetTextVariable("LOSS", loss.ToString("N0", GameCulture()))
                : new TextObject("{=AutoTrader_Msg_SoldToCoverWagesNoLoss}Sold {WHAT} to cover wages.")
                    .SetTextVariable("WHAT", what);
            AutoTraderHelpers.PrintMessage(line.ToString(), coveredByProofLog: true);
        }

        // The game's text language decides the number format, as in the trade report.
        private static System.Globalization.CultureInfo GameCulture()
        {
            try
            {
                return ReportCulture.FromLanguageId(MBTextManager.ActiveTextLanguage);
            }
            catch (Exception swallowed)
            {
                AutoTraderHelpers.LogError("AutoTraderLogic.GameCulture", swallowed);
                return System.Globalization.CultureInfo.InvariantCulture;
            }
        }

        // Speed-aware mount trading: determines once per run how many mounts to buy or sell,
        // per category, keeping war/noble mounts needed for troop upgrades. The pure decision
        // logic lives engine-free in SpeedTrading.PartySpeedAdvisor.
        private void ComputeMountBudgets()
        {
            _fleetFiguresActive = _logicConnector.UsesFleetFigures();
            _buyRegularBudget = 0;
            _buyPackBudget = 0;
            _sellRegularBudget = 0;
            _sellWarBudget = 0;
            _sellNobleBudget = 0;
            _sellPackBudget = 0;
            _sellLivestockBudget = 0;
            _buyLivestockBudget = 0;

            int warReserve = AutoTraderConfig.ReserveUpgradeMountsValue ? _logicConnector.GetWarMountUpgradeReserve() : 0;
            int nobleReserve = AutoTraderConfig.ReserveUpgradeMountsValue ? _logicConnector.GetNobleMountUpgradeReserve() : 0;

            PartySnapshot snapshot = new PartySnapshot(
                _logicConnector.GetNumPartyMembers(),
                _logicConnector.GetNumFootTroops(),
                _logicConnector.GetNumRegularRidingMounts(),
                _logicConnector.GetNumWarMounts(),
                _logicConnector.GetNumNobleMounts(),
                _logicConnector.GetNumPackAnimals(),
                _logicConnector.GetNumLivestockAnimals(),
                warReserve,
                nobleReserve,
                _logicConnector.GetCurrentWeight(),
                _logicConnector.GetInventoryCapacity());

            AutoTraderHelpers.PrintDebugMessage(" - [mount] snapshot members=" + snapshot.MemberCount + " foot=" + snapshot.FootTroopCount
                + " reg=" + snapshot.RegularMounts + " war=" + snapshot.WarMounts + " noble=" + snapshot.NobleMounts
                + " pack=" + snapshot.PackAnimals + " livestock=" + snapshot.Livestock
                + " reserves w/n=" + warReserve + "/" + nobleReserve);

            // "Sell all (junk)" sells every livestock animal in the same run's sell pass (SellGate), so
            // buying any would only pay the spread twice.
            bool buyLivestock = AutoTraderConfig.BuyLivestockValue && !AutoTraderConfig.JunkCattleValue;
            if (AutoTraderConfig.BuyLivestockValue && AutoTraderConfig.JunkCattleValue)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [livestock] not buying: livestock policy is 'Sell all (junk)'");
            }

            PartySpeedAdvisor advisor = new PartySpeedAdvisor(
                AutoTraderConfig.SellNobleMountsValue,
                AutoTraderConfig.ManagePackAnimalHerdValue && !AutoTraderConfig.ProtectPackAnimalsValue,
                AutoTraderConfig.ManageLivestockHerdValue,
                AutoTraderConfig.KeepLivestockReserveValue,
                AutoTraderConfig.UseInventorySpaceValue,
                buyLivestock,
                AutoTraderConfig.TradeBufferPercentValue);
            MountRecommendation recommendation = advisor.Recommend(snapshot)
                .ForMountMode(AutoTraderConfig.SpeedAwareMountsValue);

            _buyRegularBudget = recommendation.BuyRegular;
            _buyPackBudget = recommendation.BuyPack;
            _sellRegularBudget = recommendation.SellRegular;
            _sellWarBudget = recommendation.SellWar;
            _sellNobleBudget = recommendation.SellNoble;
            _sellPackBudget = recommendation.SellPack;
            _sellLivestockBudget = recommendation.SellLivestock;
            _buyLivestockBudget = recommendation.BuyLivestock;
            AutoTraderHelpers.PrintDebugMessage(" - mount plan: " + recommendation.Reason
                + " [buyLivestock=" + _buyLivestockBudget + " buffer=" + AutoTraderConfig.TradeBufferPercentValue + "%]");

            _herdLedger = _logicConnector.GetHerdFigures();
            _herdMen = snapshot.MemberCount;
            _livestockKeep = LivestockTrade.KeepFloor(AutoTraderConfig.KeepLivestockReserveValue, buyLivestock,
                recommendation.HerdLivestockTarget);
            _tradeLivestockRun = AutoTraderConfig.TradeLivestockActive && !_logicConnector.IsCaravan;
            _pendingTradeDetail = null;
            _livestockOffers.Clear();
            _livestockPlannedStacks.Clear();
            if (AutoTraderConfig.TradeLivestockValue && !AutoTraderConfig.TradeLivestockActive)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [livestock] not trading: policy "
                    + (AutoTraderConfig.JunkCattleValue ? "junk" : "keep"));
            }
            else if (_tradeLivestockRun)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [livestock] herd=" + _herdLedger.Herd + "/" + _herdMen + " (pack " + _herdLedger.Pack
                    + " livestock " + _herdLedger.Livestock + " excessMounts " + _herdLedger.ExcessMounts + ") keep=" + _livestockKeep
                    + " minMargin=" + AutoTraderConfig.LivestockMinMarginPercentValue + "%");
            }

            // The advisor plans by land rules. At sea there is no mounted-footmen bonus and no
            // pack-animal capacity, while every animal takes up hold space; livestock stays as the
            // food reserve and is weighed by sea rules in the buy pass.
            if (_fleetFiguresActive && (_buyRegularBudget > 0 || _buyPackBudget > 0))
            {
                AutoTraderHelpers.PrintDebugMessage(" - [mount] fleet basis: not buying riding mounts (" + _buyRegularBudget
                    + ") or pack animals (" + _buyPackBudget + "), they only add weight in the hold");
                _buyRegularBudget = 0;
                _buyPackBudget = 0;
            }
        }

        private void Sell()
        {
            AutoTraderHelpers.PrintDebugMessage("##### Selling #####");
            _logicConnector.IsBuying = false;
            var itemSellList = new List<KeyValuePair<string, KeyValuePair<float, float>>>();

            // Keys, not names: two stacks of one good (another modifier, a quest item) share the name.
            // The keys are taken up front because a stack that sells out leaves the roster and the
            // roster moves its last element into the gap.
            foreach (string stackKey in _logicConnector.GetPlayerItemRosterKeys())
            {
                AutoTraderHelpers.PrintDebugMessage("-------------------------------------------------------------------");
                if (!_logicConnector.SetCurrentElementByKey(stackKey))
                {
                    AutoTraderHelpers.PrintDebugMessage(" - skipping because the stack is gone");
                    continue;
                }
                _currentSellItemName = _logicConnector.GetItemName();
                AutoTraderHelpers.PrintDebugMessage(" - current item: " + _currentSellItemName);

                // Check if its filtered
                ReportReason filterReason;
                string filterDetail;
                if (_logicConnector.IsItemFiltered(_boughtItems, out filterReason, out filterDetail))
                {
                    AutoTraderHelpers.PrintDebugMessage(" - Item is filtered!");
                    ReportKept(filterReason, filterDetail);
                    AttachNearbyPrices(stackKey, _logicConnector.GetNearbyReportOffers);
                    continue;
                }

                int amount = _logicConnector.GetItemAmount();
                if (amount < 1)
                {
                    AutoTraderHelpers.PrintDebugMessage(" - skipping because amount is less than 1");
                    continue;
                }

                // TODO: Change on simple AI
                float averagePrice = GetAveragePrice();

                // Loss floor: what was paid for this stack, and - read only when the veto is first
                // asked for it - what the other towns pay. At most one scan per stack.
                int averagePurchase = _logicConnector.GetAveragePurchasePrice();
                IReadOnlyList<MarketOffer> offers = null;
                bool offersRead = false;
                Func<IReadOnlyList<MarketOffer>> getOffers = () =>
                {
                    if (!offersRead)
                    {
                        offers = _logicConnector.GetNearbySellOffers();
                        offersRead = true;
                    }
                    return offers;
                };

                // Sell items one by one
                bool canSell = false;
                do
                {
                    int buyout_price = 0;
                    canSell = CanSell(averagePrice, amount, averagePurchase, getOffers, out buyout_price);
                    if (canSell)
                    {
                        // Update members
                        if (!ProcessTransaction(buyout_price))
                        {
                            // The game refused this item; retrying it would only be refused again.
                            break;
                        }
                        amount--;
                    }

                } while (canSell && amount > 0);

                // Reuse the loss floor's scan when it ran; otherwise the quiet report scan.
                AttachNearbyPrices(stackKey, () => offersRead ? offers : _logicConnector.GetNearbyReportOffers());
            }
        }

        // Notes the current sell-pass stack as held back; the recorder keeps only rule-based holds.
        private void ReportKept(ReportReason reason, string detail)
        {
            string itemName = _currentSellItemName;
            _reportGuard.Run("record kept", () =>
            {
                string stackKey = _logicConnector.GetCurrentStackKey();
                _report.RecordKept(stackKey, StackKey.ItemIdOf(stackKey), itemName, reason, detail, _logicConnector.GetItemAmount());
            });
        }

        // Best nearby sell prices for a stack the report lists as sold or kept. Read at most once per
        // stack, and through the sell pass's lazy scan, so the loss floor and the report share one scan.
        private void AttachNearbyPrices(string stackKey, Func<IReadOnlyList<MarketOffer>> getOffers)
        {
            _reportGuard.Run("nearby prices", () =>
            {
                if (!_report.NeedsNearbyPrices(stackKey))
                {
                    return;
                }

                var nearby = new List<NearbyPrice>();
                // The nearby prices are optional: a failed scan leaves the line without them and the report on.
                IReadOnlyList<MarketOffer> offers = null;
                if (!_nearbyScanFailed)
                {
                    try
                    {
                        offers = getOffers();
                    }
                    catch (Exception e)
                    {
                        AutoTraderHelpers.LogError("AutoTraderLogic.AttachNearbyPrices", e);
                        _nearbyScanFailed = true;
                        AutoTraderHelpers.PrintDebugMessage("Trade report: nearby prices skipped for the rest of this run: " + e.ToString());
                    }
                }
                if (offers != null)
                {
                    foreach (MarketOffer offer in offers)
                    {
                        nearby.Add(new NearbyPrice(offer.TownName, offer.SellPrice, offer.Distance));
                    }
                }
                _report.SetNearbyPrices(stackKey, nearby);
            });
        }

        private void BuyProcess(Func<bool> filterFunc)
        {
            AutoTraderHelpers.PrintDebugMessage("##### Executing buy process #####");

            _logicConnector.IsBuying = true;
            var candidates = new List<BuyCandidate>();
            int hardwoodCount = _logicConnector.GetHardwoodCount();
            int hardwoodTarget = AutoTraderSpecialRules.EffectiveHardwoodTarget(_logicConnector);
            _carriedHardwoodYield = _logicConnector.GetCarriedSmeltHardwoodYield();
            int foodDays = _logicConnector.GetFoodDaysRemaining();
            int grainDays = GrainDaysNow();
            bool foodFirst = FoodFirstNow(foodDays, grainDays);
            int grainTarget = AutoTraderConfig.KeepGrainDaysValue;
            bool topUp = TopUpNow(foodDays);
            RefreshGrainOnSale();
            // Food that may be bought for the reserve ranks first (grain, then by unit price): grain below its target,
            // other food only while the stopgap is allowed. Resale food keeps the normal ranking.
            bool grainWanted = AutoTraderConfig.ResupplyValue && grainDays < grainTarget;
            bool stopgapWanted = FoodReserve.StopgapAllowed(AutoTraderConfig.ResupplyValue, _grainOnSale, foodDays,
                AutoTraderConfig.KeepGrainDaysValue);
            AutoTraderHelpers.PrintDebugMessage(" - [food] foodDays=" + foodDays + " grainDays=" + grainDays + " target=" + grainTarget
                + " grainOnSale=" + _grainOnSale + " topUp=" + topUp);
            AutoTraderHelpers.PrintDebugMessage(" - [hardwood] stock=" + hardwoodCount + " carried yield=" + _carriedHardwoodYield
                + " target=" + hardwoodTarget);

            // Loop through all items of merchant
            for (int itemId = 0; itemId < _logicConnector.GetMerchantItemRosterSize(); itemId++)
            {
                AutoTraderHelpers.PrintDebugMessage("-------------------------------------------------------------------");
                AutoTraderHelpers.PrintDebugMessage(" - current item ID: " + itemId.ToString());
                _logicConnector.SetCurrentElementById(itemId);

                if (filterFunc())
                {
                    AutoTraderHelpers.PrintDebugMessage(" - skipping because item is filtered");
                    continue;
                }

                int buyoutPrice = _logicConnector.GetItemPrice();
                float averagePrice = GetAveragePrice();
                AutoTraderHelpers.PrintDebugMessage(" - average price: " + averagePrice.ToString());

                // Purpose-driven buys (mounts for speed, hardwood, smelt fodder) are not bought for
                // resale profit, so the score is meaningless for them. They form tiers ahead of the
                // resale goods - their own gates in CanBuy still decide whether anything is bought.
                bool isHorse = _logicConnector.IsHorse();
                // Smelt fodder and hardwood count only while stock plus carried smelt yield is below target.
                BuyPurpose purpose = BuyRanking.PurposeFor(isHorse, isHorse && _logicConnector.IsPackAnimal(),
                    !isHorse && _logicConnector.IsWeapon(), !isHorse && _logicConnector.IsItemHardwood(),
                    AutoTraderConfig.BuySmeltablesForHardwoodValue, AutoTraderConfig.ResupplyHardwoodValue,
                    hardwoodCount, _carriedHardwoodYield, hardwoodTarget,
                    FoodReserve.InFoodTier(_logicConnector.IsConsumable(), _logicConnector.IsItemGrain(), foodFirst, grainWanted, topUp,
                        stopgapWanted, _grainOnSale));

                // Animals weigh nothing on land, but take up hold space under the fleet basis
                // (see CheckBasicBuyRequirements).
                float weight = CurrentCargoWeight();

                AutoTraderHelpers.PrintDebugMessage(" --> adding to buy list!");
                string currentKey = _logicConnector.GetCurrentStackKey();
                candidates.Add(new BuyCandidate(currentKey, buyoutPrice, weight, averagePrice, purpose, _logicConnector.IsItemGrain()));
            }

            // Rank by purpose tier, then by profit per share of the remaining gold and cargo space.
            // The budgets are a snapshot: the order is fixed before the first purchase.
            float rankGold = RankGold();
            float rankCapacity = _availableInventoryCapacity;
            List<BuyCandidate> ordered = BuyRanking.Order(candidates, rankGold, rankCapacity);
            foreach (BuyCandidate c in ordered)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [rank] score=" + BuyRanking.Score(in c, rankGold, rankCapacity).ToString()
                    + " dominant=" + BuyRanking.Dominant(in c, rankGold, rankCapacity).ToString()
                    + " purpose=" + c.Purpose.ToString() + " key=" + c.StackKey);
            }

            // Buy items in ranked order
            AutoTraderHelpers.PrintDebugMessage("### Actual buy loop ###");
            int skippedProfitable = 0;
            foreach (BuyCandidate candidate in ordered)
            {
                AutoTraderHelpers.PrintDebugMessage("-------------------------------------------------------------------");

                string stackKey = candidate.StackKey;
                float averagePrice = candidate.ExpectedSellPrice;
                int boughtUnits = 0;

                // A stack bought out earlier in this loop has left the merchant's roster.
                if (!_logicConnector.SetCurrentElementByKey(stackKey))
                {
                    AutoTraderHelpers.PrintDebugMessage(" - skipping because the stack is gone");
                    continue;
                }
                AutoTraderHelpers.PrintDebugMessage(" - current item Name: " + _logicConnector.GetItemName());
                AutoTraderHelpers.PrintDebugMessage(" - averagePrice: " + averagePrice.ToString());

                int amount = _logicConnector.GetItemAmount();
                int ownAmount = _logicConnector.GetItemAmountInPlayerRoster();

                // Buy items one by one
                bool canBuy = false;
                BuyVerdict firstVerdict = BuyVerdict.CheckPrice;
                bool firstCall = true;
                do
                {
                    int buyout_price = 0;
                    canBuy = CanBuy(averagePrice, amount, ownAmount, firstCall, out buyout_price);
                    if (firstCall)
                    {
                        firstVerdict = _lastBuyVerdict;
                        firstCall = false;
                    }

                    if (canBuy)
                    {
                        // Update members
                        if (!ProcessTransaction(buyout_price))
                        {
                            // The game refused this item; retrying it would only be refused again.
                            break;
                        }
                        amount--;
                        ownAmount++;
                        boughtUnits++;
                    }

                } while (canBuy && amount > 0);

                if (candidate.IsGrain)
                {
                    RefreshGrainOnSale();
                }

                if (BuyRanking.CountsAsSkippedProfitable(boughtUnits, candidate.Profit, firstVerdict))
                {
                    skippedProfitable++;
                }
            }

            AutoTraderHelpers.PrintDebugMessage(" - [rank] pass end: gold left=" + _availablePlayerGold.ToString()
                + " capacity left=" + _availableInventoryCapacity.ToString()
                + " skipped profitable=" + skippedProfitable.ToString());
        }

        private bool RestockFilter()
        {
            // Returns true if filtered
            if (!AutoTraderConfig.ResupplyValue)
            {
                AutoTraderHelpers.PrintDebugMessage("- Skipping resupply due to config");
                return true;
            }
            int foodDays = _logicConnector.GetFoodDaysRemaining();
            if (_logicConnector.GetItemAmount() <= 0)
            {
                AutoTraderHelpers.PrintDebugMessage(" - skipping because out of stock");
                return true;
            }
            if (!_logicConnector.IsConsumable())
            {
                AutoTraderHelpers.PrintDebugMessage(" - skipping because it is not a consumable");
                return true;
            }
            // Only grain restocks the reserve; other food only as a stopgap while the market has no grain.
            if (_logicConnector.IsItemGrain())
            {
                if (GrainDaysNow() >= AutoTraderConfig.KeepGrainDaysValue && !TopUpNow(foodDays))
                {
                    AutoTraderHelpers.PrintDebugMessage(" - skipping restock: grain reserve is covered");
                    return true;
                }
                return false;
            }
            if (!FoodReserve.StopgapAllowed(true, _grainOnSale, foodDays, AutoTraderConfig.KeepGrainDaysValue)
                && !(TopUpNow(foodDays) && !_grainOnSale))
            {
                AutoTraderHelpers.PrintDebugMessage(" - skipping restock: not grain and no stopgap needed");
                return true;
            }
            return false;
        }

        private bool BuyFilter()
        {
            var result = _logicConnector.IsItemFiltered(_soldItems);
            if(result)
                AutoTraderHelpers.PrintDebugMessage(" - skipping because item is filtered");
            return result;
        }

        private void NotePriceBlocked()
        {
            string stackKey = _logicConnector.GetCurrentStackKey();
            if (!_priceBlockedStacks.Contains(stackKey))
            {
                _priceBlockedStacks.Add(stackKey);
            }
        }

        // Moves goods the trader wanted to sell but could not into this town's warehouse, so the
        // surplus stops travelling with the party. Consignment drains it over the next days.
        //
        // Two reasons qualify: the merchant ran out of gold (always), and - while the party is over
        // its cargo quota - a price too poor to sell at here. Both are goods whose first unit passed the
        // keep rules, which says nothing about the rest of the stack: food is therefore limited per unit to
        // what may leave (FoodReserve.LeavableUnits), so the grain reserve is never stored; equipment above
        // the tier, mounts and pack animals were already kept by the gate.
        private void DepositUnsoldGoods()
        {
            _storedUnits = 0;
            if (AutoTraderConfig.WarehouseModeValue == AutoTraderConfig.WarehouseOff)
            {
                return;
            }
            if (!_logicConnector.IsInOwnedTown())
            {
                AutoTraderHelpers.PrintDebugMessage(" - [warehouse] not a town this clan owns, nothing stored");
                return;
            }

            bool overQuota = _overCargoQuota;
            AutoTraderHelpers.PrintDebugMessage(" - [warehouse] owned town: goldBlocked=" + _goldBlockedStacks.Count
                + " priceBlocked=" + _priceBlockedStacks.Count + " overCargoQuota=" + overQuota);

            List<string> stored = new List<string>();
            foreach (string stackKey in _goldBlockedStacks)
            {
                StoreItem(stackKey, stored, ReportReason.MerchantOutOfGold);
            }

            if (overQuota)
            {
                // Animals are never stored (LivestockTrade.MayStash); DepositItemToStash refuses them as well.
                foreach (string stackKey in _priceBlockedStacks)
                {
                    if (!_goldBlockedStacks.Contains(stackKey))
                    {
                        StoreItem(stackKey, stored, ReportReason.OverCargoQuota);
                    }
                }
            }

            if (_storedUnits == 0)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [warehouse] nothing qualified for storage this run");
                return;
            }

            // Say what went in and where to look at it - the vanilla stash screen sits behind
            // "Open stash" in the keep of a town your clan owns, which is easy to miss.
            string what = string.Join(", ", stored.GetRange(0, Math.Min(4, stored.Count)).ToArray());
            if (stored.Count > 4)
            {
                what += " " + AutoTraderHelpers.AndMore(stored.Count - 4);
            }
            AutoTraderHelpers.PrintMessage(
                new TextObject("{=AutoTrader_Msg_WarehouseStored}Warehouse: stored {WHAT}. It now holds {COUNT} items - see them under Keep, Open stash.")
                    .SetTextVariable("WHAT", AutoTraderHelpers.TextSafe(what))
                    .SetTextVariable("COUNT", _logicConnector.GetStashItemCount().ToString()).ToString());
        }

        // Units of a food stack the warehouse may take (figures read live, before the deposit moves anything).
        private int FoodLeavableForDeposit(bool isGrain, int stackUnits)
        {
            if (_foodUseUnknown)
            {
                return 0;
            }
            return FoodReserve.LeavableUnits(isGrain, stackUnits, _logicConnector.GetGrainCount(), _logicConnector.GetFoodUnits(),
                _dailyFoodUse, AutoTraderConfig.KeepGrainDaysValue);
        }

        // The stack is addressed by its key; the on-screen list names the good.
        private void StoreItem(string stackKey, List<string> stored, ReportReason reason)
        {
            string itemName;
            int amount = _logicConnector.DepositItemToStash(stackKey, FoodLeavableForDeposit, out itemName);
            if (amount <= 0)
            {
                return;
            }
            _storedUnits += amount;
            _reportGuard.Run("record stored", () => _report.RecordStored(stackKey, StackKey.ItemIdOf(stackKey), itemName, amount, reason));
            stored.Add($"{amount}x {itemName}");

            // Stored goods are no longer held for a better market; the warehouse line names them.
            int held = _heldStacks.IndexOf(stackKey);
            if (held >= 0)
            {
                _heldStacks.RemoveAt(held);
                _heldGoods.RemoveAt(held);
            }
        }

        // Shows a concise on-screen summary of what the trade run did.
        private void PrintTradeSummary(int netGold)
        {
            if (_unitsBought == 0 && _unitsSold == 0 && _storedUnits == 0)
            {
                return;
            }

            string goldText = (netGold >= 0 ? "+" : "") + netGold.ToString();
            string summary = new TextObject("{=AutoTrader_Msg_TradeSummary}AutoTrader: sold {SOLD}, bought {BOUGHT} items, net {NET} gold.")
                .SetTextVariable("SOLD", _unitsSold.ToString())
                .SetTextVariable("BOUGHT", _unitsBought.ToString())
                .SetTextVariable("NET", goldText).ToString();
            if (_mountsBought > 0 || _mountsSold > 0)
            {
                summary += " " + new TextObject("{=AutoTrader_Msg_TradeSummaryMounts}Mounts +{BOUGHT}/-{SOLD}.")
                    .SetTextVariable("BOUGHT", _mountsBought.ToString())
                    .SetTextVariable("SOLD", _mountsSold.ToString()).ToString();
            }
            if (_storedUnits > 0)
            {
                summary += " " + new TextObject("{=AutoTrader_Msg_TradeSummaryStored}Stored {COUNT} in the warehouse (merchant out of gold).")
                    .SetTextVariable("COUNT", _storedUnits.ToString()).ToString();
            }
            // Points to the window that holds the details (rubric 8), only when the run's report will be kept.
            if (!_reportGuard.Disabled && _report.HasLines)
            {
                summary += " " + new TextObject(AutoTrader.Report.ReportTexts.ChatSuffix).ToString();
            }
            AutoTraderHelpers.PrintMessage(summary, coveredByProofLog: true);
        }

        // Returns false when the game refused the transfer; then nothing is booked.
        private bool ProcessTransaction(int buyoutPrice)
        {
            AutoTraderHelpers.PrintDebugMessage("### Processing transaction ###");
            long goldBefore = CurrentGold();
            // Transfer first: InventoryLogic books the gold itself from the transfers it accepted, so the
            // counters below must follow only those.
            if (!_logicConnector.TransferItem())
            {
                AutoTraderHelpers.PrintDebugMessage(" - transfer rejected by the game, nothing booked");
                return false;
            }

            // The unit is in: now the mount/pack/livestock budget it was approved against is spent.
            if (_logicConnector.IsBuying)
            {
                ConsumeBuyBudget(_pendingBuyBudget);
                _pendingBuyBudget = BuyBudget.None;
            }
            else
            {
                ConsumeSellBudget(_pendingSellBudget);
                _pendingSellBudget = SellBudget.None;
            }

            // Update available gold
            _availablePlayerGold += _logicConnector.IsBuying ? -buyoutPrice : buyoutPrice;
            if (CashFloor.CountsAsNonFoodSpend(_logicConnector.IsBuying, _logicConnector.IsConsumable()))
            {
                _spentThisRunNonFood += buyoutPrice;
            }
            _availableMerchantGold += _logicConnector.IsBuying ? buyoutPrice : -buyoutPrice;
            bool isMount = _logicConnector.IsHorse();
            // The herd cap holds across all buys of the run: every animal that moves is booked.
            bool isLivestock = _logicConnector.IsLivestock();
            if (isLivestock || (isMount && _logicConnector.IsPackAnimal()))
            {
                HerdKind kind = isLivestock ? HerdKind.Livestock : HerdKind.Pack;
                if (_logicConnector.IsBuying)
                {
                    _herdLedger.Bought(kind);
                }
                else
                {
                    if (_herdLedger.Sold(kind))
                    {
                        AutoTraderHelpers.PrintDebugMessage(" - [livestock] herd ledger would go below zero (" + kind + "), clamped at 0");
                    }
                }
            }
            if (_logicConnector.IsBuying)
            {
                _unitsBought++;
                if (isMount)
                {
                    _mountsBought++;
                }
            }
            else
            {
                _unitsSold++;
                if (isMount)
                {
                    _mountsSold++;
                }
            }

            // Mark the item
            string name = _logicConnector.GetItemName();
            _reportGuard.Run("record unit", () =>
            {
                string bookedKey = _logicConnector.GetCurrentStackKey();
                _report.RecordUnit(_logicConnector.IsBuying ? ReportAction.Bought : ReportAction.Sold, bookedKey,
                    StackKey.ItemIdOf(bookedKey), name, buyoutPrice, _pendingReason,
                    _logicConnector.IsBuying ? 0 : _pendingPurchasePrice);
            });
            if (_logicConnector.IsBuying && _logicConnector.IsConsumable())
            {
                NoteFoodUnit(name, _pendingReason);
            }
            _proofTrades.Add(_logicConnector.IsBuying, name, buyoutPrice, _pendingReason, goldBefore, CurrentGold(),
                LivestockProofDetail(isLivestock, buyoutPrice));
            if (!_logicConnector.IsBuying && _pendingReason == ReportReason.SoldToCoverWages)
            {
                _runForcedSales++;
            }
            _pendingReason = ReportReason.None;
            _pendingTradeDetail = null;
            if (_logicConnector.IsBuying)
            {
                if (!_boughtItems.Exists(x => x == name))
                    _boughtItems.Add(name);
            } else
            {
                if (!_soldItems.Exists(x => x == name))
                    _soldItems.Add(name);
            }

            // Update available weight (after the transfer: MobileParty.TotalWeightCarried is recomputed
            // when the party's ItemRoster changes, so only now it includes this unit)
            UpdateAvailableInventoryCapacity();
            return true;
        }

        // Books one bought food unit for the grain reserve chat line and the [day] stopgap count.
        private void NoteFoodUnit(string name, ReportReason reason)
        {
            _foodLog.AddBought(name, reason == ReportReason.GrainReserve, reason == ReportReason.FoodStopgap);
        }

        // At the end of a run: the grain reserve row of the report and the one chat line (only when the reserve was
        // bought or a stopgap happened). The log needs no food line of its own: [buy]/[sell] carry the units and reasons,
        // [run] start/end the grain and food days.
        private void ReportFoodRun()
        {
            try
            {
                int grainDays = GrainDaysNow();
                int keepDays = AutoTraderConfig.KeepGrainDaysValue;
                if (grainDays != int.MaxValue)
                {
                    _reportGuard.Run("grain reserve", () => _report.SetGrainReserve(grainDays, keepDays));
                }
                if (_foodLog.StopgapUnits > 0)
                {
                    AutoTraderHelpers.PrintMessage(new TextObject("{=AutoTrader_Msg_FoodStopgap}No grain on sale here: bought {WHAT} as a stopgap (grain reserve {DAYS} of {TARGET} days).")
                        .SetTextVariable("WHAT", AutoTraderHelpers.TextSafe(_foodLog.DescribeStopgap()))
                        .SetTextVariable("DAYS", grainDays.ToString())
                        .SetTextVariable("TARGET", keepDays.ToString()).ToString(), coveredByProofLog: true);
                }
                else if (_foodLog.GrainReserveUnits > 0)
                {
                    AutoTraderHelpers.PrintMessage(new TextObject("{=AutoTrader_Msg_GrainReserve}Grain reserve: bought {UNITS} grain ({DAYS} days now).")
                        .SetTextVariable("UNITS", _foodLog.GrainReserveUnits.ToString())
                        .SetTextVariable("DAYS", grainDays.ToString()).ToString(), coveredByProofLog: true);
                }
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("AutoTraderLogic.ReportFoodRun", e);
                AutoTraderHelpers.PrintDebugMessage("food report failed: " + e);
            }
        }

        // Names the current mount's category for logging.
        private string DescribeMountCategory()
        {
            if (_logicConnector.IsPackAnimal())
            {
                return "pack";
            }
            if (_logicConnector.IsNobleMount())
            {
                return "noble";
            }
            if (_logicConnector.IsWarMount())
            {
                return "war";
            }
            return "regular";
        }

        private bool CanBuy(float averagePrice, int amount, int ownAmount, bool firstUnitOfStack, out int buyoutPrice)
        {
            AutoTraderHelpers.PrintDebugMessage("### Can buy check ###");
            _pendingBuyBudget = BuyBudget.None;
            _pendingFodderYield = 0;
            _pendingReason = ReportReason.None;
            _pendingTradeDetail = null;
            _useWageReserve = false;
            // TODO: Refactor, too many return statements

            // Retrieve price
            buyoutPrice = _logicConnector.GetCostOfRosterElement();

            // Everything that decides what is worth buying lives in the engine-free
            // Trading.BuyGate, so it can be unit tested. Only the price logic below stays here.
            ItemView item = BuildItemView(buyoutPrice, amount);
            if (_foodOnly && !item.IsConsumable)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [buy] Skip: cash floor, only food is bought now");
                _lastBuyVerdict = BuyVerdict.Skip;
                return false;
            }
            BuySettings settings = BuildBuySettings();
            BuyDecision decision = BuyGate.Evaluate(item, settings,
                new BuyBudgets(_buyRegularBudget, _buyPackBudget), ownAmount);
            _lastBuyVerdict = decision.Verdict;
            if (decision.Verdict == BuyVerdict.Buy && CashFloor.IsDiscretionary(decision.Code)
                && CashFloor.SkipsDiscretionary(RunBand()))
            {
                AutoTraderHelpers.PrintDebugMessage(" - [buy] Skip: cash floor, " + decision.Reason + " waits until gold is back at 2C (gold="
                    + CurrentGold() + " C=" + _cashFloor + ")");
                _lastBuyVerdict = BuyVerdict.Skip;
                return false;
            }
            bool hardwoodRelevant = (item.IsWeapon && settings.CollectSmeltFodder)
                || (item.IsHardwood && settings.BuyHardwoodDirectly);
            AutoTraderHelpers.PrintDebugMessage(" - [buy] " + decision.Verdict + ": " + decision.Reason
                + (hardwoodRelevant
                    ? " (hardwood stock=" + settings.HardwoodCount + " carried yield=" + settings.CarriedHardwoodYield
                        + " target=" + settings.HardwoodTarget + ")"
                    : ""));

            if (decision.Verdict == BuyVerdict.Skip)
            {
                return false;
            }
            if (decision.Verdict == BuyVerdict.Buy)
            {
                _useWageReserve = CashFloor.WageReserveSpendable(_foodOnly, decision.Code, GrainDaysNow(), AutoTraderConfig.KeepGrainDaysValue);
                if (!CheckBasicBuyRequirements(amount, buyoutPrice, decision.Code))
                {
                    return false;
                }
                if (SkipByReleaseBudget(decision.Code, buyoutPrice))
                {
                    return false;
                }
                _pendingBuyBudget = decision.Budget;
                _pendingReason = decision.Code;
                if (decision.Budget == BuyBudget.SmeltFodder)
                {
                    _pendingFodderYield = item.HardwoodSmeltYield;
                }
                return true;
            }

            // Livestock bought to trade: the margin gate below replaces the generic price gate. The herd path
            // (budget left) keeps the generic gate and the LivestockForHerd branch unchanged.
            if (_tradeLivestockRun && _logicConnector.IsLivestock()
                && !(AutoTraderConfig.BuyLivestockValue && _buyLivestockBudget > 0))
            {
                return CanBuyTradeLivestock(amount, ownAmount, buyoutPrice);
            }

            // Price niveau
            if (AutoTraderConfig.SimpleTradingAI)
            {
                // Case: buying
                float averagePriceFactorItemCategory = _logicConnector.GetAveragePriceFactorItemCategory();
                AutoTraderHelpers.PrintDebugMessage(" - average price factor item category: " + averagePriceFactorItemCategory.ToString());

                if (averagePriceFactorItemCategory != -99.0)
                {
                    float priceFactor = _logicConnector.GetCurrentTownPriceFactor();
                    AutoTraderHelpers.PrintDebugMessage(" - price factor: " + priceFactor.ToString());
                    if (priceFactor > averagePriceFactorItemCategory * 0.8f)
                    {
                        AutoTraderHelpers.PrintDebugMessage(" - do not buy because the price factor is too bad (" + priceFactor.ToString() + " > " + (averagePriceFactorItemCategory * 0.8f).ToString() + ")");
                        return false;
                    }
                        
                } else {
                    AutoTraderHelpers.PrintDebugMessage("- no average price found for " + _logicConnector.GetItemName());
                    return false;
                }
            }
            else
            {
                // Check threshold
                float priceFactor = (float)buyoutPrice / averagePrice;
                AutoTraderHelpers.PrintDebugMessage(" - price factor: " + priceFactor.ToString());
                if (priceFactor > (float)AutoTraderConfig.BuyThresholdValue / 100.0f)
                {
                    AutoTraderHelpers.PrintDebugMessage(" - do not buy because priceFactor is above threshold (" + priceFactor.ToString() + " > " + ((float)AutoTraderConfig.BuyThresholdValue / 100.0f).ToString() + ")");
                    return false;
                }
            }

            // Specials rules after price check
            // Check if we have enough cattle: bought only against the per-run livestock budget
            // (herd room below the party size minus the buffer), so the herd sell side never undoes it.
            if (AutoTraderSpecialRules.CheckBuyCattleCondition(_logicConnector))
            {
                if (_buyLivestockBudget > 0)
                {
                    if (!CheckBasicBuyRequirements(amount, buyoutPrice, ReportReason.LivestockForHerd))
                    {
                        return false;
                    }
                    if (SkipByReleaseBudget(ReportReason.LivestockForHerd, buyoutPrice))
                    {
                        return false;
                    }
                    _pendingBuyBudget = BuyBudget.Livestock;
                    _pendingReason = ReportReason.LivestockForHerd;
                    return true;
                }
                else
                {
                    AutoTraderHelpers.PrintDebugMessage("- do not buy because we need no more cattle");
                    return false; // Don't buy more cattle   
                }
            }

            // Check weight
            if (AutoTraderSpecialRules.CheckBuyMaxCapacityRule(_logicConnector, (int)_logicConnector.GetInventoryCapacity(), ownAmount))
            {
                // A stack the party cannot buy anyway (gold, cargo, stock) is not a floor skip.
                if (!CheckBasicBuyRequirements(amount, buyoutPrice, ReportReason.ResaleProfit))
                {
                    return false;
                }

                if (SkipByReleaseBudget(ReportReason.ResaleProfit, buyoutPrice))
                {
                    return false;
                }

                // A resale stack must be worth the gold and the trade report. Decided once per stack, on
                // its first unit: later units see a smaller remainder and must not cut the stack short.
                if (firstUnitOfStack && IsBelowMinResaleProfit(averagePrice, buyoutPrice, amount, ownAmount))
                {
                    // A deliberate rule rejection, not a missed opportunity: keep it out of "skipped profitable".
                    _lastBuyVerdict = BuyVerdict.Skip;
                    return false;
                }

                // Booked only once the unit is approved; the next CanBuy resets it either way.
                _pendingReason = ReportReason.ResaleProfit;
                return true;
            }
            else
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because we are at capacity");
                return false;
            }
        }

        // One unit of trade livestock (Trading.LivestockTrade): room under the herd cap, then the net margin at the
        // second-best destination after price impact and the capital cost of the travel days.
        private bool CanBuyTradeLivestock(int amount, int ownAmount, int buyoutPrice)
        {
            string name = _logicConnector.GetItemName();
            // Units of this item that will be sold into the destination before this one (the price impact is per item).
            int queue = Math.Min(Math.Max(0, ownAmount), Math.Max(0, _herdLedger.Livestock - _livestockKeep));
            int room = LivestockTrade.Room(_herdMen, AutoTraderConfig.TradeBufferPercentValue, _herdLedger.Herd,
                _buyPackBudget + _buyLivestockBudget);
            int minMargin = AutoTraderConfig.LivestockMinMarginPercentValue;
            // Room and lot limit first: the offers scan (map distances) only runs when a unit could still be bought.
            LivestockOfferSet set = room >= 1 && queue < LivestockTrade.MaxLotUnits ? GetLivestockOffers() : new LivestockOfferSet();
            LivestockBuyDecision decision = LivestockTrade.Decide(room, queue, buyoutPrice, set.Offers, minMargin);
            string facts = "q=" + queue + " price=" + buyoutPrice + " ref=" + decision.Offer.Town + " sell=" + decision.Offer.SellPrice
                + " est=" + LivestockTrade.SellPriceAt(decision.Offer.SellPrice, queue)
                + " days=" + decision.Offer.Days.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " margin=" + FormatPercent(decision.Margin) + " room=" + room + " herd=" + _herdLedger.Herd + "/" + _herdMen;
            if (!decision.Buy)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [livestock] skip " + name + " " + facts + ": " + LivestockSkipText(decision.Skip, set));
                return false;
            }

            // The lot is judged once, on the first trade unit of the stack, like a resale stack.
            if (_livestockPlannedStacks.Add(_logicConnector.GetCurrentStackKey()))
            {
                LivestockLotPlan plan = LivestockTrade.PlanLot(queue, buyoutPrice, room, amount, BuyGold(), set.Offers, minMargin,
                    AutoTraderConfig.MinResaleProfitGoldValue, AutoTraderConfig.MinResaleProfitPercentValue);
                if (plan.Skipped)
                {
                    string planWhy = plan.Units == 0 ? LivestockSkipText(plan.Skip, set)
                        : "expected profit " + plan.ExpectedProfit + " below floor " + plan.Floor;
                    AutoTraderHelpers.PrintDebugMessage(" - [livestock] skip " + name + " " + facts + ": " + planWhy
                        + " [stack " + _logicConnector.GetCurrentStackKey() + "]");
                    _lastBuyVerdict = BuyVerdict.Skip;
                    return false;
                }
            }

            if (!CheckBasicBuyRequirements(amount, buyoutPrice, ReportReason.LivestockForTrade))
            {
                return false;
            }
            if (SkipByReleaseBudget(ReportReason.LivestockForTrade, buyoutPrice))
            {
                return false;
            }
            AutoTraderHelpers.PrintDebugMessage(" - [livestock] buy " + name + " " + facts);
            _pendingBuyBudget = BuyBudget.None;
            _pendingReason = ReportReason.LivestockForTrade;
            _pendingTradeDetail = "margin=" + FormatPercent(decision.Margin) + " to=" + decision.Offer.Town
                + " days=" + decision.Offer.Days.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }

        private static string LivestockSkipText(LivestockSkip skip, LivestockOfferSet set)
        {
            return skip == LivestockSkip.HerdFull ? "herd full"
                : skip == LivestockSkip.LotBeyondRange ? "lot beyond measured range"
                : skip == LivestockSkip.NoOffer ? (set.NoDistance ? "no distance" : set.NoSpeed ? "no speed" : "no offer")
                : "margin below minimum";
        }

        // The destinations of the current livestock stack with their travel days, scanned once per stack and run.
        private LivestockOfferSet GetLivestockOffers()
        {
            string key = _logicConnector.GetCurrentStackKey();
            LivestockOfferSet set;
            if (_livestockOffers.TryGetValue(key, out set))
            {
                return set;
            }
            set = new LivestockOfferSet();
            try
            {
                float speed = _logicConnector.GetPartySpeed();
                float fallback = speed > 0f ? 0f : _logicConnector.GetPartyModelSpeed();
                foreach (MarketOffer offer in _logicConnector.GetNearbySellOffers())
                {
                    double days;
                    if (offer.SellPrice <= 0)
                    {
                        continue;
                    }
                    if (!LivestockTrade.HasDistance(offer.Distance))
                    {
                        set.NoDistance = true;
                        continue;
                    }
                    if (!LivestockTrade.TryTravelDays(offer.Distance, speed, fallback, out days))
                    {
                        set.NoSpeed = true;
                        continue;
                    }
                    set.Offers.Add(new LivestockOffer(offer.SellPrice, days, offer.TownName));
                }
            }
            catch (Exception ex)
            {
                // An engine failure (e.g. the map distance model) means no offer for this stack, never an aborted run.
                AutoTraderHelpers.PrintDebugMessage(" - [livestock] offers scan failed: " + ex.GetType().Name + ": " + ex.Message);
                set.Offers.Clear();
            }
            _livestockOffers[key] = set;
            return set;
        }

        // "+23%" / "-4%", whole percent.
        private static string FormatPercent(double fraction)
        {
            double percent = Math.Round(fraction * 100.0);
            return (percent >= 0.0 ? "+" : "") + percent.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        // The proof-log detail of a livestock line: the herd after the unit, and the margin figures when trading.
        private string LivestockProofDetail(bool isLivestock, int price)
        {
            if (!isLivestock || !_tradeLivestockRun)
            {
                return null;
            }
            string detail = "herd=" + _herdLedger.Herd + "/" + _herdMen;
            if (_logicConnector.IsBuying)
            {
                return _pendingReason == ReportReason.LivestockForTrade && _pendingTradeDetail != null
                    ? detail + " " + _pendingTradeDetail
                    : detail;
            }
            return _pendingPurchasePrice > 0
                ? detail + " margin=" + FormatPercent((double)(price - _pendingPurchasePrice) / _pendingPurchasePrice)
                : detail;
        }

        // The minimum-profit rule for a plain resale stack (Trading.MinResaleProfit); logs each skipped stack.
        private bool IsBelowMinResaleProfit(float averagePrice, int buyoutPrice, int amount, int ownAmount)
        {
            float unitWeight = CurrentCargoWeight();
            int shareRoom = MinResaleProfit.ShareRoomUnits(unitWeight, _logicConnector.GetInventoryCapacity(),
                AutoTraderConfig.MaxCapacityValue, ownAmount);
            MinProfitCheck check = MinResaleProfit.Check(ReportReason.ResaleProfit,
                AutoTraderConfig.MinResaleProfitGoldValue, AutoTraderConfig.MinResaleProfitPercentValue,
                averagePrice, buyoutPrice, amount, _availablePlayerGold, unitWeight,
                _availableInventoryCapacity, shareRoom);
            if (check.Skip)
            {
                AutoTraderHelpers.PrintDebugMessage(" - [buy] skip " + _logicConnector.GetItemName()
                    + ": expected profit " + check.ExpectedProfit + " below floor " + check.Floor
                    + " [stack " + _logicConnector.GetCurrentStackKey() + "]");
            }
            return check.Skip;
        }

        // Snapshots the item on offer for the engine-free sell rules.
        private ItemView BuildItemView(int buyoutPrice, int amount)
        {
            bool isHorse = _logicConnector.IsHorse();
            return new ItemView(
                buyoutPrice,
                amount,
                _logicConnector.GetItemTier(),
                _logicConnector.IsArmor(),
                _logicConnector.IsWeapon(),
                _logicConnector.IsPlayerCraftedWeapon(),
                _logicConnector.GetCurrentItemHardwoodSmeltYield(),
                _logicConnector.IsItemHardwood(),
                isHorse,
                isHorse && _logicConnector.IsPackAnimal(),
                isHorse && _logicConnector.IsWarMount(),
                isHorse && _logicConnector.IsNobleMount(),
                _logicConnector.IsConsumable(),
                _logicConnector.IsItemGrain(),
                _logicConnector.IsLivestock());
        }

        private BuySettings BuildBuySettings()
        {
            int foodDays = _logicConnector.GetFoodDaysRemaining();
            int grainDays = GrainDaysNow();
            return new BuySettings(
                AutoTraderConfig.BuyHorsesValue,
                AutoTraderConfig.SpeedAwareMountsValue,
                _fleetFiguresActive,
                AutoTraderConfig.BuyWeaponsValue,
                AutoTraderConfig.BuySmeltablesForHardwoodValue,
                AutoTraderConfig.ResupplyHardwoodValue,
                _logicConnector.GetHardwoodCount(),
                _carriedHardwoodYield,
                AutoTraderSpecialRules.EffectiveHardwoodTarget(_logicConnector),
                _logicConnector.GetHardwoodUnitValue(),
                AutoTraderConfig.ResupplyValue,
                foodDays,
                grainDays,
                AutoTraderConfig.KeepGrainDaysValue,
                AutoTraderConfig.KeepFoodDaysValue,
                RunBand() == CashBand.Comfortable,
                _dailyFoodUse,
                _grainOnSale,
                AutoTraderConfig.KeepGrainsMaxValue,
                AutoTraderConfig.KeepConsumablesMaxValue);
        }

        private void ConsumeBuyBudget(BuyBudget budget)
        {
            if (budget == BuyBudget.RegularMount)
            {
                _buyRegularBudget--;
            }
            else if (budget == BuyBudget.PackAnimal)
            {
                _buyPackBudget--;
            }
            else if (budget == BuyBudget.Livestock)
            {
                _buyLivestockBudget--;
            }
            else if (budget == BuyBudget.SmeltFodder)
            {
                _carriedHardwoodYield += _pendingFodderYield;
            }
            _pendingFodderYield = 0;
        }

        // Weight one unit of the current item adds to the cargo basis in use: animals weigh nothing
        // on land and their sea weight (naval model, perks included) under the fleet basis.
        private float CurrentCargoWeight()
        {
            bool isHorse = _logicConnector.IsHorse();
            bool isLivestock = _logicConnector.IsLivestock();
            bool fleet = _fleetFiguresActive;
            float seaWeight = fleet && (isHorse || isLivestock) ? _logicConnector.GetItemSeaWeight() : -1f;
            return BuyGate.CargoWeight(isHorse, isHorse && _logicConnector.IsPackAnimal(), isLivestock, fleet,
                _logicConnector.GetItemWeight(), seaWeight);
        }

        private SellSettings BuildSellSettings()
        {
            return new SellSettings(
                EffectiveSellUpToTier(),
                AutoTraderConfig.KeepSmeltingValue,
                AutoTraderConfig.BuySmeltablesForHardwoodValue,
                _logicConnector.GetHardwoodCount(),
                AutoTraderSpecialRules.EffectiveHardwoodTarget(_logicConnector),
                _logicConnector.GetHardwoodUnitValue(),
                AutoTraderConfig.SpeedAwareMountsValue,
                AutoTraderConfig.ProtectPackAnimalsValue,
                AutoTraderConfig.KeepMountsAboveValueValue,
                _logicConnector.GetGrainCount(),
                AutoTraderConfig.KeepGrainDaysValue,
                _dailyFoodUse,
                AutoTraderConfig.KeepGrainsMaxValue,
                AutoTraderConfig.KeepConsumablesMaxValue,
                AutoTraderConfig.JunkCattleValue,
                AutoTraderConfig.ResupplyHardwoodValue || AutoTraderConfig.BuySmeltablesForHardwoodValue,
                AutoTraderConfig.TradeBufferPercentValue,
                AutoTraderConfig.BuyLivestockValue,
                !AutoTraderConfig.SellLivestockValue,
                _logicConnector.GetFoodUnits(),
                AutoTraderConfig.ResupplyValue,
                AutoTraderConfig.ResupplyValue ? int.MaxValue : _logicConnector.GetFoodDaysRemaining(),
                AutoTraderConfig.KeepFoodDaysValue,
                _foodUseUnknown,
                tradeLivestock: _tradeLivestockRun,
                livestockUnits: _herdLedger.Livestock,
                livestockKeep: _livestockKeep);
        }

        /// <summary>
        /// The equipment tier the trader may sell up to. In automatic mode this follows what the
        /// party actually wears, so gear that could still be an upgrade is safe without the player
        /// raising a number by hand as the campaign progresses: anything below the best tier the
        /// heroes carry is loot, anything at or above it is a candidate and is kept.
        /// </summary>
        private int EffectiveSellUpToTier()
        {
            if (!AutoTraderConfig.MatchEquipmentToHeroesValue)
            {
                return AutoTraderConfig.WeaponsArmorTierValue;
            }

            int equipped = _logicConnector.GetBestEquippedTier();
            int effective = Math.Max(1, equipped - 1);
            AutoTraderHelpers.PrintDebugMessage(" - [gear] heroes wear tier " + equipped
                + ", selling up to tier " + effective);
            return effective;
        }

        private void ConsumeSellBudget(SellBudget budget)
        {
            switch (budget)
            {
                case SellBudget.RegularMount:
                    _sellRegularBudget--;
                    break;
                case SellBudget.WarMount:
                    _sellWarBudget--;
                    break;
                case SellBudget.NobleMount:
                    _sellNobleBudget--;
                    break;
                case SellBudget.PackAnimal:
                    _sellPackBudget--;
                    break;
                case SellBudget.Livestock:
                    _sellLivestockBudget--;
                    break;
            }
        }

        private bool CanSell(float averagePrice, int amount, int averagePurchase,
            Func<IReadOnlyList<MarketOffer>> getOffers, out int buyoutPrice)
        {
            AutoTraderHelpers.PrintDebugMessage("### Can sell check ###");
            _pendingSellBudget = SellBudget.None;
            _pendingReason = ReportReason.None;
            _pendingPurchasePrice = averagePurchase;
            // Retrieve price
            buyoutPrice = _logicConnector.GetCostOfRosterElement();

            // Everything that protects an item from being sold, or releases it, is decided in the
            // engine-free Trading.SellGate so it can be unit tested. Only the price logic below
            // stays here, because it needs the live market.
            ItemView itemView = BuildItemView(buyoutPrice, amount);
            SellDecision decision = SellGate.Evaluate(itemView, BuildSellSettings(),
                new SellBudgets(_sellRegularBudget, _sellWarBudget, _sellNobleBudget, _sellPackBudget, _sellLivestockBudget));
            AutoTraderHelpers.PrintDebugMessage(" - [sell] " + decision.Verdict + ": " + decision.Reason);

            if (decision.Verdict == SellVerdict.Keep)
            {
                ReportKept(decision.Code, null);
                return false;
            }
            if (decision.Verdict == SellVerdict.Sell)
            {
                // Only gear the trader may have bought is vetoed; budgeted animal sales and food
                // above the cap serve speed and anti-hoarding, not profit.
                if (SellRules.LossVetoApplies(decision.Verdict, decision.Budget, itemView.IsArmor, itemView.IsWeapon,
                        averagePurchase > 0, AutoTraderConfig.NoLossSalesValue)
                    && HoldForBetterMarket(buyoutPrice, averagePurchase, getOffers()))
                {
                    return false;
                }
                if (!CheckBasicSellRequirements(amount, buyoutPrice))
                {
                    return false;
                }
                _pendingSellBudget = decision.Budget;
                _pendingReason = decision.Code;
                return true;
            }


            ReportReason priceReason;
            if (decision.Verdict == SellVerdict.CheckPrice && _tradeLivestockRun && itemView.IsLivestock && averagePurchase > 0)
            {
                // A trade animal sells while the live price keeps the minimum margin over what was paid
                // (the capital is already spent); the next unit is re-quoted, so the sale stops by itself.
                priceReason = ReportReason.ProfitTargetReached;
                if (!LivestockTrade.PriceAllowsSale(buyoutPrice, averagePurchase, AutoTraderConfig.LivestockMinMarginPercentValue, false))
                {
                    AutoTraderHelpers.PrintDebugMessage("- do not sell livestock: price " + buyoutPrice + " is below the margin over " + averagePurchase);
                    // Not NotePriceBlocked(): the animals are never stored, and the held report line stays.
                    ReportPriceBlocked(buyoutPrice, averagePurchase);
                    return false;
                }
            }
            else if (AutoTraderConfig.SimpleTradingAI)
            {
                // Profit taking: a good bought for less sells once it fetches the profit-taking
                // percentage (default 125) of the purchase price. Everything else, bought or not,
                // needs a price well above the market average.
                float priceFactor = (float)buyoutPrice / averagePrice;
                AutoTraderHelpers.PrintDebugMessage(" - averagePurchase: " + averagePurchase.ToString()
                    + " priceFactor: " + priceFactor.ToString()
                    + " profitTakingPercent: " + AutoTraderConfig.ProfitTakingPercentValue.ToString());
                if (!SellRules.PriceAllowsSale(true, buyoutPrice, averagePrice, averagePurchase, 0,
                    AutoTraderConfig.ProfitTakingPercentValue, out priceReason))
                {
                    AutoTraderHelpers.PrintDebugMessage("- do not sell because price factor is too low: " + priceFactor.ToString());
                    NotePriceBlocked();
                    ReportPriceBlocked(buyoutPrice, averagePurchase);
                    return false;
                }

            }
            else
            {
                // Check threshold
                float priceFactor = (float)buyoutPrice / averagePrice;
                if (!SellRules.PriceAllowsSale(false, buyoutPrice, averagePrice, averagePurchase, AutoTraderConfig.SellThresholdValue,
                    SellRules.DefaultProfitTakingPercent, out priceReason))
                {
                    AutoTraderHelpers.PrintDebugMessage("- do not sell because price factor is less than sell threshold: " + priceFactor.ToString());
                    NotePriceBlocked();
                    ReportPriceBlocked(buyoutPrice, averagePurchase);
                    return false;
                }

            }

            if (SellRules.LossVetoApplies(decision.Verdict, decision.Budget, itemView.IsArmor, itemView.IsWeapon,
                    averagePurchase > 0, AutoTraderConfig.NoLossSalesValue)
                && HoldForBetterMarket(buyoutPrice, averagePurchase, getOffers()))
            {
                return false;
            }

            _pendingReason = priceReason;
            return CheckBasicSellRequirements(amount, buyoutPrice);
        }

        // A price too poor to sell at is reported as kept only when it is below what was paid.
        private void ReportPriceBlocked(int priceHere, int averagePurchase)
        {
            ReportKept(averagePurchase > 0 && priceHere < averagePurchase
                ? ReportReason.BelowPurchasePrice
                : ReportReason.PriceTooLow, null);
        }

        // The loss-floor veto (Trading.LossFloor): true when the sale must not happen because a
        // known nearby town pays at least the purchase price. Records the stack as price-blocked
        // and for the on-screen note.
        private bool HoldForBetterMarket(int priceHere, int averagePurchase, IReadOnlyList<MarketOffer> offers)
        {
            MarketOffer best;
            LossFloorVerdict verdict = LossFloor.Evaluate(priceHere, averagePurchase, offers,
                _overCargoQuota,
                new LossFloorSettings(AutoTraderConfig.NoLossSalesValue, AutoTraderConfig.LossFloorMarginPercentValue,
                    AutoTraderConfig.TransportPercentPer100DistanceValue),
                out best);
            if (verdict == LossFloorVerdict.Disabled || verdict == LossFloorVerdict.NoBasis)
            {
                return false;
            }

            AutoTraderHelpers.PrintDebugMessage(" - [floor] " + verdict + " here=" + priceHere + " paid=" + averagePurchase
                + " best=" + best.SellPrice + "@" + best.Distance);
            if (verdict != LossFloorVerdict.Hold)
            {
                return false;
            }

            NotePriceBlocked();
            ReportKept(ReportReason.BetterMarketNearby, best.TownName);
            string stackKey = _logicConnector.GetCurrentStackKey();
            if (!_heldStacks.Contains(stackKey))
            {
                _heldStacks.Add(stackKey);
                _heldGoods.Add(new HeldGood(_logicConnector.GetItemName(), best.TownName));
            }
            return true;
        }

        private bool CheckBasicBuyRequirements(int amount, int price, ReportReason reason)
        {
            AutoTraderHelpers.PrintDebugMessage("### Checking basic buy requirements ###");
            if (price >= BuyGold())
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because not enough gold: " + price.ToString() + " >= " + BuyGold().ToString());
                return false;
            }

            if (amount <= 0)
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because not enough stock");
                return false;
            }


            // Animals weigh nothing on land; under the fleet basis they are checked with their sea weight.
            float cargoWeight = CurrentCargoWeight();
            float room = BuyGate.UsesFullCapacity(reason) ? _fullInventoryCapacity : _availableInventoryCapacity;
            if (!BuyGate.FitsCargo(cargoWeight, room))
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because not enough capacity: " + cargoWeight.ToString() + " > " + room.ToString());
                return false;
            }

            AutoTraderHelpers.PrintDebugMessage("- fulfills basic buy requirements");
            return true;
        }

        private bool CheckBasicSellRequirements(int amount, int price)
        {
            AutoTraderHelpers.PrintDebugMessage("### Checking basic sell requirements ###");
            if (price >= _availableMerchantGold)
            {
                AutoTraderHelpers.PrintDebugMessage(" - not selling because not enough merchant gold");
                string blockedStack = _logicConnector.GetCurrentStackKey();
                if (!_goldBlockedStacks.Contains(blockedStack))
                {
                    _goldBlockedStacks.Add(blockedStack);
                }
                return false;
            }
                

            if (amount <= 0)
            {
                AutoTraderHelpers.PrintDebugMessage(" - not selling because not enough stock");
                return false;
            }

            AutoTraderHelpers.PrintDebugMessage("- fulfills basic sell requirements");
            return true;
        }

        private delegate bool RangeCheck(int id, out float distance);

        /// <summary>
        /// Adds the buy and sell price of one settlement kind to the running average. Towns and
        /// villages differ only in which connector calls to use, so they share this.
        /// </summary>
        private void ScanSettlements(string kind, int count_, RangeCheck inRange, Func<int, bool> isCurrent,
            Func<int, bool, float> priceOf, ref float averagePrice, ref float count)
        {
            bool weighted = AutoTraderConfig.UseWeightedValue;
            bool unlimitedRadius = AutoTraderConfig.SearchRadiusValue > 999;

            for (int id = 0; id < count_; id++)
            {
                float distance;
                if (!weighted && !unlimitedRadius && !inRange(id, out distance))
                {
                    continue;
                }
                inRange(id, out distance);

                // A weighted scan compares against everywhere else, so the town we are standing in
                // would only average its own price back into itself.
                if (weighted && isCurrent(id))
                {
                    continue;
                }

                try
                {
                    float divisor = (weighted && distance > 0f) ? distance : 1f;
                    averagePrice += priceOf(id, true) / divisor;
                    averagePrice += priceOf(id, false) / divisor;
                    count += 2.0f / divisor;
                }
                catch (Exception e)
                {
                    AutoTraderHelpers.LogError("AutoTraderLogic.ScanSettlements", e);
                    AutoTraderHelpers.PrintDebugMessage("ERROR: Could not retrieve average price for "
                        + kind + ": " + e.ToString());
                }
            }
        }

        private float GetAveragePrice()
        {
            AutoTraderHelpers.PrintDebugMessage("### Getting average price ###");
            float averagePrice = 0;
            float count = 0.0f;

            ScanSettlements("town", _logicConnector.GetTownListSize(),
                (int id, out float distance) => _logicConnector.IsTownInRange(id, out distance),
                _logicConnector.IsCurrentTown,
                _logicConnector.GetTownItemPrice,
                ref averagePrice, ref count);

            // Villages only stock trade goods, so there is nothing to compare for anything else.
            if (_logicConnector.IsItemTradeGood())
            {
                ScanSettlements("village", _logicConnector.GetVillageListSize(),
                    (int id, out float distance) => _logicConnector.IsVillageInRange(id, out distance),
                    _logicConnector.IsCurrentVillage,
                    _logicConnector.GetVillageItemPrice,
                    ref averagePrice, ref count);
            }

            if (count == 0.0f)
                return _logicConnector.GetAveragePriceFallback();

            averagePrice /= count;
            AutoTraderHelpers.PrintDebugMessage(" - average price: " + averagePrice.ToString());
            return averagePrice > 0 ? averagePrice : _logicConnector.GetAveragePriceFallback();
        }

    }
}
