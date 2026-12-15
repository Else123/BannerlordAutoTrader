using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using AutoTrader.Trading;

namespace AutoTrader
{
    /// <summary>
    /// Read-only view of the cash floor for other mods (SPEC-CASH-FLOOR.md). Not used by any mod yet.
    /// </summary>
    public static class CashFloorApi
    {
        /// <summary>
        /// The cash floor C (wages for the configured days plus the grain missing for the grain reserve days) of the main
        /// party right now, computed with the same formula as a trade run (<see cref="CashFloor"/>).
        /// 0 when there is no campaign or main party; never throws. Outside a trade screen the food price is
        /// the cheapest food in the current town's market, else the cheapest food item's base value.
        /// The result is cached per in-game hour (<see cref="CampaignTime"/>), because finding the cheapest food
        /// walks every item object; within the same hour repeated reads return the cached figure.
        /// </summary>
        public static int CurrentCashFloorGold
        {
            get
            {
                try
                {
                    MobileParty party = Campaign.Current == null ? null : MobileParty.MainParty;
                    if (party == null)
                    {
                        return 0;
                    }

                    long hour = (long)CampaignTime.Now.ToHours;
                    if (_cachedHour == hour && _cachedParty == party)
                    {
                        return _cachedFloor;
                    }

                    int wageNeed = AutoTraderConfig.KeepWagesValue * party.TotalWage;
                    double dailyFoodUse = Math.Max(0.0, -(double)party.FoodChange);
                    int grainDays = FoodReserve.GrainDays(party.ItemRoster.GetItemNumber(DefaultItems.Grain), dailyFoodUse);
                    int foodNeed = CashFloor.FoodNeed(AutoTraderConfig.KeepGrainDaysValue, grainDays, dailyFoodUse,
                        FoodReserve.ReservePrice(GrainPrice(party), CheapestFoodPrice(party)));
                    int floor = CashFloor.Compute(wageNeed, foodNeed);
                    _cachedHour = hour;
                    _cachedParty = party;
                    _cachedFloor = floor;
                    return floor;
                }
                catch (Exception e)
                {
                    AutoTraderHelpers.LogError("CashFloorApi.CashFloor", e);
                    try
                    {
                        AutoTraderHelpers.PrintDebugMessage("CashFloorApi: could not compute the cash floor: " + e.Message);
                    }
                    catch (Exception)
                    {
                        // The getter never throws, not even from its own logging.
                    }
                    return 0;
                }
            }
        }

        private static long _cachedHour = -1;
        private static MobileParty _cachedParty;
        private static int _cachedFloor;

        // The grain price in the current town's market (the item's base value outside a town); 0 never, grain always has one.
        private static int GrainPrice(MobileParty party)
        {
            Town town = Settlement.CurrentSettlement == null ? null : Settlement.CurrentSettlement.Town;
            ItemObject grain = DefaultItems.Grain;
            if (grain == null)
            {
                return 0;
            }
            return town != null ? (int)town.MarketData.GetPrice(grain, party, false) : grain.Value;
        }

        private static int CheapestFoodPrice(MobileParty party)
        {
            Town town = Settlement.CurrentSettlement == null ? null : Settlement.CurrentSettlement.Town;
            int cheapest = 0;
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (item == null || !AutoTraderHelpers.IsConsumable(item))
                {
                    continue;
                }
                int price = town != null ? (int)town.MarketData.GetPrice(item, party, false) : item.Value;
                if (price > 0 && (cheapest == 0 || price < cheapest))
                {
                    cheapest = price;
                }
            }
            return cheapest;
        }
    }
}
