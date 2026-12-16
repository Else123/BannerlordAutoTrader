using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class SellGateTests
    {
        private static SellSettings Settings(int sellUpToTier = 2, bool keepCrafted = true,
            bool collectFodder = false, int hardwoodCount = 0, int hardwoodTarget = 0, int hardwoodUnitValue = 10,
            bool speedAware = true, bool protectPack = false, int keepMountsAbove = 2000,
            int grainUnits = 30, int grainTarget = 14, double dailyUse = 1.0, int keepGrainsMax = 100, int keepConsumablesMax = 20,
            bool junkCattle = false, bool hardwoodActive = false, int bufferPercent = 0,
            bool buyLivestock = false, bool keepLivestock = false, int foodUnits = int.MaxValue, bool restockFood = true,
            int foodDaysRemaining = int.MaxValue, int keepFoodDays = 0, bool foodUseUnknown = false,
            bool tradeLivestock = false, int livestockUnits = 0, int livestockKeep = 0)
        {
            return new SellSettings(sellUpToTier, keepCrafted, collectFodder, hardwoodCount, hardwoodTarget,
                hardwoodUnitValue, speedAware, protectPack, keepMountsAbove, grainUnits, grainTarget,
                dailyUse, keepGrainsMax, keepConsumablesMax, junkCattle, hardwoodActive, bufferPercent, buyLivestock, keepLivestock,
                foodUnits, restockFood, foodDaysRemaining, keepFoodDays, foodUseUnknown, tradeLivestock, livestockUnits, livestockKeep);
        }

        private static ItemView Hardwood()
        {
            return new ItemView(10, 1, 1, false, false, false, 0, true,
                false, false, false, false, false, false, false);
        }

        private static SellBudgets Budgets(int regular = 0, int war = 0, int noble = 0, int pack = 0, int livestock = 0)
        {
            return new SellBudgets(regular, war, noble, pack, livestock);
        }

        private static ItemView Weapon(int tier, int price = 100, bool playerCrafted = false, int smeltYield = 0)
        {
            return new ItemView(price, 1, tier, false, true, playerCrafted, smeltYield, false,
                false, false, false, false, false, false, false);
        }

        private static ItemView Armor(int tier, int price = 100)
        {
            return new ItemView(price, 1, tier, true, false, false, 0, false,
                false, false, false, false, false, false, false);
        }

        private static ItemView Mount(int price, bool pack = false, bool war = false, bool noble = false)
        {
            return new ItemView(price, 1, 1, false, false, false, 0, false,
                true, pack, war, noble, false, false, false);
        }

        private static ItemView Food(int amount, bool grain = false)
        {
            return new ItemView(10, amount, 1, false, false, false, 0, false,
                false, false, false, false, true, grain, false);
        }

        // --- the regression that stopped selling entirely ---------------------

        [Fact]
        public void AVanillaWeaponIsNotTreatedAsPlayerCrafted()
        {
            // Most vanilla weapons have a crafting design; only the player's own smithing counts.
            // Testing the design instead protected nearly the whole armoury and stopped selling.
            var d = SellGate.Evaluate(Weapon(tier: 2, playerCrafted: false), Settings(keepCrafted: true), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
        }

        [Fact]
        public void APlayerCraftedWeaponIsKeptWhenAsked()
        {
            var d = SellGate.Evaluate(Weapon(tier: 2, playerCrafted: true), Settings(keepCrafted: true), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
        }

        [Fact]
        public void APlayerCraftedWeaponIsSoldWhenCraftingToSell()
        {
            var d = SellGate.Evaluate(Weapon(tier: 2, playerCrafted: true), Settings(keepCrafted: false), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
        }

        // --- equipment tier ---------------------------------------------------

        [Fact]
        public void EquipmentAboveTheTierLimitIsKept()
        {
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Weapon(tier: 5), Settings(sellUpToTier: 2), Budgets()).Verdict);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Armor(tier: 5), Settings(sellUpToTier: 2), Budgets()).Verdict);
        }

        [Fact]
        public void EquipmentAtOrBelowTheTierLimitIsSold()
        {
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(Weapon(tier: 2), Settings(sellUpToTier: 2), Budgets()).Verdict);
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(Armor(tier: 1), Settings(sellUpToTier: 2), Budgets()).Verdict);
        }

        // --- smelt fodder ------------------------------------------------------

        [Fact]
        public void CheapSmeltFodderIsKeptWhileHardwoodIsShort()
        {
            var item = Weapon(tier: 1, price: 20, smeltYield: 3);
            var d = SellGate.Evaluate(item, Settings(collectFodder: true, hardwoodCount: 0, hardwoodTarget: 100,
                hardwoodUnitValue: 10), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
        }

        [Fact]
        public void AValuableWeaponIsSoldEvenThoughItWouldYieldHardwood()
        {
            // 3 wood at 10 each is worth 30; a 900 gold weapon is not smelt fodder.
            var item = Weapon(tier: 1, price: 900, smeltYield: 3);
            var d = SellGate.Evaluate(item, Settings(collectFodder: true, hardwoodCount: 0, hardwoodTarget: 100,
                hardwoodUnitValue: 10), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
        }

        // --- food ---------------------------------------------------------------

        [Fact]
        public void GrainIsKeptWhileTheReserveIsNotCovered()
        {
            var d = SellGate.Evaluate(Food(amount: 500, grain: true), Settings(grainUnits: 5, grainTarget: 5), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
            Assert.Equal(ReportReason.FoodReserve, d.Code);
        }

        [Fact]
        public void OtherFoodIsOrdinaryResaleEvenWhileTheGrainReserveIsShort()
        {
            var d = SellGate.Evaluate(Food(amount: 10), Settings(grainUnits: 0, grainTarget: 5, keepConsumablesMax: 20), Budgets());
            Assert.Equal(SellVerdict.CheckPrice, d.Verdict);
        }

        [Fact]
        public void OtherFoodAboveTheAntiHoardingCapIsSoldEvenWhileTheGrainReserveIsShort()
        {
            var d = SellGate.Evaluate(Food(amount: 500), Settings(grainUnits: 0, grainTarget: 5, keepConsumablesMax: 20), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
        }

        [Fact]
        public void SurplusGrainIsSoldOnceTheReserveIsCoveredAndTheCapIsExceeded()
        {
            var d = SellGate.Evaluate(Food(amount: 500, grain: true), Settings(grainUnits: 30, grainTarget: 14, dailyUse: 2.0,
                keepGrainsMax: 100), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
        }

        [Fact]
        public void GrainCapIsRaisedToWhatTheTargetNeeds()
        {
            // 9 days x 30 per day = 270 units: 250 grain is within the raised cap, so it is not "surplus".
            var d = SellGate.Evaluate(Food(amount: 250, grain: true), Settings(grainUnits: 300, grainTarget: 9, dailyUse: 30.0,
                keepGrainsMax: 100), Budgets());
            Assert.Equal(SellVerdict.CheckPrice, d.Verdict);
        }

        [Fact]
        public void RestockOff_KeepsAllFoodWhileItLastsNoMoreThanKeepFoodDays_AsOnMain()
        {
            // Resupply off: main kept all food while foodDays <= KeepFoodDays, whatever the grain reserve.
            var off = Settings(grainUnits: 500, grainTarget: 5, restockFood: false, foodDaysRemaining: 14, keepFoodDays: 14);
            var d = SellGate.Evaluate(Food(amount: 500, grain: true), off, Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
            Assert.Equal(ReportReason.FoodReserve, d.Code);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Food(amount: 10), off, Budgets()).Verdict);

            var offCovered = Settings(grainUnits: 500, grainTarget: 5, restockFood: false, foodDaysRemaining: 15, keepFoodDays: 14);
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(Food(amount: 500, grain: true), offCovered, Budgets()).Verdict);
        }

        [Fact]
        public void RestockOff_StillHoldsTheGrainFloor_AndRestockOnIgnoresTheMainRule()
        {
            var offAboveMain = Settings(grainUnits: 5, grainTarget: 5, restockFood: false, foodDaysRemaining: 99, keepFoodDays: 14);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Food(amount: 500, grain: true), offAboveMain, Budgets()).Verdict);

            var on = Settings(grainUnits: 500, grainTarget: 5, restockFood: true, foodDaysRemaining: 3, keepFoodDays: 14);
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(Food(amount: 500, grain: true), on, Budgets()).Verdict);
        }

        [Fact]
        public void UnreadableDailyFoodUse_KeepsAllFood_FailClosed()
        {
            var unknown = Settings(grainUnits: 5000, grainTarget: 5, dailyUse: 0.0, foodUseUnknown: true);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Food(amount: 500, grain: true), unknown, Budgets()).Verdict);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Food(amount: 500), unknown, Budgets()).Verdict);

            // A real daily use of 0 is not a failure: nothing is eaten, the food is ordinary trade goods.
            var zero = Settings(grainUnits: 5000, grainTarget: 5, dailyUse: 0.0);
            Assert.Equal(SellVerdict.Sell, SellGate.Evaluate(Food(amount: 500), zero, Budgets()).Verdict);
        }

        // --- animals -------------------------------------------------------------

        [Fact]
        public void AValuableMountIsNeverSold()
        {
            var d = SellGate.Evaluate(Mount(price: 5000), Settings(keepMountsAbove: 2000), Budgets(regular: 10));
            Assert.Equal(SellVerdict.Keep, d.Verdict);
        }

        [Fact]
        public void SurplusMountsAreSoldAgainstTheirOwnBudget()
        {
            Assert.Equal(SellBudget.RegularMount,
                SellGate.Evaluate(Mount(100), Settings(), Budgets(regular: 1)).Budget);
            Assert.Equal(SellBudget.WarMount,
                SellGate.Evaluate(Mount(100, war: true), Settings(), Budgets(war: 1)).Budget);
            Assert.Equal(SellBudget.NobleMount,
                SellGate.Evaluate(Mount(100, noble: true), Settings(), Budgets(noble: 1)).Budget);
        }

        [Fact]
        public void MountsWithoutBudgetAreKept()
        {
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Mount(100), Settings(), Budgets()).Verdict);
        }

        [Fact]
        public void PackAnimalsAreKeptUnlessTheyAreHerdSurplus()
        {
            Assert.Equal(SellVerdict.Keep,
                SellGate.Evaluate(Mount(100, pack: true), Settings(), Budgets()).Verdict);
            Assert.Equal(SellVerdict.Keep,
                SellGate.Evaluate(Mount(100, pack: true), Settings(protectPack: true), Budgets(pack: 5)).Verdict);
            Assert.Equal(SellBudget.PackAnimal,
                SellGate.Evaluate(Mount(100, pack: true), Settings(), Budgets(pack: 5)).Budget);
        }

        [Fact]
        public void InManualModeRidingMountsGoToThePriceLogic()
        {
            var d = SellGate.Evaluate(Mount(100), Settings(speedAware: false), Budgets());
            Assert.Equal(SellVerdict.CheckPrice, d.Verdict);
        }

        [Fact]
        public void PackAnimalsStayManagedInManualMode()
        {
            // Their own settings govern them, not the mount mode.
            var d = SellGate.Evaluate(Mount(100, pack: true), Settings(speedAware: false), Budgets(pack: 3));
            Assert.Equal(SellBudget.PackAnimal, d.Budget);
        }

        // --- ordinary goods -------------------------------------------------------

        [Fact]
        public void PlainTradeGoodsAreLeftToThePriceLogic()
        {
            var goods = new ItemView(50, 10, 1, false, false, false, 0, false,
                false, false, false, false, false, false, false);
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(goods, Settings(), Budgets()).Verdict);
        }

        // --- hardwood keep band (SPEC-BUDGET-DAMPING) ------------------------------

        [Fact]
        public void Hardwood_KeptBelowTargetPlusBand_DirectRouteOnly()
        {
            // AC5: the smelt-fodder route is off (collectFodder false), only the direct route is on.
            var s = Settings(collectFodder: false, hardwoodActive: true, hardwoodCount: 160,
                hardwoodTarget: 150, bufferPercent: 10);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Hardwood(), s, Budgets()).Verdict);

            // 164 is still kept, so a stock of 170 is sold down to 164 and no further.
            var edge = Settings(hardwoodActive: true, hardwoodCount: 164, hardwoodTarget: 150, bufferPercent: 10);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Hardwood(), edge, Budgets()).Verdict);
        }

        [Fact]
        public void Hardwood_SoldAboveTargetPlusBand()
        {
            var s = Settings(hardwoodActive: true, hardwoodCount: 165, hardwoodTarget: 150, bufferPercent: 10);
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(Hardwood(), s, Budgets()).Verdict);
        }

        [Fact]
        public void Hardwood_BufferZero_KeptBelowTargetOnly()
        {
            var below = Settings(hardwoodActive: true, hardwoodCount: 149, hardwoodTarget: 150);
            Assert.Equal(SellVerdict.Keep, SellGate.Evaluate(Hardwood(), below, Budgets()).Verdict);
            var at = Settings(hardwoodActive: true, hardwoodCount: 150, hardwoodTarget: 150);
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(Hardwood(), at, Budgets()).Verdict);
        }

        [Fact]
        public void Hardwood_NotKept_WhenNoRouteActive()
        {
            var s = Settings(hardwoodActive: false, hardwoodCount: 0, hardwoodTarget: 150, bufferPercent: 10);
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(Hardwood(), s, Budgets()).Verdict);
        }

        private static ItemView Sheep()
        {
            return new ItemView(50, 1, 0, false, false, false, 0, false,
                false, false, false, false, false, false, true);
        }

        [Fact]
        public void Livestock_BuyOn_SurplusZero_IsKept()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(buyLivestock: true), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
            Assert.Equal("livestock within the herd room", d.Reason);
        }

        [Fact]
        public void Livestock_BuyOn_SurplusBudget_IsSold()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(buyLivestock: true), Budgets(livestock: 3));
            Assert.Equal(SellVerdict.Sell, d.Verdict);
            Assert.Equal(SellBudget.Livestock, d.Budget);
        }

        [Fact]
        public void Livestock_BuyOff_SellSurplusPolicy_GoesToPrice()
        {
            Assert.Equal(SellVerdict.CheckPrice, SellGate.Evaluate(Sheep(), Settings(), Budgets()).Verdict);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Livestock_KeepPolicy_IsKept(bool buy)
        {
            var d = SellGate.Evaluate(Sheep(), Settings(buyLivestock: buy, keepLivestock: true), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
        }

        [Fact]
        public void Livestock_JunkPolicy_IsSold()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(junkCattle: true, buyLivestock: true), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
        }

        [Fact]
        public void Livestock_Trade_AboveKeep_GoesToPrice()
        {
            // 8 animals, keep 5: the unit being checked is the 8th, so it is above the keep.
            var d = SellGate.Evaluate(Sheep(), Settings(tradeLivestock: true, livestockUnits: 8, livestockKeep: 5), Budgets());
            Assert.Equal(SellVerdict.CheckPrice, d.Verdict);
            Assert.Equal("livestock above the herd keep", d.Reason);
        }

        [Fact]
        public void Livestock_Trade_AboveKeep_BuyLivestockOn_StillGoesToPrice()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(buyLivestock: true, tradeLivestock: true, livestockUnits: 31, livestockKeep: 30), Budgets());
            Assert.Equal(SellVerdict.CheckPrice, d.Verdict);
        }

        [Fact]
        public void Livestock_Trade_AtKeep_IsKept_NeededForHerd()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(tradeLivestock: true, livestockUnits: 5, livestockKeep: 5), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
            Assert.Equal(ReportReason.NeededForHerd, d.Code);
        }

        [Fact]
        public void Livestock_Trade_BuyLivestockOn_WithinKeep_KeepsEstablishedHerdRoomReason()
        {
            // The rig scenarios (budget damping) match the established keep text; trade on must not rename it.
            var d = SellGate.Evaluate(Sheep(), Settings(buyLivestock: true, tradeLivestock: true, livestockUnits: 30, livestockKeep: 30), Budgets());
            Assert.Equal(SellVerdict.Keep, d.Verdict);
            Assert.Equal(ReportReason.NeededForHerd, d.Code);
            Assert.Equal("livestock within the herd room", d.Reason);
        }

        [Fact]
        public void Livestock_Trade_SurplusBudgetFirst()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(tradeLivestock: true, livestockUnits: 3, livestockKeep: 5), Budgets(livestock: 2));
            Assert.Equal(SellVerdict.Sell, d.Verdict);
            Assert.Equal(SellBudget.Livestock, d.Budget);
            Assert.Equal(ReportReason.HerdSurplus, d.Code);
        }

        [Fact]
        public void Livestock_Trade_JunkStillSells()
        {
            var d = SellGate.Evaluate(Sheep(), Settings(junkCattle: true, tradeLivestock: true, livestockUnits: 1, livestockKeep: 5), Budgets());
            Assert.Equal(SellVerdict.Sell, d.Verdict);
            Assert.Equal(ReportReason.LivestockAsJunk, d.Code);
        }

        [Fact]
        public void Livestock_TradeOff_UnchangedFromMain()
        {
            // The new figures are ignored while trade is off.
            Assert.Equal(SellVerdict.CheckPrice,
                SellGate.Evaluate(Sheep(), Settings(livestockUnits: 1, livestockKeep: 5), Budgets()).Verdict);
            var kept = SellGate.Evaluate(Sheep(), Settings(buyLivestock: true, livestockUnits: 99, livestockKeep: 0), Budgets());
            Assert.Equal(SellVerdict.Keep, kept.Verdict);
            Assert.Equal("livestock within the herd room", kept.Reason);
        }
    }
}
