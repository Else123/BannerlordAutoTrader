using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AutoTrader;
using AutoTrader.Report;
using AutoTrader.Trading;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.livestock-measure (T-0650): a MEASUREMENT, no product assertions. Every check passes when the measurement
    /// was taken (premise holds, value read); the measured numbers are in the check's <c>actual</c> and in the log. The only
    /// expectation checks are the M1 formula and the "animals weigh nothing on land" reading, both from the research.
    /// M1 herd speed penalty: parties of 20 and 60 men (mid-tier infantry on foot; only the hero may ride), 0/10/30/60 cows and 30 sheep in the
    /// roster; per case the model's base speed (<c>CalculateBaseSpeed</c>, live, no cache write), its explanation lines, the
    /// final speed, the herd line, inventory capacity, carried weight, food and the loss against the same men without animals,
    /// compared with max(-0.8, -0.3 * (herd - men) / men) of the base speed.
    /// M3 price spread (read-only, run first so the days of M2 cannot move the market): first-unit buy and sell price of cow,
    /// sheep, hog, goose, chicken (and grain, meat, hides) in every town and village market, min/median/max, the best net
    /// round trip (sell price / buy price - 1) and how many markets stock each animal. Then one AutoTrader run in a town with
    /// livestock stocked (20,000 gold, defaults of a fresh settings object except DebugMode): once with the defaults and a
    /// party herd above the party size (what is sold), once with BuyLivestock on and no party livestock (what is bought);
    /// livestock report lines with reasons and the livestock/herd lines of the mod log.
    /// M4 price impact (right after M3a, before M1/M3b; restores itself): for cow, sheep and hog the best 5 town-to-town pairs by
    /// first-unit net plus the pair closest to the median net among pairs >= 10 %; per pair lots of 1, 5, 10, 20 units (capped by
    /// the buy town's stock, the cap is logged): units are bought one at a time in the buy town and sold one at a time in the
    /// sell town, the price read before each unit through the town's market data (as the trade screen does) and the unit moved
    /// through the live item rosters, whose update event feeds the market data (Town.OnInventoryUpdated). Total cost and revenue,
    /// net %, average and last unit prices and the map distance per lot; the check per animal shows that the prices react.
    /// No gold is moved. Everything is moved back after each lot and the stock counts and first-unit prices are compared.
    /// M2 food order and emergency slaughter: 20 men, 2 days of grain and 10 sheep, no other food; up to 8 campaign days
    /// (ScenarioStep.Days(1)), stopping 2 days after the grain is gone; per day grain, sheep, meat, hides, food days, daily
    /// use, remaining food percentage, starvation flag, days starving and morale.
    /// Restored in the finally block: MCM values, hero gold, party items, the used town's gold, market and stash, purchase
    /// records (<see cref="TradeStateBackup"/>), the added troops and the party's remaining food percentage. Not restorable:
    /// the days M2 lets pass. The campaign is never saved.
    /// </summary>
    public sealed class LivestockMeasureScenario : IScenario
    {
        private static readonly int[] MenTargets = { 20, 60 };
        private const int MaxFoodDays = 8;
        private const int GraceDaysAfterGrain = 2;
        private const int SheepForM2 = 10;
        private const int ComfortableGold = 20000;
        private const int WageGold = 50000;
        private const string CrashLogMarker = "Something terrible happened";
        private const double OpenTimeoutSeconds = 10;
        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const int SettleTicks = 30;
        private const float FormulaTolerance = 0.002f;
        private static readonly Regex LivestockLogLine = new Regex("livestock|herd|cattle|sheep|\\bcow\\b|\\bhog\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public string Id => "autotrader.livestock-measure";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            MobileParty party = MobileParty.MainParty;
            PartySpeedModel model = Campaign.Current.Models.PartySpeedCalculatingModel;
            ctx.Check("setup.model", model != null, "PartySpeedCalculatingModel present", model != null ? model.GetType().FullName : "null");
            bool onLand = !party.IsCurrentlyAtSea;
            ctx.Check("setup.on-land", onLand, "main party on land", onLand ? "land" : "at sea");
            int attached = party.AttachedParties.Count;
            ctx.Check("setup.no-attached-parties", attached == 0, "no attached parties", attached.ToString(CultureInfo.InvariantCulture));

            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");

            var animals = new List<ItemObject>();
            foreach (string id in new[] { "cow", "sheep", "hog", "goose", "chicken" })
            {
                ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(id);
                ctx.Log("animal item " + id + ": " + (item == null ? "not in the game" : Describe(item)));
                if (item != null)
                {
                    animals.Add(item);
                }
            }

            ItemObject cow = animals.FirstOrDefault(i => i.StringId == "cow");
            ItemObject sheep = animals.FirstOrDefault(i => i.StringId == "sheep");
            ItemObject grain = DefaultItems.Grain;
            ctx.Check("setup.items", cow != null && sheep != null && grain != null, "cow, sheep and grain items found",
                (cow != null ? "cow" : "no cow") + ", " + (sheep != null ? "sheep" : "no sheep") + ", " + (grain != null ? "grain" : "no grain"));
            if (model == null || !onLand || attached != 0 || settings == null || trade == null || cow == null || sheep == null || grain == null)
            {
                yield break;
            }

            foreach (ItemObject other in MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.IsAnimal && !animals.Contains(i) && !i.NotMerchandise).OrderBy(i => i.StringId, StringComparer.Ordinal))
            {
                ctx.Log("other animal item (merchandise): " + Describe(other));
            }

            // A foreign town at peace whose market lists livestock (BudgetDampingScenario's choice); else the nearest one, seeded.
            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s)
                && s.ItemRoster.NumberOfLivestockAnimals > 0);
            bool seeded = false;
            if (town == null)
            {
                town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
                seeded = true;
            }

            if (town == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            ctx.Log("trade town " + town.StringId + " (livestock on offer " + town.ItemRoster.NumberOfLivestockAnimals + (seeded ? ", none: market seeded for M3b" : string.Empty) + ")");
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);
            ItemRoster townItems = new ItemRoster(town.ItemRoster);
            ItemRoster townStash = new ItemRoster(town.Stash);
            ItemRoster partyItems = new ItemRoster(party.ItemRoster);
            int townGold = town.Town.Gold;
            int originalFoodPercentage = party.Party.RemainingFoodPercentage;
            Dictionary<string, object> originalSettings = EarlyGameScenario.SettingsValues.Read(settings);
            var troops = new List<FixedTroops>();
            try
            {
                // M3 (a): read-only, first.
                Dictionary<string, List<Quote>> quotes = MeasurePrices(ctx, animals, grain);

                // M4: after M3a (needs its quotes), before M1/M3b. It only moves animal units between two towns' rosters and the
                // party roster, moves every unit back after each lot (market data follows the roster events) and checks the counts.
                MeasurePriceImpact(ctx, quotes, animals);

                // M1: no gold, trade or town needed.
                MeasureHerdPenalty(ctx, party, model, cow, sheep, troops);
                ClearTroops(ctx, troops);

                // M3 (b): the AutoTrader run.
                if (seeded)
                {
                    SeedMarket(town, cow, sheep);
                }

                townItems = new ItemRoster(town.ItemRoster);
                foreach (ScenarioStep step in MeasureTrade(ctx, trade, settings, town, townItems, townStash, townGold, cow, sheep, troops))
                {
                    yield return step;
                }

                ClearTroops(ctx, troops);
                TownFixture.LeaveTownNow();

                // M2 last: it lets days pass.
                foreach (ScenarioStep step in MeasureFoodOrder(ctx, party, grain, sheep, troops))
                {
                    yield return step;
                }
            }
            finally
            {
                EarlyGameScenario.SettingsValues.Write(settings, originalSettings);
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                backup.RestoreAndCheck(ctx);
                ClearTroops(ctx, troops);
                try
                {
                    party.Party.RemainingFoodPercentage = originalFoodPercentage;
                }
                catch (Exception e)
                {
                    ctx.Log("restoring the remaining food percentage failed: " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        // ---------------------------------------------------------------- M1

        private sealed class HerdCase
        {
            public ItemObject Item;
            public int Count;
        }

        private static void MeasureHerdPenalty(IScenarioContext ctx, MobileParty party, PartySpeedModel model, ItemObject cow, ItemObject sheep, List<FixedTroops> troops)
        {
            var cases = new List<HerdCase>
            {
                new HerdCase { Item = cow, Count = 0 },
                new HerdCase { Item = cow, Count = 10 },
                new HerdCase { Item = cow, Count = 30 },
                new HerdCase { Item = cow, Count = 60 },
                new HerdCase { Item = sheep, Count = 30 }
            };

            foreach (int target in MenTargets)
            {
                EnsureMen(ctx, party, target, troops);
                int men = party.MemberRoster.TotalManCount;
                int foot = party.Party.NumberOfMenWithoutHorse;
                string tag = "m1.men" + target;
                int heroRides = Hero.MainHero.CharacterObject.IsMounted ? 1 : 0;
                ctx.Check(tag + ".premise", men == target && foot == men - heroRides,
                    "men == " + target + " and all troops on foot (only the hero may ride; the herd penalty counts men, not mounts)",
                    "men " + men + ", foot " + foot + ", with horse " + party.Party.NumberOfMenWithHorse + ", wounded " + party.MemberRoster.TotalWounded
                    + ", attached parties " + party.AttachedParties.Count);

                ExplainedNumber baseline = default(ExplainedNumber);
                float capacity0 = 0f;
                float weight0 = 0f;
                float finalBaseline = 0f;
                foreach (HerdCase herdCase in cases)
                {
                    ItemRoster roster = party.ItemRoster;
                    roster.Clear();
                    if (herdCase.Count > 0)
                    {
                        roster.AddToCounts(herdCase.Item, herdCase.Count);
                    }

                    int herd = roster.NumberOfPackAnimals + roster.NumberOfLivestockAnimals + Math.Max(0, roster.NumberOfMounts - foot);
                    ExplainedNumber speed = model.CalculateBaseSpeed(party, true);
                    string lines = speed.GetExplanations().Replace("\r", string.Empty);
                    string herdLine = lines.Split('\n').FirstOrDefault(l => l.IndexOf("herd", StringComparison.OrdinalIgnoreCase) >= 0
                        || l.IndexOf("animal", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("livestock", StringComparison.OrdinalIgnoreCase) >= 0);
                    string finalText;
                    float finalSpeed = float.NaN;
                    try
                    {
                        finalSpeed = model.CalculateFinalSpeed(party, speed).ResultNumber;
                        finalText = finalSpeed.ToString("R", CultureInfo.InvariantCulture);
                    }
                    catch (Exception e)
                    {
                        finalText = "n/a (" + e.GetType().Name + ")";
                    }

                    float capacity = party.InventoryCapacity;
                    float weight = party.TotalWeightCarried;
                    bool isBaseline = herdCase.Count == 0;
                    if (isBaseline)
                    {
                        baseline = speed;
                        capacity0 = capacity;
                        weight0 = weight;
                        finalBaseline = finalSpeed;
                    }

                    float delta = baseline.BaseNumber > 0f ? (speed.ResultNumber - baseline.ResultNumber) / baseline.BaseNumber : float.NaN;
                    float loss = baseline.ResultNumber > 0f ? 1f - speed.ResultNumber / baseline.ResultNumber : float.NaN;
                    int herdOverMen = herd - men;
                    float expected = herdOverMen <= 0 ? 0f : Math.Max(-0.8f, -0.3f * herdOverMen / men);
                    string caseTag = tag + "." + herdCase.Item.StringId + herdCase.Count;

                    ctx.Log(caseTag + ": men " + men + ", herd " + herd + " (livestock " + roster.NumberOfLivestockAnimals + ", pack " + roster.NumberOfPackAnimals
                        + ", mounts " + roster.NumberOfMounts + "), base speed " + speed.ResultNumber.ToString("R", CultureInfo.InvariantCulture)
                        + " (base number " + speed.BaseNumber.ToString("R", CultureInfo.InvariantCulture) + "), final speed " + finalText
                        + ", herd factor of base " + F(delta) + " (formula " + F(expected) + "), speed loss vs no animals " + F(loss)
                        + ", herd line [" + (herdLine ?? "none found") + "], capacity " + capacity + " (no animals " + capacity0 + "), weight " + weight
                        + " (no animals " + weight0 + "), total food " + roster.TotalFood + ", food days " + party.GetNumDaysForFoodToLast()
                        + " [" + lines.Replace('\n', '|') + "]");
                    ctx.Check(caseTag + ".measured", !float.IsNaN(speed.ResultNumber) && speed.ResultNumber > 0f,
                        "base speed, herd line, capacity and weight read",
                        "speed " + speed.ResultNumber.ToString("R", CultureInfo.InvariantCulture) + ", herd " + herd + "/" + men + " men, herd factor " + F(delta)
                        + ", loss " + F(loss) + ", herd line [" + (herdLine ?? "none") + "], capacity " + capacity + ", weight " + weight
                        + ", final " + finalText + (isBaseline ? string.Empty : " (baseline final " + finalBaseline.ToString("R", CultureInfo.InvariantCulture) + ")"));
                    if (!isBaseline)
                    {
                        ctx.Check(caseTag + ".formula", Math.Abs(delta - expected) <= FormulaTolerance,
                            "(speed - speed without animals) / base number == max(-0.8, -0.3 * (herd - men) / men) = " + F(expected) + " (herd 0 when <= men), tolerance " + FormulaTolerance.ToString(CultureInfo.InvariantCulture),
                            "measured " + F(delta) + ", herd " + herd + ", men " + men);
                        ctx.Check(caseTag + ".weight-capacity-unchanged", weight == weight0 && capacity == capacity0,
                            "carried weight and capacity equal the values without animals (weight " + weight0 + ", capacity " + capacity0 + ")",
                            "weight " + weight + ", capacity " + capacity);
                    }
                }
            }

            party.ItemRoster.Clear();
        }

        // ---------------------------------------------------------------- M3 (a)

        private sealed class Quote
        {
            public Settlement Settlement;
            public bool IsTown;
            public int Stock;
            public int Buy;
            public int Sell;
        }

        private static Dictionary<string, List<Quote>> MeasurePrices(IScenarioContext ctx, List<ItemObject> animals, ItemObject grain)
        {
            var result = new Dictionary<string, List<Quote>>();
            var items = new List<ItemObject>(animals);
            items.Add(grain);
            if (DefaultItems.Meat != null)
            {
                items.Add(DefaultItems.Meat);
            }

            if (DefaultItems.Hides != null)
            {
                items.Add(DefaultItems.Hides);
            }

            List<Settlement> markets = Settlement.All.Where(s => (s.IsTown || s.IsVillage) && s.SettlementComponent != null).ToList();
            int towns = markets.Count(s => s.IsTown);
            ctx.Log("markets: " + towns + " towns, " + (markets.Count - towns) + " villages; prices are first-unit prices for the main party (buy = isSelling false, sell = isSelling true)");

            foreach (ItemObject item in items)
            {
                var quotes = new List<Quote>();
                int errors = 0;
                foreach (Settlement s in markets)
                {
                    try
                    {
                        quotes.Add(new Quote
                        {
                            Settlement = s,
                            IsTown = s.IsTown,
                            Stock = s.ItemRoster.GetItemNumber(item),
                            Buy = s.SettlementComponent.GetItemPrice(item, MobileParty.MainParty, false),
                            Sell = s.SettlementComponent.GetItemPrice(item, MobileParty.MainParty, true)
                        });
                    }
                    catch (Exception)
                    {
                        errors++;
                    }
                }

                result[item.StringId] = quotes;
                List<Quote> townQuotes = quotes.Where(q => q.IsTown).ToList();
                List<Quote> villageQuotes = quotes.Where(q => !q.IsTown).ToList();
                List<Quote> townStocked = townQuotes.Where(q => q.Stock > 0).ToList();
                List<Quote> villageStocked = villageQuotes.Where(q => q.Stock > 0).ToList();

                string summary = item.StringId + " (value " + item.Value + "): stocked in " + townStocked.Count + "/" + townQuotes.Count + " towns (total "
                    + townStocked.Sum(q => q.Stock) + " units) and " + villageStocked.Count + "/" + villageQuotes.Count + " villages (total " + villageStocked.Sum(q => q.Stock) + ")"
                    + "; town buy (stocked towns) " + Stats(townStocked.Select(q => q.Buy))
                    + "; town sell (all towns) " + Stats(townQuotes.Select(q => q.Sell))
                    + "; village buy (stocked villages) " + Stats(villageStocked.Select(q => q.Buy))
                    + "; village sell " + Stats(villageQuotes.Select(q => q.Sell))
                    + "; best round trip town->town " + BestTrip(townStocked, townQuotes)
                    + "; best village->town " + BestTrip(villageStocked, townQuotes)
                    + "; town->town pairs with net >= 10 %: " + PairsAtLeast(townStocked, townQuotes, 0.10)
                    + (errors > 0 ? "; price read failed in " + errors + " market(s)" : string.Empty);
                ctx.Log("m3 " + summary);
                ctx.Check("m3.prices." + item.StringId, quotes.Count > 0, "buy and sell prices read in the markets", summary);
            }

            return result;
        }

        private static string Stats(IEnumerable<int> values)
        {
            List<int> sorted = values.OrderBy(v => v).ToList();
            if (sorted.Count == 0)
            {
                return "none";
            }

            double median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2.0;
            return "n " + sorted.Count + " min " + sorted[0] + " median " + median.ToString("0.#", CultureInfo.InvariantCulture) + " max " + sorted[sorted.Count - 1];
        }

        private static IEnumerable<KeyValuePair<Quote, Quote>> Trips(List<Quote> buyAt, List<Quote> sellAt)
        {
            foreach (Quote a in buyAt)
            {
                if (a.Buy <= 0)
                {
                    continue;
                }

                foreach (Quote b in sellAt)
                {
                    if (b.Settlement != a.Settlement && b.Sell > 0)
                    {
                        yield return new KeyValuePair<Quote, Quote>(a, b);
                    }
                }
            }
        }

        private static string BestTrip(List<Quote> buyAt, List<Quote> sellAt)
        {
            Quote bestA = null;
            Quote bestB = null;
            double best = double.NegativeInfinity;
            foreach (KeyValuePair<Quote, Quote> trip in Trips(buyAt, sellAt))
            {
                double net = (double)trip.Value.Sell / trip.Key.Buy - 1.0;
                if (net > best)
                {
                    best = net;
                    bestA = trip.Key;
                    bestB = trip.Value;
                }
            }

            return bestA == null ? "none"
                : "buy " + bestA.Settlement.StringId + " at " + bestA.Buy + ", sell " + bestB.Settlement.StringId + " at " + bestB.Sell
                    + " = " + (best * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %";
        }

        private static int PairsAtLeast(List<Quote> buyAt, List<Quote> sellAt, double net)
        {
            return Trips(buyAt, sellAt).Count(t => (double)t.Value.Sell / t.Key.Buy - 1.0 >= net);
        }

        // ---------------------------------------------------------------- M4

        private const int BestPairs = 5;
        private const double TargetNet = 0.10;
        private static readonly int[] LotSizes = { 1, 5, 10, 20 };
        private static readonly string[] ImpactAnimals = { "cow", "sheep", "hog" };

        private sealed class Pair
        {
            public Quote Buy;
            public Quote Sell;
            public double Net;
            public string Kind;
        }

        private sealed class Lot
        {
            public int Size;
            public readonly List<int> Buys = new List<int>();
            public readonly List<int> Sells = new List<int>();
            public string RestoreProblem = string.Empty;
            public long Cost { get { return Buys.Sum(p => (long)p); } }
            public long Revenue { get { return Sells.Sum(p => (long)p); } }

            // What LivestockTrade predicts for the lot from its first measured sell price.
            public long ModelRevenue
            {
                get
                {
                    long sum = 0;
                    for (int q = 0; q < Sells.Count; q++)
                    {
                        sum += LivestockTrade.SellPriceAt(Sells[0], q);
                    }
                    return sum;
                }
            }
            public double Net { get { return Cost > 0 ? (double)(Revenue - Cost) / Cost : double.NaN; } }
        }

        // Best pairs by first-unit net plus the pair closest to the median net among pairs >= TargetNet; the buy town must have stock.
        private static List<Pair> PickPairs(List<Quote> quotes)
        {
            List<Quote> towns = quotes.Where(q => q.IsTown).ToList();
            List<Pair> all = Trips(towns.Where(q => q.Stock > 0).ToList(), towns)
                .Select(t => new Pair { Buy = t.Key, Sell = t.Value, Net = (double)t.Value.Sell / t.Key.Buy - 1.0 })
                .OrderByDescending(p => p.Net).ThenBy(p => p.Buy.Settlement.StringId, StringComparer.Ordinal)
                .ThenBy(p => p.Sell.Settlement.StringId, StringComparer.Ordinal).ToList();
            List<Pair> picked = all.Take(BestPairs).ToList();
            foreach (Pair p in picked)
            {
                p.Kind = "best";
            }

            List<Pair> good = all.Where(p => p.Net >= TargetNet).ToList();
            if (good.Count > 0)
            {
                double median = good.Count % 2 == 1 ? good[good.Count / 2].Net : (good[good.Count / 2 - 1].Net + good[good.Count / 2].Net) / 2.0;
                Pair mid = good.Where(p => !picked.Contains(p)).OrderBy(p => Math.Abs(p.Net - median)).FirstOrDefault();
                if (mid != null)
                {
                    mid.Kind = "median";
                    picked.Add(mid);
                }
            }

            return picked;
        }

        // The price a trade screen shows for the next unit: the town's market data, with the main party as client and the town as merchant
        // (InventoryLogic.GetItemPrice -> IMarketData.GetPrice). isSelling is from the player's view (false = the player buys).
        private static int MarketPrice(Settlement town, ItemObject item, bool isSelling)
        {
            return town.Town.MarketData.GetPrice(new EquipmentElement(item), MobileParty.MainParty, isSelling, town.Party);
        }

        private static void Move(ItemRoster roster, ItemObject item, int count)
        {
            if (count != 0)
            {
                roster.AddToCounts(item, count);
            }
        }

        // Buys size units one at a time in buyAt, then sells them one at a time in sellAt; the price is read before each unit and the unit
        // then moved between the live rosters like InventoryLogic.TransferItem does (its ItemRoster update event reaches
        // Town.OnInventoryUpdated -> TownMarketData.OnTownInventoryUpdated, which changes the town's in-store data and so the next price).
        // No gold moves. Whatever was moved is moved back in the finally block.
        private static Lot ExecuteLot(Settlement buyAt, Settlement sellAt, ItemObject item, int size)
        {
            ItemRoster party = MobileParty.MainParty.ItemRoster;
            int buyStock = buyAt.ItemRoster.GetItemNumber(item);
            int sellStock = sellAt.ItemRoster.GetItemNumber(item);
            int partyStock = party.GetItemNumber(item);
            int buyPrice = MarketPrice(buyAt, item, false);
            int sellPrice = MarketPrice(sellAt, item, true);
            var lot = new Lot { Size = size };
            int fromBuyTown = 0;
            int toParty = 0;
            int fromParty = 0;
            int toSellTown = 0;
            try
            {
                for (int i = 0; i < size; i++)
                {
                    lot.Buys.Add(MarketPrice(buyAt, item, false));
                    buyAt.ItemRoster.AddToCounts(item, -1);
                    fromBuyTown++;
                    party.AddToCounts(item, 1);
                    toParty++;
                }

                for (int i = 0; i < size; i++)
                {
                    lot.Sells.Add(MarketPrice(sellAt, item, true));
                    party.AddToCounts(item, -1);
                    fromParty++;
                    sellAt.ItemRoster.AddToCounts(item, 1);
                    toSellTown++;
                }
            }
            finally
            {
                Move(sellAt.ItemRoster, item, -toSellTown);
                Move(party, item, fromParty - toParty);
                Move(buyAt.ItemRoster, item, fromBuyTown);
                var problems = new List<string>();
                if (buyAt.ItemRoster.GetItemNumber(item) != buyStock)
                {
                    problems.Add("buy town stock " + buyStock + " -> " + buyAt.ItemRoster.GetItemNumber(item));
                }

                if (sellAt.ItemRoster.GetItemNumber(item) != sellStock)
                {
                    problems.Add("sell town stock " + sellStock + " -> " + sellAt.ItemRoster.GetItemNumber(item));
                }

                if (party.GetItemNumber(item) != partyStock)
                {
                    problems.Add("party " + partyStock + " -> " + party.GetItemNumber(item));
                }

                int buyAfter = MarketPrice(buyAt, item, false);
                int sellAfter = MarketPrice(sellAt, item, true);
                if (buyAfter != buyPrice || sellAfter != sellPrice)
                {
                    problems.Add("first-unit prices buy " + buyPrice + " -> " + buyAfter + ", sell " + sellPrice + " -> " + sellAfter);
                }

                lot.RestoreProblem = string.Join("; ", problems);
            }

            return lot;
        }

        private static string Distance(Settlement from, Settlement to)
        {
            try
            {
                return Campaign.Current.Models.MapDistanceModel.GetDistance(from, to, false, false, MobileParty.NavigationType.Default)
                    .ToString("0.0", CultureInfo.InvariantCulture);
            }
            catch (Exception e)
            {
                return "n/a (" + e.GetType().Name + ")";
            }
        }

        private static string Pct(double net)
        {
            return double.IsNaN(net) ? "n/a" : (net * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %";
        }

        private static void MeasurePriceImpact(IScenarioContext ctx, Dictionary<string, List<Quote>> quotes, List<ItemObject> animals)
        {
            int modelLots = 0;
            int modelOverLots = 0;
            double worstRatio = 0.0;
            string worstLot = "none";
            foreach (string id in ImpactAnimals)
            {
                ItemObject item = animals.FirstOrDefault(i => i.StringId == id);
                List<Quote> itemQuotes;
                if (item == null || !quotes.TryGetValue(id, out itemQuotes))
                {
                    ctx.Check("m4.measured." + id, false, "price impact measured", "item or quotes missing");
                    continue;
                }

                List<Pair> pairs = PickPairs(itemQuotes);
                int lotsRun = 0;
                int testedLots = 0;
                int buyReacted = 0;
                int sellReacted = 0;
                var restoreProblems = new List<string>();
                var results = new List<KeyValuePair<Pair, Dictionary<int, Lot>>>();
                foreach (Pair pair in pairs)
                {
                    Settlement buyAt = pair.Buy.Settlement;
                    Settlement sellAt = pair.Sell.Settlement;
                    string distance = Distance(buyAt, sellAt);
                    var byRequested = new Dictionary<int, Lot>();
                    var byEffective = new Dictionary<int, Lot>();
                    results.Add(new KeyValuePair<Pair, Dictionary<int, Lot>>(pair, byRequested));
                    foreach (int k in LotSizes)
                    {
                        int stock = buyAt.ItemRoster.GetItemNumber(item);
                        int size = Math.Min(k, stock);
                        if (size <= 0)
                        {
                            ctx.Log("m4 " + id + " " + pair.Kind + " " + buyAt.StringId + "->" + sellAt.StringId + " k=" + k + ": buy town has no stock, skipped");
                            continue;
                        }

                        Lot lot;
                        bool reused = byEffective.TryGetValue(size, out lot);
                        if (!reused)
                        {
                            lot = ExecuteLot(buyAt, sellAt, item, size);
                            byEffective[size] = lot;
                            lotsRun++;
                            if (lot.RestoreProblem.Length > 0)
                            {
                                restoreProblems.Add(buyAt.StringId + "->" + sellAt.StringId + " k=" + size + ": " + lot.RestoreProblem);
                            }

                            if (size >= 2)
                            {
                                int index = Math.Min(5, size) - 1;
                                testedLots++;
                                buyReacted += lot.Buys[index] != lot.Buys[0] ? 1 : 0;
                                sellReacted += lot.Sells[index] != lot.Sells[0] ? 1 : 0;
                                modelLots++;
                                double ratio = lot.Revenue > 0 ? (double)lot.ModelRevenue / lot.Revenue : double.PositiveInfinity;
                                modelOverLots += lot.ModelRevenue > lot.Revenue ? 1 : 0;
                                if (ratio > worstRatio)
                                {
                                    worstRatio = ratio;
                                    worstLot = id + " " + buyAt.StringId + "->" + sellAt.StringId + " k=" + size + " (model " + lot.ModelRevenue + ", measured " + lot.Revenue + ")";
                                }
                            }
                        }

                        byRequested[k] = lot;
                        ctx.Log("m4 " + id + " " + pair.Kind + " " + buyAt.StringId + "->" + sellAt.StringId + " k=" + k
                            + (size != k ? " (capped to " + size + ", stock " + stock + (reused ? ", same lot as before" : string.Empty) + ")" : string.Empty)
                            + ": cost " + lot.Cost + ", revenue " + lot.Revenue + " (model " + lot.ModelRevenue + "), net " + Pct(lot.Net)
                            + ", avg buy " + ((double)lot.Cost / size).ToString("0.0", CultureInfo.InvariantCulture)
                            + ", avg sell " + ((double)lot.Revenue / size).ToString("0.0", CultureInfo.InvariantCulture)
                            + ", unit1 buy " + lot.Buys[0] + " sell " + lot.Sells[0] + ", last buy " + lot.Buys[size - 1] + " sell " + lot.Sells[size - 1]
                            + ", first-unit net (M3a) " + Pct(pair.Net) + ", distance " + distance
                            + (lot.RestoreProblem.Length > 0 ? ", RESTORE " + lot.RestoreProblem : string.Empty));
                    }
                }

                var parts = new List<string>();
                foreach (int k in LotSizes.Where(l => l >= 5))
                {
                    List<Lot> lots = results.Where(r => r.Value.ContainsKey(k)).Select(r => r.Value[k]).ToList();
                    int keep = lots.Count(l => l.Net >= TargetNet);
                    int capped = lots.Count(l => l.Size < k);
                    int fullKeep = lots.Count(l => l.Size == k && l.Net >= TargetNet);
                    parts.Add("k=" + k + ": " + keep + "/" + lots.Count + " pairs >= " + (TargetNet * 100).ToString("0", CultureInfo.InvariantCulture)
                        + " % net (capped by stock " + capped + ", full lots >= 10 % " + fullKeep + ")");
                }

                string summary = id + ": " + pairs.Count + " pairs, " + lotsRun + " lots run; " + string.Join("; ", parts)
                    + "; price reaction in lots of >= 2 units (unit min(5, size) vs unit 1): buy " + buyReacted + "/" + testedLots + ", sell " + sellReacted + "/" + testedLots;
                ctx.Log("m4 summary " + summary);
                ctx.Check("m4.measured." + id, pairs.Count > 0 && lotsRun > 0, "pairs picked from the M3a quotes and lots bought and sold unit by unit", summary);
                ctx.Check("m4.price-reacts." + id, testedLots > 0 && buyReacted + sellReacted > 0,
                    "buying/selling units one at a time moves the price (unit 5 or the last unit differs from unit 1), so the method reflects a trade",
                    testedLots == 0 ? "no lot of >= 2 units could be run" : "buy price reacted in " + buyReacted + "/" + testedLots + " lots, sell price in " + sellReacted + "/" + testedLots);
                ctx.Check("m4.restored." + id, restoreProblems.Count == 0,
                    "stock counts of both towns and the party and the first-unit prices are back to their values before each lot",
                    restoreProblems.Count == 0 ? "all " + lotsRun + " lots restored" : string.Join(" | ", restoreProblems));
            }

            ctx.Check("m4.model-conservative", modelLots > 0 && modelOverLots == 0,
                "LivestockTrade.SellPriceAt (from the first measured sell price) predicts no more revenue than measured for every executed lot of >= 2 units",
                modelLots == 0 ? "no lot of >= 2 units could be run"
                    : modelOverLots + "/" + modelLots + " lots over-estimated; worst model/measured " + worstRatio.ToString("0.000", CultureInfo.InvariantCulture) + " at " + worstLot);
        }

        // ---------------------------------------------------------------- M3 (b)

        private static void SeedMarket(Settlement town, ItemObject cow, ItemObject sheep)
        {
            town.ItemRoster.AddToCounts(cow, 15);
            town.ItemRoster.AddToCounts(sheep, 30);
            ItemObject hog = MBObjectManager.Instance.GetObject<ItemObject>("hog");
            if (hog != null)
            {
                town.ItemRoster.AddToCounts(hog, 10);
            }
        }

        private sealed class RunResult
        {
            public bool Completed;
            public string Log = string.Empty;
        }

        private static IEnumerable<ScenarioStep> MeasureTrade(IScenarioContext ctx, TradeBehavior trade, AutoTraderMcmSettings settings, Settlement town,
            ItemRoster townItems, ItemRoster townStash, int townGold, ItemObject cow, ItemObject sheep, List<FixedTroops> troops)
        {
            MobileParty party = MobileParty.MainParty;
            EnsureMen(ctx, party, 20, troops);
            foreach (ScenarioStep step in TownFixture.EnterTown(town))
            {
                yield return step;
            }

            Dictionary<string, object> defaults = EarlyGameScenario.SettingsValues.Read(new AutoTraderMcmSettings());
            foreach (string variant in new[] { "defaults", "buy-on" })
            {
                string tag = "m3b." + variant;
                ctx.Log("===== " + tag + " =====");
                town.ItemRoster.Clear();
                town.ItemRoster.Add(townItems);
                town.Stash.Clear();
                town.Stash.Add(townStash);
                town.Town.ChangeGold(townGold - town.Town.Gold);

                EarlyGameScenario.SettingsValues.Write(settings, defaults);
                settings.DebugMode = true;
                settings.BuyLivestock = variant == "buy-on";
                AutoTraderMcmSettings.Apply();

                // defaults: a herd above the party size (what gets sold); buy-on: no livestock (what gets bought).
                party.ItemRoster.Clear();
                if (variant == "defaults")
                {
                    party.ItemRoster.AddToCounts(cow, 10);
                    party.ItemRoster.AddToCounts(sheep, 20);
                }

                Hero.MainHero.ChangeHeroGold(ComfortableGold - Hero.MainHero.Gold);
                int members = party.Party.NumberOfAllMembers;
                int floor = CashFloorApi.CurrentCashFloorGold;
                int marketLivestock = town.ItemRoster.NumberOfLivestockAnimals;
                int partyBefore = party.ItemRoster.NumberOfLivestockAnimals;
                ctx.Log(tag + " before: members " + members + ", gold " + Hero.MainHero.Gold + ", cash floor C " + floor + ", BuyLivestock " + settings.BuyLivestock
                    + ", LivestockPolicy index " + settings.LivestockPolicy.SelectedIndex + ", KeepLivestockReserve " + settings.KeepLivestockReserve
                    + ", party livestock " + partyBefore + " (cow " + party.ItemRoster.GetItemNumber(cow) + ", sheep " + party.ItemRoster.GetItemNumber(sheep) + ")"
                    + ", market livestock " + marketLivestock + " (cow " + town.ItemRoster.GetItemNumber(cow) + " at " + town.Town.GetItemPrice(new EquipmentElement(cow), party, false)
                    + ", sheep " + town.ItemRoster.GetItemNumber(sheep) + " at " + town.Town.GetItemPrice(new EquipmentElement(sheep), party, false) + ")");
                ctx.Check(tag + ".premise", marketLivestock > 0 && Hero.MainHero.Gold >= 2 * floor,
                    "market lists livestock and gold >= 2C (Comfortable)", "market livestock " + marketLivestock + ", gold " + Hero.MainHero.Gold + ", C " + floor);

                TradeRunReport newestBefore = trade.TradeReports.Count > 0 ? trade.TradeReports[0] : null;
                var run = new RunResult();
                foreach (ScenarioStep step in RunTrade(ctx, trade, tag, run))
                {
                    yield return step;
                }

                TradeRunReport report = trade.TradeReports.Count > 0 && !ReferenceEquals(trade.TradeReports[0], newestBefore) ? trade.TradeReports[0] : null;
                int partyAfter = party.ItemRoster.NumberOfLivestockAnimals;
                string lines = report == null ? "no new report"
                    : DescribeLivestock(report.Lines.Where(l => IsAnimalLine(l)));
                var logLines = run.Log.Replace("\r", string.Empty).Split('\n').Where(l => LivestockLogLine.IsMatch(l)).ToList();
                ctx.Log(tag + " after: gold " + Hero.MainHero.Gold + ", party livestock " + partyBefore + " -> " + partyAfter + " (cow " + party.ItemRoster.GetItemNumber(cow)
                    + ", sheep " + party.ItemRoster.GetItemNumber(sheep) + "); livestock report lines: " + lines + "; all report lines " + (report == null ? 0 : report.Lines.Count));
                ctx.Log(tag + " mod log lines about livestock/herd: " + logLines.Count + (logLines.Count > 12 ? " (first 12)" : string.Empty));
                foreach (string line in logLines.Take(12))
                {
                    ctx.Log(tag + " log> " + (line.Length > 220 ? line.Substring(0, 220) : line));
                }

                ctx.Check(tag + ".run-read", run.Completed && report != null,
                    "screen opened and closed, a new trade report exists and its livestock lines are read",
                    "completed " + run.Completed + ", party livestock " + partyBefore + " -> " + partyAfter + ", livestock lines: " + lines + ", log lines " + logLines.Count);
            }

            foreach (ScenarioStep step in TownFixture.LeaveTown())
            {
                yield return step;
            }
        }

        private static bool IsAnimalLine(ReportLine line)
        {
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(line.ItemId);
            return item != null && item.IsAnimal;
        }

        private static string DescribeLivestock(IEnumerable<ReportLine> lines)
        {
            string text = string.Join(", ", lines.Select(l => l.Action + " " + l.ItemId + " x" + l.Quantity + " (" + l.Reason
                + (l.Total != 0 ? ", total " + l.Total : string.Empty) + (l.KeptUnits != 0 ? ", kept " + l.KeptUnits : string.Empty) + ")"));
            return text.Length == 0 ? "none" : text;
        }

        // One AutoTrader run through TradeBehavior directly, closed like BudgetDampingScenario does.
        private static IEnumerable<ScenarioStep> RunTrade(IScenarioContext ctx, TradeBehavior trade, string phase, RunResult result)
        {
            long logOffset = ModLogFile.Length();
            trade.AutoTradeGoodsConsequence(null);

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                phase + ": inventory screen open or '" + CrashLogMarker + "' logged");

            bool opened = ScreenFixture.IsInventoryOpen;
            ctx.Log(phase + " screen " + (opened ? "opened" : "did not open") + ", crash marker " + (HasCrashSince(logOffset) ? "found" : "none"));
            if (opened)
            {
                yield return ScenarioStep.Ticks(ScreenTicks);
                foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(SettleTicks);
            }

            result.Log = ModLogFile.ReadSince(logOffset);
            result.Completed = opened && !ScreenFixture.IsInventoryOpen;
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        // ---------------------------------------------------------------- M2

        private static IEnumerable<ScenarioStep> MeasureFoodOrder(IScenarioContext ctx, MobileParty party, ItemObject grain, ItemObject sheep, List<FixedTroops> troops)
        {
            ItemObject meat = DefaultItems.Meat;
            ItemObject hides = DefaultItems.Hides;
            EnsureMen(ctx, party, 20, troops);
            Hero.MainHero.ChangeHeroGold(WageGold - Hero.MainHero.Gold);
            party.ItemRoster.Clear();
            party.Party.RemainingFoodPercentage = 0;

            double use = -party.FoodChange;
            int grainUnits = (int)Math.Ceiling(2 * use);
            party.ItemRoster.AddToCounts(grain, grainUnits);
            party.ItemRoster.AddToCounts(sheep, SheepForM2);
            int meatPerSheep = sheep.HorseComponent != null ? sheep.HorseComponent.MeatCount : 0;
            int hidesPerSheep = sheep.HorseComponent != null ? sheep.HorseComponent.HideCount : 0;
            int expectedFood = grainUnits + SheepForM2 * meatPerSheep;
            ctx.Log("m2 start: men " + party.MemberRoster.TotalManCount + ", daily use " + use.ToString("R", CultureInfo.InvariantCulture) + ", grain " + grainUnits
                + ", sheep " + SheepForM2 + " (meat " + meatPerSheep + ", hides " + hidesPerSheep + " per sheep), total food " + party.ItemRoster.TotalFood
                + ", party at settlement " + (party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "no") + ", gold " + Hero.MainHero.Gold);
            ctx.Check("m2.premise", use > 0 && party.ItemRoster.TotalFood == expectedFood && party.MemberRoster.TotalManCount > 0,
                "daily use > 0 and the only food is " + grainUnits + " grain + " + SheepForM2 + " sheep (total food " + expectedFood + ")",
                "use " + use.ToString("R", CultureInfo.InvariantCulture) + ", total food " + party.ItemRoster.TotalFood + ", men " + party.MemberRoster.TotalManCount);

            var rows = new List<string>();
            int grainGoneDay = -1;
            int firstSlaughterDay = -1;
            string slaughter = "no sheep slaughtered";
            int prevSheep = SheepForM2;
            int prevMeat = 0;
            int prevHides = 0;
            float moraleStart = party.Morale;
            for (int day = 0; day <= MaxFoodDays; day++)
            {
                if (day > 0)
                {
                    yield return ScenarioStep.Days(1);
                }

                int g = party.ItemRoster.GetItemNumber(grain);
                int s = party.ItemRoster.GetItemNumber(sheep);
                int m = meat != null ? party.ItemRoster.GetItemNumber(meat) : 0;
                int h = hides != null ? party.ItemRoster.GetItemNumber(hides) : 0;
                if (grainGoneDay < 0 && g == 0)
                {
                    grainGoneDay = day;
                }

                if (firstSlaughterDay < 0 && s < prevSheep)
                {
                    firstSlaughterDay = day;
                    slaughter = "day " + day + ": sheep " + prevSheep + " -> " + s + ", meat " + prevMeat + " -> " + m + ", hides " + prevHides + " -> " + h
                        + ", remaining food percentage " + party.Party.RemainingFoodPercentage + ", grain " + g;
                }

                string row = "day " + day + ": grain " + g + ", sheep " + s + ", meat " + m + ", hides " + h + ", total food " + party.ItemRoster.TotalFood
                    + ", food days " + party.GetNumDaysForFoodToLast() + ", daily use " + (-party.FoodChange).ToString("R", CultureInfo.InvariantCulture)
                    + ", remaining food % " + party.Party.RemainingFoodPercentage + ", starving " + party.Party.IsStarving
                    + ", days starving " + party.Party.DaysStarving.ToString("R", CultureInfo.InvariantCulture)
                    + ", morale " + party.Morale.ToString("0.0", CultureInfo.InvariantCulture) + ", men " + party.MemberRoster.TotalManCount;
                rows.Add(row);
                ctx.Log("m2 " + row);
                prevSheep = s;
                prevMeat = m;
                prevHides = h;

                if (grainGoneDay >= 0 && day >= grainGoneDay + GraceDaysAfterGrain)
                {
                    break;
                }
            }

            ctx.Check("m2.series", rows.Count >= 3,
                "daily series recorded (grain, sheep, meat, hides, food days, starvation, morale) until grain gone + " + GraceDaysAfterGrain + " days or " + MaxFoodDays + " days",
                rows.Count + " samples, grain gone on day " + (grainGoneDay < 0 ? "never" : grainGoneDay.ToString(CultureInfo.InvariantCulture))
                + ", first slaughter: " + slaughter + ", morale " + moraleStart.ToString("0.0", CultureInfo.InvariantCulture) + " -> " + party.Morale.ToString("0.0", CultureInfo.InvariantCulture)
                + ", last: " + rows[rows.Count - 1]);
        }

        // ---------------------------------------------------------------- helpers

        // Brings the party to the target number of men with unmounted tier 2-3 troops (only adds; a larger party is logged as is).
        private static void EnsureMen(IScenarioContext ctx, MobileParty party, int target, List<FixedTroops> troops)
        {
            int need = target - party.MemberRoster.TotalManCount;
            if (need > 0)
            {
                FixedTroops added = FixedTroops.AddMidTier(need);
                troops.Add(added);
                ctx.Log("added " + added.Added + " x " + added.TroopId + " -> men " + party.MemberRoster.TotalManCount + " (target " + target + ")");
            }
            else
            {
                ctx.Log("men " + party.MemberRoster.TotalManCount + " (target " + target + ", nothing added)");
            }
        }

        private static void ClearTroops(IScenarioContext ctx, List<FixedTroops> troops)
        {
            for (int i = troops.Count - 1; i >= 0; i--)
            {
                ctx.Log(troops[i].Remove());
            }

            troops.Clear();
        }

        private static string Describe(ItemObject item)
        {
            HorseComponent horse = item.HorseComponent;
            return "value " + item.Value + ", weight " + item.Weight.ToString("0.#", CultureInfo.InvariantCulture)
                + (horse != null ? ", meat " + horse.MeatCount + ", hides " + horse.HideCount + ", livestock " + horse.IsLiveStock + ", rideable " + horse.IsRideable : string.Empty)
                + ", merchandise " + !item.NotMerchandise;
        }

        private static string F(float value)
        {
            return float.IsNaN(value) ? "n/a" : value.ToString("0.0000", CultureInfo.InvariantCulture);
        }
    }
}
