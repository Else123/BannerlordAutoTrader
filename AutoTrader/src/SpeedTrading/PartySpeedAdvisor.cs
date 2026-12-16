using System;
using AutoTrader.Trading;

namespace AutoTrader.SpeedTrading
{
    /// <summary>
    /// Decides how many mounts to buy/sell using the heuristic "ridable spare mounts == foot
    /// soldiers" (land travel only), while troop upgrades are not starved of war/noble mounts.
    /// It does not compute a map speed.
    ///
    /// Vanilla rules (DefaultPartySpeedCalculatingModel, v1.5.7):
    ///  - Spare mounts up to the number of foot soldiers mount the infantry: a speed bonus of
    ///    0.15 * mounted / men. They do NOT count toward the herd.
    ///  - The herd is pack animals + livestock + spare mounts beyond the foot-soldier count. The
    ///    herding penalty is 0 while herd &lt;= men and only starts above the party size.
    ///  - So a mount beyond the foot-soldier count costs no speed while the herd stays within the
    ///    party size. The sell side keeps a buffer band of such mounts (TradeBuffer) while they
    ///    fit in the herd room, and sheds the rest. The buy side is exact.
    ///  - Pack animals and livestock add to the herd independently; selling mounts cannot
    ///    offset that, so they are out of scope here.
    /// Land only: with War Sails at sea there is no mounted-footmen or herd term, and mounts are
    /// plain cargo weight (50 each); this class does not look at ships. Under the fleet cargo
    /// basis the caller (AutoTraderLogic.ComputeMountBudgets) therefore sets the riding-mount and
    /// pack-animal buy budgets to 0, and BuyGate skips both; livestock is still bought and weighed
    /// by its sea weight (SPEC-SEA-ANIMALS).
    /// </summary>
    public sealed class PartySpeedAdvisor
    {
        /// <summary>
        /// Cargo capacity one pack animal provides: DefaultInventoryCapacityModel adds
        /// PackAnimalsFactor (10) * _itemAverageWeight (10) per pack animal.
        /// </summary>
        private const float CapacityPerPackAnimal = 100f;

        private readonly bool _allowNobleSell;
        private readonly bool _managePackHerd;
        private readonly bool _manageLivestockHerd;
        private readonly int _livestockReserve;
        private readonly int _cargoUtilizationPercent;
        private readonly bool _buyLivestock;
        private readonly int _bufferPercent;

        public PartySpeedAdvisor(bool allowNobleSell = false, bool managePackHerd = false,
            bool manageLivestockHerd = false, int livestockReserve = 0,
            int cargoUtilizationPercent = 100, bool buyLivestock = false, int bufferPercent = 0)
        {
            _buyLivestock = buyLivestock;
            _bufferPercent = bufferPercent;
            _allowNobleSell = allowNobleSell;
            _managePackHerd = managePackHerd;
            _manageLivestockHerd = manageLivestockHerd;
            _livestockReserve = livestockReserve;
            _cargoUtilizationPercent = cargoUtilizationPercent;
        }

        /// <summary>
        /// Pack animals to buy: only when the cargo does not fit within the configured share of
        /// the capacity, only as many as the shortfall needs, and never so many that the herd
        /// penalty starts (pack + livestock must stay within the party size).
        /// </summary>
        public int PackAnimalsToBuy(in PartySnapshot p)
        {
            int headroom = Math.Max(0, p.MemberCount - p.Livestock - p.PackAnimals);
            if (headroom == 0)
            {
                return 0;
            }

            float usableCapacity = p.InventoryCapacity * _cargoUtilizationPercent / 100f;
            float shortfall = p.InventoryWeight - usableCapacity;
            if (shortfall <= 0f)
            {
                return 0;
            }

            int needed = (int)Math.Ceiling(shortfall / CapacityPerPackAnimal);
            return Math.Min(headroom, needed);
        }

        /// <summary>
        /// Ridable spare mounts wanted: one per foot soldier (herd-free and gives the mounted-footmen
        /// bonus on land). Not a computed speed optimum.
        /// </summary>
        public int SpeedTarget(in PartySnapshot p)
        {
            return p.FootTroopCount;
        }

        /// <summary>Derives a per-category buy/sell plan from the snapshot.</summary>
        public MountRecommendation Recommend(in PartySnapshot p)
        {
            int target = SpeedTarget(in p);
            int ridable = p.RidableMounts;

            // Buy regular horses up to the foot-soldier count (gold/capacity handled in the gate).
            int buyRegular = Math.Max(0, target - ridable);

            // Pack animals are the party's carriers, so selling them is capacity-guarded below.
            // Ridable mounts beyond the foot-soldier count are not: they add only 20 capacity each
            // while contributing to a herd penalty that scales far higher once the herd exceeds the
            // party size, and guarding them would deadlock an overburdened party into never
            // shedding its herd. Animals themselves weigh
            // nothing (DefaultInventoryCapacityModel returns 0 for anything with a HorseComponent),
            // so buying them can never overburden the party either.
            float spareCapacity = p.InventoryCapacity - p.InventoryWeight;

            // Sell mounts beyond the foot-soldier count: regular first, then war above its upgrade
            // reserve, and noble last and only if explicitly allowed. A band of spare mounts stays
            // (SPEC-BUDGET-DAMPING) as long as it fits in the herd room below the party size, where
            // vanilla charges no speed for it; that band keeps small party changes from selling
            // and rebuying horses. Buying still fills up to the foot-soldier count.
            // Pack animals bought in this run take part of that room, so they are counted too.
            int buyPack = PackAnimalsToBuy(in p);
            int herdRoom = Math.Max(0, p.MemberCount - p.PackAnimals - buyPack - p.Livestock);
            int keepSpare = Math.Min(TradeBuffer.Band(target, _bufferPercent), herdRoom);
            int surplus = Math.Max(0, ridable - target - keepSpare);
            int keptSpare = Math.Min(keepSpare, Math.Max(0, ridable - target));
            int sellRegular = Math.Min(p.RegularMounts, surplus);
            int rest = surplus - sellRegular;

            int sellWar = Math.Min(Math.Max(0, p.WarMounts - p.WarUpgradeReserve), rest);
            rest -= sellWar;

            int sellNoble = 0;
            if (_allowNobleSell)
            {
                sellNoble = Math.Min(Math.Max(0, p.NobleMounts - p.NobleUpgradeReserve), rest);
                rest -= sellNoble;
            }

            // Pack animals and livestock both add to the herd penalty, which starts once the herd
            // exceeds the party size. Shed the excess, livestock first: livestock provides no cargo
            // capacity at all, while every pack animal carries CapacityPerPackAnimal.
            int sellLivestock = 0;
            int sellPack = 0;
            int herdExcess = Math.Max(0, p.PackAnimals + p.Livestock - p.MemberCount);

            if (_manageLivestockHerd && herdExcess > 0)
            {
                int sellableLivestock = Math.Max(0, p.Livestock - _livestockReserve);
                sellLivestock = Math.Min(herdExcess, sellableLivestock);
                herdExcess -= sellLivestock;
            }

            if (_managePackHerd && herdExcess > 0)
            {
                int sellableWithoutOverburden = (int)Math.Floor(spareCapacity / CapacityPerPackAnimal);
                sellPack = Math.Max(0, Math.Min(Math.Min(herdExcess, p.PackAnimals), sellableWithoutOverburden));
            }

            // Livestock is bought only to below the party size by the buffer, so the sell side
            // (herd above the party size) never undoes the purchase. Kept spare mounts and the pack
            // animals bought in this run count as herd.
            int buyLivestock = 0;
            int herdLivestockTarget = 0;
            if (_buyLivestock)
            {
                int herdTarget = p.MemberCount - TradeBuffer.Band(p.MemberCount, _bufferPercent);
                herdLivestockTarget = Math.Max(0, herdTarget - p.PackAnimals - buyPack - keptSpare);
                buyLivestock = Math.Max(0, herdLivestockTarget - p.Livestock);
            }

            string reason;
            if (buyRegular > 0 || buyPack > 0 || buyLivestock > 0)
            {
                reason = $"Buy reg={buyRegular} pack={buyPack} livestock={buyLivestock} (ridable {ridable}/{target} foot soldiers; " +
                    $"cargo {p.InventoryWeight:0}/{p.InventoryCapacity:0}, pack {p.PackAnimals} of max {Math.Max(0, p.MemberCount - p.Livestock)}).";
            }
            else if (sellRegular + sellWar + sellNoble + sellPack + sellLivestock > 0)
            {
                reason = $"Sell surplus reg={sellRegular} war={sellWar} noble={sellNoble} pack={sellPack} livestock={sellLivestock} " +
                    $"(ridable {ridable}, target {target}; herd pack={p.PackAnimals}+livestock={p.Livestock} vs members={p.MemberCount}; " +
                    $"spare capacity {p.InventoryCapacity - p.InventoryWeight:0}).";
            }
            else if (herdExcess > 0)
            {
                // Say so instead of claiming everything is fine: the herd is too big but the cargo
                // needs the carriers, so the trader has to sell goods before animals can go.
                reason = $"Herd {p.PackAnimals} pack + {p.Livestock} livestock over {p.MemberCount} members, " +
                    $"but capacity is needed for the cargo ({p.InventoryWeight:0}/{p.InventoryCapacity:0}) - sell goods first.";
            }
            else
            {
                reason = "Animals already balanced for speed, upgrades and capacity.";
            }

            return new MountRecommendation(buyRegular, buyPack, sellRegular, sellWar, sellNoble, sellPack, sellLivestock, reason, buyLivestock, herdLivestockTarget);
        }
    }
}
