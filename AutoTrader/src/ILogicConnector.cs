using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TaleWorlds.Core;

namespace AutoTrader
{
    /// <summary>
    /// This interface allows to exchange the actual source that provides the data for the autotrading logic.
    /// Initially this was done to make unittesting possible but right now it has only one implementation.
    /// </summary>
    public interface ILogicConnector
    {
        bool IsCaravan { get; set; }
        bool IsBuying { get; set; }

        void SetCurrentElementById(int itemId);
        /// <summary>
        /// Makes the roster element with this stack key (see Trading.StackKey) current. False when no
        /// element has the key (any more); then no element is current and the caller must skip it.
        /// </summary>
        bool SetCurrentElementByKey(string stackKey);
        /// <summary>Stack key of the current element.</summary>
        string GetCurrentStackKey();
        int GetInitialGold();
        int GetTroopWage();
        float GetCurrentWeight();
        float GetInventoryCapacity();
        /// <summary>
        /// True when weight and capacity really come from the fleet (fleet basis on, War Sails active,
        /// ships with capacity); false when they fall back to the land figures.
        /// </summary>
        bool UsesFleetFigures();
        int GetPlayerItemRosterSize();
        /// <summary>Stack keys of the party's roster elements, in roster order.</summary>
        List<string> GetPlayerItemRosterKeys();
        int GetNumPartyMembers();
        int GetNumLivestockAnimals();
        int GetNumFootTroops();
        int GetNumRegularRidingMounts();
        int GetNumWarMounts();
        int GetNumNobleMounts();
        int GetNumPackAnimals();
        int GetWarMountUpgradeReserve();
        int GetNobleMountUpgradeReserve();
        bool IsWarMount();
        bool IsNobleMount();
        int GetMerchantItemRosterSize();
        List<string> GetLocks();
        bool IsItemLocked();
        bool IsItemTradeGood();
        int GetItemAmount();
        /// <summary>Units of the current item the party holds, summed over all its stacks.</summary>
        int GetItemAmountInPlayerRoster();
        string GetItemName();
        float GetItemWeight();
        bool IsPlayerCraftedWeapon();
        int GetItemTier();
        int GetBestEquippedTier();
        bool IsPackAnimal();
        bool IsItemGrain();
        bool IsItemHardwood();
        int GetPartyHardwoodIndex();
        // On the interface so the logic never has to cast to the concrete connector - a test
        // double can implement these as no-ops.
        void BeginInventoryDisplayRefresh();
        void TickInventoryDisplayRefresh();
        int GetFoodDaysRemaining();
        /// <summary>Food items the main party eats per day (MobileParty.FoodChange, sign flipped); 0 when unknown.</summary>
        double GetDailyFoodUse();

        /// <summary>Food items of all kinds the party holds (<c>ItemRoster.TotalFood</c>, the figure the game's food days divide).</summary>
        int GetFoodUnits();
        /// <summary>
        /// Lowest price per unit of a food item the current merchant has in stock (what buying it costs the player);
        /// 0 when the merchant sells no food. Valid once the trade screen is open.
        /// </summary>
        int GetCheapestFoodPrice();
        /// <summary>Units of grain in the main party's inventory (all stacks).</summary>
        int GetGrainCount();
        /// <summary>Weight of one unit of grain.</summary>
        float GetGrainUnitWeight();
        /// <summary>What buying one grain costs the player here; 0 when the merchant has none on sale. Valid once the trade screen is open.</summary>
        int GetGrainPrice();
        bool IsInOwnedTown();
        /// <summary>
        /// Stores the party's stack with this key in the town's stash; itemName is its display name. For a food stack only
        /// the units <paramref name="foodLeavable"/> (isGrain, stack units) allows are stored; other items go whole.
        /// </summary>
        int DepositItemToStash(string stackKey, Func<bool, int, int> foodLeavable, out string itemName);
        int GetStashItemCount();
        /// <summary>Units this screen's run stored in the warehouse that a Reset/Cancel has not taken back.</summary>
        int GetDepositedUnits();
        /// <summary>True when the current trade screen was reset (Reset button or Cancel) after the run staged its trades.</summary>
        bool WasTradeScreenReset();
        int GetHardwoodCount();
        int GetHardwoodUnitValue();
        int GetRefinableMaterialCount();
        int GetCurrentItemHardwoodSmeltYield();
        /// <summary>Hardwood all carried weapons would smelt into; player-crafted weapons excluded.</summary>
        int GetCarriedSmeltHardwoodYield();
        /// <summary>Hold weight of one unit of the current item at sea; -1 when the naval model is not active.</summary>
        float GetItemSeaWeight();
        float GetRosterElementWeight();
        /// <summary>
        /// Opens the trade screen. <paramref name="onTradeClosed"/> runs once when the player closes it, with
        /// true when the staged transfers were booked (Done) and false when they were reverted (Cancel).
        /// </summary>
        bool InitInventory(Action<bool> onTradeClosed);
        int GetMerchantGold();
        bool IsItemTierLowerThan(ItemObject.ItemTiers tier);

        bool IsItemFiltered(List<string> doneItems = null);

        /// <summary>
        /// As <see cref="IsItemFiltered(List{string})"/>, with the reason as a code for the trade report.
        /// A quest need is reported only when it alone keeps the item (then the detail is the quest title);
        /// otherwise the code of the rule that filters the item anyway.
        /// </summary>
        bool IsItemFiltered(List<string> doneItems, out Report.ReportReason reasonCode, out string reasonDetail);

        /// <summary>The main party's map speed (MobileParty.Speed), for the trade report.</summary>
        float GetPartySpeed();

        /// <summary>The speed model's final speed of the main party (used when <see cref="GetPartySpeed"/> reads 0 inside a settlement); 0 when unavailable.</summary>
        float GetPartyModelSpeed();

        /// <summary>The main party's herd as the vanilla speed penalty counts it: pack animals, livestock, mounts beyond the foot soldiers.</summary>
        Trading.HerdLedger GetHerdFigures();

        /// <summary>Name of the settlement traded in, or of the caravan party traded with; empty when neither.</summary>
        string GetTradePlaceName();

        /// <summary>The current campaign day (whole days since the campaign start).</summary>
        int GetCampaignDay();

        /// <summary>
        /// On-screen note naming the goods held back this run because an active quest needs them
        /// ("Kept for quests: A, B"), or null when nothing was held back.
        /// </summary>
        string GetQuestKeptNote();
        /// <summary>
        /// Moves one unit of the current item. True only if the game executed the transfer; false when
        /// it refused (e.g. a quest item), in which case nothing changed.
        /// </summary>
        bool TransferItem();
        /// <summary>
        /// Average price the player paid for the current item (vanilla trade record), rounded; 0 when
        /// there is no record (loot, production, quest rewards) or the stack carries an item modifier.
        /// </summary>
        int GetAveragePurchasePrice();
        /// <summary>
        /// What every other town within the search radius pays the player for the current item
        /// (same radius convention as the average-price scan).
        /// </summary>
        IReadOnlyList<Trading.MarketOffer> GetNearbySellOffers();
        /// <summary>
        /// The same offers for the trade report: null-safe, without the per-town debug lines of the loss-floor scan,
        /// and with one distance per town per run. Never used for a trade decision.
        /// </summary>
        IReadOnlyList<Trading.MarketOffer> GetNearbyReportOffers();
        /// <summary>Drops what the connector cached for the run (the report's town distances); called when the run ends.</summary>
        void ReleaseRunCaches();
        int GetItemPrice();
        float GetAveragePriceFallback();
        int GetCostOfRosterElement();
        float GetAveragePriceFactorItemCategory();

        /// Towns
        int GetTownListSize();
        bool IsTownInRange(int townId, out float actualDistance);
        bool IsCurrentTown(int townId);
        float GetTownItemPrice(int townId, bool isSelling);
        float GetCurrentTownPriceFactor();

        /// Villages
        int GetVillageListSize();
        bool IsVillageInRange(int villageId, out float actualDistance);
        bool IsCurrentVillage(int townId);
        float GetVillageItemPrice(int townId, bool isSelling);

        // Workshops (T-0629 slice 1, shadow mode: read only)
        /// <summary>
        /// Guarded probe, once per session: the warehouse behaviour exists and its getters work on the first owned workshop.
        /// Null when it passes (also when no workshop is owned yet, then it is tried again later); else the failure text.
        /// </summary>
        string ProbeWorkshops();

        /// <summary>Plain values of every owned workshop. Throws on engine failures; a single unreadable town price is skipped.</summary>
        IReadOnlyList<Trading.WorkshopSnapshot> ReadWorkshops();

        /// <summary>StringId of the town the main party trades in; null in a caravan trade or outside a town.</summary>
        string GetCurrentTownId();

        /// Helper Wrapper
        bool IsArmor();
        bool IsWeapon();
        bool IsHorse();
        bool IsConsumable();
        bool IsLivestock();

    }
}
