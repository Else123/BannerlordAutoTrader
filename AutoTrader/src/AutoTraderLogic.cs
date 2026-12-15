using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;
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
        private readonly TradeReportGuard _reportGuard = new TradeReportGuard(AutoTraderHelpers.PrintDebugMessage);
        // Report reason and purchase record of the unit CanBuy/CanSell just approved; booked with it.
        private ReportReason _pendingReason;
        private int _pendingPurchasePrice;
        // Name of the stack the sell pass is looking at, for kept lines (read once, as logged).
        private string _currentSellItemName;
        // Cargo figures of the latest UpdateAvailableInventoryCapacity, the same source the trade logic uses.
        private float _lastWeight;
        private float _lastCapacity;

        public AutoTraderLogic(ILogicConnector logicConnector)
        {
            AutoTraderHelpers.PrintDebugMessage("####### AutoTrader Initialization #######");
            _logicConnector = logicConnector;
            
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
            TradeScreenOpened = false;
            AutoTraderHelpers.PrintDebugMessage("####### Performing AutoTrade #######");
            _logicConnector.IsCaravan = isCaravan;
            AutoTraderHelpers.PrintDebugMessage(" - isCaravan: " + isCaravan);
            int initialGold = _logicConnector.GetInitialGold();
            int troopWage = _logicConnector.GetTroopWage();
            _availablePlayerGold = initialGold - (AutoTraderConfig.KeepWagesValue * troopWage);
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
                AutoTraderHelpers.PrintDebugMessage("##### Restocking #####");
                BuyProcess(RestockFilter);
                BuyProcess(BuyFilter);
                Sell();
                BuyProcess(BuyFilter);
                DepositUnsoldGoods();
                _logicConnector.BeginInventoryDisplayRefresh();
                PrintTradeSummary(_availablePlayerGold - startAvailableGold);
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

        private void UpdateAvailableInventoryCapacity()
        {
            float currentWeight = _logicConnector.GetCurrentWeight();
            float inventoryCapacity = _logicConnector.GetInventoryCapacity();
           
            _availableInventoryCapacity = inventoryCapacity * ((float)AutoTraderConfig.UseInventorySpaceValue / 100.0f);
            _availableInventoryCapacity -= currentWeight;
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
                _report.RecordKept(stackKey, StackKey.ItemIdOf(stackKey), itemName, reason, detail);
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
                    hardwoodCount, _carriedHardwoodYield, hardwoodTarget);

                // Animals weigh nothing on land, but take up hold space under the fleet basis
                // (see CheckBasicBuyRequirements).
                float weight = CurrentCargoWeight();

                AutoTraderHelpers.PrintDebugMessage(" --> adding to buy list!");
                string currentKey = _logicConnector.GetCurrentStackKey();
                candidates.Add(new BuyCandidate(currentKey, buyoutPrice, weight, averagePrice, purpose));
            }

            // Rank by purpose tier, then by profit per share of the remaining gold and cargo space.
            // The budgets are a snapshot: the order is fixed before the first purchase.
            float rankGold = _availablePlayerGold;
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
            if (!AutoTraderSpecialRules.NeedsMoreFood(_logicConnector))
            {
                AutoTraderHelpers.PrintDebugMessage(" - skipping restock: food reserve is covered");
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
        // its cargo quota - a price too poor to sell at here. Both are goods already judged
        // sellable, so nothing the keep rules protect (food below the reserve, equipment above the
        // tier, mounts, pack animals) is ever stored.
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

            bool overQuota = _availableInventoryCapacity < 0f;
            AutoTraderHelpers.PrintDebugMessage(" - [warehouse] owned town: goldBlocked=" + _goldBlockedStacks.Count
                + " priceBlocked=" + _priceBlockedStacks.Count + " overCargoQuota=" + overQuota);

            List<string> stored = new List<string>();
            foreach (string stackKey in _goldBlockedStacks)
            {
                StoreItem(stackKey, stored, ReportReason.MerchantOutOfGold);
            }

            if (overQuota)
            {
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

        // The stack is addressed by its key; the on-screen list names the good.
        private void StoreItem(string stackKey, List<string> stored, ReportReason reason)
        {
            string itemName;
            int amount = _logicConnector.DepositItemToStash(stackKey, out itemName);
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
            AutoTraderHelpers.PrintMessage(summary);
        }

        // Returns false when the game refused the transfer; then nothing is booked.
        private bool ProcessTransaction(int buyoutPrice)
        {
            AutoTraderHelpers.PrintDebugMessage("### Processing transaction ###");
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
            _availableMerchantGold += _logicConnector.IsBuying ? buyoutPrice : -buyoutPrice;
            bool isMount = _logicConnector.IsHorse();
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
            _pendingReason = ReportReason.None;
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
            // TODO: Refactor, too many return statements

            // Retrieve price
            buyoutPrice = _logicConnector.GetCostOfRosterElement();

            // Everything that decides what is worth buying lives in the engine-free
            // Trading.BuyGate, so it can be unit tested. Only the price logic below stays here.
            ItemView item = BuildItemView(buyoutPrice, amount);
            BuySettings settings = BuildBuySettings();
            BuyDecision decision = BuyGate.Evaluate(item, settings,
                new BuyBudgets(_buyRegularBudget, _buyPackBudget), ownAmount);
            _lastBuyVerdict = decision.Verdict;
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
                if (!CheckBasicBuyRequirements(amount, buyoutPrice))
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
                    if (!CheckBasicBuyRequirements(amount, buyoutPrice))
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
                if (!CheckBasicBuyRequirements(amount, buyoutPrice))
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
                _logicConnector.GetFoodDaysRemaining(),
                AutoTraderConfig.KeepFoodDaysValue,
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
                _logicConnector.GetFoodDaysRemaining(),
                AutoTraderConfig.KeepFoodDaysValue,
                AutoTraderConfig.KeepGrainsMaxValue,
                AutoTraderConfig.KeepConsumablesMaxValue,
                AutoTraderConfig.JunkCattleValue,
                AutoTraderConfig.ResupplyHardwoodValue || AutoTraderConfig.BuySmeltablesForHardwoodValue,
                AutoTraderConfig.TradeBufferPercentValue,
                AutoTraderConfig.BuyLivestockValue,
                !AutoTraderConfig.SellLivestockValue);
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
            if (AutoTraderConfig.SimpleTradingAI)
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
                _availableInventoryCapacity < 0f,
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

        private bool CheckBasicBuyRequirements(int amount, int price)
        {
            AutoTraderHelpers.PrintDebugMessage("### Checking basic buy requirements ###");
            if (price >= _availablePlayerGold)
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because not enough gold: " + price.ToString() + " >= " + _availablePlayerGold.ToString());
                return false;
            }

            if (amount <= 0)
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because not enough stock");
                return false;
            }


            // Animals weigh nothing on land; under the fleet basis they are checked with their sea weight.
            float cargoWeight = CurrentCargoWeight();
            if (!BuyGate.FitsCargo(cargoWeight, _availableInventoryCapacity))
            {
                AutoTraderHelpers.PrintDebugMessage("- do not buy because not enough capacity: " + cargoWeight.ToString() + " > " + _availableInventoryCapacity.ToString());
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
