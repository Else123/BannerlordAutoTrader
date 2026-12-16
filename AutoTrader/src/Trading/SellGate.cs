using AutoTrader.Report;

namespace AutoTrader.Trading
{
    /// <summary>What the keep rules decided about one item.</summary>
    public enum SellVerdict
    {
        /// <summary>Keep it: a rule protects this item.</summary>
        Keep,

        /// <summary>Sell it without asking the price logic.</summary>
        Sell,

        /// <summary>No rule applies; let the price logic decide.</summary>
        CheckPrice
    }

    /// <summary>Which per-run budget a sale consumes.</summary>
    public enum SellBudget
    {
        None,
        RegularMount,
        WarMount,
        NobleMount,
        PackAnimal,
        Livestock
    }

    /// <summary>The outcome of <see cref="SellGate.Evaluate"/>, with the reason for the log.</summary>
    public readonly struct SellDecision
    {
        public readonly SellVerdict Verdict;
        public readonly SellBudget Budget;
        public readonly string Reason;

        /// <summary>The reason as a code for the trade report; None when no rule applied.</summary>
        public readonly ReportReason Code;

        public SellDecision(SellVerdict verdict, string reason, SellBudget budget = SellBudget.None,
            ReportReason code = ReportReason.None)
        {
            Code = code;
            Verdict = verdict;
            Reason = reason;
            Budget = budget;
        }
    }

    /// <summary>Everything the keep rules need to know about the item on offer.</summary>
    public readonly struct ItemView
    {
        public readonly int Price;
        public readonly int Amount;
        public readonly int Tier;
        public readonly bool IsArmor;
        public readonly bool IsWeapon;
        public readonly bool IsPlayerCrafted;
        public readonly int HardwoodSmeltYield;
        public readonly bool IsHardwood;
        public readonly bool IsHorse;
        public readonly bool IsPackAnimal;
        public readonly bool IsWarMount;
        public readonly bool IsNobleMount;
        public readonly bool IsConsumable;
        public readonly bool IsGrain;
        public readonly bool IsLivestock;

        public ItemView(int price, int amount, int tier, bool isArmor, bool isWeapon, bool isPlayerCrafted,
            int hardwoodSmeltYield, bool isHardwood, bool isHorse, bool isPackAnimal, bool isWarMount,
            bool isNobleMount, bool isConsumable, bool isGrain, bool isLivestock)
        {
            Price = price;
            Amount = amount;
            Tier = tier;
            IsArmor = isArmor;
            IsWeapon = isWeapon;
            IsPlayerCrafted = isPlayerCrafted;
            HardwoodSmeltYield = hardwoodSmeltYield;
            IsHardwood = isHardwood;
            IsHorse = isHorse;
            IsPackAnimal = isPackAnimal;
            IsWarMount = isWarMount;
            IsNobleMount = isNobleMount;
            IsConsumable = isConsumable;
            IsGrain = isGrain;
            IsLivestock = isLivestock;
        }
    }

    /// <summary>The settings and party state the keep rules read.</summary>
    public readonly struct SellSettings
    {
        public readonly int SellUpToTier;
        public readonly bool KeepPlayerCraftedWeapons;
        public readonly bool CollectSmeltFodder;
        public readonly int HardwoodCount;
        public readonly int HardwoodTarget;
        public readonly int HardwoodUnitValue;
        public readonly bool SpeedAwareMounts;
        public readonly bool ProtectPackAnimals;
        public readonly int KeepMountsAboveValue;

        /// <summary>Grain units the party holds (the reserve floor is measured in units, see <see cref="FoodReserve.MayLeave"/>).</summary>
        public readonly int GrainUnits;

        /// <summary>The grain reserve R in days (KeepGrainDays): a floor grain never goes below.</summary>
        public readonly int GrainTarget;

        /// <summary>Food items held right now, all kinds together (the game's <c>ItemRoster.TotalFood</c>).</summary>
        public readonly int FoodUnits;

        /// <summary>The food restock (Resupply) is on: only then the grain cap is raised to what the reserve needs.</summary>
        public readonly bool RestockFood;

        /// <summary>Food items the party eats per day.</summary>
        public readonly double DailyFoodUse;

        /// <summary>Days all food together lasts (the game's figure); read only with the food restock off.</summary>
        public readonly int FoodDaysRemaining;

        /// <summary>KeepFoodDays: with the restock off, all food is kept while it lasts no more than this (as on main).</summary>
        public readonly int KeepFoodDays;

        /// <summary>Reading the daily food use failed this run: all food stays (fail-closed).</summary>
        public readonly bool FoodUseUnknown;
        public readonly int KeepGrainsMax;
        public readonly int KeepConsumablesMax;
        public readonly bool JunkCattle;

        /// <summary>"Buy livestock" is on: the trader maintains a herd.</summary>
        public readonly bool BuyLivestock;

        /// <summary>The livestock policy is "Keep".</summary>
        public readonly bool KeepLivestock;

        /// <summary>A hardwood supply route is on (buy directly or via smelt fodder).</summary>
        public readonly bool HardwoodTargetActive;

        /// <summary>The shared buy-back buffer, see <see cref="TradeBuffer"/>.</summary>
        public readonly int BufferPercent;

        /// <summary>"Trade livestock" is active (SPEC-LIVESTOCK-TRADE): animals above the herd keep go to the price logic.</summary>
        public readonly bool TradeLivestock;

        /// <summary>Livestock animals held right now, the unit being checked included (the ledger figure).</summary>
        public readonly int LivestockUnits;

        /// <summary>The animals trade never sells for price, see <see cref="LivestockTrade.KeepFloor"/>.</summary>
        public readonly int LivestockKeep;

        public SellSettings(int sellUpToTier, bool keepPlayerCraftedWeapons, bool collectSmeltFodder,
            int hardwoodCount, int hardwoodTarget, int hardwoodUnitValue, bool speedAwareMounts,
            bool protectPackAnimals, int keepMountsAboveValue, int grainUnits, int grainTarget,
            double dailyFoodUse, int keepGrainsMax, int keepConsumablesMax, bool junkCattle, bool hardwoodTargetActive = false,
            int bufferPercent = 0, bool buyLivestock = false, bool keepLivestock = false,
            int foodUnits = int.MaxValue, bool restockFood = true, int foodDaysRemaining = int.MaxValue, int keepFoodDays = 0,
            bool foodUseUnknown = false, bool tradeLivestock = false, int livestockUnits = 0, int livestockKeep = 0)
        {
            TradeLivestock = tradeLivestock;
            LivestockUnits = livestockUnits;
            LivestockKeep = livestockKeep;
            FoodDaysRemaining = foodDaysRemaining;
            KeepFoodDays = keepFoodDays;
            FoodUseUnknown = foodUseUnknown;
            FoodUnits = foodUnits;
            RestockFood = restockFood;
            BuyLivestock = buyLivestock;
            KeepLivestock = keepLivestock;
            HardwoodTargetActive = hardwoodTargetActive;
            BufferPercent = bufferPercent;
            SellUpToTier = sellUpToTier;
            KeepPlayerCraftedWeapons = keepPlayerCraftedWeapons;
            CollectSmeltFodder = collectSmeltFodder;
            HardwoodCount = hardwoodCount;
            HardwoodTarget = hardwoodTarget;
            HardwoodUnitValue = hardwoodUnitValue;
            SpeedAwareMounts = speedAwareMounts;
            ProtectPackAnimals = protectPackAnimals;
            KeepMountsAboveValue = keepMountsAboveValue;
            GrainUnits = grainUnits;
            GrainTarget = grainTarget;
            DailyFoodUse = dailyFoodUse;
            KeepGrainsMax = keepGrainsMax;
            KeepConsumablesMax = keepConsumablesMax;
            JunkCattle = junkCattle;
        }
    }

    /// <summary>Per-run allowances left for selling animals.</summary>
    public readonly struct SellBudgets
    {
        public readonly int Regular;
        public readonly int War;
        public readonly int Noble;
        public readonly int Pack;
        public readonly int Livestock;

        public SellBudgets(int regular, int war, int noble, int pack, int livestock)
        {
            Regular = regular;
            War = war;
            Noble = noble;
            Pack = pack;
            Livestock = livestock;
        }
    }

    /// <summary>
    /// The rules that protect things from being sold, and the ones that release them, decided
    /// before any price is considered.
    ///
    /// This is engine-free on purpose. Every behaviour regression this mod has had so far lived in
    /// exactly these rules - keeping the whole armoury because a vanilla weapon has a crafting
    /// design, selling a large party's food down to a handful of items - and none of them could be
    /// caught by a test while the logic sat inside the trade loop with the game types.
    /// </summary>
    public static class SellGate
    {
        public static SellDecision Evaluate(in ItemView item, in SellSettings s, in SellBudgets budgets)
        {
            if (item.IsArmor)
            {
                return item.Tier <= s.SellUpToTier
                    ? new SellDecision(SellVerdict.Sell, "armor within the tier limit", code: ReportReason.GearWithinTierLimit)
                    : new SellDecision(SellVerdict.Keep, "armor above the tier limit", code: ReportReason.GearAboveTierLimit);
            }

            if (item.IsWeapon)
            {
                // Only weapons the player actually smithed are protected here. Testing for a
                // weapon design instead would match most vanilla weapons, which are themselves
                // defined from crafting pieces.
                if (s.KeepPlayerCraftedWeapons && item.IsPlayerCrafted)
                {
                    return new SellDecision(SellVerdict.Keep, "the player crafted it", code: ReportReason.PlayerCrafted);
                }

                // Cheap smelt fodder is kept while the forge is short of hardwood; valuable
                // weapons that happen to yield some are not.
                if (s.CollectSmeltFodder && s.HardwoodCount < s.HardwoodTarget
                    && item.HardwoodSmeltYield > 0
                    && item.Price <= item.HardwoodSmeltYield * s.HardwoodUnitValue)
                {
                    return new SellDecision(SellVerdict.Keep, "cheap smelt fodder for hardwood", code: ReportReason.SmeltFodder);
                }

                return item.Tier <= s.SellUpToTier
                    ? new SellDecision(SellVerdict.Sell, "weapon within the tier limit", code: ReportReason.GearWithinTierLimit)
                    : new SellDecision(SellVerdict.Keep, "weapon above the tier limit", code: ReportReason.GearAboveTierLimit);
            }

            if (item.IsHorse)
            {
                return EvaluateHorse(in item, in s, in budgets);
            }

            if (item.IsConsumable)
            {
                // Grain up to the reserve R is a floor that never goes; other food only while the party still eats
                // enough afterwards (FoodReserve.MayLeave). What may leave is ordinary resale (price logic, caps).
                // Without the food restock the main rule holds in addition: all food stays while it lasts no more than
                // KeepFoodDays. An unreadable daily food use keeps all food (fail-closed).
                if (item.Amount > 0 && (s.FoodUseUnknown
                    || (!s.RestockFood && s.FoodDaysRemaining <= s.KeepFoodDays)
                    || !FoodReserve.MayLeave(item.IsGrain, s.GrainUnits, s.FoodUnits, s.GrainTarget, s.DailyFoodUse)))
                {
                    return new SellDecision(SellVerdict.Keep, "food reserve not covered", code: ReportReason.FoodReserve);
                }

                int max = item.IsGrain ? FoodReserve.GrainCap(s.KeepGrainsMax, s.GrainTarget, s.DailyFoodUse, s.RestockFood) : s.KeepConsumablesMax;
                if (item.Amount > max)
                {
                    return new SellDecision(SellVerdict.Sell, "more food of this kind than we keep", code: ReportReason.FoodAboveStackLimit);
                }
            }

            if (item.IsLivestock)
            {
                if (s.JunkCattle)
                {
                    return new SellDecision(SellVerdict.Sell, "livestock treated as junk", code: ReportReason.LivestockAsJunk);
                }
                if (budgets.Livestock > 0)
                {
                    return new SellDecision(SellVerdict.Sell, "livestock herd surplus", SellBudget.Livestock,
                        ReportReason.HerdSurplus);
                }
                // Trade livestock: the first K animals are the herd and stay; the rest is trade stock the price logic sells.
                if (s.TradeLivestock)
                {
                    return LivestockTrade.MayLeaveForPrice(s.LivestockUnits, s.LivestockKeep)
                        ? new SellDecision(SellVerdict.CheckPrice, "livestock above the herd keep")
                        : new SellDecision(SellVerdict.Keep, "livestock within the herd keep", code: ReportReason.NeededForHerd);
                }
                // Not surplus: the herd the trader maintains (or the player asked to keep) is not
                // sold for price, or the spread is paid twice.
                if (s.KeepLivestock || s.BuyLivestock)
                {
                    return new SellDecision(SellVerdict.Keep, "livestock within the herd room", code: ReportReason.NeededForHerd);
                }
            }

            // Buying stops at the target, so keeping up to target + band leaves a dead zone where
            // neither side trades. Either supply route counts, not only the smelt-fodder one.
            if (item.IsHardwood && s.HardwoodTargetActive
                && s.HardwoodCount < s.HardwoodTarget + TradeBuffer.Band(s.HardwoodTarget, s.BufferPercent))
            {
                return new SellDecision(SellVerdict.Keep, "hardwood still below the target plus buffer", code: ReportReason.HardwoodReserve);
            }

            return new SellDecision(SellVerdict.CheckPrice, "no rule applies");
        }

        private static SellDecision EvaluateHorse(in ItemView item, in SellSettings s, in SellBudgets budgets)
        {
            if (item.IsPackAnimal)
            {
                if (s.ProtectPackAnimals)
                {
                    return new SellDecision(SellVerdict.Keep, "pack animals are protected", code: ReportReason.PackAnimalsProtected);
                }
                if (budgets.Pack > 0)
                {
                    return new SellDecision(SellVerdict.Sell, "pack animal herd surplus", SellBudget.PackAnimal,
                        ReportReason.HerdSurplus);
                }
                return new SellDecision(SellVerdict.Keep, "pack animal needed to carry the cargo", code: ReportReason.NeededForCargo);
            }

            if (!s.SpeedAwareMounts)
            {
                // Manual mode: the item filter already decided whether horses may be sold at all,
                // so the price logic takes it from here.
                return new SellDecision(SellVerdict.CheckPrice, "manual mount mode");
            }

            // Unique and named mounts are not necessarily in the war or noble item categories, so
            // the category alone would treat them as ordinary riding horses.
            if (s.KeepMountsAboveValue > 0 && item.Price >= s.KeepMountsAboveValue)
            {
                return new SellDecision(SellVerdict.Keep, "mount too valuable to sell", code: ReportReason.MountTooValuable);
            }

            if (item.IsNobleMount)
            {
                return budgets.Noble > 0
                    ? new SellDecision(SellVerdict.Sell, "noble mount surplus", SellBudget.NobleMount, ReportReason.SpareMount)
                    : new SellDecision(SellVerdict.Keep, "noble mount needed for speed or upgrades", code: ReportReason.NeededForUpgradesOrSpeed);
            }

            if (item.IsWarMount)
            {
                return budgets.War > 0
                    ? new SellDecision(SellVerdict.Sell, "war mount surplus", SellBudget.WarMount, ReportReason.SpareMount)
                    : new SellDecision(SellVerdict.Keep, "war mount needed for speed or upgrades", code: ReportReason.NeededForUpgradesOrSpeed);
            }

            return budgets.Regular > 0
                ? new SellDecision(SellVerdict.Sell, "riding mount surplus", SellBudget.RegularMount, ReportReason.SpareMount)
                : new SellDecision(SellVerdict.Keep, "riding mount needed for party speed", code: ReportReason.NeededForUpgradesOrSpeed);
        }
    }
}
