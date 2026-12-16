using System;
using AutoTrader.Report;

namespace AutoTrader.Trading
{
    /// <summary>What the buy rules decided about one item on a merchant's shelf.</summary>
    public enum BuyVerdict
    {
        /// <summary>Do not buy it: a rule rejects it outright.</summary>
        Skip,

        /// <summary>Buy it for a stated reason, without consulting the price logic.</summary>
        Buy,

        /// <summary>No rule applies; let the price logic decide.</summary>
        CheckPrice
    }

    /// <summary>Which per-run allowance a purchase consumes.</summary>
    public enum BuyBudget
    {
        None,
        RegularMount,
        PackAnimal,
        Livestock,

        /// <summary>Smelt fodder: its hardwood yield counts towards the target for the rest of the pass.</summary>
        SmeltFodder
    }

    public readonly struct BuyDecision
    {
        public readonly BuyVerdict Verdict;
        public readonly BuyBudget Budget;
        public readonly string Reason;

        /// <summary>The reason as a code for the trade report; None for skips, which are not reported.</summary>
        public readonly ReportReason Code;

        public BuyDecision(BuyVerdict verdict, string reason, BuyBudget budget = BuyBudget.None,
            ReportReason code = ReportReason.None)
        {
            Code = code;
            Verdict = verdict;
            Reason = reason;
            Budget = budget;
        }
    }

    /// <summary>The settings and party state the buy rules read.</summary>
    public readonly struct BuySettings
    {
        public readonly bool BuyPackAnimals;
        public readonly bool SpeedAwareMounts;

        /// <summary>The player chose the fleet cargo basis (War Sails): animals are measured by sea rules.</summary>
        public readonly bool FleetCargoMode;
        public readonly bool BuyWeapons;
        public readonly bool CollectSmeltFodder;
        public readonly bool BuyHardwoodDirectly;

        /// <summary>Hardwood in stock.</summary>
        public readonly int HardwoodCount;

        /// <summary>
        /// Hardwood the carried weapons would smelt into (player-crafted ones excluded), including the
        /// smelt fodder bought earlier in the running pass.
        /// </summary>
        public readonly int CarriedHardwoodYield;
        public readonly int HardwoodTarget;
        public readonly int HardwoodUnitValue;
        public readonly bool RestockFood;

        /// <summary>Days all food together lasts (the game's figure).</summary>
        public readonly int FoodDaysRemaining;

        /// <summary>Days the grain alone lasts (<see cref="FoodReserve.GrainDays"/>).</summary>
        public readonly int GrainDays;

        /// <summary>The grain reserve R in days (KeepGrainDays): the grain restock and the stopgap buy up to it.</summary>
        public readonly int KeepGrainDays;

        /// <summary>The total food top-up target in days (KeepFoodDays), used only while the gold is Comfortable.</summary>
        public readonly int KeepFoodDays;

        /// <summary>The run's band is Comfortable (the top-up is allowed).</summary>
        public readonly bool Comfortable;

        /// <summary>Food items the party eats per day.</summary>
        public readonly double DailyFoodUse;

        /// <summary>The merchant has grain on sale.</summary>
        public readonly bool GrainOnSale;

        public readonly int KeepGrainsMax;
        public readonly int KeepConsumablesMax;

        public BuySettings(bool buyPackAnimals, bool speedAwareMounts, bool fleetCargoMode,
            bool buyWeapons, bool collectSmeltFodder, bool buyHardwoodDirectly, int hardwoodCount,
            int carriedHardwoodYield, int hardwoodTarget, int hardwoodUnitValue, bool restockFood,
            int foodDaysRemaining, int grainDays, int keepGrainDays, int keepFoodDays, bool comfortable, double dailyFoodUse,
            bool grainOnSale, int keepGrainsMax, int keepConsumablesMax)
        {
            BuyPackAnimals = buyPackAnimals;
            SpeedAwareMounts = speedAwareMounts;
            FleetCargoMode = fleetCargoMode;
            BuyWeapons = buyWeapons;
            CollectSmeltFodder = collectSmeltFodder;
            BuyHardwoodDirectly = buyHardwoodDirectly;
            HardwoodCount = hardwoodCount;
            CarriedHardwoodYield = carriedHardwoodYield;
            HardwoodTarget = hardwoodTarget;
            HardwoodUnitValue = hardwoodUnitValue;
            RestockFood = restockFood;
            FoodDaysRemaining = foodDaysRemaining;
            GrainDays = grainDays;
            KeepGrainDays = keepGrainDays;
            KeepFoodDays = keepFoodDays;
            Comfortable = comfortable;
            DailyFoodUse = dailyFoodUse;
            GrainOnSale = grainOnSale;
            KeepGrainsMax = keepGrainsMax;
            KeepConsumablesMax = keepConsumablesMax;
        }

        /// <summary>
        /// What the hardwood target is compared with: the stock plus what the carried weapons would
        /// smelt into. Buying a weapon does not change the stock - only smelting does - so comparing
        /// the stock alone would buy fodder until gold or cargo runs out.
        /// </summary>
        public int HardwoodPending
        {
            get { return HardwoodCount + CarriedHardwoodYield; }
        }
    }

    /// <summary>Per-run allowances left for buying animals.</summary>
    public readonly struct BuyBudgets
    {
        public readonly int RegularMounts;
        public readonly int PackAnimals;

        public BuyBudgets(int regularMounts, int packAnimals)
        {
            RegularMounts = regularMounts;
            PackAnimals = packAnimals;
        }
    }

    /// <summary>
    /// The rules that decide what is worth buying, before any price is considered.
    ///
    /// Engine-free for the same reason as <see cref="SellGate"/>: the buy side is where the
    /// unbounded pack-animal purchase lived, which bought 900 mules in a single run because an
    /// inherited rule compared the party size against the livestock count. Rules that only speak
    /// up during a playthrough are rules nobody can check.
    /// </summary>
    public static class BuyGate
    {
        /// <summary>Sea weights of the naval inventory model without perks (NavalDLCInventoryCapacityModel).</summary>
        public const float SeaMountWeight = 50f;
        public const float SeaPackAnimalWeight = 30f;
        public const float SeaLivestockWeight = 20f;

        /// <summary>
        /// The weight one unit adds to the cargo basis in use. On land animals carry themselves and
        /// weigh nothing; under the fleet basis they take up hold space at their sea weight. A
        /// negative <paramref name="seaWeight"/> means the naval model could not be asked; the
        /// perk-free constants stand in then. Goods weigh their item weight on either basis.
        /// </summary>
        public static float CargoWeight(bool isHorse, bool isPackAnimal, bool isLivestock, bool fleetCargoMode,
            float itemWeight, float seaWeight)
        {
            bool isAnimal = isHorse || isLivestock;
            if (!isAnimal)
            {
                return itemWeight;
            }
            if (!fleetCargoMode)
            {
                return 0f;
            }
            if (seaWeight >= 0f)
            {
                return seaWeight;
            }
            if (isLivestock && !isHorse)
            {
                return SeaLivestockWeight;
            }
            return isPackAnimal ? SeaPackAnimalWeight : SeaMountWeight;
        }

        /// <summary>
        /// Whether one unit of this cargo weight still fits into the free capacity. Something that weighs
        /// nothing always fits, also into an overloaded party: on land animals carry themselves, and pack
        /// animals are bought exactly when the party is over its cargo quota.
        /// </summary>
        public static bool FitsCargo(float cargoWeight, float availableCapacity)
        {
            return cargoWeight <= 0f || cargoWeight <= availableCapacity;
        }

        /// <summary>
        /// Weight the party can still take on for a purchase with this reason. The grain reserve may fill the
        /// whole carrying capacity; everything else (including the food stopgap) keeps the configured percentage.
        /// </summary>
        public static float AvailableCapacity(float inventoryCapacity, float currentWeight, int usePercent, ReportReason reason)
        {
            int percent = UsesFullCapacity(reason) ? 100 : usePercent;
            return inventoryCapacity * ((float)percent / 100.0f) - currentWeight;
        }

        /// <summary>
        /// Whether the resale cargo is over the capacity budget. The protected reserve grain
        /// (<paramref name="reserveGrainWeight"/>) is outside the resale quota, so it is left out of the weight: reserve
        /// buys may fill the 90-100 % band without making resale goods look overloaded (loss floor, warehouse).
        /// A real overload (total weight above the capacity) always counts, whatever the reserve.
        /// </summary>
        public static bool OverCargoQuota(float inventoryCapacity, float currentWeight, int usePercent, float reserveGrainWeight)
        {
            if (currentWeight > inventoryCapacity)
            {
                return true;
            }

            return AvailableCapacity(inventoryCapacity, currentWeight - Math.Max(0f, reserveGrainWeight), usePercent,
                ReportReason.ResaleProfit) < 0f;
        }

        /// <summary>
        /// Only the grain reserve buy is not bound by the capacity percentage. The food stopgap, the total food
        /// top-up above the reserve and all resale reasons are.
        /// </summary>
        public static bool UsesFullCapacity(ReportReason reason)
        {
            return reason == ReportReason.GrainReserve;
        }

        public static BuyDecision Evaluate(in ItemView item, in BuySettings s, in BuyBudgets budgets,
            int ownAmount)
        {
            if (item.IsHorse)
            {
                return EvaluateHorse(in item, in s, in budgets);
            }

            // Cheap weapons that smelt into hardwood, while stock plus carried fodder is short of the target.
            if (s.CollectSmeltFodder && item.IsWeapon && s.HardwoodPending < s.HardwoodTarget
                && item.HardwoodSmeltYield > 0
                && item.Price <= item.HardwoodSmeltYield * s.HardwoodUnitValue)
            {
                return new BuyDecision(BuyVerdict.Buy, "cheap smelt fodder for hardwood", BuyBudget.SmeltFodder,
                    ReportReason.HardwoodForSmithing);
            }

            // A weapon only got this far to be considered as smelt fodder; it must not slip into
            // the generic price logic unless the player actually wants weapons bought.
            if (item.IsWeapon && !s.BuyWeapons)
            {
                return new BuyDecision(BuyVerdict.Skip, "not smelt fodder and weapon buying is off");
            }

            // Carried fodder counts here too, so "Both" supply routes do not fill the same gap twice.
            if (s.BuyHardwoodDirectly && item.IsHardwood && s.HardwoodPending < s.HardwoodTarget)
            {
                return new BuyDecision(BuyVerdict.Buy, "restocking hardwood", code: ReportReason.HardwoodForSmithing);
            }

            if (item.IsConsumable)
            {
                // Grain is the reserve R, a floor: bought up to R, and in a Comfortable run on to the total food top-up
                // (grain first, the cheapest food). Other food fills the reserve only as a stopgap while the market has
                // no grain; the top-up takes it only then too. Everything else is resale (the price logic) under the
                // anti-hoarding caps, grain above R included.
                bool topUp = FoodReserve.TopUpWanted(s.RestockFood, s.Comfortable, s.FoodDaysRemaining, s.KeepFoodDays);
                if (item.IsGrain)
                {
                    if (ownAmount >= FoodReserve.GrainCap(s.KeepGrainsMax, s.KeepGrainDays, s.DailyFoodUse, s.RestockFood))
                    {
                        return new BuyDecision(BuyVerdict.Skip, "already holding enough grain");
                    }
                    if (s.RestockFood && s.GrainDays < s.KeepGrainDays)
                    {
                        return new BuyDecision(BuyVerdict.Buy, "restocking the grain reserve", code: ReportReason.GrainReserve);
                    }
                    if (topUp)
                    {
                        return new BuyDecision(BuyVerdict.Buy, "topping up the food", code: ReportReason.FoodReserveRestock);
                    }
                }
                else
                {
                    if (ownAmount >= s.KeepConsumablesMax)
                    {
                        return new BuyDecision(BuyVerdict.Skip, "already holding enough of this food");
                    }
                    if (FoodReserve.StopgapAllowed(s.RestockFood, s.GrainOnSale, s.FoodDaysRemaining, s.KeepGrainDays))
                    {
                        return new BuyDecision(BuyVerdict.Buy, "no grain on sale: food stopgap", code: ReportReason.FoodStopgap);
                    }
                    if (topUp && !s.GrainOnSale)
                    {
                        return new BuyDecision(BuyVerdict.Buy, "no grain on sale: topping up the food", code: ReportReason.FoodReserveRestock);
                    }
                }
            }

            return new BuyDecision(BuyVerdict.CheckPrice, "no rule applies");
        }

        private static BuyDecision EvaluateHorse(in ItemView item, in BuySettings s, in BuyBudgets budgets)
        {
            if (item.IsPackAnimal)
            {
                if (!s.BuyPackAnimals)
                {
                    return new BuyDecision(BuyVerdict.Skip, "pack animal buying is off");
                }
                // At sea the pack-animal capacity term is skipped and each one weighs 30.
                if (s.FleetCargoMode)
                {
                    return new BuyDecision(BuyVerdict.Skip, "fleet basis: pack animals only add weight at sea");
                }
                return budgets.PackAnimals > 0
                    ? new BuyDecision(BuyVerdict.Buy, "pack animal needed for the cargo", BuyBudget.PackAnimal,
                        ReportReason.PackAnimalForCargo)
                    : new BuyDecision(BuyVerdict.Skip, "cargo fits, or the herd has no room");
            }

            // Riding mounts are only bought to reach the speed target.
            if (!s.SpeedAwareMounts)
            {
                return new BuyDecision(BuyVerdict.Skip, "mount management is off");
            }

            if (item.IsWarMount || item.IsNobleMount)
            {
                return new BuyDecision(BuyVerdict.Skip, "war and noble mounts are upgrade material, not speed");
            }

            // At sea there is no mounted-footmen bonus, and each mount weighs 50 in the hold.
            if (s.FleetCargoMode)
            {
                return new BuyDecision(BuyVerdict.Skip, "fleet basis: no mounts for the infantry at sea");
            }

            if (budgets.RegularMounts <= 0)
            {
                return new BuyDecision(BuyVerdict.Skip, "enough mounts for the foot soldiers");
            }

            return new BuyDecision(BuyVerdict.Buy, "riding mount for the speed target", BuyBudget.RegularMount,
                ReportReason.RidingMountForSpeed);
        }
    }
}
