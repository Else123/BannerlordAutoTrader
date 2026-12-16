using System;
using System.Collections.Generic;

namespace AutoTrader.Trading
{
    /// <summary>Which kind of animal the <see cref="HerdLedger"/> books.</summary>
    public enum HerdKind
    {
        Pack,
        Livestock
    }

    /// <summary>
    /// The herd as the vanilla speed model counts it, kept for one run: pack animals, livestock and the riding
    /// mounts beyond the foot soldiers. Engine-free; the run fills it from the roster once and books every
    /// bought or sold animal, so the cap holds across all buys and both buy passes.
    /// </summary>
    public sealed class HerdLedger
    {
        public HerdLedger(int pack, int livestock, int excessMounts)
        {
            Pack = Math.Max(0, pack);
            Livestock = Math.Max(0, livestock);
            ExcessMounts = Math.Max(0, excessMounts);
        }

        public int Pack { get; private set; }

        public int Livestock { get; private set; }

        /// <summary><c>max(0, mounts - menWithoutHorse)</c>, fixed for the run.</summary>
        public int ExcessMounts { get; private set; }

        /// <summary>The herd count of the vanilla speed penalty.</summary>
        public int Herd { get { return Pack + Livestock + ExcessMounts; } }

        /// <summary>The ledger from the vanilla roster properties: pack + livestock + max(0, mounts - foot).</summary>
        public static HerdLedger FromRoster(int pack, int livestock, int mounts, int menWithoutHorse)
        {
            return new HerdLedger(pack, livestock, Math.Max(0, mounts - menWithoutHorse));
        }

        public void Bought(HerdKind kind)
        {
            if (kind == HerdKind.Pack)
            {
                Pack++;
            }
            else
            {
                Livestock++;
            }
        }

        /// <summary>Books a sold animal; true when the ledger would have gone below zero and was clamped (a drift to log).</summary>
        public bool Sold(HerdKind kind)
        {
            if (kind == HerdKind.Pack)
            {
                bool clamped = Pack <= 0;
                Pack = Math.Max(0, Pack - 1);
                return clamped;
            }
            bool clampedLivestock = Livestock <= 0;
            Livestock = Math.Max(0, Livestock - 1);
            return clampedLivestock;
        }
    }

    /// <summary>A town that would buy the animals: its first-unit sell price and the travel days to reach it.</summary>
    public readonly struct LivestockOffer
    {
        public readonly int SellPrice;
        public readonly double Days;
        public readonly string Town;

        public LivestockOffer(int sellPrice, double days, string town)
        {
            SellPrice = sellPrice;
            Days = days;
            Town = town;
        }
    }

    public enum LivestockSkip
    {
        None,
        HerdFull,
        LotBeyondRange,
        NoOffer,
        MarginBelowMinimum
    }

    /// <summary>The verdict for one unit.</summary>
    public readonly struct LivestockBuyDecision
    {
        public readonly bool Buy;
        public readonly LivestockSkip Skip;

        /// <summary>Net margin (fraction) at the reference offer; 0 when there was no offer.</summary>
        public readonly double Margin;

        /// <summary>The reference offer (default when there was none).</summary>
        public readonly LivestockOffer Offer;

        public LivestockBuyDecision(bool buy, LivestockSkip skip, double margin, LivestockOffer offer)
        {
            Buy = buy;
            Skip = skip;
            Margin = margin;
            Offer = offer;
        }
    }

    /// <summary>The plan of one lot (the units of a stack bought in a run).</summary>
    public readonly struct LivestockLotPlan
    {
        public readonly int Units;
        public readonly long ExpectedProfit;
        public readonly long Floor;
        public readonly bool Skipped;
        public readonly LivestockSkip Skip;

        /// <summary>The reference offer of the last planned unit.</summary>
        public readonly LivestockOffer Offer;

        public LivestockLotPlan(int units, long expectedProfit, long floor, bool skipped, LivestockSkip skip, LivestockOffer offer)
        {
            Units = units;
            ExpectedProfit = expectedProfit;
            Floor = floor;
            Skipped = skipped;
            Skip = skip;
            Offer = offer;
        }
    }

    /// <summary>
    /// Livestock as a trade good (docs/SPEC-LIVESTOCK-TRADE.md): the price-impact estimate, the capital cost of
    /// the travel days, the margin gate, the lot plan and the sell trigger. Engine-free; the numbers are
    /// conservative models fitted to the measured points (cow, sheep, hog), kept as named constants.
    /// </summary>
    public static class LivestockTrade
    {
        /// <summary>
        /// Exponent p of the sell impact: the unit at queue position q sells for <c>s * (1 + q)^-p</c>. Fitted to the M4 rig
        /// measurement of cow, sheep and hog (the price falls steeply first, then flatter): 0.27 is at or below every
        /// measured lot, 0.28 keeps a small buffer.
        /// </summary>
        public const double SellImpactExponent = 0.28;

        /// <summary>Buy price rise per unit bought, percent; only sizes the lot plan, the live gate uses the real quote.</summary>
        public const int BuyImpactPercentPerUnit = 1;

        /// <summary>The measured range: no more units of one item per run, no extrapolation.</summary>
        public const int MaxLotUnits = 20;

        /// <summary>Cost of the gold tied up while travelling to the destination, percent per day (uncalibrated).</summary>
        public const double CapitalPercentPerDay = 1.0;

        public const double HoursPerDay = 24.0;

        /// <summary>Offers farther than this many travel days are ignored (the rig premise accepts 0.1 to 15 days).</summary>
        public const double MaxOfferDays = 10.0;

        private const double MarginEpsilon = 1e-9;

        /// <summary>The unit at queue position <paramref name="queue"/> sells for <c>floor(s * (1 + q)^-0.28)</c>.</summary>
        public static int SellPriceAt(int firstUnitPrice, int queue)
        {
            if (firstUnitPrice <= 0)
            {
                return 0;
            }
            double factor = Math.Pow(1.0 + Math.Max(0, queue), -SellImpactExponent);
            return (int)Math.Floor(firstUnitPrice * factor + 1e-9);
        }

        /// <summary>
        /// <c>distance / (speed * 24)</c>. A speed of 0 (inside a settlement) falls back to
        /// <paramref name="fallbackSpeed"/>; false when neither is positive.
        /// </summary>
        public static bool TryTravelDays(double distance, double speed, double fallbackSpeed, out double days)
        {
            double used = speed > 0.0 ? speed : fallbackSpeed;
            if (used <= 0.0 || double.IsNaN(used) || double.IsInfinity(used) || distance < 0.0 || double.IsNaN(distance))
            {
                days = 0.0;
                return false;
            }
            days = distance / (used * HoursPerDay);
            return true;
        }

        /// <summary>A usable distance: not NaN, not infinite, not negative.</summary>
        public static bool HasDistance(double distance)
        {
            return !double.IsNaN(distance) && !double.IsInfinity(distance) && distance >= 0.0;
        }

        /// <summary>Animals never go to the warehouse: they weigh nothing on land, so storing them does not help the cargo quota and would take the kept herd.</summary>
        public static bool MayStash(bool isLivestock)
        {
            return !isLivestock;
        }

        /// <summary>The capital cost as a fraction of the buy price.</summary>
        public static double Capital(double days)
        {
            return CapitalPercentPerDay * Math.Max(0.0, days) / 100.0;
        }

        /// <summary>Net margin of one unit: <c>SellPriceAt(s, q) / price - 1 - capital(days)</c>.</summary>
        public static double Margin(int firstUnitSellPrice, int queue, double buyPrice, double days)
        {
            return SellPriceAt(firstUnitSellPrice, queue) / buyPrice - 1.0 - Capital(days);
        }

        /// <summary>
        /// Units the run may still buy for trade: <c>max(0, men - band - herd - reserved)</c>, where reserved is
        /// what the pack and herd budgets are still entitled to buy.
        /// </summary>
        public static int Room(int men, int bufferPercent, int herd, int reserved)
        {
            if (men <= 0)
            {
                return 0;
            }
            return Math.Max(0, men - TradeBuffer.Band(men, bufferPercent) - herd - Math.Max(0, reserved));
        }

        /// <summary>
        /// The buy decision for the next unit at queue position <paramref name="queue"/>: the reference is the
        /// second-best offer by net margin (the only one when there is one); buys when its margin reaches
        /// <paramref name="minMarginPercent"/> (equality buys).
        /// </summary>
        public static LivestockBuyDecision Decide(int room, int queue, int price, IList<LivestockOffer> offers,
            int minMarginPercent)
        {
            if (room < 1)
            {
                return new LivestockBuyDecision(false, LivestockSkip.HerdFull, 0.0, default(LivestockOffer));
            }
            if (queue >= MaxLotUnits)
            {
                return new LivestockBuyDecision(false, LivestockSkip.LotBeyondRange, 0.0, default(LivestockOffer));
            }
            if (price <= 0 || offers == null || offers.Count == 0)
            {
                return new LivestockBuyDecision(false, LivestockSkip.NoOffer, 0.0, default(LivestockOffer));
            }
            List<LivestockOffer> reachable = new List<LivestockOffer>(offers.Count);
            for (int i = 0; i < offers.Count; i++)
            {
                if (offers[i].Days <= MaxOfferDays)
                {
                    reachable.Add(offers[i]);
                }
            }
            if (reachable.Count == 0)
            {
                return new LivestockBuyDecision(false, LivestockSkip.NoOffer, 0.0, default(LivestockOffer));
            }
            return DecideAt(queue, price, reachable, minMarginPercent);
        }

        private static LivestockBuyDecision DecideAt(int queue, double price, IList<LivestockOffer> offers, int minMarginPercent)
        {
            // Highest and second-highest net margin; ties keep the earlier offer first.
            int best = -1;
            int second = -1;
            double bestNet = 0.0;
            double secondNet = 0.0;
            for (int i = 0; i < offers.Count; i++)
            {
                double net = Margin(offers[i].SellPrice, queue, price, offers[i].Days);
                if (best < 0 || net > bestNet)
                {
                    second = best;
                    secondNet = bestNet;
                    best = i;
                    bestNet = net;
                }
                else if (second < 0 || net > secondNet)
                {
                    second = i;
                    secondNet = net;
                }
            }
            int reference = second >= 0 ? second : best;
            double referenceNet = second >= 0 ? secondNet : bestNet;
            bool buy = referenceNet + MarginEpsilon >= minMarginPercent / 100.0;
            return new LivestockBuyDecision(buy, buy ? LivestockSkip.None : LivestockSkip.MarginBelowMinimum,
                referenceNet, offers[reference]);
        }

        /// <summary>
        /// Plans the lot of a stack from its first unit: walks the units (queue <c>q + i</c>, buy price rising
        /// <see cref="BuyImpactPercentPerUnit"/> % per unit) until the margin gate fails, the room, the merchant's
        /// stock, the gold or <see cref="MaxLotUnits"/> ends it. The lot is skipped when its expected profit
        /// (after impact and capital cost) is below <see cref="MinResaleProfit.Floor"/>.
        /// </summary>
        public static LivestockLotPlan PlanLot(int queue, int price, int room, int merchantStock, long gold,
            IList<LivestockOffer> offers, int minMarginPercent, int minProfitGold, int minProfitPercent)
        {
            long floor = MinResaleProfit.Floor(minProfitGold, minProfitPercent,
                (int)Math.Max(0L, Math.Min(gold, int.MaxValue)));
            int units = 0;
            double profit = 0.0;
            double spent = 0.0;
            LivestockOffer last = default(LivestockOffer);
            LivestockSkip stop = LivestockSkip.None;
            for (int i = 0; i < MaxLotUnits; i++)
            {
                double unitPrice = price * Math.Pow(1.0 + BuyImpactPercentPerUnit / 100.0, i);
                if (i >= merchantStock || spent + unitPrice > gold)
                {
                    break;
                }
                LivestockBuyDecision d = Decide(room - i, queue + i, (int)Math.Round(unitPrice), offers, minMarginPercent);
                if (!d.Buy)
                {
                    stop = d.Skip;
                    break;
                }
                last = d.Offer;
                profit += SellPriceAt(d.Offer.SellPrice, queue + i) - unitPrice - unitPrice * Capital(d.Offer.Days);
                spent += unitPrice;
                units++;
            }

            long expected = (long)Math.Floor(profit);
            if (units == 0)
            {
                return new LivestockLotPlan(0, 0, floor, true, stop == LivestockSkip.None ? LivestockSkip.MarginBelowMinimum : stop, last);
            }
            bool below = floor > 0 && expected < floor;
            return new LivestockLotPlan(units, expected, floor, below, LivestockSkip.None, last);
        }

        /// <summary>
        /// The sell trigger of a trade unit: sell while <c>price * 100 >= averagePurchase * (100 + minMargin)</c>
        /// (no capital cost: the capital is already spent). Without a purchase record (loot) the generic rule decides.
        /// </summary>
        public static bool PriceAllowsSale(int price, int averagePurchase, int minMarginPercent, bool genericAllows)
        {
            if (averagePurchase <= 0)
            {
                return genericAllows;
            }
            return (long)price * 100 >= (long)averagePurchase * (100 + Math.Max(0, minMarginPercent));
        }

        /// <summary>Whether the unit may leave through the price logic: the first <paramref name="keep"/> animals never do.</summary>
        public static bool MayLeaveForPrice(int livestockBeforeUnit, int keep)
        {
            return livestockBeforeUnit - 1 >= keep;
        }

        /// <summary>The animals kept for the herd: the reserve, and with "Buy livestock" at least the herd target.</summary>
        public static int KeepFloor(int keepLivestockReserve, bool buyLivestock, int herdLivestockTarget)
        {
            int reserve = Math.Max(0, keepLivestockReserve);
            return buyLivestock ? Math.Max(reserve, herdLivestockTarget) : reserve;
        }
    }
}
