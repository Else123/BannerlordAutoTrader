using AutoTrader.Report;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class BuyGateTests
    {
        private static BuySettings Settings(bool buyPack = true, bool speedAware = true, bool fleet = false,
            bool buyWeapons = false, bool collectFodder = false, bool buyHardwood = false, int hardwoodCount = 0,
            int carriedYield = 0, int hardwoodTarget = 0, int hardwoodUnitValue = 10, bool restockFood = true,
            int foodDays = 30, int grainDays = 30, int keepGrainDays = 5, int keepFoodDays = 14, bool comfortable = false,
            double dailyUse = 1.0, bool grainOnSale = true, int keepGrainsMax = 100, int keepConsumablesMax = 20)
        {
            return new BuySettings(buyPack, speedAware, fleet, buyWeapons, collectFodder, buyHardwood,
                hardwoodCount, carriedYield, hardwoodTarget, hardwoodUnitValue, restockFood,
                foodDays, grainDays, keepGrainDays, keepFoodDays, comfortable, dailyUse, grainOnSale,
                keepGrainsMax, keepConsumablesMax);
        }

        private static ItemView Mount(bool pack = false, bool war = false, bool noble = false, int price = 100)
        {
            return new ItemView(price, 1, 1, false, false, false, 0, false,
                true, pack, war, noble, false, false, false);
        }

        private static ItemView Weapon(int price = 100, int smeltYield = 0)
        {
            return new ItemView(price, 1, 1, false, true, false, smeltYield, false,
                false, false, false, false, false, false, false);
        }

        private static ItemView Hardwood(int price = 10)
        {
            return new ItemView(price, 1, 1, false, false, false, 0, true,
                false, false, false, false, false, false, false);
        }

        private static ItemView Food(bool grain = false)
        {
            return new ItemView(10, 1, 1, false, false, false, 0, false,
                false, false, false, false, true, grain, false);
        }

        // --- the regression that bought 900 mules -----------------------------

        [Fact]
        public void PackAnimalsAreOnlyBoughtAgainstTheirBudget()
        {
            // The inherited rule was unbounded, so it bought hundreds in a single run.
            Assert.Equal(BuyVerdict.Skip,
                BuyGate.Evaluate(Mount(pack: true), Settings(), new BuyBudgets(0, 0), 0).Verdict);

            var d = BuyGate.Evaluate(Mount(pack: true), Settings(), new BuyBudgets(0, 5), 0);
            Assert.Equal(BuyVerdict.Buy, d.Verdict);
            Assert.Equal(BuyBudget.PackAnimal, d.Budget);
        }

        [Fact]
        public void PackAnimalsCanBeTurnedOffEntirely()
        {
            Assert.Equal(BuyVerdict.Skip,
                BuyGate.Evaluate(Mount(pack: true), Settings(buyPack: false), new BuyBudgets(0, 5), 0).Verdict);
        }

        // --- riding mounts ------------------------------------------------------

        [Fact]
        public void RidingMountsAreBoughtUpToTheSpeedBudget()
        {
            var d = BuyGate.Evaluate(Mount(), Settings(), new BuyBudgets(3, 0), 0);
            Assert.Equal(BuyBudget.RegularMount, d.Budget);
            Assert.Equal(BuyVerdict.Skip, BuyGate.Evaluate(Mount(), Settings(), new BuyBudgets(0, 0), 0).Verdict);
        }

        [Fact]
        public void WarAndNobleMountsAreNotBoughtForSpeed()
        {
            Assert.Equal(BuyVerdict.Skip,
                BuyGate.Evaluate(Mount(war: true), Settings(), new BuyBudgets(9, 0), 0).Verdict);
            Assert.Equal(BuyVerdict.Skip,
                BuyGate.Evaluate(Mount(noble: true), Settings(), new BuyBudgets(9, 0), 0).Verdict);
        }

        [Fact]
        public void WithMountManagementOffNoRidingMountIsBought_ButPackAnimalsStillAre()
        {
            // Zeroing every budget for manual mode once stopped pack animals from being bought too.
            Assert.Equal(BuyVerdict.Skip,
                BuyGate.Evaluate(Mount(), Settings(speedAware: false), new BuyBudgets(9, 9), 0).Verdict);
            Assert.Equal(BuyVerdict.Buy,
                BuyGate.Evaluate(Mount(pack: true), Settings(speedAware: false), new BuyBudgets(0, 9), 0).Verdict);
        }

        // --- fleet cargo basis (SPEC-SEA-ANIMALS) ----------------------------------

        [Fact]
        public void FleetBasis_NoRidingMountsForTheInfantry()
        {
            // At sea there is no mounted-footmen bonus, and each mount weighs 50 in the hold.
            var d = BuyGate.Evaluate(Mount(), Settings(fleet: true), new BuyBudgets(5, 0), 0);
            Assert.Equal(BuyVerdict.Skip, d.Verdict);
            Assert.Equal("fleet basis: no mounts for the infantry at sea", d.Reason);
            Assert.Equal(BuyBudget.None, d.Budget);
        }

        [Fact]
        public void FleetBasis_NoPackAnimals()
        {
            // At sea a pack animal adds 30 weight and no capacity: buying one worsens the shortfall.
            var d = BuyGate.Evaluate(Mount(pack: true), Settings(fleet: true), new BuyBudgets(0, 5), 0);
            Assert.Equal(BuyVerdict.Skip, d.Verdict);
            Assert.Equal(BuyBudget.None, d.Budget);
        }

        [Fact]
        public void LandBasis_AnimalsWeighNothing_GoodsTheirItemWeight()
        {
            Assert.Equal(0f, BuyGate.CargoWeight(true, false, false, false, 350f, 50f));
            Assert.Equal(0f, BuyGate.CargoWeight(false, false, true, false, 40f, 20f));
            Assert.Equal(7f, BuyGate.CargoWeight(false, false, false, false, 7f, -1f));
        }

        [Fact]
        public void FleetBasis_AnimalsWeighTheirSeaWeight()
        {
            Assert.Equal(20f, BuyGate.CargoWeight(false, false, true, true, 40f, 20f));
            // A perk-reduced sea weight is taken as the model reports it.
            Assert.Equal(14f, BuyGate.CargoWeight(false, false, true, true, 40f, 14f));
            // Goods keep their item weight.
            Assert.Equal(7f, BuyGate.CargoWeight(false, false, false, true, 7f, -1f));
        }

        [Fact]
        public void FleetBasis_SeaWeightFallsBackToTheNavalConstants()
        {
            // A negative sea weight means the naval model could not be asked.
            Assert.Equal(50f, BuyGate.CargoWeight(true, false, false, true, 350f, -1f));
            Assert.Equal(30f, BuyGate.CargoWeight(true, true, false, true, 300f, -1f));
            Assert.Equal(20f, BuyGate.CargoWeight(false, false, true, true, 40f, -1f));
        }

        [Fact]
        public void FleetBasis_LivestockIsNotBoughtWhenItsSeaWeightExceedsTheFreeCapacity()
        {
            float seaWeight = BuyGate.CargoWeight(false, false, true, true, 40f, 20f);
            Assert.False(BuyGate.FitsCargo(seaWeight, 19.5f));
            Assert.True(BuyGate.FitsCargo(seaWeight, 20f));
            // On land the same animal fits any hold.
            Assert.True(BuyGate.FitsCargo(BuyGate.CargoWeight(false, false, true, false, 40f, 20f), 0f));
        }

        [Fact]
        public void FitsCargo_WeightlessAnimal_FitsAnOverloadedParty()
        {
            // On land an animal weighs 0; pack animals are bought exactly when the party is over its
            // cargo quota, i.e. when the free capacity is negative (T-0588 review K1).
            float landPack = BuyGate.CargoWeight(true, true, false, false, 0f, -1f);
            Assert.True(BuyGate.FitsCargo(landPack, -12f));
            Assert.False(BuyGate.FitsCargo(1f, -12f));
        }

        [Fact]
        public void FleetBasis_LivestockIsRankedWithItsSeaWeight()
        {
            // Two goods with the same profit: livestock at sea weighs 20 and loses to a 1-weight good
            // when cargo space is scarce; on land it would weigh nothing and win.
            float seaWeight = BuyGate.CargoWeight(false, false, true, true, 40f, 20f);
            var cow = new BuyCandidate("cow", 100, seaWeight, 150f, BuyPurpose.None);
            var grain = new BuyCandidate("grain", 100, 1f, 150f, BuyPurpose.None);
            var ordered = BuyRanking.Order(new[] { cow, grain }, 10000f, 30f);
            Assert.Equal("grain", ordered[0].StackKey);

            var landCow = new BuyCandidate("cow", 100, BuyGate.CargoWeight(false, false, true, false, 40f, 20f),
                150f, BuyPurpose.None);
            Assert.Equal("cow", BuyRanking.Order(new[] { landCow, grain }, 10000f, 30f)[0].StackKey);
        }

        // --- smelt fodder and weapons -------------------------------------------

        [Fact]
        public void SmeltFodderStopsWhenTheBoughtYieldCoversTheGap()
        {
            // SPEC-SMELT-FODDER-CAP AC1: stock 10, target 50, nothing carried, yield 2 per weapon. The
            // logic adds the yield of each bought unit to the carried figure; 20 units cover the gap.
            var weapon = Weapon(price: 15, smeltYield: 2);
            int bought = 0;
            while (bought < 100)
            {
                var d = BuyGate.Evaluate(weapon, Settings(collectFodder: true, hardwoodCount: 10,
                    carriedYield: 2 * bought, hardwoodTarget: 50, hardwoodUnitValue: 10), new BuyBudgets(0, 0), 0);
                if (d.Verdict != BuyVerdict.Buy)
                {
                    break;
                }
                Assert.True(10 + 2 * bought < 50);
                Assert.Equal(BuyBudget.SmeltFodder, d.Budget);
                bought++;
            }
            Assert.Equal(20, bought);
        }

        [Fact]
        public void CarriedSmeltYieldThatCoversTheGapStopsFodderAndHardwood()
        {
            // SPEC-SMELT-FODDER-CAP AC2: stock 10 + carried 40 = target 50.
            var s = Settings(collectFodder: true, buyHardwood: true, hardwoodCount: 10, carriedYield: 40,
                hardwoodTarget: 50, hardwoodUnitValue: 10);
            Assert.Equal(BuyVerdict.Skip,
                BuyGate.Evaluate(Weapon(price: 15, smeltYield: 2), s, new BuyBudgets(0, 0), 0).Verdict);
            Assert.NotEqual(BuyVerdict.Buy,
                BuyGate.Evaluate(Hardwood(), s, new BuyBudgets(0, 0), 0).Verdict);
        }

        [Fact]
        public void HardwoodIsStillBoughtWhileStockPlusCarriedYieldIsShort()
        {
            var s = Settings(buyHardwood: true, hardwoodCount: 10, carriedYield: 39, hardwoodTarget: 50);
            Assert.Equal(BuyVerdict.Buy, BuyGate.Evaluate(Hardwood(), s, new BuyBudgets(0, 0), 0).Verdict);
        }

        [Fact]
        public void CheapSmeltFodderIsBoughtWhileHardwoodIsShort()
        {
            var d = BuyGate.Evaluate(Weapon(price: 20, smeltYield: 3),
                Settings(collectFodder: true, hardwoodCount: 0, hardwoodTarget: 100, hardwoodUnitValue: 10),
                new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.Buy, d.Verdict);
        }

        [Fact]
        public void SmeltFodderStopsAtTheHardwoodTarget()
        {
            var d = BuyGate.Evaluate(Weapon(price: 20, smeltYield: 3),
                Settings(collectFodder: true, hardwoodCount: 100, hardwoodTarget: 100),
                new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.Skip, d.Verdict);
        }

        [Fact]
        public void AWeaponIsNotBoughtByThePriceLogicWhileWeaponBuyingIsOff()
        {
            var d = BuyGate.Evaluate(Weapon(price: 900), Settings(buyWeapons: false), new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.Skip, d.Verdict);
        }

        [Fact]
        public void WithWeaponBuyingOnThePriceLogicDecides()
        {
            var d = BuyGate.Evaluate(Weapon(price: 900), Settings(buyWeapons: true), new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.CheckPrice, d.Verdict);
        }

        // --- supplies --------------------------------------------------------------

        [Fact]
        public void HardwoodIsRestockedWhileBelowTheTarget()
        {
            Assert.Equal(BuyVerdict.Buy, BuyGate.Evaluate(Hardwood(),
                Settings(buyHardwood: true, hardwoodCount: 10, hardwoodTarget: 100), new BuyBudgets(0, 0), 0).Verdict);
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(Hardwood(),
                Settings(buyHardwood: true, hardwoodCount: 100, hardwoodTarget: 100), new BuyBudgets(0, 0), 0).Verdict);
        }

        [Fact]
        public void GrainIsRestockedWhileTheGrainReserveIsShort()
        {
            var d = BuyGate.Evaluate(Food(grain: true), Settings(grainDays: 3), new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.Buy, d.Verdict);
            Assert.Equal(ReportReason.GrainReserve, d.Code);
        }

        [Fact]
        public void GrainIsNotBoughtForTheReserveOnceTheTargetIsReached()
        {
            var d = BuyGate.Evaluate(Food(grain: true), Settings(grainDays: 5), new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.CheckPrice, d.Verdict);
        }

        [Fact]
        public void OtherFoodIsNotBoughtForTheReserveWhileTheMarketSellsGrain()
        {
            // Wine-like trade foods must not be used up as food: the shortage is only filled with grain.
            var d = BuyGate.Evaluate(Food(), Settings(foodDays: 1, grainDays: 0, grainOnSale: true),
                new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.CheckPrice, d.Verdict);
        }

        [Fact]
        public void OtherFoodIsBoughtAsAStopgapOnlyWithoutGrainAndWhileTheLiveTotalIsShort()
        {
            var shortOnFood = Settings(foodDays: 2, grainDays: 0, keepGrainDays: 5, grainOnSale: false);
            var d = BuyGate.Evaluate(Food(), shortOnFood, new BuyBudgets(0, 0), 0);
            Assert.Equal(BuyVerdict.Buy, d.Verdict);
            Assert.Equal(ReportReason.FoodStopgap, d.Code);

            // All food together already lasts the reserve days: no stopgap. The shortfall is read live, never frozen.
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(Food(),
                Settings(foodDays: 5, grainDays: 0, keepGrainDays: 5, grainOnSale: false), new BuyBudgets(0, 0), 0).Verdict);
        }

        [Fact]
        public void StopgapAndGrainReserveBuyNothingWhenRestockIsOff()
        {
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(Food(grain: true),
                Settings(restockFood: false, grainDays: 0), new BuyBudgets(0, 0), 0).Verdict);
            Assert.Equal(BuyVerdict.CheckPrice, BuyGate.Evaluate(Food(),
                Settings(restockFood: false, foodDays: 0, grainDays: 0, grainOnSale: false), new BuyBudgets(0, 0), 0).Verdict);
        }

        [Fact]
        public void GrainCapNeverBlocksTheReserve()
        {
            // 100 grain held, cap 100 - but a party eating 30 a day needs 5 x 30 = 150 for the reserve.
            var s = Settings(grainDays: 3, dailyUse: 30.0, keepGrainsMax: 100);
            Assert.Equal(BuyVerdict.Buy, BuyGate.Evaluate(Food(grain: true), s, new BuyBudgets(0, 0), 100).Verdict);
            Assert.Equal(BuyVerdict.Skip, BuyGate.Evaluate(Food(grain: true), s, new BuyBudgets(0, 0), 150).Verdict);
        }

        [Fact]
        public void GrainCapStillAppliesWithASmallTarget()
        {
            var s = Settings(grainDays: 3, dailyUse: 2.0, keepGrainsMax: 100);
            Assert.Equal(BuyVerdict.Skip, BuyGate.Evaluate(Food(grain: true), s, new BuyBudgets(0, 0), 100).Verdict);
        }

        [Fact]
        public void FoodIsNotStockpiledBeyondTheKeepAmount()
        {
            var d = BuyGate.Evaluate(Food(), Settings(foodDays: 6, keepConsumablesMax: 20, grainOnSale: false),
                new BuyBudgets(0, 0), ownAmount: 20);
            Assert.Equal(BuyVerdict.Skip, d.Verdict);
        }

        [Fact]
        public void OrdinaryGoodsGoToThePriceLogic()
        {
            var goods = new ItemView(50, 10, 1, false, false, false, 0, false,
                false, false, false, false, false, false, false);
            Assert.Equal(BuyVerdict.CheckPrice,
                BuyGate.Evaluate(goods, Settings(), new BuyBudgets(0, 0), 0).Verdict);
        }
    }
}
