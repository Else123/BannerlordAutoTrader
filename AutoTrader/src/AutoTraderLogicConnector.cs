using AutoTrader.Trading;
using AutoTrader.Warehouse;
using AutoTrader.Warsails;
using Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace AutoTrader
{
    /// <summary>
    /// The single implementation of <see cref="ILogicConnector"/>: every call into TaleWorlds
    /// lives here, so the decision logic stays engine-free and testable.
    ///
    /// Split across partial files by role - Items, Party, Market, Warehouse - because one flat
    /// class of nearly eighty methods hid which of them were plain queries and which carried
    /// rules. This file keeps the shared state and the inventory session itself.
    /// </summary>
    partial class AutoTraderLogicConnector : ILogicConnector
    {

        public bool _isCaravan = false;
        public bool _isBuying = false;

        private ItemRosterElement _currentItemRosterElement;
        private InventoryLogic _inventoryLogic;
        private int _inventoryDisplayRefreshTicks;
        // Distance to each other town, read once per run for the trade report (cleared in InitInventory).
        private readonly Dictionary<Town, float> _reportTownDistances = new Dictionary<Town, float>();
        private bool _reportScanFailureLogged;
        // Warehouse deposits of the current trade screen, undone on Reset/Cancel (see TradeScreenDeposits).
        private TradeScreenDeposits _screenDeposits;
        // The trade screen whose Reset is watched for the trade report, and whether it was reset after the run.
        private InventoryLogic _resetWatchedLogic;
        private bool _tradeScreenReset;

        bool ILogicConnector.IsCaravan { get { return _isCaravan; } set { _isCaravan = value; } }
        bool ILogicConnector.IsBuying { get { return _isBuying; } set { _isBuying = value; } }

        public enum MerchantType
        {
            Town,
            Village,
            Caravan
        }

        public void SetCurrentElementById(int itemId)
        {
            _currentItemRosterElement = GetItemRoster()[itemId];
            AutoTraderHelpers.PrintDebugMessage(" - Current Item: " + _currentItemRosterElement.EquipmentElement.Item.Name.ToString());
        }




        // --- Speed-aware mount trading: per-category inventory counts + upgrade reserves ---

















        // --- Warehouse: store goods the local merchant could not afford ------




        // --- Smithing supply: cheap smeltable weapons as a hardwood source ---





        public bool InitInventory(Action<bool> onTradeClosed)
        {
            ReleaseRunCaches();
            if (_screenDeposits != null)
            {
                _screenDeposits.Detach();
                _screenDeposits = null;
            }
            RefreshQuestDemands();
            var merchantType = GetMerchantType();
            Action doneLogicExtras = () => ReportTradeClosed(onTradeClosed);
            if (merchantType == MerchantType.Town)
            {
                InventoryScreenHelper.OpenScreenAsTrade(Settlement.CurrentSettlement.ItemRoster, Settlement.CurrentSettlement.Town,
                    InventoryScreenHelper.InventoryCategoryType.None, doneLogicExtras);
            }
            else if (merchantType == MerchantType.Village)
            {
                InventoryScreenHelper.OpenScreenAsTrade(Settlement.CurrentSettlement.ItemRoster, Settlement.CurrentSettlement.Village, InventoryScreenHelper.InventoryCategoryType.None, doneLogicExtras);
            }
            else if (merchantType == MerchantType.Caravan)
            {
                InventoryScreenHelper.OpenTradeWithCaravanOrAlleyParty(MobileParty.ConversationParty, InventoryScreenHelper.InventoryCategoryType.None);
                // Vanilla's caravan overload takes no done delegate; the state's field is the same one the others fill.
                var caravanState = InventoryScreenHelper.GetActiveInventoryState();
                if (caravanState != null)
                {
                    caravanState.DoneLogicExtrasDelegate = doneLogicExtras;
                }
            }
            else
            {
                return false;
            }

            return TryPrepareInventoryLogic();
        }

        // Runs from InventoryScreenHelper.CloseInventoryPresentation after Done AND after Cancel (v1.5.7, ilspy).
        // Cancel first calls InventoryLogic.Reset, which clears the transaction history and restores the rosters;
        // DoneLogic does not clear the history. So "something was bought or sold" tells Done from Cancel.
        private void ReportTradeClosed(Action<bool> onTradeClosed)
        {
            bool booked = true;
            try
            {
                InventoryLogic logic = InventoryScreenHelper.GetActiveInventoryState()?.InventoryLogic;
                if (logic != null)
                {
                    booked = logic.GetBoughtItems().Count > 0 || logic.GetSoldItems().Count > 0;
                }
                else
                {
                    AutoTraderHelpers.PrintDebugMessage("Trade screen closed without an inventory logic; keeping the report");
                }
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("AutoTraderLogicConnector.ReportTradeClosed", e);
                AutoTraderHelpers.PrintDebugMessage("Could not tell Done from Cancel, keeping the report: " + e.Message);
            }
            try
            {
                onTradeClosed?.Invoke(booked);
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("AutoTraderLogicConnector.ReportTradeClosed", e);
                // Never interrupt vanilla's close path: a throw here would skip PopState and a second Done would book twice.
                AutoTraderHelpers.PrintDebugMessage("ERROR: trade report close handler failed: " + e);
            }
            // The screen is gone: no Reset can reach its deposit state any more. The stored units stay readable.
            if (_screenDeposits != null)
            {
                _screenDeposits.Detach();
            }
            UnwatchReset();
        }

        public bool WasTradeScreenReset()
        {
            return _tradeScreenReset;
        }

        // The run stages its trades right after the screen opens and never calls Reset itself, so any AfterReset
        // of this screen (the Reset button, or Cancel) comes after the run and reverts it.
        private void WatchReset(InventoryLogic logic)
        {
            UnwatchReset();
            _tradeScreenReset = false;
            _resetWatchedLogic = logic;
            _resetWatchedLogic.AfterReset += OnTradeScreenReset;
        }

        private void UnwatchReset()
        {
            if (_resetWatchedLogic != null)
            {
                _resetWatchedLogic.AfterReset -= OnTradeScreenReset;
                _resetWatchedLogic = null;
            }
        }

        private void OnTradeScreenReset(InventoryLogic logic, bool fromCancel)
        {
            if (ReferenceEquals(logic, _resetWatchedLogic))
            {
                _tradeScreenReset = true;
            }
        }

        /// <summary>
        /// In 1.4.6, TransactionDebt invokes TotalAmountChange without a null-check.
        /// Autotrading runs before the trade UI wires its handler, so we provide a temporary no-op.
        /// </summary>
        private bool TryPrepareInventoryLogic()
        {
            _inventoryLogic = InventoryScreenHelper.GetActiveInventoryState()?.InventoryLogic;
            if (_inventoryLogic == null)
            {
                AutoTraderHelpers.PrintDebugMessage("Failed to get active inventory logic!");
                return false;
            }

            // One state per screen: every screen has its own InventoryLogic.
            _screenDeposits = new TradeScreenDeposits(_inventoryLogic);
            _screenDeposits.Attach();
            WatchReset(_inventoryLogic);

            if (_inventoryLogic.TotalAmountChange == null)
            {
                _inventoryLogic.TotalAmountChange = _ => { };
            }
            return true;
        }

        public void BeginInventoryDisplayRefresh()
        {
            _inventoryDisplayRefreshTicks = 15;
        }

        public void TickInventoryDisplayRefresh()
        {
            if (_inventoryDisplayRefreshTicks <= 0)
            {
                return;
            }

            if (InventoryScreenHelper.GetActiveInventoryState() == null)
            {
                _inventoryDisplayRefreshTicks = 0;
                return;
            }

            _inventoryLogic = InventoryScreenHelper.GetActiveInventoryState()?.InventoryLogic ?? _inventoryLogic;
            _inventoryLogic?.TotalAmountChange?.Invoke(_inventoryLogic.TotalAmount);
            _inventoryDisplayRefreshTicks--;
        }


        private ItemRoster GetItemRoster()
        {
            if (_isBuying)
            {
                if (GetMerchantType() == MerchantType.Caravan)
                    return MobileParty.ConversationParty.ItemRoster;
                return Settlement.CurrentSettlement.ItemRoster;
                
            } else
                return PartyBase.MainParty.ItemRoster;
        }



        public bool TransferItem()
        {
            // Generate command
            TransferCommand transferCommand = TransferCommand.Transfer(1,
                _isBuying ? InventoryLogic.InventorySide.OtherInventory : InventoryLogic.InventorySide.PlayerInventory,
                _isBuying ? InventoryLogic.InventorySide.PlayerInventory : InventoryLogic.InventorySide.OtherInventory,
                _currentItemRosterElement, EquipmentIndex.None, EquipmentIndex.None, CharacterObject.PlayerCharacter);

            // AddTransferCommand returns nothing. InventoryLogic raises AfterTransfer synchronously with the
            // list of roster changes the transfer made; a refused transfer (quest item, element not in the
            // source roster) raises it with an empty list. This reads the game's own verdict and does not
            // depend on prices or on the stack being removed from the roster when it is sold out.
            bool executed = false;
            InventoryLogic.ProcessResultListDelegate onAfterTransfer = (logic, results) => executed = results != null && results.Count > 0;
            _inventoryLogic.AfterTransfer += onAfterTransfer;
            try
            {
                _inventoryLogic.AddTransferCommand(transferCommand);
            }
            finally
            {
                _inventoryLogic.AfterTransfer -= onAfterTransfer;
            }

            if (executed)
            {
                AutoTraderHelpers.PrintDebugMessage(" - Transfer of item " + GetItemName() + " complete! (" + (_isBuying? "Buy" : "Sell") + ")");
            }
            return executed;
        }




        







        public bool SetCurrentElementByKey(string stackKey)
        {
            foreach (ItemRosterElement element in GetItemRoster())
            {
                if (element.EquipmentElement.Item != null && GetStackKey(element) == stackKey)
                {
                    AutoTraderHelpers.PrintDebugMessage("Found by key: " + element.EquipmentElement.GetModifiedItemName().ToString() + " == " + stackKey);
                    _currentItemRosterElement = element;
                    return true;
                }
            }

            // Nothing stays current, so no later call can act on the element of an earlier item.
            _currentItemRosterElement = ItemRosterElement.Invalid;
            AutoTraderHelpers.PrintDebugMessage(" - no element with key " + stackKey + " in the roster any more");
            return false;
        }

        public string GetCurrentStackKey()
        {
            return GetStackKey(_currentItemRosterElement);
        }

        // Item and modifier are what the game itself tells stacks apart by (EquipmentElement.IsEqualTo).
        private static string GetStackKey(ItemRosterElement element)
        {
            EquipmentElement equipment = element.EquipmentElement;
            return StackKey.Of(equipment.Item.StringId, equipment.ItemModifier?.StringId, equipment.IsQuestItem);
        }


    }
}
