using AutoTrader.SpeedTrading;
using Xunit;

namespace SpeedTradingTests
{
    public class PartySpeedAdvisorTests
    {
        // Convenience wrapper so tests read clearly; mirrors the v2 snapshot constructor.
        private static PartySnapshot Snapshot(
            int members, int foot,
            int regular = 0, int war = 0, int noble = 0, int pack = 0, int livestock = 0,
            int warReserve = 0, int nobleReserve = 0,
            float weight = 0f, float capacity = 100000f)
        {
            return new PartySnapshot(members, foot, regular, war, noble, pack, livestock,
                warReserve, nobleReserve, weight, capacity);
        }

        [Fact]
        public void MountModeOff_StillBuysPackAnimalsForCargo()
        {
            var advisor = new PartySpeedAdvisor(cargoUtilizationPercent: 100);
            // Cargo is 200 over capacity and the herd has room, so mules are still needed. The
            // surplus riding mounts (80 for 50 foot soldiers) must NOT be traded in manual mode.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 80, pack: 10,
                weight: 1200f, capacity: 1000f));
            Assert.Equal(30, plan.SellRegular);
            Assert.Equal(2, plan.BuyPack);

            var manual = plan.ForMountMode(false);
            Assert.Equal(0, manual.BuyRegular);
            Assert.Equal(0, manual.SellRegular);
            Assert.Equal(0, manual.SellWar);
            Assert.Equal(0, manual.SellNoble);
            Assert.Equal(2, manual.BuyPack);
        }

        [Fact]
        public void MountModeOff_StillShedsTheLivestockHerd()
        {
            var advisor = new PartySpeedAdvisor(manageLivestockHerd: true);
            // Herd is 90 pack + 30 livestock over 100 members -> 20 too many.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 80, pack: 90, livestock: 30));
            var manual = plan.ForMountMode(false);
            Assert.Equal(20, manual.SellLivestock);
            Assert.Equal(0, manual.SellRegular);
        }

        [Fact]
        public void MountModeOn_LeavesThePlanUntouched()
        {
            var advisor = new PartySpeedAdvisor();
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 80));
            var speedAware = plan.ForMountMode(true);
            Assert.Equal(plan.SellRegular, speedAware.SellRegular);
            Assert.Equal(30, speedAware.SellRegular);
        }

        [Fact]
        public void EmptyParty_DoesNothing()
        {
            var advisor = new PartySpeedAdvisor();
            var plan = advisor.Recommend(Snapshot(members: 0, foot: 0));
            Assert.False(plan.HasAction);
        }

        [Fact]
        public void SpeedTarget_EqualsFootSoldierCount()
        {
            var advisor = new PartySpeedAdvisor();
            Assert.Equal(150, advisor.SpeedTarget(Snapshot(members: 200, foot: 150)));
        }

        [Fact]
        public void FootTroopsAndNoMounts_BuysRegularUpToFootCount()
        {
            var advisor = new PartySpeedAdvisor();
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50));
            Assert.Equal(50, plan.BuyRegular);
            Assert.Equal(0, plan.SellRegular);
        }

        [Fact]
        public void BuyTarget_IsNotCappedByPartySize()
        {
            var advisor = new PartySpeedAdvisor();
            // Almost the whole party is on foot; mounting them all is herd-free, so buy all 55.
            var plan = advisor.Recommend(Snapshot(members: 60, foot: 55));
            Assert.Equal(55, plan.BuyRegular);
        }

        [Fact]
        public void ExcessRegularMounts_SellsRegularSurplus()
        {
            var advisor = new PartySpeedAdvisor();
            // target 50, have 60 regular -> sell 10.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 60));
            Assert.Equal(0, plan.BuyRegular);
            Assert.Equal(10, plan.SellRegular);
        }

        [Fact]
        public void PackAnimals_DoNotForceMountSales()
        {
            var advisor = new PartySpeedAdvisor();
            // Ridable mounts already equal foot soldiers (50). Even with a huge pack herd, selling
            // mounts would not reduce the herd penalty (pack animals cause it) and would cost the
            // mounted-footmen bonus -> keep the mounts.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 50, pack: 80));
            Assert.False(plan.HasAction);
            Assert.Equal(0, plan.SellPack); // pack management off by default in this advisor
        }

        [Fact]
        public void PackHerdManagement_SellsPackAnimalsAboveAllowance()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true);
            // allowance = members - livestock = 100; 130 pack animals -> sell 30, mounts untouched.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 50, pack: 130));
            Assert.Equal(30, plan.SellPack);
            Assert.Equal(0, plan.SellRegular);
        }

        [Fact]
        public void HerdManagement_ShedsLivestockBeforePackAnimals()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true, manageLivestockHerd: true);
            // herd = 70 pack + 40 livestock = 110 vs 100 members -> excess 10. Livestock carries no
            // cargo capacity, so it is shed first and the pack animals stay.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 50, pack: 70, livestock: 40));
            Assert.Equal(10, plan.SellLivestock);
            Assert.Equal(0, plan.SellPack);
        }

        [Fact]
        public void LivestockHerdManagement_RespectsTheFoodReserve()
        {
            var advisor = new PartySpeedAdvisor(manageLivestockHerd: true, livestockReserve: 20);
            // excess 30, but only 25 livestock may go (45 - 20 reserve).
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, pack: 85, livestock: 45));
            Assert.Equal(25, plan.SellLivestock);
        }

        [Fact]
        public void LivestockHerdManagement_PackAnimalsCoverTheRemainingExcess()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true, manageLivestockHerd: true, livestockReserve: 20);
            // excess 30: 25 livestock (down to the reserve) then 5 pack animals; capacity is ample.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, pack: 85, livestock: 45));
            Assert.Equal(25, plan.SellLivestock);
            Assert.Equal(5, plan.SellPack);
        }

        [Fact]
        public void PackHerdManagement_KeepsPackAnimalsWithinAllowance()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true);
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 50, pack: 40));
            Assert.Equal(0, plan.SellPack);
        }

        [Fact]
        public void PackAnimals_AreNotBoughtWhileTheCargoFits()
        {
            var advisor = new PartySpeedAdvisor(cargoUtilizationPercent: 90);
            // 1000 of 5000 capacity used - no shortfall, so no mules regardless of headroom.
            var plan = advisor.Recommend(Snapshot(members: 320, foot: 0, pack: 10,
                weight: 1000f, capacity: 5000f));
            Assert.Equal(0, plan.BuyPack);
        }

        [Fact]
        public void PackAnimals_AreBoughtOnlyForTheActualShortfall()
        {
            var advisor = new PartySpeedAdvisor(cargoUtilizationPercent: 100);
            // 250 over capacity, each pack animal carries 100 -> 3 cover it.
            var plan = advisor.Recommend(Snapshot(members: 320, foot: 0, pack: 10,
                weight: 5250f, capacity: 5000f));
            Assert.Equal(3, plan.BuyPack);
        }

        [Fact]
        public void PackAnimals_AreCappedByTheHerdHeadroom()
        {
            var advisor = new PartySpeedAdvisor(cargoUtilizationPercent: 100);
            // Huge shortfall, but pack + livestock may not exceed the 100 members: 90 + 5 -> 5 left.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 0, pack: 90, livestock: 5,
                weight: 100000f, capacity: 1000f));
            Assert.Equal(5, plan.BuyPack);
        }

        [Fact]
        public void RidableSurplus_IsSoldEvenWhenOverburdened()
        {
            var advisor = new PartySpeedAdvisor();
            // Overburdened (weight > capacity): the surplus mounts are pure herd burden beyond the
            // foot soldiers, so they must still go - otherwise the party can never recover.
            var plan = advisor.Recommend(Snapshot(members: 320, foot: 158, regular: 489,
                weight: 70000f, capacity: 65000f));
            Assert.Equal(331, plan.SellRegular);
        }

        [Fact]
        public void PackHerdManagement_DoesNotSellIntoOverburden()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true);
            // 30 pack animals above the allowance, but only 250 spare capacity: each pack animal
            // carries 100, so at most 2 may go before the party would be overburdened.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 50, pack: 130,
                weight: 750f, capacity: 1000f));
            Assert.Equal(2, plan.SellPack);
        }

        [Fact]
        public void PackHerdManagement_FullCargoBlocksPackSales()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true);
            // No spare capacity at all -> keep every pack animal despite the herd penalty.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 50, regular: 50, pack: 130,
                weight: 1000f, capacity: 1000f));
            Assert.Equal(0, plan.SellPack);
        }

        [Fact]
        public void WarMounts_ProtectedByUpgradeReserve()
        {
            var advisor = new PartySpeedAdvisor();
            // all-cavalry party: foot 0 -> target 0, so all 40 ridable are surplus, but 20 war are
            // reserved for upgrades -> only 10 war sellable. Noble selling off by default.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 0, war: 30, noble: 10,
                warReserve: 20, nobleReserve: 5));
            Assert.Equal(0, plan.SellRegular);
            Assert.Equal(10, plan.SellWar);
            Assert.Equal(0, plan.SellNoble);
        }

        [Fact]
        public void NobleMounts_SoldOnlyWhenAllowed_AndAboveReserve()
        {
            var advisor = new PartySpeedAdvisor(allowNobleSell: true);
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 0, war: 30, noble: 10,
                warReserve: 20, nobleReserve: 5));
            Assert.Equal(10, plan.SellWar);
            Assert.Equal(5, plan.SellNoble); // 10 noble - 5 reserve
        }

        [Fact]
        public void SellOrder_RegularBeforeWarBeforeNoble()
        {
            var advisor = new PartySpeedAdvisor(allowNobleSell: true);
            // foot 0 -> target 0. ridable = 5 reg + 5 war + 5 noble = 15, all surplus, no reserves.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 0, regular: 5, war: 5, noble: 5));
            Assert.Equal(5, plan.SellRegular);
            Assert.Equal(5, plan.SellWar);
            Assert.Equal(5, plan.SellNoble);
        }

        [Fact]
        public void BufferZero_MountsMatchOldBehaviour()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 0);
            // Without a buffer the sell side is the old one-number rule (SPEC-MOUNT-LOGIC-DOCS D1 a,
            // SPEC-BUDGET-DAMPING: the buffer defaults to 10 % in the mod, 0 restores this).
            // Vanilla v1.5.7, 100 men, 70 on foot, 10 pack, 10 livestock, 90 spare regular horses:
            //   mounted = min(70, 90) = 70, bonus = 0.15 * 70 / 100 = +0.105
            //   herd = 10 + 10 + (90 - 70) = 40 < 100 men -> herding modifier 0
            // Selling 20 horses therefore gains no speed (and costs 20 x 20 capacity plus the
            // merchant spread); the buffer exists to keep some of them.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 90, pack: 10, livestock: 10));
            Assert.Equal(20, plan.SellRegular);
            Assert.Equal(0, plan.BuyRegular);
        }

        [Fact]
        public void Recommend_SparesAboveHerdLimit_AreSold()
        {
            var advisor = new PartySpeedAdvisor();
            // Characterization: here selling is right.
            // Vanilla v1.5.7, 100 men, 70 on foot, 60 pack, 50 livestock, 90 spare regular horses:
            //   herd = 60 + 50 + (90 - 70) = 130 -> herding = -0.3 * (130 - 100) / 100 = -0.09
            //   after selling 20: herd = 110 -> -0.3 * 10 / 100 = -0.03, a gain of +0.06 base speed.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 90, pack: 60, livestock: 50));
            Assert.Equal(20, plan.SellRegular);
        }

        // --- SPEC-BUDGET-DAMPING: one buffer percentage, no state ---------------------------

        [Fact]
        public void MountSurplusWithinBand_NotSold()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            // AC3: 60 members, 10 pack, 40 foot soldiers -> band 4. 42 ridable: nothing sold.
            var plan = advisor.Recommend(Snapshot(members: 60, foot: 40, regular: 42, pack: 10));
            Assert.Equal(0, plan.SellRegular);
            Assert.Equal(0, plan.BuyRegular);
        }

        [Fact]
        public void MountSurplusBeyondBand_SellsOnlyExcess()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            // 45 ridable, target 40 + band 4 -> exactly one sold.
            var plan = advisor.Recommend(Snapshot(members: 60, foot: 40, regular: 45, pack: 10));
            Assert.Equal(1, plan.SellRegular);
        }

        [Fact]
        public void MountBuying_StillFillsUpToFootSoldiers()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            var plan = advisor.Recommend(Snapshot(members: 60, foot: 40, regular: 30, pack: 10));
            Assert.Equal(10, plan.BuyRegular);
            Assert.Equal(0, plan.SellRegular);
        }

        [Fact]
        public void KeptSpareMounts_NeverExceedHerdRoom()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            // AC4: band(40) = 4, but pack 28 + livestock 30 leave room for only 2 of 60 members.
            var plan = advisor.Recommend(Snapshot(members: 60, foot: 40, regular: 50, pack: 28, livestock: 30));
            Assert.Equal(8, plan.SellRegular); // 50 - 40 - 2 kept
        }

        [Fact]
        public void KeptSpareMounts_ZeroWhenTheHerdAlreadyFillsTheParty()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            // pack 60 + livestock 50 over 100 members: no room, so the old rule applies in full.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 90, pack: 60, livestock: 50));
            Assert.Equal(20, plan.SellRegular);
        }

        [Fact]
        public void BufferTen_KeepsSomeSparesOfTheDocumentedExample()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            // The BufferZero example with a 10 % band: 7 of the 20 free spares stay (band of 70 foot).
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 90, pack: 10, livestock: 10));
            Assert.Equal(13, plan.SellRegular);
        }

        [Fact]
        public void LivestockBuy_StopsAtMembersMinusBandMinusPack()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            // AC1: 50 members, band 5, 10 pack animals, no livestock -> at most 35.
            var plan = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10));
            Assert.Equal(35, plan.BuyLivestock);
            Assert.True(plan.HasAction);
        }

        [Fact]
        public void LivestockBuy_CountsKeptSpareMounts()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            // AC2: 100 members, band 10, 10 pack, 70 foot (band 7) with 75 ridable -> 5 spares are
            // kept and count toward the herd: 100 - 10 - 10 - 0 - 5 = 75.
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 75, pack: 10));
            Assert.Equal(75, plan.BuyLivestock);
            Assert.Equal(0, plan.SellRegular);
        }

        [Fact]
        public void LivestockBuy_ZeroWhenOff()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: false, bufferPercent: 10);
            var plan = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10));
            Assert.Equal(0, plan.BuyLivestock);
        }

        [Fact]
        public void LivestockBuy_BufferZero_FillsMembersMinusPackMinusLivestock()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 0);
            // AC6: no band -> up to members - pack - livestock.
            var plan = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10, livestock: 5));
            Assert.Equal(35, plan.BuyLivestock);
        }

        [Fact]
        public void HerdLivestockTarget_IsMenMinusBandMinusPackMinusSpares()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            // 50 members, band 5, 10 pack, 5 animals already held: the target is the herd goal, not the room left.
            var plan = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10, livestock: 5));
            Assert.Equal(35, plan.HerdLivestockTarget);
            Assert.Equal(30, plan.BuyLivestock);

            // 100 members, band 10, 10 pack, 70 foot with 75 ridable: 5 kept spares count -> 100 - 10 - 10 - 0 - 5.
            var spares = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 75, pack: 10));
            Assert.Equal(75, spares.HerdLivestockTarget);

            // Pack animals bought in this run count too (cargo 200 over capacity -> 2 mules).
            var cargo = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 0, cargoUtilizationPercent: 100)
                .Recommend(Snapshot(members: 100, foot: 100, pack: 10, weight: 1200f, capacity: 1000f));
            Assert.Equal(2, cargo.BuyPack);
            Assert.Equal(100 - 10 - 2, cargo.HerdLivestockTarget);
        }

        [Fact]
        public void HerdLivestockTarget_ZeroWithoutBuyLivestock()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: false, bufferPercent: 10);
            Assert.Equal(0, advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10)).HerdLivestockTarget);
        }

        [Fact]
        public void ForMountMode_KeepsHerdLivestockTarget()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            var plan = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10));
            Assert.Equal(35, plan.ForMountMode(false).HerdLivestockTarget);
            Assert.Equal(35, plan.ForMountMode(true).HerdLivestockTarget);
        }

        [Fact]
        public void TwoRunSimulation_NoLivestockSoldAfterBuying()
        {
            var advisor = new PartySpeedAdvisor(manageLivestockHerd: true, livestockReserve: 5,
                buyLivestock: true, bufferPercent: 10);
            var run1 = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10));
            Assert.Equal(35, run1.BuyLivestock);

            // Same party, the bought animals now in the roster.
            var run2 = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10, livestock: run1.BuyLivestock));
            Assert.Equal(0, run2.SellLivestock);
            Assert.Equal(0, run2.BuyLivestock);
        }

        [Fact]
        public void ForMountModeOff_KeepsLivestockBudget()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            var manual = advisor.Recommend(Snapshot(members: 50, foot: 0, pack: 10)).ForMountMode(false);
            Assert.Equal(35, manual.BuyLivestock);
        }

        // --- the herd room is shared by pack animals bought in the same run ----------------

        [Fact]
        public void LivestockBuy_CountsPackAnimalsBoughtInTheSameRun()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            // Cargo is 1000 over capacity: 10 more pack animals are needed (headroom allows them).
            var s = Snapshot(members: 50, foot: 0, pack: 10, weight: 2000f, capacity: 1000f);
            var plan = advisor.Recommend(s);
            Assert.Equal(10, plan.BuyPack);
            Assert.Equal(25, plan.BuyLivestock);
            // Herd after the run stays within members - band (45).
            Assert.True(s.PackAnimals + plan.BuyPack + s.Livestock + plan.BuyLivestock <= 50 - 5);
        }

        [Fact]
        public void TwoRunSimulation_PackAndLivestockBoughtTogether_NothingSoldBack()
        {
            var advisor = new PartySpeedAdvisor(managePackHerd: true, manageLivestockHerd: true,
                livestockReserve: 5, buyLivestock: true, bufferPercent: 10);
            var run1 = advisor.Recommend(Snapshot(members: 100, foot: 30, regular: 40, pack: 10,
                weight: 2000f, capacity: 1000f));
            Assert.True(run1.BuyPack > 0);
            Assert.True(run1.BuyLivestock > 0);

            var run2 = advisor.Recommend(Snapshot(members: 100, foot: 30,
                regular: 40 - run1.SellRegular + run1.BuyRegular,
                pack: 10 + run1.BuyPack, livestock: run1.BuyLivestock,
                weight: 2000f, capacity: 1000f + 100f * run1.BuyPack));
            Assert.Equal(0, run2.SellLivestock);
            Assert.Equal(0, run2.SellPack);
            Assert.Equal(0, run2.SellRegular + run2.SellWar + run2.SellNoble);
        }

        [Fact]
        public void TwoRunSimulation_MountsAlone_PackPurchaseShrinksTheBand()
        {
            var advisor = new PartySpeedAdvisor(bufferPercent: 10);
            // 60 members, 40 foot soldiers (band 4), 50 ridable; the cargo needs 50 more pack
            // animals, which uses up the whole herd room, so no spare mount may be kept.
            var run1 = advisor.Recommend(Snapshot(members: 60, foot: 40, regular: 50, pack: 10,
                weight: 6000f, capacity: 1000f));
            Assert.Equal(50, run1.BuyPack);
            Assert.Equal(10, run1.SellRegular);

            var run2 = advisor.Recommend(Snapshot(members: 60, foot: 40, regular: 50 - run1.SellRegular,
                pack: 10 + run1.BuyPack, weight: 6000f, capacity: 1000f + 100f * run1.BuyPack));
            Assert.Equal(0, run2.SellRegular);
            Assert.Equal(0, run2.BuyRegular);
        }

        // --- edge cases ----------------------------------------------------------------------

        [Fact]
        public void LivestockBuy_ZeroMembers_BuysNothing()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            var plan = advisor.Recommend(Snapshot(members: 0, foot: 0));
            Assert.Equal(0, plan.BuyLivestock);
            Assert.False(plan.HasAction);
        }

        [Fact]
        public void LivestockBuy_FiftyPercentBuffer_HalvesTheHerdTarget()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 50);
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 0, pack: 10));
            Assert.Equal(40, plan.BuyLivestock); // 100 - 50 - 10
        }

        [Fact]
        public void LivestockBuy_HerdAlreadyLargerThanTheParty_BuysNothing()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 0, pack: 80, livestock: 30));
            Assert.Equal(0, plan.BuyLivestock);
        }

        [Fact]
        public void LivestockBuy_FewerMountsThanFootSoldiers_KeepsNoSpares()
        {
            var advisor = new PartySpeedAdvisor(buyLivestock: true, bufferPercent: 10);
            var plan = advisor.Recommend(Snapshot(members: 100, foot: 70, regular: 30, pack: 10));
            Assert.Equal(40, plan.BuyRegular);
            Assert.Equal(80, plan.BuyLivestock); // 100 - 10 band - 10 pack, no spare kept
        }
    }
}
