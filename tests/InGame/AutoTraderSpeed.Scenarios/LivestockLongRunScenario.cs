using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AutoTrader;
using AutoTrader.Diagnostics;
using AutoTrader.Trading;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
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
    /// autotrader.livestock-longrun (T-0663): the long-run guarantees of livestock trading, measured while the party plays like a
    /// trading player. Two phases of the same length with the shipped default settings (a fresh <see cref="AutoTraderMcmSettings"/>),
    /// phase "on" as shipped (TradeLivestock on), phase "off" with TradeLivestock = false; both start from the same set-up (40 members
    /// with mid-tier foot troops, 15,000 gold, only grain for the reserve, the same start town with its market as captured).
    /// Route rule, the same in both phases and not biased by the AutoTrader: from the town just visited the main party is ordered
    /// (<c>SetMoveGoToSettlement</c>) to the nearest town by map distance that is none of the last 4 visited, not besieged, without a map
    /// event and whose faction is not at war with the player; the game runs in <c>ScenarioStep.Days(1)</c> steps (time only runs inside
    /// them), on arrival the live <c>autotrader_town</c> option runs, the party leaves and the next leg starts, until 60 campaign days
    /// have passed. No battle is fought: the party is ignored by other parties; a map event or a foreign encounter fails
    /// <c>noBattle</c> and ends the phase. Checks per phase (prefix "on." / "off."): herd-le-men, no-same-town-loop,
    /// livestock-net-positive (on only), grain-reserve-held, days-reached, visits, noBattle, visits-ran; "off.no-livestock-trade-buys";
    /// "compare.logged". The comparison numbers are in the log. The world is not reset between the phases (only the start town's
    /// market and gold are), so the two phases see different markets; the campaign is never saved.
    /// </summary>
    public sealed class LivestockLongRunScenario : IScenario
    {
        private const string TownOptionId = "autotrader_town";
        private const int TargetDays = 60;
        private const int Men = 40;
        private const int StartGold = 15000;
        private const int MinVisits = 8;
        private const int RecentExcluded = 4;
        private const int MaxLegDays = 14;
        private const int MaxViolationsShown = 5;
        private const string CrashLogMarker = "Something terrible happened";
        private const double OpenTimeoutSeconds = 10;
        private const double MenuSoftSeconds = 15;
        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const int SettleTicks = 30;

        private static readonly Regex ProofLine = new Regex(
            @"\[(?<tag>buy|sell)\] (?<item>.+?) x(?<q>\d+) @(?<p>\d+) reason=(?<reason>\w+) \(gold (?<g0>-?\d+)->(?<g1>-?\d+)\)"
            + @"(?: herd=(?<h>\d+)/(?<m>\d+))?(?: margin=(?<mg>[+-]?\d+)%)?", RegexOptions.CultureInvariant);
        private static readonly Regex RunStart = new Regex(@"\[run\] start town=.+? gold=(?<g>-?\d+) band=(?<b>\w+) C=(?<c>\d+)", RegexOptions.CultureInvariant);
        private static readonly Regex RunEnd = new Regex(@"\[run\] end sold=(?<s>\d+) bought=(?<b>\d+) net=(?<n>[+-]?\d+)", RegexOptions.CultureInvariant);

        public string Id => "autotrader.livestock-longrun";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");
            string recordProblem;
            PurchaseRecords records = PurchaseRecords.Open(out recordProblem);
            ctx.Check("setup.purchase-records", records != null, "vanilla purchase records reachable", records != null ? "ok" : recordProblem);
            ItemObject grain = DefaultItems.Grain;
            Dictionary<string, ItemObject> livestock = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.HorseComponent != null && i.HorseComponent.IsLiveStock && i.Name != null)
                .GroupBy(i => i.Name.ToString()).ToDictionary(g => g.Key, g => g.OrderBy(i => i.StringId, StringComparer.Ordinal).First());
            ctx.Check("setup.items", grain != null && livestock.Count > 0, "grain and livestock items found",
                (grain != null ? "grain" : "no grain") + ", livestock " + string.Join("/", livestock.Keys));
            if (settings == null || trade == null || records == null || grain == null || livestock.Count == 0)
            {
                yield break;
            }

            MobileParty party = MobileParty.MainParty;
            Settlement start = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            if (start == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            ctx.Log("start town " + start.StringId + " (gold " + start.Town.Gold + "); mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(start);
            int originalMembers = party.Party.NumberOfAllMembers;
            int originalGold = Hero.MainHero.Gold;
            Dictionary<string, int> originalPartyItems = ItemCounts(party.ItemRoster);
            Dictionary<string, object> originalSettings = EarlyGameScenario.SettingsValues.Read(settings);
            CampaignVec2 originalPosition = party.Position;
            bool wasIgnored = party.ShouldBeIgnored;
            ItemRoster startItems = new ItemRoster(start.ItemRoster);
            int startTownGold = start.Town.Gold;

            var rig = new Rig
            {
                Ctx = ctx, Trade = trade, Settings = settings, Records = records, Grain = grain, Livestock = livestock, Start = start,
                StartItems = startItems, StartTownGold = startTownGold,
                Defaults = EarlyGameScenario.SettingsValues.Read(new AutoTraderMcmSettings())
            };
            var results = new List<Phase>();

            try
            {
                party.IgnoreByOtherPartiesTill(CampaignTime.Never);
                foreach (bool on in new[] { true, false })
                {
                    var phase = new Phase { Key = on ? "on" : "off", LivestockOn = on };
                    results.Add(phase);
                    foreach (ScenarioStep step in RunPhase(rig, phase))
                    {
                        yield return step;
                    }
                }
            }
            finally
            {
                EarlyGameScenario.SettingsValues.Write(settings, originalSettings);
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                backup.RestoreAndCheck(ctx);
                try
                {
                    start.ItemRoster.Clear();
                    start.ItemRoster.Add(startItems);
                    start.Town.ChangeGold(startTownGold - start.Town.Gold);
                    party.Position = originalPosition;
                    party.SetMoveModeHold();
                    if (!wasIgnored)
                    {
                        party.IgnoreByOtherPartiesTill(CampaignTime.Now);
                    }
                }
                catch (Exception e)
                {
                    ctx.Log("restoring the start town or the party position failed: " + e.GetType().Name + ": " + e.Message);
                }

                if (rig.Troops != null)
                {
                    ctx.Log(rig.Troops.Remove());
                    rig.Troops = null;
                }

                ctx.Check("cleanup.hero-gold", Hero.MainHero.Gold == originalGold, "hero gold as before (" + originalGold + ")", Hero.MainHero.Gold.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, int> partyItemsNow = ItemCounts(party.ItemRoster);
                ctx.Check("cleanup.party-items", SameCounts(originalPartyItems, partyItemsNow), "party cargo as before (" + originalPartyItems.Count + " kinds)",
                    partyItemsNow.Count + " kinds");
                ctx.Check("cleanup.troops", party.Party.NumberOfAllMembers == originalMembers, "party members as before (" + originalMembers + ")",
                    party.Party.NumberOfAllMembers.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, object> settingsNow = EarlyGameScenario.SettingsValues.Read(settings);
                bool sameSettings = originalSettings.Count == settingsNow.Count && originalSettings.All(kv => settingsNow.ContainsKey(kv.Key) && Equals(kv.Value, settingsNow[kv.Key]));
                ctx.Check("cleanup.mcm", sameSettings, "MCM values as before the scenario", sameSettings ? "same" : "differ");
                ctx.Check("cleanup.start-town", start.Town.Gold == startTownGold && SameCounts(ItemCounts(startItems), ItemCounts(start.ItemRoster)),
                    "start town gold and market as before", "gold " + start.Town.Gold + "/" + startTownGold);
            }

            CompareAndCheck(ctx, results);
        }

        // ------------------------------------------------------------------ phase

        private static IEnumerable<ScenarioStep> RunPhase(Rig rig, Phase p)
        {
            IScenarioContext ctx = rig.Ctx;
            MobileParty party = MobileParty.MainParty;
            string k = p.Key;
            ctx.Log("===== longrun phase " + k + " (TradeLivestock " + (p.LivestockOn ? "on" : "off") + ") =====");

            // Out of the town of the previous phase, back to the start town with its market as captured: only done at the phase start.
            if (party.CurrentSettlement != null)
            {
                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }

            TownFixture.LeaveTownNow();
            party.Position = rig.Start.GatePosition;
            rig.Start.ItemRoster.Clear();
            rig.Start.ItemRoster.Add(rig.StartItems);
            rig.Start.Town.ChangeGold(rig.StartTownGold - rig.Start.Town.Gold);

            EarlyGameScenario.SettingsValues.Write(rig.Settings, rig.Defaults);
            rig.Settings.TradeLivestock = p.LivestockOn;
            AutoTraderMcmSettings.Apply();
            PrepareParty(rig);
            party.IgnoreByOtherPartiesTill(CampaignTime.Never);
            AutoTraderMcmSettings s = rig.Settings;
            ctx.Log(k + " settings: defaults, TradeLivestock " + s.TradeLivestock + ", BuyLivestock " + s.BuyLivestock + ", livestock policy " + s.LivestockPolicy.SelectedIndex
                + ", KeepGrainDays " + s.KeepGrainDays + ", KeepWages " + s.KeepWages + ", SearchRadius " + s.SearchRadius + ", DebugMode " + s.DebugMode + ", ProofLog " + s.ProofLog);

            foreach (ScenarioStep step in TownFixture.EnterTown(rig.Start))
            {
                yield return step;
            }

            int men = party.Party.NumberOfAllMembers;
            int foot = party.Party.NumberOfMenWithoutHorse;
            ctx.Check(k + ".premise", men == Men && Hero.MainHero.Gold == StartGold && foot >= men - 1 && !party.IsMoving && party.MapEvent == null,
                Men + " members (at most the hero mounted), " + StartGold + " gold, standing in the start town, no map event",
                "members " + men + ", on foot " + foot + ", gold " + Hero.MainHero.Gold + ", moving " + party.IsMoving + ", wage " + party.TotalWage);

            p.Day0 = ctx.Day;
            p.StartGold = Hero.MainHero.Gold;
            Settlement here = rig.Start;
            Settlement target = null;
            bool pendingVisit = true;
            bool visitOk = true;
            int legDays = 0;

            while (true)
            {
                int days = ctx.Day - p.Day0;
                if (pendingVisit)
                {
                    pendingVisit = false;
                    if (visitOk)
                    {
                        p.History.Add(here);
                        foreach (ScenarioStep step in Visit(rig, p, here, days))
                        {
                            yield return step;
                        }
                    }

                    if (days < TargetDays)
                    {
                        Settlement next = NextTown(p, here);
                        if (next == null)
                        {
                            ctx.Log(k + " no next town from " + here.StringId + ", phase ends early");
                            p.Aborted = "no next town from " + here.StringId + " on day " + days;
                        }
                        else
                        {
                            if (party.CurrentSettlement != null)
                            {
                                foreach (ScenarioStep step in TownFixture.LeaveTown())
                                {
                                    yield return step;
                                }
                            }
                            else
                            {
                                TownFixture.LeaveTownNow();
                            }

                            if (party.CurrentSettlement != null || PlayerEncounter.Current != null)
                            {
                                p.Aborted = "still in an encounter after leaving " + here.StringId + " on day " + days;
                            }
                            else
                            {
                                target = next;
                                legDays = 0;
                                float distance = MapDistance(here, next);
                                party.SetMoveGoToSettlement(next, MobileParty.NavigationType.Default, false);
                                ctx.Log(k + " leg " + p.Legs++ + ": " + here.StringId + " -> " + next.StringId + ", map distance " + distance.ToString("0.0", CultureInfo.InvariantCulture)
                                    + ", speed " + ModelSpeed(party).ToString("0.00", CultureInfo.InvariantCulture));
                            }
                        }
                    }
                }

                Sample(rig, p, days, target);
                if (days >= TargetDays || p.Aborted != null)
                {
                    break;
                }

                yield return ScenarioStep.Days(1);
                legDays++;
                days = ctx.Day - p.Day0;

                bool atTarget = party.CurrentSettlement == target || (PlayerEncounter.Current != null && PlayerEncounter.EncounterSettlement == target);
                if (party.MapEvent != null || (PlayerEncounter.Current != null && !atTarget))
                {
                    p.BattleDetail = "day " + days + ": map event " + (party.MapEvent != null) + ", encounter " + (PlayerEncounter.Current != null)
                        + ", settlement " + (party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "none") + ", target " + (target != null ? target.StringId : "none");
                    ctx.Log(k + " NOT A QUIET RUN: " + p.BattleDetail);
                    p.Aborted = "battle or foreign encounter";
                    TownFixture.LeaveTownNow();
                    continue;
                }

                if (atTarget)
                {
                    if (PlayerEncounter.Current == null)
                    {
                        EncounterManager.StartSettlementEncounter(party, target);
                    }

                    foreach (ScenarioStep step in WaitForTownMenu())
                    {
                        yield return step;
                    }

                    here = target;
                    pendingVisit = true;
                    visitOk = TownFixture.IsInTownMenu();
                    if (!visitOk)
                    {
                        p.Denied.Add(target.StringId);
                        p.SkippedVisits++;
                        ctx.Log(k + " day " + days + ": " + target.StringId + " did not open the town menu (denied), visit skipped");
                    }

                    continue;
                }

                if (party.DefaultBehavior != AiBehavior.GoToSettlement || party.TargetSettlement != target)
                {
                    p.Reorders++;
                    party.SetMoveGoToSettlement(target, MobileParty.NavigationType.Default, false);
                    ctx.Log(k + " day " + days + ": move order was gone, re-issued toward " + target.StringId);
                }

                if (legDays > MaxLegDays)
                {
                    p.StuckLegs++;
                    p.Aborted = "no arrival at " + target.StringId + " after " + legDays + " days";
                    ctx.Log(k + " " + p.Aborted);
                }
            }

            p.Days = ctx.Day - p.Day0;
            p.EndGold = Hero.MainHero.Gold;
            ctx.Log(k + " phase end after " + p.Days + " days" + (p.Aborted != null ? " (aborted: " + p.Aborted + ")" : "") + ", visits " + p.Visits);
            party.SetMoveModeHold();
            FinishChecks(rig, p);
        }

        // Arrival detection helper: the town menu, or ten stable ticks on an access-denied menu, or 15 s.
        private static IEnumerable<ScenarioStep> WaitForTownMenu()
        {
            int denied = 0;
            Stopwatch soft = Stopwatch.StartNew();
            yield return ScenarioStep.Until(
                () =>
                {
                    if (TownFixture.IsInTownMenu())
                    {
                        return true;
                    }

                    string id = CurrentMenuId();
                    denied = id == "town_outside" || id == "naval_town_outside" || id == "town_inside_criminal" ? denied + 1 : 0;
                    return denied >= 10 || soft.Elapsed.TotalSeconds >= MenuSoftSeconds;
                },
                MenuSoftSeconds + 5,
                "menu 'town' or access denied");
        }

        private static string CurrentMenuId()
        {
            MenuContext context = Campaign.Current.CurrentMenuContext;
            return context == null || context.GameMenu == null ? null : context.GameMenu.StringId;
        }

        // ------------------------------------------------------------------ visit

        // One AutoTrader run in the town: the live menu option, screen opened and closed, then the proof lines are read.
        private static IEnumerable<ScenarioStep> Visit(Rig rig, Phase p, Settlement town, int days)
        {
            IScenarioContext ctx = rig.Ctx;
            MobileParty party = MobileParty.MainParty;
            string k = p.Key;
            p.Visits++;
            bool grainOnSale = town.ItemRoster.GetItemNumber(rig.Grain) > 0;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            GameMenuOption option = menu != null && menu.GameMenu != null ? menu.GameMenu.MenuOptions.FirstOrDefault(o => o.IdString == TownOptionId) : null;

            long logOffset = ModLogFile.Length();
            bool usable = option != null && option.GetConditionsHold(Game.Current, menu);
            if (usable)
            {
                option.RunConsequence(menu);
            }
            else
            {
                ctx.Log(k + " visit " + p.Visits + ": menu option unusable, trading through TradeBehavior.AutoTradeGoodsConsequence");
                rig.Trade.AutoTradeGoodsConsequence(null);
            }

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                "inventory screen open or '" + CrashLogMarker + "' logged");
            bool opened = ScreenFixture.IsInventoryOpen;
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
            string log = ModLogFile.ReadSince(logOffset);
            bool crash = log.IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
            bool runEnded = log.IndexOf("[run] end", StringComparison.Ordinal) >= 0;
            if (!(opened && closed && runEnded && !crash))
            {
                p.FailedRuns++;
                ctx.Log(k + " visit " + p.Visits + " at " + town.StringId + " day " + days + " FAILED: opened " + opened + ", closed " + closed + ", [run] end " + runEnded + ", crash " + crash);
            }

            // Proof lines in order: lots (FIFO) and the per-visit sets of bought and sold livestock.
            var boughtNames = new HashSet<string>(StringComparer.Ordinal);
            var soldNames = new HashSet<string>(StringComparer.Ordinal);
            int buyUnits = 0;
            int buyGold = 0;
            int sellUnits = 0;
            int sellGold = 0;
            foreach (Match m in ProofLine.Matches(log))
            {
                string item = m.Groups["item"].Value;
                if (!rig.Livestock.ContainsKey(item))
                {
                    continue;
                }

                bool buying = m.Groups["tag"].Value == "buy";
                int q = int.Parse(m.Groups["q"].Value, CultureInfo.InvariantCulture);
                int price = int.Parse(m.Groups["p"].Value, CultureInfo.InvariantCulture);
                string reason = m.Groups["reason"].Value;
                Queue<Lot> lots;
                if (!p.Lots.TryGetValue(item, out lots))
                {
                    lots = new Queue<Lot>();
                    p.Lots[item] = lots;
                }

                if (buying)
                {
                    boughtNames.Add(item);
                    buyUnits += q;
                    buyGold += q * price;
                    bool trade = reason == "LivestockForTrade";
                    if (trade)
                    {
                        p.TradeBuyLines++;
                    }

                    lots.Enqueue(new Lot { Qty = q, Price = price, Trade = trade });
                }
                else
                {
                    soldNames.Add(item);
                    sellUnits += q;
                    sellGold += q * price;
                    int left = q;
                    while (left > 0 && lots.Count > 0)
                    {
                        Lot lot = lots.Peek();
                        int use = Math.Min(left, lot.Qty);
                        long profit = (long)use * (price - lot.Price);
                        if (lot.Trade)
                        {
                            p.RealizedTrade += profit;
                        }
                        else
                        {
                            p.RealizedOther += profit;
                        }

                        lot.Qty -= use;
                        left -= use;
                        if (lot.Qty == 0)
                        {
                            lots.Dequeue();
                        }
                    }

                    if (left > 0)
                    {
                        p.UnmatchedUnits += left;
                        p.UnmatchedRevenue += (long)left * price;
                    }
                }
            }

            p.TodayBuyUnits += buyUnits;
            p.TodayBuyGold += buyGold;
            p.TodaySellUnits += sellUnits;
            p.TodaySellGold += sellGold;
            foreach (Match m in RunEnd.Matches(log))
            {
                p.RunNet += long.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
            }

            string both = string.Join(",", boughtNames.Intersect(soldNames, StringComparer.Ordinal).ToArray());
            if (both.Length > 0)
            {
                p.SameTownViolations.Add("day " + days + " " + town.StringId + ": " + both);
            }

            // Grain reserve and herd after the run.
            Match start = RunStart.Match(log);
            int startGold = start.Success ? int.Parse(start.Groups["g"].Value, CultureInfo.InvariantCulture) : -1;
            int floor = start.Success ? int.Parse(start.Groups["c"].Value, CultureInfo.InvariantCulture) : -1;
            double use2 = Math.Max(0.0, -party.FoodChange);
            int grainNow = party.ItemRoster.GetItemNumber(rig.Grain);
            int grainDays = FoodReserve.GrainDays(grainNow, use2);
            int reserve = rig.Settings.KeepGrainDays;
            bool checkedRun = grainOnSale && start.Success && startGold >= floor;
            if (checkedRun)
            {
                p.GrainRunsChecked++;
                if (grainDays < reserve)
                {
                    p.GrainViolations.Add("day " + days + " " + town.StringId + ": grain days " + ProofLines.Days(grainDays) + " < " + reserve + " (gold at start " + startGold + ", C " + floor + ")");
                }
            }

            int men = party.Party.NumberOfAllMembers;
            int herd = Herd(party);
            NoteHerd(p, herd, men, days, "after the run at " + town.StringId);
            ctx.Log(k + " visit " + p.Visits + " at " + town.StringId + " day " + days + ": gold " + (start.Success ? startGold.ToString(CultureInfo.InvariantCulture) : "?") + " -> " + Hero.MainHero.Gold
                + ", livestock bought " + buyUnits + " u/" + buyGold + " g (trade lines so far " + p.TradeBuyLines + "), sold " + sellUnits + " u/" + sellGold + " g, herd " + herd + "/" + men
                + ", grain " + grainNow + " (" + ProofLines.Days(grainDays) + " days, reserve " + reserve + ", market grain " + grainOnSale + ", checked " + checkedRun + ")");
        }

        // ------------------------------------------------------------------ per day

        private static void Sample(Rig rig, Phase p, int days, Settlement target)
        {
            MobileParty party = MobileParty.MainParty;
            int men = party.Party.NumberOfAllMembers;
            int herd = Herd(party);
            NoteHerd(p, herd, men, days, "day sample");
            bool starving = party.Party.IsStarving;
            if (starving)
            {
                p.StarvingDays++;
                if (p.StarvingDetail.Count < MaxViolationsShown)
                {
                    p.StarvingDetail.Add("day " + days);
                }
            }

            double speed = ModelSpeed(party);
            p.SpeedSum += speed;
            p.SpeedCount++;
            double use = Math.Max(0.0, -party.FoodChange);
            int grain = party.ItemRoster.GetItemNumber(rig.Grain);
            int grainDays = FoodReserve.GrainDays(grain, use);
            string where = party.CurrentSettlement != null ? "town " + party.CurrentSettlement.StringId
                : "en route" + (target != null ? " to " + target.StringId : string.Empty);
            rig.Ctx.Log("longrun " + p.Key + " day " + days + ": " + where + ", men " + men + ", herd " + herd + " (vanilla formula), grain " + grain + ", grain days " + ProofLines.Days(grainDays)
                + " (reserve " + rig.Settings.KeepGrainDays + "), gold " + Hero.MainHero.Gold + ", livestock since last line bought " + p.TodayBuyUnits + " u/" + p.TodayBuyGold
                + " g, sold " + p.TodaySellUnits + " u/" + p.TodaySellGold + " g, run net so far " + p.RunNet + ", livestock realized " + p.RealizedTrade + (starving ? ", STARVING" : string.Empty));
            p.TodayBuyUnits = 0;
            p.TodayBuyGold = 0;
            p.TodaySellUnits = 0;
            p.TodaySellGold = 0;
        }

        private static void NoteHerd(Phase p, int herd, int men, int days, string when)
        {
            double ratio = men > 0 ? herd / (double)men : (herd > 0 ? double.PositiveInfinity : 0.0);
            if (ratio > p.MaxRatio || p.MaxRatioWhen == null)
            {
                p.MaxRatio = ratio;
                p.MaxRatioWhen = herd + "/" + men + " on day " + days + " (" + when + ")";
            }

            if (herd > men)
            {
                p.HerdOver++;
                if (p.HerdOverDetail.Count < MaxViolationsShown)
                {
                    p.HerdOverDetail.Add(herd + "/" + men + " day " + days + " " + when);
                }
            }
        }

        // ------------------------------------------------------------------ route and set-up

        private static Settlement NextTown(Phase p, Settlement origin)
        {
            List<Settlement> recent = p.History.Skip(Math.Max(0, p.History.Count - RecentExcluded)).ToList();
            return Settlement.All
                .Where(s => s.IsTown && s != origin && !recent.Contains(s) && !p.Denied.Contains(s.StringId) && s.SiegeEvent == null && s.Party.MapEvent == null
                    && TownFixture.IsAtPeaceWithPlayer(s))
                .Select(s => new { Town = s, Distance = MapDistance(origin, s) })
                .Where(x => x.Distance > 0 && x.Distance < 100000f)
                .OrderBy(x => x.Distance).ThenBy(x => x.Town.StringId, StringComparer.Ordinal)
                .Select(x => x.Town).FirstOrDefault();
        }

        // Party of exactly Men members, StartGold, no purchase records, only grain for the reserve.
        private static void PrepareParty(Rig rig)
        {
            MobileParty party = MobileParty.MainParty;
            if (rig.Troops != null)
            {
                rig.Ctx.Log(rig.Troops.Remove());
                rig.Troops = null;
            }

            int need = Men - party.Party.NumberOfAllMembers;
            if (need > 0)
            {
                rig.Troops = FixedTroops.AddMidTier(need);
                rig.Ctx.Log("added " + rig.Troops.Added + " x " + rig.Troops.TroopId + " -> members " + party.Party.NumberOfAllMembers + " (target " + Men + ")");
            }

            party.ItemRoster.Clear();
            rig.Records.Clear();
            Hero.MainHero.ChangeHeroGold(StartGold - Hero.MainHero.Gold);
            double use = Math.Max(0.0, -party.FoodChange);
            int grain = (int)Math.Ceiling(rig.Settings.KeepGrainDays * use) + 1;
            party.ItemRoster.AddToCounts(rig.Grain, grain);
            rig.Ctx.Log("party: members " + party.Party.NumberOfAllMembers + ", wage " + party.TotalWage + ", gold " + Hero.MainHero.Gold + ", grain " + grain + " (daily use " + use.ToString("0.00", CultureInfo.InvariantCulture) + ")");
        }

        // ------------------------------------------------------------------ checks

        private static void FinishChecks(Rig rig, Phase p)
        {
            IScenarioContext ctx = rig.Ctx;
            string k = p.Key;
            MobileParty party = MobileParty.MainParty;

            ctx.Check(k + ".noBattle", p.BattleDetail == null && p.StuckLegs == 0, "no map event or foreign encounter, every leg ended in a town",
                p.BattleDetail ?? (p.StuckLegs == 0 ? "none" : "stuck legs " + p.StuckLegs + ", " + p.Aborted));
            ctx.Check(k + ".days-reached", p.Days >= TargetDays, ">= " + TargetDays + " campaign days in the phase", p.Days + " days" + (p.Aborted != null ? ", aborted: " + p.Aborted : string.Empty));
            ctx.Check(k + ".visits", p.Visits >= MinVisits, ">= " + MinVisits + " town visits with an AutoTrader run", p.Visits + " visits, " + p.SkippedVisits + " skipped (denied), " + p.Reorders + " re-issued orders");
            ctx.Check(k + ".visits-ran", p.FailedRuns == 0, "every AutoTrader run opened and closed the screen and ended with a [run] end line", p.FailedRuns + " failed of " + p.Visits);
            ctx.Check(k + ".herd-le-men", p.HerdOver == 0 && p.MaxRatioWhen != null, "herd (pack + livestock + max(0, mounts - men without horse)) <= men on every day and after every run",
                "max herd/men " + p.MaxRatioWhen + ", violations " + p.HerdOver + (p.HerdOverDetail.Count > 0 ? ": " + string.Join("; ", p.HerdOverDetail.ToArray()) : string.Empty));
            ctx.Check(k + ".no-same-town-loop", p.SameTownViolations.Count == 0, "no livestock item both bought and sold in one town visit",
                p.SameTownViolations.Count == 0 ? "none" : string.Join("; ", p.SameTownViolations.ToArray()));
            ctx.Check(k + ".grain-reserve-held", p.GrainViolations.Count == 0 && p.StarvingDays == 0,
                "grain days >= KeepGrainDays (" + rig.Settings.KeepGrainDays + ") after every run in a town with grain while gold >= the cash floor, and never starving",
                "runs checked " + p.GrainRunsChecked + ", starving days " + p.StarvingDays + (p.StarvingDetail.Count > 0 ? " (" + string.Join(", ", p.StarvingDetail.ToArray()) + ")" : string.Empty)
                + (p.GrainViolations.Count > 0 ? "; violations: " + string.Join("; ", p.GrainViolations.Take(MaxViolationsShown).ToArray()) : string.Empty));

            // Mark to market of the remaining trade stock at the sell price of the last visited town (first-unit price: an upper bound for a large stock).
            Settlement last = p.History.Count > 0 ? p.History[p.History.Count - 1] : rig.Start;
            long remainingUnits = 0;
            long remainingCost = 0;
            long remainingValue = 0;
            foreach (KeyValuePair<string, Queue<Lot>> pair in p.Lots)
            {
                ItemObject item = rig.Livestock[pair.Key];
                int units = pair.Value.Where(l => l.Trade).Sum(l => l.Qty);
                if (units == 0)
                {
                    continue;
                }

                remainingUnits += units;
                remainingCost += pair.Value.Where(l => l.Trade).Sum(l => (long)l.Qty * l.Price);
                remainingValue += (long)(units * MarketPrice(last, item, true));
            }

            p.Mtm = remainingValue - remainingCost;
            p.RemainingTradeUnits = (int)remainingUnits;
            long total = p.RealizedTrade + p.Mtm;
            ctx.Log(k + " livestock: trade lines " + p.TradeBuyLines + ", realized trade profit " + p.RealizedTrade + ", other livestock realized " + p.RealizedOther + ", sold units without a matching buy " + p.UnmatchedUnits
                + " (" + p.UnmatchedRevenue + " g); remaining trade stock " + remainingUnits + " u, cost " + remainingCost + ", value at " + last.StringId + " " + remainingValue + ", mark-to-market " + p.Mtm
                + ", total " + total + "; party livestock in the roster " + party.ItemRoster.NumberOfLivestockAnimals);
            if (p.LivestockOn)
            {
                ctx.Check(k + ".livestock-net-positive", p.RealizedTrade > 0 && total > 0,
                    "realized livestock trade profit (sell revenue - FIFO cost of LivestockForTrade units) > 0 and realized + mark-to-market > 0",
                    "realized " + p.RealizedTrade + ", mark-to-market " + p.Mtm + " (" + remainingUnits + " u left), total " + total + ", trade buy lines " + p.TradeBuyLines);
            }
            else
            {
                ctx.Check("off.no-livestock-trade-buys", p.TradeBuyLines == 0, "no [buy] line with reason LivestockForTrade while TradeLivestock is off", p.TradeBuyLines + " line(s)");
            }
        }

        private static void CompareAndCheck(IScenarioContext ctx, List<Phase> results)
        {
            bool ok = results.Count == 2 && results.All(p => p.Days > 0 && p.SpeedCount > 0 && p.Visits > 0);
            foreach (Phase p in results)
            {
                ctx.Log("compare " + p.Key + ": gold " + p.StartGold + " -> " + p.EndGold + " (" + (p.EndGold - p.StartGold >= 0 ? "+" : string.Empty) + (p.EndGold - p.StartGold) + "), AutoTrader run net " + p.RunNet
                    + ", livestock net realized " + p.RealizedTrade + " + mark-to-market " + p.Mtm + " = " + (p.RealizedTrade + p.Mtm) + ", days " + p.Days + ", visits " + p.Visits
                    + ", average party speed " + (p.SpeedCount > 0 ? (p.SpeedSum / p.SpeedCount).ToString("0.00", CultureInfo.InvariantCulture) : "n/a")
                    + ", max herd/men " + (p.MaxRatioWhen ?? "n/a") + ", starving days " + p.StarvingDays);
            }

            ctx.Check("compare.logged", ok, "both phases produced days, visits and speed samples (numbers are in the log lines 'compare on/off')",
                string.Join("; ", results.Select(p => p.Key + ": days " + p.Days + ", visits " + p.Visits + ", samples " + p.SpeedCount).ToArray()));
        }

        // ------------------------------------------------------------------ state

        private sealed class Rig
        {
            public IScenarioContext Ctx;
            public TradeBehavior Trade;
            public AutoTraderMcmSettings Settings;
            public PurchaseRecords Records;
            public ItemObject Grain;
            public Dictionary<string, ItemObject> Livestock;
            public Settlement Start;
            public ItemRoster StartItems;
            public int StartTownGold;
            public Dictionary<string, object> Defaults;
            public FixedTroops Troops;
        }

        private sealed class Lot
        {
            public int Qty;
            public int Price;
            public bool Trade;
        }

        private sealed class Phase
        {
            public string Key;
            public bool LivestockOn;
            public int Day0;
            public int Days;
            public int StartGold;
            public int EndGold;
            public int Visits;
            public int SkippedVisits;
            public int FailedRuns;
            public int Legs;
            public int Reorders;
            public int StuckLegs;
            public string Aborted;
            public string BattleDetail;
            public readonly List<Settlement> History = new List<Settlement>();
            public readonly HashSet<string> Denied = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, Queue<Lot>> Lots = new Dictionary<string, Queue<Lot>>(StringComparer.Ordinal);
            public int TradeBuyLines;
            public long RealizedTrade;
            public long RealizedOther;
            public long UnmatchedRevenue;
            public int UnmatchedUnits;
            public long Mtm;
            public int RemainingTradeUnits;
            public long RunNet;
            public double MaxRatio;
            public string MaxRatioWhen;
            public int HerdOver;
            public readonly List<string> HerdOverDetail = new List<string>();
            public readonly List<string> SameTownViolations = new List<string>();
            public readonly List<string> GrainViolations = new List<string>();
            public int GrainRunsChecked;
            public int StarvingDays;
            public readonly List<string> StarvingDetail = new List<string>();
            public double SpeedSum;
            public int SpeedCount;
            public int TodayBuyUnits;
            public int TodayBuyGold;
            public int TodaySellUnits;
            public int TodaySellGold;
        }

        // ------------------------------------------------------------------ helpers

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

        private static float MapDistance(Settlement origin, Settlement to)
        {
            return Campaign.Current.Models.MapDistanceModel.GetDistance(origin, to, false, false, MobileParty.NavigationType.Default);
        }

        private static double ModelSpeed(MobileParty party)
        {
            PartySpeedModel model = Campaign.Current.Models.PartySpeedCalculatingModel;
            return model.CalculateFinalSpeed(party, model.CalculateBaseSpeed(party, true)).ResultNumber;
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
