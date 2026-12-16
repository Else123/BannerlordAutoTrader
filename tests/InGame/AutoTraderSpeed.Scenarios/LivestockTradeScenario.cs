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
    /// autotrader.livestock-trade: livestock as a traded good (docs/SPEC-LIVESTOCK-TRADE.md, AK2, AK4, AK8-AK12, AK14). One rig run covers
    /// phases A-G in the live game, every run is one <c>AutoTradeGoodsConsequence</c> pass (screen opened and closed) with a fresh
    /// <see cref="AutoTraderMcmSettings"/> except DebugMode on, SearchRadius 900, trade buffer 10 % unless stated, policy "Sell surplus",
    /// pack-animal buying, mount management and the upgrade-mount reserve off (so nothing but the livestock rules moves the herd).
    /// Market seeding (the premise is that a town's prices follow its roster, measured by LivestockMeasureScenario m4): the buy town
    /// gets +80 cows (cheap), the three nearest other towns in reach lose their cows (dear); all their rosters are copied first and
    /// restored in the finally block. Phases run in the order A, D, E (the party of A walks to a dear town and back), B, C, F, G.
    /// A buys within the cap. D sells at a dear town only while the unit price keeps the minimum margin over the purchase price.
    /// E holds the herd at a cheap town. B raises the minimum margin above everything A saw and must buy nothing. C: the herd stops at
    /// the men count (buffer 0, margin 0), a second run buys nothing and sells no surplus. F: surplus above the men count is sold first
    /// (HerdSurplus) and nothing is bought. G: grain comes from grain (with 15 cows in the party) and the wage reserve and food-only
    /// mode keep their rules. The campaign is never saved.
    /// </summary>
    public sealed class LivestockTradeScenario : IScenario
    {
        private const int BuyMarketCows = 80;
        private const int DearTowns = 3;
        private const double MaxReferenceDistance = 600;
        private const double MinReferenceRatio = 1.5;
        private const int MenA = 50;
        private const int MenSmall = 20;
        private const int GoldA = 30000;
        private const int GoldG = 20000;
        private const int ReferenceGold = 50000;
        private const int MinMargin = 10;
        // Phase D only: high enough that the cows (paid ~96, floor ~125) run out of margin before they run out of units, so the AK10 stop happens.
        private const int MarginD = 30;
        private const int Buffer = 10;
        private const int PackForC = 8;
        private const int SheepForC = 3;
        private const int SurplusCows = 25;
        private const int HerdG = 15;
        private const int MarketGrain = 300;
        private const string CrashLogMarker = "Something terrible happened";
        private const double OpenTimeoutSeconds = 10;
        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const int SettleTicks = 30;

        private static readonly Regex ProofLine = new Regex(
            @"\[(?<tag>buy|sell)\] (?<item>.+?) x(?<q>\d+) @(?<p>\d+) reason=(?<reason>\w+) \(gold (?<g0>-?\d+)->(?<g1>-?\d+)\)"
            + @"(?: herd=(?<h>\d+)/(?<m>\d+))?(?: margin=(?<mg>[+-]?\d+)%)?", RegexOptions.CultureInvariant);
        private static readonly Regex DebugBuy = new Regex(@"\[livestock\] buy .*? margin=(?<mg>[+-]?\d+)%", RegexOptions.CultureInvariant);
        private static readonly Regex RunStart = new Regex(@"\[livestock\] herd=(?<h>\d+)/(?<m>\d+) .*?keep=(?<k>\d+) minMargin=(?<mm>\d+)%", RegexOptions.CultureInvariant);

        public string Id => "autotrader.livestock-trade";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");
            string recordProblem;
            PurchaseRecords records = PurchaseRecords.Open(out recordProblem);
            ctx.Check("setup.purchase-records", records != null, "vanilla purchase records reachable", records != null ? "ok" : recordProblem);

            ItemObject cow = MBObjectManager.Instance.GetObject<ItemObject>("cow");
            ItemObject sheep = MBObjectManager.Instance.GetObject<ItemObject>("sheep");
            ItemObject pack = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.HorseComponent != null && i.HorseComponent.IsPackAnimal && !i.NotMerchandise)
                .OrderBy(i => i.StringId, StringComparer.Ordinal).FirstOrDefault();
            ItemObject grain = DefaultItems.Grain;
            ctx.Check("setup.items", cow != null && sheep != null && pack != null && grain != null, "cow, sheep, a pack animal and grain found",
                (cow != null ? "cow" : "no cow") + ", " + (sheep != null ? "sheep" : "no sheep") + ", " + (pack != null ? pack.StringId : "no pack animal")
                + ", " + (grain != null ? "grain" : "no grain"));
            if (settings == null || trade == null || records == null || cow == null || sheep == null || pack == null || grain == null)
            {
                yield break;
            }

            Settlement buy = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            if (buy == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            // The nearest other foreign towns at peace within reach (SearchRadius 900 from the buy town, with room for map-distance differences).
            List<Settlement> refs = Town.AllTowns.Select(t => t.Settlement)
                .Where(s => s != buy && s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s) && MapDistance(buy, s) <= MaxReferenceDistance)
                .OrderBy(s => MapDistance(buy, s)).ThenBy(s => s.StringId, StringComparer.Ordinal).Take(DearTowns).ToList();
            ctx.Check("setup.reference-towns", refs.Count >= DearTowns, DearTowns + " other foreign towns at peace within " + MaxReferenceDistance + " map units of " + buy.StringId,
                refs.Count + ": " + string.Join(", ", refs.Select(r => r.StringId + " " + MapDistance(buy, r).ToString("0.0", CultureInfo.InvariantCulture))));
            if (refs.Count < DearTowns)
            {
                yield break;
            }

            ctx.Log("buy town " + buy.StringId + " (gold " + buy.Town.Gold + "), reference towns " + string.Join(", ", refs.Select(r => r.StringId + " (gold " + r.Town.Gold + ", cows " + r.ItemRoster.GetItemNumber(cow) + ")")));
            ctx.Log("mod log " + ModLogFile.Path);

            MobileParty party = MobileParty.MainParty;
            TradeStateBackup backup = TradeStateBackup.Capture(buy);
            int heroGold = Hero.MainHero.Gold;
            int originalMembers = party.Party.NumberOfAllMembers;
            Dictionary<string, int> originalPartyItems = ItemCounts(party.ItemRoster);
            Dictionary<string, object> originalSettings = EarlyGameScenario.SettingsValues.Read(settings);
            var refBackup = new Dictionary<Settlement, ItemRoster>();
            var refGold = new Dictionary<Settlement, int>();
            var refCows = new Dictionary<Settlement, int>();
            foreach (Settlement r in refs)
            {
                refBackup[r] = new ItemRoster(r.ItemRoster);
                refGold[r] = r.Town.Gold;
                refCows[r] = r.ItemRoster.GetItemNumber(cow);
            }

            int buyCows = buy.ItemRoster.GetItemNumber(cow);
            int buyGold = buy.Town.Gold;
            var rig = new Rig
            {
                Ctx = ctx, Trade = trade, Settings = settings, Records = records, Buy = buy, Refs = refs, Cow = cow, Sheep = sheep, Pack = pack, Grain = grain,
                Defaults = EarlyGameScenario.SettingsValues.Read(new AutoTraderMcmSettings()), BuyGold = buyGold
            };

            try
            {
                // Market seeding, once; every phase restores these two states.
                double buyBase = MarketPrice(buy, cow, false);
                var refBase = refs.ToDictionary(r => r, r => MarketPrice(r, cow, true));
                buy.ItemRoster.AddToCounts(cow, BuyMarketCows);
                foreach (Settlement r in refs)
                {
                    int have = r.ItemRoster.GetItemNumber(cow);
                    if (have > 0)
                    {
                        r.ItemRoster.AddToCounts(cow, -have);
                    }
                    r.Town.ChangeGold(Math.Max(0, ReferenceGold - r.Town.Gold));
                }

                rig.SeededBuy = new ItemRoster(buy.ItemRoster);
                rig.SeededRefs = refs.ToDictionary(r => r, r => new ItemRoster(r.ItemRoster));
                rig.BuyBase = buyBase;
                rig.RefBase = refBase;
                rig.RefCowsBefore = new Dictionary<Settlement, int>(refCows);
                ctx.Log("seeded: buy town cow price " + buyBase.ToString("0", CultureInfo.InvariantCulture) + " -> " + MarketPrice(buy, cow, false).ToString("0", CultureInfo.InvariantCulture)
                    + " (stock " + buyCows + " -> " + buy.ItemRoster.GetItemNumber(cow) + "); dear towns sell price " + string.Join(", ", refs.Select(r =>
                        r.StringId + " " + refBase[r].ToString("0", CultureInfo.InvariantCulture) + " -> " + MarketPrice(r, cow, true).ToString("0", CultureInfo.InvariantCulture))));

                foreach (ScenarioStep step in TownFixture.EnterTown(buy))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in PhaseA(rig))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in PhaseDE(rig))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in PhaseB(rig))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in PhaseC(rig))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in PhaseF(rig))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in PhaseG(rig))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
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
                foreach (Settlement r in refs)
                {
                    try
                    {
                        r.ItemRoster.Clear();
                        r.ItemRoster.Add(refBackup[r]);
                        r.Town.ChangeGold(refGold[r] - r.Town.Gold);
                    }
                    catch (Exception e)
                    {
                        ctx.Log("restoring " + r.StringId + " failed: " + e.GetType().Name + ": " + e.Message);
                    }
                }

                if (rig.Troops != null)
                {
                    ctx.Log(rig.Troops.Remove());
                    rig.Troops = null;
                }

                ctx.Check("cleanup.towns", buy.ItemRoster.GetItemNumber(cow) == buyCows && buy.Town.Gold == buyGold
                    && refs.All(r => r.ItemRoster.GetItemNumber(cow) == refCows[r] && r.Town.Gold == refGold[r]),
                    "buy town and reference towns have their original cow stock and gold",
                    "buy cows " + buy.ItemRoster.GetItemNumber(cow) + "/" + buyCows + ", gold " + buy.Town.Gold + "/" + buyGold + "; "
                    + string.Join(", ", refs.Select(r => r.StringId + " cows " + r.ItemRoster.GetItemNumber(cow) + "/" + refCows[r] + " gold " + r.Town.Gold + "/" + refGold[r])));
                ctx.Check("cleanup.hero-gold", Hero.MainHero.Gold == heroGold, "hero gold as before (" + heroGold + ")", Hero.MainHero.Gold.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, int> partyItemsNow = ItemCounts(party.ItemRoster);
                ctx.Check("cleanup.party-items", SameCounts(originalPartyItems, partyItemsNow), "party cargo as before (" + originalPartyItems.Count + " kinds)",
                    partyItemsNow.Count + " kinds");
                ctx.Check("cleanup.troops", party.Party.NumberOfAllMembers == originalMembers, "party members as before (" + originalMembers + ")",
                    party.Party.NumberOfAllMembers.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, object> settingsNow = EarlyGameScenario.SettingsValues.Read(settings);
                bool sameSettings = originalSettings.Count == settingsNow.Count && originalSettings.All(kv => settingsNow.ContainsKey(kv.Key) && Equals(kv.Value, settingsNow[kv.Key]));
                ctx.Check("cleanup.mcm", sameSettings, "MCM values as before the scenario", sameSettings ? "same" : "differ");
            }
        }

        // ------------------------------------------------------------------ phases

        // A: buys within the cap.
        private static IEnumerable<ScenarioStep> PhaseA(Rig rig)
        {
            IScenarioContext ctx = rig.Ctx;
            ConfigureSettings(rig, MinMargin, Buffer);
            PrepareParty(rig, MenA, GoldA, true);
            MobileParty party = MobileParty.MainParty;
            int men = party.Party.NumberOfAllMembers;
            int cap = men - TradeBuffer.Band(men, Buffer);
            int wage = rig.Settings.KeepWages * party.TotalWage;

            double buyPrice = MarketPrice(rig.Buy, rig.Cow, false);
            double speed = PartySpeed(party);
            var offers = rig.Refs.Select(r => new Offer { Town = r, Sell = MarketPrice(r, rig.Cow, true), Days = TravelDays(r, speed) }).ToList();
            List<double> ratios = offers.Select(o => o.Sell / buyPrice).OrderByDescending(x => x).ToList();
            double reference = ratios.Count > 1 ? ratios[1] : 0;
            double minDays = offers.Min(o => o.Days);
            double maxDays = offers.Max(o => o.Days);
            // A dear town that already had no cows keeps its price (the seeding removes nothing there), so: none cheaper, and at least one
            // dearer unless every dear town was already without cows (then the market was dear before; the reference ratio still has to hold).
            bool refsWereEmpty = offers.All(o => rig.RefCowsBefore[o.Town] == 0);
            bool moved = buyPrice < rig.BuyBase && offers.All(o => o.Sell >= rig.RefBase[o.Town])
                && (offers.Any(o => o.Sell > rig.RefBase[o.Town]) || refsWereEmpty);
            ctx.Log("a before: men " + men + ", cap " + cap + ", gold " + Hero.MainHero.Gold + ", wage reserve W " + wage + ", speed " + speed.ToString("0.00", CultureInfo.InvariantCulture)
                + ", buy price " + buyPrice.ToString("0", CultureInfo.InvariantCulture) + ", offers " + string.Join("; ", offers.Select(o => o.Town.StringId + " sell " + o.Sell.ToString("0", CultureInfo.InvariantCulture)
                    + " days " + o.Days.ToString("0.00", CultureInfo.InvariantCulture))));
            ctx.Check("a.premise", men == MenA && offers.Count >= 2 && moved && reference >= MinReferenceRatio && minDays >= 0.1 && maxDays <= 15,
                "50 members, >= 2 offers, seeded prices moved (buy cheaper, no dear town cheaper and at least one dearer than before), second-best reference first-unit sell / buy >= " + MinReferenceRatio
                + ", days of nearest and farthest offer within 0.1-15",
                "members " + men + ", offers " + offers.Count + ", prices moved " + moved + (refsWereEmpty ? " (dear towns had no cows before seeding)" : string.Empty) + " (buy " + buyPrice.ToString("0", CultureInfo.InvariantCulture) + " vs base " + rig.BuyBase.ToString("0", CultureInfo.InvariantCulture)
                + "), reference ratio " + reference.ToString("0.00", CultureInfo.InvariantCulture) + ", days " + minDays.ToString("0.00", CultureInfo.InvariantCulture) + "-" + maxDays.ToString("0.00", CultureInfo.InvariantCulture));

            var run = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "a", run))
            {
                yield return step;
            }

            if (run.Report == null)
            {
                yield break;
            }

            List<ProofEntry> proof = ParseProof(run.Log);
            List<ProofEntry> buys = proof.Where(p => p.Buying && p.Reason == "LivestockForTrade").ToList();
            List<ReportLine> lines = run.Report.Lines.Where(l => l.Action == ReportAction.Bought && l.Reason == ReportReason.LivestockForTrade).ToList();
            int units = lines.Sum(l => l.Quantity);
            int herd = Herd(party);
            ctx.Log("a after: gold " + Hero.MainHero.Gold + ", herd " + herd + ", report livestock lines " + Describe(lines) + "; proof lines: " + string.Join(" | ", buys.Select(p => p.Text)));

            rig.AAveragePrice = buys.Sum(p => (long)p.Price * p.Quantity) > 0 ? (int)(buys.Sum(p => (long)p.Price * p.Quantity) / buys.Sum(p => p.Quantity)) : 0;
            string cowName = rig.Cow.Name.ToString();
            List<ProofEntry> cowBuys = buys.Where(p => p.Item == cowName).ToList();
            rig.ACowPrice = cowBuys.Sum(p => p.Quantity) > 0 ? (int)(cowBuys.Sum(p => (long)p.Price * p.Quantity) / cowBuys.Sum(p => p.Quantity)) : 0;
            List<int> margins = DebugBuy.Matches(run.Log).Cast<Match>().Select(m => int.Parse(m.Groups["mg"].Value, CultureInfo.InvariantCulture)).ToList();
            rig.BestMargin = margins.Count > 0 ? (int?)margins.Max() : null;
            ctx.Log("a margins of the bought units: " + (margins.Count == 0 ? "none" : "best " + margins.Max() + "%, worst " + margins.Min() + "%") + ", average price " + rig.AAveragePrice);

            ctx.Check("a.bought", lines.Count > 0 && units >= 1 && units <= cap, "livestock lines with reason LivestockForTrade, 1.." + cap + " units", "lines " + Describe(lines) + ", units " + units);
            ctx.Check("a.cap", herd <= men && herd <= cap, "roster herd after <= men (" + men + ") and <= men - band (" + cap + ")", "herd " + herd);
            ProofEntry last = buys.Count > 0 ? buys[buys.Count - 1] : null;
            ctx.Check("a.ledger-matches-roster", last != null && last.Herd.HasValue && last.Herd.Value == herd,
                "the herd= figure of the last livestock [buy] line equals the roster herd", "last line " + (last != null ? last.Text : "none") + ", roster herd " + herd);
            ctx.Check("a.proof-buy", buys.Count > 0 && buys.All(p => p.Herd.HasValue && p.Men == men && p.Margin.HasValue && p.Margin.Value >= MinMargin),
                "every livestock [buy] line has reason=LivestockForTrade, herd=H/" + men + " and margin >= +" + MinMargin + "%", buys.Count + " line(s): " + string.Join(" | ", buys.Select(p => p.Text)));
            ctx.Check("a.cash-floor", Hero.MainHero.Gold >= wage && run.Log.IndexOf("[run] end", StringComparison.Ordinal) >= 0,
                "gold after >= W (" + wage + ") and a [run] end line", "gold " + Hero.MainHero.Gold + ", [run] end " + (run.Log.IndexOf("[run] end", StringComparison.Ordinal) >= 0));
        }

        // D and E: the party of A sells at a dear town, then holds its herd at the cheap buy town.
        private static IEnumerable<ScenarioStep> PhaseDE(Rig rig)
        {
            IScenarioContext ctx = rig.Ctx;
            MobileParty party = MobileParty.MainParty;
            Settlement dear = rig.Refs[0];
            int livestockBefore = party.ItemRoster.NumberOfLivestockAnimals;
            int cowsBefore = party.ItemRoster.GetItemNumber(rig.Cow);
            ConfigureSettings(rig, MarginD, Buffer);

            foreach (ScenarioStep step in TownFixture.LeaveTown())
            {
                yield return step;
            }

            foreach (ScenarioStep step in TownFixture.EnterTown(dear))
            {
                yield return step;
            }

            double dearPrice = MarketPrice(dear, rig.Cow, true);
            ctx.Log("d before: town " + dear.StringId + " (gold " + dear.Town.Gold + ", cows " + dear.ItemRoster.GetItemNumber(rig.Cow) + ", sell price " + dearPrice.ToString("0", CultureInfo.InvariantCulture)
                + "), party livestock " + livestockBefore + " (cows " + cowsBefore + "), average purchase price of A " + rig.AAveragePrice + ", of the cows " + rig.ACowPrice + ", minimum margin " + MarginD + "%");
            ctx.Check("d.premise", rig.ACowPrice > 0 && cowsBefore > 0 && dearPrice >= rig.ACowPrice * (1 + MarginD / 100.0),
                "A left cows with a known purchase price and the dear town pays the first unit >= cow purchase x (1 + " + MarginD + " %)",
                "A cow price " + rig.ACowPrice + ", cows " + cowsBefore + ", dear price " + dearPrice.ToString("0", CultureInfo.InvariantCulture));

            var runD = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "d", runD))
            {
                yield return step;
            }

            if (runD.Report != null)
            {
                List<ProofEntry> sells = ParseProof(runD.Log).Where(p => !p.Buying && IsLivestockName(rig, p.Item)).ToList();
                List<ReportLine> sold = runD.Report.Lines.Where(l => l.Action == ReportAction.Sold && IsLivestockId(l.ItemId)).ToList();
                Match start = RunStart.Match(runD.Log);
                int keep = start.Success ? int.Parse(start.Groups["k"].Value, CultureInfo.InvariantCulture) : -1;
                int livestockAfter = party.ItemRoster.NumberOfLivestockAnimals;
                int cowsAfter = party.ItemRoster.GetItemNumber(rig.Cow);
                bool blocked = runD.Log.IndexOf("do not sell livestock: price", StringComparison.Ordinal) >= 0;
                ctx.Log("d after: livestock " + livestockBefore + " -> " + livestockAfter + " (cows " + cowsBefore + " -> " + cowsAfter + "; the run may buy other animals after selling), keep K " + keep + ", price block logged " + blocked + ", report sold " + Describe(sold)
                    + "; proof: " + string.Join(" | ", sells.Select(p => p.Text)));
                ctx.Check("d.sold", sold.Count > 0 && sold.All(l => l.Profit.HasValue && l.Profit.Value > 0), "livestock Sold lines, each with a profit > 0", Describe(sold));
                ctx.Check("d.each-unit-margin", sells.Count > 0 && sells.All(p => p.Margin.HasValue && p.Margin.Value >= MarginD),
                    "every livestock [sell] line (its last unit is the lowest) has margin >= +" + MarginD + "%", sells.Count + " line(s): " + string.Join(" | ", sells.Select(p => p.Text)));
                // Judged on the cows: the run also buys trade animals (sheep) after selling, so the total says nothing about where selling stopped.
                // At MarginD the price falls below the floor before the cows run out: units must remain and the stop must be logged (AK10).
                ctx.Check("d.stops-at-margin", keep >= 0 && cowsAfter > 0 && blocked,
                    "cows remain after the sale and the stop is logged with a 'do not sell livestock: price' line",
                    "cows after " + cowsAfter + ", livestock after " + livestockAfter + ", K " + keep + ", block line " + blocked);
                ctx.Check("d.proof-sell", sells.Any(p => p.Herd.HasValue && p.Margin.HasValue), "a livestock [sell] line with herd= and margin=", sells.Count + " line(s)");
                int reserve = Math.Min(rig.Settings.KeepLivestockReserve, livestockBefore);
                ctx.Check("d.keep-floor", livestockAfter >= reserve, "livestock after >= KeepLivestockReserve (" + rig.Settings.KeepLivestockReserve + ", capped by what was held)", "livestock " + livestockAfter);
            }

            // E: back at the cheap town with a full herd (so nothing is bought either) bought at the dear price.
            ConfigureSettings(rig, MinMargin, Buffer);
            foreach (ScenarioStep step in TownFixture.LeaveTown())
            {
                yield return step;
            }

            foreach (ScenarioStep step in TownFixture.EnterTown(rig.Buy))
            {
                yield return step;
            }

            ResetMarkets(rig);
            int men = party.Party.NumberOfAllMembers;
            int herdCows = men - TradeBuffer.Band(men, Buffer);
            party.ItemRoster.Clear();
            party.ItemRoster.AddToCounts(rig.Cow, herdCows);
            rig.Records.Clear();
            int paid = (int)Math.Round(dearPrice);
            rig.Records.Set(rig.Cow, paid, herdCows);
            Hero.MainHero.ChangeHeroGold(GoldA - Hero.MainHero.Gold);
            double here = MarketPrice(rig.Buy, rig.Cow, true);
            ctx.Log("e before: cows " + herdCows + " bought at " + paid + " (records), price here " + here.ToString("0", CultureInfo.InvariantCulture) + ", herd " + Herd(party));
            ctx.Check("e.premise", here < paid * (1 + MinMargin / 100.0), "the cheap town pays less than purchase x (1 + " + MinMargin + " %)",
                "price here " + here.ToString("0", CultureInfo.InvariantCulture) + ", paid " + paid);

            var runE = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "e", runE))
            {
                yield return step;
            }

            if (runE.Report != null)
            {
                List<ReportLine> sold = runE.Report.Lines.Where(l => l.Action == ReportAction.Sold && IsLivestockId(l.ItemId)).ToList();
                List<ReportLine> kept = runE.Report.Lines.Where(l => l.Action == ReportAction.Kept && IsLivestockId(l.ItemId)).ToList();
                List<ProofEntry> sells = ParseProof(runE.Log).Where(p => !p.Buying && IsLivestockName(rig, p.Item)).ToList();
                int cowsAfter = party.ItemRoster.GetItemNumber(rig.Cow);
                ctx.Log("e after: cows " + cowsAfter + ", report kept " + string.Join(", ", kept.Select(l => l.ItemId + " kept " + l.KeptUnits + " (" + l.Reason + ")")));
                ctx.Check("e.nothing-sold", sold.Count == 0 && sells.Count == 0, "no livestock Sold line and no livestock [sell] line", "sold " + Describe(sold) + ", proof " + sells.Count);
                ctx.Check("e.kept-reported", kept.Any(l => l.KeptUnits > 0), "the herd is reported as Kept (reason logged)", kept.Count + " kept line(s)");
                ctx.Check("e.herd-unchanged", cowsAfter == herdCows, "party cows unchanged (" + herdCows + ")", "cows " + cowsAfter);
            }
        }

        // B: no livestock is bought below the minimum margin. The minimum is set above everything A saw (best + 5), so normally
        // nothing is bought; when the market offers more than the MCM maximum allows (best + 5 > 200), the minimum is 200 and every
        // buy must carry a margin of at least 200 %.
        private static IEnumerable<ScenarioStep> PhaseB(Rig rig)
        {
            IScenarioContext ctx = rig.Ctx;
            int best = rig.BestMargin ?? -1;
            int margin = Math.Min(200, best + 5);
            bool aboveAll = best + 5 <= 200;
            ctx.Check("b.premise", best >= 0, "A saw a best margin", "best margin " + best + "%, minimum " + margin + "%"
                + (aboveAll ? " (above everything A saw)" : " (MCM maximum; the market offers more)"));
            ConfigureSettings(rig, margin, Buffer);
            PrepareParty(rig, MenA, GoldA, true);
            var run = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "b", run))
            {
                yield return step;
            }

            if (run.Report == null)
            {
                yield break;
            }

            List<ProofEntry> buys = ParseProof(run.Log).Where(p => p.Buying && p.Reason == "LivestockForTrade").ToList();
            List<ReportLine> lines = run.Report.Lines.Where(l => l.Action == ReportAction.Bought && l.Reason == ReportReason.LivestockForTrade).ToList();
            bool skip = run.Log.Split('\n').Any(l => l.Contains("[livestock] skip") && l.Contains("margin below minimum"));
            if (aboveAll)
            {
                ctx.Check("b.nothing-bought", buys.Count == 0 && lines.Count == 0, "no LivestockForTrade line (report and proof log) at minimum margin " + margin + "%", "report " + Describe(lines) + ", proof " + buys.Count);
            }
            else
            {
                bool allAtMinimum = buys.All(p => p.Margin.HasValue && p.Margin.Value >= margin);
                ctx.Check("b.nothing-bought", allAtMinimum && lines.Sum(l => l.Quantity) == buys.Sum(p => p.Quantity),
                    "every LivestockForTrade [buy] line has margin >= " + margin + "% (MCM maximum) and the report shows the same units",
                    "proof " + (buys.Count == 0 ? "none" : string.Join(" | ", buys.Select(p => p.Text))) + "; report " + Describe(lines));
            }
            ctx.Check("b.skip-logged", skip, "a '[livestock] skip ... margin below minimum' debug line", skip ? "found" : "none");
        }

        // C: the herd stops at the men count; a second run buys nothing and sells no surplus.
        private static IEnumerable<ScenarioStep> PhaseC(Rig rig)
        {
            IScenarioContext ctx = rig.Ctx;
            ConfigureSettings(rig, 0, 0);
            PrepareParty(rig, MenSmall, GoldA, true);
            MobileParty party = MobileParty.MainParty;
            party.ItemRoster.AddToCounts(rig.Pack, PackForC);
            party.ItemRoster.AddToCounts(rig.Sheep, SheepForC);
            int men = party.Party.NumberOfAllMembers;
            int herdBefore = Herd(party);
            ctx.Log("c before: men " + men + ", herd " + herdBefore + " (pack " + party.ItemRoster.NumberOfPackAnimals + ", livestock " + party.ItemRoster.NumberOfLivestockAnimals + "), market cows " + rig.Buy.ItemRoster.GetItemNumber(rig.Cow));
            ctx.Check("c.premise", men == MenSmall && herdBefore == PackForC + SheepForC && rig.Buy.ItemRoster.GetItemNumber(rig.Cow) >= men - herdBefore,
                "20 members, herd = 8 pack + 3 sheep, enough cows on sale to fill the room", "men " + men + ", herd " + herdBefore + ", market cows " + rig.Buy.ItemRoster.GetItemNumber(rig.Cow));

            var run1 = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "c1", run1))
            {
                yield return step;
            }

            int herd1 = Herd(party);
            var run2 = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "c2", run2, false))
            {
                yield return step;
            }

            int herd2 = Herd(party);
            if (run1.Report == null)
            {
                yield break;
            }

            // Run 2 may have no report at all: with the herd full there is nothing to buy or sell, and an empty report is not stored.
            List<ReportLine> lines2 = run2.Report != null ? run2.Report.Lines.ToList() : new List<ReportLine>();
            List<ReportLine> bought2 = lines2.Where(l => l.Action == ReportAction.Bought && IsLivestockId(l.ItemId)).ToList();
            List<ReportLine> surplus = run1.Report.Lines.Concat(lines2).Where(l => l.Action == ReportAction.Sold && l.Reason == ReportReason.HerdSurplus).ToList();
            bool surplusProof = ParseProof(run1.Log + "\n" + run2.Log).Any(p => !p.Buying && p.Reason == "HerdSurplus");
            ctx.Log("c after: herd " + herdBefore + " -> " + herd1 + " -> " + herd2 + ", run 2 livestock buys " + Describe(bought2));
            ctx.Check("c.herd-equals-men", herd1 == men && herd2 <= men, "roster herd after run 1 == men (" + men + ") and never more after run 2", "herd " + herd1 + " then " + herd2);
            ctx.Check("c.second-run-buys-none", bought2.Count == 0 && herd2 == herd1, "run 2 buys no livestock and the herd stays", "run 2 buys " + Describe(bought2) + ", herd " + herd1 + " -> " + herd2);
            ctx.Check("c.no-herd-surplus-line", surplus.Count == 0 && !surplusProof, "no HerdSurplus sale in either run (traded animals under the cap are not surplus)", Describe(surplus) + ", proof " + surplusProof);
        }

        // F: surplus above the men count is sold first and price blind, and nothing is bought.
        private static IEnumerable<ScenarioStep> PhaseF(Rig rig)
        {
            IScenarioContext ctx = rig.Ctx;
            ConfigureSettings(rig, MinMargin, Buffer);
            PrepareParty(rig, MenSmall, GoldA, true);
            MobileParty party = MobileParty.MainParty;
            party.ItemRoster.AddToCounts(rig.Cow, SurplusCows);
            int men = party.Party.NumberOfAllMembers;
            int surplusExpected = SurplusCows - men;
            ctx.Check("f.premise", men == MenSmall && Herd(party) == SurplusCows && surplusExpected > 0, "20 members and a herd of 25 cows from loot (no purchase record)",
                "men " + men + ", herd " + Herd(party));

            var run = new RunResult();
            foreach (ScenarioStep step in RunTrade(rig, "f", run))
            {
                yield return step;
            }

            if (run.Report == null)
            {
                yield break;
            }

            List<ReportLine> surplus = run.Report.Lines.Where(l => l.Action == ReportAction.Sold && l.Reason == ReportReason.HerdSurplus).ToList();
            int units = surplus.Sum(l => l.Quantity);
            List<ReportLine> trade = run.Report.Lines.Where(l => l.Action == ReportAction.Bought && l.Reason == ReportReason.LivestockForTrade).ToList();
            bool tradeProof = ParseProof(run.Log).Any(p => p.Buying && p.Reason == "LivestockForTrade");
            ctx.Log("f after: herd " + Herd(party) + ", surplus lines " + Describe(surplus) + ", trade buys " + Describe(trade));
            ctx.Check("f.surplus-sold", units == surplusExpected && Herd(party) == men, "exactly " + surplusExpected + " units sold with reason HerdSurplus and the herd after == men (" + men + ")",
                "units " + units + ", herd " + Herd(party));
            ctx.Check("f.no-trade-buy", trade.Count == 0 && !tradeProof, "no LivestockForTrade purchase (room 0)", Describe(trade) + ", proof " + tradeProof);
        }

        // G: grain comes from grain, the wage reserve stays, food-only mode buys no animal.
        private static IEnumerable<ScenarioStep> PhaseG(Rig rig)
        {
            IScenarioContext ctx = rig.Ctx;
            foreach (string key in new[] { "g1", "g2" })
            {
                ConfigureSettings(rig, MinMargin, Buffer);
                PrepareParty(rig, MenSmall, GoldG, true);
                MobileParty party = MobileParty.MainParty;
                int have = rig.Buy.ItemRoster.GetItemNumber(rig.Grain);
                if (have != MarketGrain)
                {
                    rig.Buy.ItemRoster.AddToCounts(rig.Grain, MarketGrain - have);
                }

                party.ItemRoster.AddToCounts(rig.Cow, HerdG);
                double use = -party.FoodChange;
                int keepGrainDays = rig.Settings.KeepGrainDays;
                int wage = rig.Settings.KeepWages * party.TotalWage;
                int grainBefore = party.ItemRoster.GetItemNumber(rig.Grain);
                int grainDaysBefore = FoodReserve.GrainDays(grainBefore, use);
                int grainPrice = (int)MarketPrice(rig.Buy, rig.Grain, false);
                int foodNeed = CashFloor.FoodNeed(keepGrainDays, grainDaysBefore, use, grainPrice);
                int floor = CashFloorApi.CurrentCashFloorGold;
                int gold = GoldG;
                if (key == "g2")
                {
                    gold = Math.Max(1, foodNeed / 2);
                }

                Hero.MainHero.ChangeHeroGold(gold - Hero.MainHero.Gold);
                ctx.Log(key + " before: gold " + Hero.MainHero.Gold + ", W " + wage + ", F " + foodNeed + ", cash floor C " + floor + ", daily food use " + use.ToString("0.00", CultureInfo.InvariantCulture)
                    + ", grain " + grainBefore + " (" + grainDaysBefore + " days), herd " + Herd(party) + ", grain price " + grainPrice);
                bool premise = use > 0 && grainDaysBefore < keepGrainDays && rig.Settings.Resupply
                    && (key == "g1" ? Hero.MainHero.Gold >= 2 * floor : CashFloor.FoodOnly(Hero.MainHero.Gold, 0, foodNeed, true));
                ctx.Check(key + ".premise", premise,
                    key == "g1" ? "party without grain, daily use > 0, Resupply on, gold >= 2C (Comfortable)" : "party without grain, Resupply on, gold below the food need F (food-only mode)",
                    "use " + use.ToString("0.00", CultureInfo.InvariantCulture) + ", grain days " + grainDaysBefore + ", gold " + Hero.MainHero.Gold + ", C " + floor + ", F " + foodNeed);

                var run = new RunResult();
                foreach (ScenarioStep step in RunTrade(rig, key, run))
                {
                    yield return step;
                }

                if (run.Report == null)
                {
                    continue;
                }

                List<ReportLine> bought = run.Report.Lines.Where(l => l.Action == ReportAction.Bought).ToList();
                List<ReportLine> livestockBought = bought.Where(l => IsLivestockId(l.ItemId)).ToList();
                List<ReportLine> foodReasons = bought.Where(l => l.Reason == ReportReason.GrainReserve || l.Reason == ReportReason.FoodStopgap
                    || l.Reason == ReportReason.FoodReserveRestock || l.Reason == ReportReason.FoodReserve).ToList();
                int grainAfter = party.ItemRoster.GetItemNumber(rig.Grain);
                int grainDaysAfter = FoodReserve.GrainDays(grainAfter, use);
                ctx.Log(key + " after: gold " + Hero.MainHero.Gold + ", grain " + grainAfter + " (" + grainDaysAfter + " days), bought " + Describe(bought));
                if (key == "g1")
                {
                    ctx.Check("g.grain-from-grain", grainDaysAfter >= keepGrainDays && foodReasons.Count > 0 && foodReasons.Where(l => l.Reason == ReportReason.GrainReserve).All(l => l.ItemId == rig.Grain.StringId)
                        && !foodReasons.Any(l => IsLivestockId(l.ItemId)),
                        "grain days after >= KeepGrainDays (" + keepGrainDays + "), GrainReserve lines only for grain, no livestock line with a food-reserve reason",
                        "grain days " + grainDaysAfter + ", food-reserve lines " + Describe(foodReasons));
                    ctx.Check("g.wage-reserve-intact", Hero.MainHero.Gold >= wage, "gold after >= W (" + wage + ")", "gold " + Hero.MainHero.Gold);
                }
                else
                {
                    ctx.Check("g.no-livestock-in-food-only", livestockBought.Count == 0 && !ParseProof(run.Log).Any(p => p.Buying && IsLivestockName(rig, p.Item)),
                        "no animal bought while gold < F (food-only mode)", "livestock buys " + Describe(livestockBought));
                }
            }
        }

        // ------------------------------------------------------------------ state

        private sealed class Rig
        {
            public IScenarioContext Ctx;
            public TradeBehavior Trade;
            public AutoTraderMcmSettings Settings;
            public PurchaseRecords Records;
            public Settlement Buy;
            public List<Settlement> Refs;
            public ItemObject Cow;
            public ItemObject Sheep;
            public ItemObject Pack;
            public ItemObject Grain;
            public Dictionary<string, object> Defaults;
            public ItemRoster SeededBuy;
            public Dictionary<Settlement, ItemRoster> SeededRefs;
            public double BuyBase;
            public Dictionary<Settlement, double> RefBase;
            public Dictionary<Settlement, int> RefCowsBefore;
            public int BuyGold;
            public FixedTroops Troops;
            public int? BestMargin;
            public int AAveragePrice;
            public int ACowPrice;
        }

        private sealed class Offer
        {
            public Settlement Town;
            public double Sell;
            public double Days;
        }

        private sealed class RunResult
        {
            public string Log = string.Empty;
            public TradeRunReport Report;
        }

        private sealed class ProofEntry
        {
            public bool Buying;
            public string Item;
            public int Quantity;
            public int Price;
            public string Reason;
            public int? Herd;
            public int? Men;
            public int? Margin;
            public string Text;
        }

        private static void ConfigureSettings(Rig rig, int minMargin, int buffer)
        {
            AutoTraderMcmSettings s = rig.Settings;
            EarlyGameScenario.SettingsValues.Write(s, rig.Defaults);
            s.DebugMode = true;
            s.SearchRadius = 900;
            s.TradeBufferPercent = buffer;
            s.TradeLivestock = true;
            s.LivestockMinMargin = minMargin;
            s.LivestockPolicy.SelectedIndex = 1;
            s.BuyLivestock = false;
            s.BuyPackAnimals = false;
            s.MountManagement.SelectedIndex = 0;
            s.ReserveUpgradeMounts = false;
            AutoTraderMcmSettings.Apply();
        }

        // Party of exactly <men> members (all of them counted), empty cargo, no purchase records, seeded markets, gold.
        private static void PrepareParty(Rig rig, int men, int gold, bool clearRecords)
        {
            MobileParty party = MobileParty.MainParty;
            if (rig.Troops != null)
            {
                rig.Ctx.Log(rig.Troops.Remove());
                rig.Troops = null;
            }

            int need = men - party.Party.NumberOfAllMembers;
            if (need > 0)
            {
                rig.Troops = FixedTroops.AddMidTier(need);
                rig.Ctx.Log("added " + rig.Troops.Added + " x " + rig.Troops.TroopId + " -> members " + party.Party.NumberOfAllMembers + " (target " + men + ")");
            }

            party.ItemRoster.Clear();
            if (clearRecords)
            {
                rig.Records.Clear();
            }

            ResetMarkets(rig);
            Hero.MainHero.ChangeHeroGold(gold - Hero.MainHero.Gold);
        }

        private static void ResetMarkets(Rig rig)
        {
            rig.Buy.ItemRoster.Clear();
            rig.Buy.ItemRoster.Add(rig.SeededBuy);
            rig.Buy.Town.ChangeGold(rig.BuyGold - rig.Buy.Town.Gold);
            foreach (Settlement r in rig.Refs)
            {
                r.ItemRoster.Clear();
                r.ItemRoster.Add(rig.SeededRefs[r]);
            }
        }

        // One AutoTrader run through TradeBehavior (screen opened and closed like the sibling scenarios do); the log and the new report are in the result.
        private static IEnumerable<ScenarioStep> RunTrade(Rig rig, string tag, RunResult result, bool reportExpected = true)
        {
            IScenarioContext ctx = rig.Ctx;
            ctx.Log("===== " + tag + " =====");
            TradeBehavior trade = rig.Trade;
            // By reference, not by count: the history is capped, so the count stops growing.
            TradeRunReport newestBefore = trade.TradeReports.Count > 0 ? trade.TradeReports[0] : null;
            long logOffset = ModLogFile.Length();
            trade.AutoTradeGoodsConsequence(null);

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                tag + ": inventory screen open or '" + CrashLogMarker + "' logged");

            bool opened = ScreenFixture.IsInventoryOpen;
            bool crash = HasCrashSince(logOffset);
            if (opened)
            {
                yield return ScenarioStep.Ticks(ScreenTicks);
                foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(SettleTicks);
            }

            bool closed = !ScreenFixture.IsInventoryOpen;
            result.Log = ModLogFile.ReadSince(logOffset);
            result.Report = trade.TradeReports.Count > 0 && !ReferenceEquals(trade.TradeReports[0], newestBefore) ? trade.TradeReports[0] : null;
            crash = crash || result.Log.IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
            // A run without a single transaction or kept line leaves no report by design (TradeReportHistory.Add ignores it); its [run] end line proves it ran.
            bool runEnded = result.Log.IndexOf("[run] end", StringComparison.Ordinal) >= 0;
            ctx.Check(tag + ".run-completed", opened && closed && (reportExpected ? result.Report != null : runEnded) && !crash,
                reportExpected ? "screen opened and closed, a new trade report exists, no '" + CrashLogMarker + "' in the log"
                    : "screen opened and closed, a [run] end line (no report needed: nothing to trade), no '" + CrashLogMarker + "' in the log",
                "opened " + opened + ", closed " + closed + ", report " + (result.Report != null) + ", [run] end " + runEnded + ", crash marker " + crash);
            foreach (string line in result.Log.Replace("\r", string.Empty).Split('\n').Where(l => l.Contains("[livestock]") && !l.Contains("[livestock] buy") && !l.Contains("[livestock] skip")).Take(6))
            {
                ctx.Log(tag + " log> " + (line.Length > 220 ? line.Substring(0, 220) : line));
            }
        }

        // ------------------------------------------------------------------ helpers

        private static List<ProofEntry> ParseProof(string log)
        {
            var list = new List<ProofEntry>();
            foreach (Match m in ProofLine.Matches(log))
            {
                list.Add(new ProofEntry
                {
                    Buying = m.Groups["tag"].Value == "buy",
                    Item = m.Groups["item"].Value,
                    Quantity = int.Parse(m.Groups["q"].Value, CultureInfo.InvariantCulture),
                    Price = int.Parse(m.Groups["p"].Value, CultureInfo.InvariantCulture),
                    Reason = m.Groups["reason"].Value,
                    Herd = m.Groups["h"].Success ? (int?)int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture) : null,
                    Men = m.Groups["m"].Success ? (int?)int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) : null,
                    Margin = m.Groups["mg"].Success ? (int?)int.Parse(m.Groups["mg"].Value, CultureInfo.InvariantCulture) : null,
                    Text = m.Value
                });
            }

            return list;
        }

        private static bool IsLivestockId(string id)
        {
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(id);
            return item != null && item.HorseComponent != null && item.HorseComponent.IsLiveStock;
        }

        private static bool IsLivestockName(Rig rig, string name)
        {
            return MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Any(i => i.HorseComponent != null && i.HorseComponent.IsLiveStock && i.Name != null && i.Name.ToString() == name);
        }

        // The herd as the product's ledger sees it (HerdLedger.FromRoster).
        private static int Herd(MobileParty party)
        {
            ItemRoster roster = party.ItemRoster;
            return roster.NumberOfPackAnimals + roster.NumberOfLivestockAnimals + Math.Max(0, roster.NumberOfMounts - party.Party.NumberOfMenWithoutHorse);
        }

        // The price a trade screen shows for the next unit (isSelling from the player's view).
        private static double MarketPrice(Settlement town, ItemObject item, bool isSelling)
        {
            return town.Town.MarketData.GetPrice(new EquipmentElement(item), MobileParty.MainParty, isSelling, town.Party);
        }

        private static double MapDistance(Settlement from, Settlement to)
        {
            return Campaign.Current.Models.MapDistanceModel.GetDistance(from, to, false, false, MobileParty.NavigationType.Default);
        }

        private static double PartySpeed(MobileParty party)
        {
            double speed = party.IsActive ? party.Speed : 0;
            if (speed > 0)
            {
                return speed;
            }

            PartySpeedModel model = Campaign.Current.Models.PartySpeedCalculatingModel;
            return model.CalculateFinalSpeed(party, model.CalculateBaseSpeed(party, true)).ResultNumber;
        }

        // The product's travel days: distance of the main party to the town / (speed x 24).
        private static double TravelDays(Settlement town, double speed)
        {
            float ratio;
            double distance = Campaign.Current.Models.MapDistanceModel.GetDistance(MobileParty.MainParty, town, false, MobileParty.NavigationType.Default, out ratio);
            return speed > 0 ? distance / (speed * 24.0) : double.NaN;
        }

        private static string Describe(IEnumerable<ReportLine> lines)
        {
            string text = string.Join(", ", lines.Select(l => l.Action + " " + l.ItemId + " x" + l.Quantity + " (" + l.Reason + ")"));
            return text.Length == 0 ? "none" : text;
        }

        private static Dictionary<string, int> ItemCounts(ItemRoster roster)
        {
            var counts = new Dictionary<string, int>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement e = roster.GetElementCopyAtIndex(i);
                if (e.EquipmentElement.Item == null || e.Amount <= 0)
                {
                    continue;
                }

                string id = e.EquipmentElement.Item.StringId;
                int have;
                counts.TryGetValue(id, out have);
                counts[id] = have + e.Amount;
            }

            return counts;
        }

        private static bool SameCounts(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            return a.Count == b.Count && a.All(kv => b.ContainsKey(kv.Key) && b[kv.Key] == kv.Value);
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }
    }
}
