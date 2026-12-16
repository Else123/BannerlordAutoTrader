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
    /// autotrader.livestock-longrun-on-1..4 and -off-1..4 (T-0663): the long-run guarantees of livestock trading, measured while the party
    /// plays like a trading player. The harness ends every scenario after 300 s real time, so the run is split into 8 segment scenarios
    /// (4 per phase, up to 15 campaign days each, 60 days per phase) that run one after another in the same game session and share their
    /// state through <see cref="LongRunState"/>. Phase "on" uses the shipped default settings (a fresh <see cref="AutoTraderMcmSettings"/>,
    /// TradeLivestock on), phase "off" TradeLivestock = false; both start from the same set-up (40 members with mid-tier foot troops,
    /// 40,000 gold, only grain for the reserve, the same start town with its market as captured; "off" re-checks the start town and takes the
    /// nearest usable town if it no longer works).
    /// Route rule, the same in both phases and not biased by the AutoTrader: from the town just visited the main party is ordered
    /// (<c>SetMoveGoToSettlement</c>) to the nearest town by map distance that is none of the last 4 visited, not besieged, without a map
    /// event and whose faction is not at war with the player; the game runs in <c>ScenarioStep.Days(1)</c> steps (time only runs inside
    /// them), on arrival the live <c>autotrader_town</c> option runs, the party leaves and the next leg starts, until 60 campaign days
    /// have passed. No battle is fought: the party is ignored by other parties; a map event or a foreign encounter fails
    /// <c>noBattle</c> and ends the phase.
    /// A segment stops early after 180 s real time and leaves the rest to the later segments of the phase; the last segment of a phase goes
    /// on until 60 days or its own 180 s are used (<c>days-reached</c> then reports the shortfall). The first segment of a phase sets it up,
    /// the last one emits the per-phase checks (prefix "on." / "off."): herd-le-men, no-same-town-loop, livestock-net-positive (on only),
    /// grain-reserve-held, men-stable, days-reached, visits, noBattle, visits-ran; "off.no-livestock-trade-buys"; "compare.logged" and the
    /// final restore (cleanup.*) come with off-4. Every segment adds one "segment" check. The world is not reset between the phases (only the
    /// start town's market and gold are), so the two phases see different markets; the campaign is never saved.
    /// </summary>
    public abstract class LivestockLongRunScenario : IScenario
    {
        private const string TownOptionId = "autotrader_town";
        private const int TargetDays = 60;
        private const int SegmentsPerPhase = 4;
        private const int SegmentDays = 15;
        private const double SegmentBudgetSeconds = 180;
        private const int Men = 40;
        // Wages of 40 mid-tier troops are about 200 gold a day: 40,000 gold keep the cash floor out of the way for 60 days.
        private const int StartGold = 40000;
        private const int MinVisits = 8;
        private const int MinGrainRuns = 3;
        private const int RecentExcluded = 4;
        private const int MaxLegDays = 14;
        private const int MaxViolationsShown = 5;
        private const string CrashLogMarker = "Something terrible happened";
        private const double OpenSoftSeconds = 10;
        private const double OpenHardSeconds = 15;
        private const double MenuSoftSeconds = 15;
        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const int SettleTicks = 30;

        private static readonly Regex ProofLine = new Regex(
            @"\[(?<tag>buy|sell)\] (?<item>.+?) x(?<q>\d+) @(?<p>\d+) reason=(?<reason>\w+) \(gold (?<g0>-?\d+)->(?<g1>-?\d+)\)"
            + @"(?: herd=(?<h>\d+)/(?<m>\d+))?(?: margin=(?<mg>[+-]?\d+)%)?", RegexOptions.CultureInvariant);
        private static readonly Regex RunStart = new Regex(@"\[run\] start town=.+? gold=(?<g>-?\d+) band=(?<b>\w+) C=(?<c>\d+)", RegexOptions.CultureInvariant);
        private static readonly Regex RunEnd = new Regex(@"\[run\] end sold=(?<s>\d+) bought=(?<b>\d+) net=(?<n>[+-]?\d+)", RegexOptions.CultureInvariant);

        private readonly bool _on;
        private readonly int _index;

        protected LivestockLongRunScenario(bool on, int index)
        {
            _on = on;
            _index = index;
        }

        public string Id => "autotrader.livestock-longrun-" + (_on ? "on" : "off") + "-" + _index.ToString(CultureInfo.InvariantCulture);

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            // Starts with the first MoveNext, which the harness does at once when the scenario starts.
            Stopwatch watch = Stopwatch.StartNew();
            string k = _on ? "on" : "off";
            string seg = k + "-" + _index.ToString(CultureInfo.InvariantCulture);
            bool first = _index == 1;
            bool last = _index == SegmentsPerPhase;

            if (_on && first)
            {
                LongRunState.Reset();
                string setupProblem = Setup(ctx);
                if (setupProblem != null)
                {
                    LongRunState.Aborted = "set-up failed: " + setupProblem;
                    yield break;
                }
            }
            else
            {
                string problem = LongRunState.Problem(_on, first);
                if (problem != null)
                {
                    ctx.Log(seg + ": " + problem + ", segment not played");
                    ctx.Check(k + ".premise", false, "the state of the earlier segments is usable", problem);
                    yield break;
                }
            }

            Rig rig = LongRunState.Rig;
            rig.Ctx = ctx;
            MobileParty party = MobileParty.MainParty;
            bool finished = false;
            try
            {
                if (_on && first)
                {
                    party.IgnoreByOtherPartiesTill(CampaignTime.Never);
                }

                Phase p;
                if (first)
                {
                    p = new Phase { Key = k, LivestockOn = _on };
                    if (_on)
                    {
                        LongRunState.On = p;
                    }
                    else
                    {
                        LongRunState.Off = p;
                    }

                    foreach (ScenarioStep step in StartPhase(rig, p))
                    {
                        yield return step;
                    }

                    if (LongRunState.Aborted != null)
                    {
                        yield break;
                    }
                }
                else
                {
                    p = _on ? LongRunState.On : LongRunState.Off;
                }

                string stop = "phase already finished";
                bool played = !p.Done;
                if (played)
                {
                    p.Segments++;
                    int limit = last ? TargetDays : Math.Min(TargetDays, SegmentDays * _index);
                    var segment = new SegmentResult();
                    foreach (ScenarioStep step in PlaySegment(rig, p, limit, watch, segment))
                    {
                        yield return step;
                    }

                    stop = segment.Stop;
                    p.Days = ctx.Day - p.Day0;
                    if (p.Aborted != null || last || p.Days >= TargetDays)
                    {
                        p.Done = true;
                        p.EndGold = Hero.MainHero.Gold;
                        ctx.Log(k + " phase end after " + p.Days + " days" + (p.Aborted != null ? " (aborted: " + p.Aborted + ")" : string.Empty) + ", visits " + p.Visits
                            + ", min gold " + p.MinGold + ", min men " + p.MinMen + " (start " + p.StartMen + ")");
                        party.SetMoveModeHold();
                        FinishChecks(rig, p);
                    }
                }

                double seconds = watch.Elapsed.TotalSeconds;
                ctx.Log(seg + " end: phase " + k + ", days so far " + p.Days + ", visits so far " + p.Visits + ", real seconds used " + seconds.ToString("0.0", CultureInfo.InvariantCulture)
                    + " (stop: " + stop + ")");
                ctx.Check(k + ".segment-" + _index, !played || p.Aborted == null, "segment " + seg + " ran without a phase abort",
                    "days " + p.Days + ", visits " + p.Visits + ", " + seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s, stop: " + stop + (p.Aborted != null ? ", aborted: " + p.Aborted : string.Empty));

                if (!_on && last)
                {
                    CompareAndCheck(ctx);
                }

                finished = true;
            }
            finally
            {
                // An intermediate segment that ended normally keeps the world as it is for the next segment.
                bool keep = finished && !last && LongRunState.Aborted == null;
                if (!finished && LongRunState.Aborted == null)
                {
                    LongRunState.Aborted = "segment " + seg + " ended early (error, timeout or stop)";
                }

                if (!keep)
                {
                    RestoreAll(rig, ctx);
                }
            }
        }

        // ------------------------------------------------------------------ set-up and restore

        // Returns null when the run is set up, else the reason. Changes nothing in the game.
        private static string Setup(IScenarioContext ctx)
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
                return "a set-up check failed";
            }

            MobileParty party = MobileParty.MainParty;
            Settlement start = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            ctx.Check("setup.start-town", start != null, "a foreign town at peace with the player", start != null ? start.StringId : "none");
            if (start == null)
            {
                return "no foreign town at peace with the player";
            }

            ctx.Log("start town " + start.StringId + " (gold " + start.Town.Gold + "); mod log " + ModLogFile.Path);

            var rig = new Rig
            {
                Ctx = ctx, Trade = trade, Settings = settings, Records = records, Grain = grain, Livestock = livestock, Start = start,
                StartItems = new ItemRoster(start.ItemRoster), StartTownGold = start.Town.Gold,
                Defaults = EarlyGameScenario.SettingsValues.Read(new AutoTraderMcmSettings()),
                Backup = TradeStateBackup.Capture(start),
                OriginalMembers = party.Party.NumberOfAllMembers,
                OriginalGold = Hero.MainHero.Gold,
                OriginalPartyItems = ItemCounts(party.ItemRoster),
                OriginalSettings = EarlyGameScenario.SettingsValues.Read(settings),
                OriginalPosition = party.Position,
                WasIgnored = party.ShouldBeIgnored
            };
            LongRunState.Rig = rig;
            LongRunState.Started = true;
            return null;
        }

        // Puts back everything the run changed and emits the cleanup checks. Never throws.
        private static void RestoreAll(Rig rig, IScenarioContext ctx)
        {
            if (rig == null || rig.Restored)
            {
                return;
            }

            rig.Restored = true;
            MobileParty party = MobileParty.MainParty;
            AutoTraderMcmSettings settings = rig.Settings;
            try
            {
                EarlyGameScenario.SettingsValues.Write(settings, rig.OriginalSettings);
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                foreach (TradeStateBackup extra in rig.ExtraBackups)
                {
                    ctx.Log(extra.Restore());
                }

                rig.Backup.RestoreAndCheck(ctx);
                try
                {
                    rig.Start.ItemRoster.Clear();
                    rig.Start.ItemRoster.Add(rig.StartItems);
                    rig.Start.Town.ChangeGold(rig.StartTownGold - rig.Start.Town.Gold);
                    party.Position = rig.OriginalPosition;
                    party.SetMoveModeHold();
                    if (!rig.WasIgnored)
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

                ctx.Check("cleanup.hero-gold", Hero.MainHero.Gold == rig.OriginalGold, "hero gold as before (" + rig.OriginalGold + ")", Hero.MainHero.Gold.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, int> partyItemsNow = ItemCounts(party.ItemRoster);
                ctx.Check("cleanup.party-items", SameCounts(rig.OriginalPartyItems, partyItemsNow), "party cargo as before (" + rig.OriginalPartyItems.Count + " kinds)",
                    partyItemsNow.Count + " kinds");
                ctx.Check("cleanup.troops", party.Party.NumberOfAllMembers == rig.OriginalMembers, "party members as before (" + rig.OriginalMembers + ")",
                    party.Party.NumberOfAllMembers.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, object> settingsNow = EarlyGameScenario.SettingsValues.Read(settings);
                bool sameSettings = rig.OriginalSettings.Count == settingsNow.Count && rig.OriginalSettings.All(kv => settingsNow.ContainsKey(kv.Key) && Equals(kv.Value, settingsNow[kv.Key]));
                ctx.Check("cleanup.mcm", sameSettings, "MCM values as before the scenario", sameSettings ? "same" : "differ");
                ctx.Check("cleanup.start-town", rig.Start.Town.Gold == rig.StartTownGold && SameCounts(ItemCounts(rig.StartItems), ItemCounts(rig.Start.ItemRoster)),
                    "start town gold and market as before", "gold " + rig.Start.Town.Gold + "/" + rig.StartTownGold);
            }
            catch (Exception e)
            {
                ctx.Log("restore failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ------------------------------------------------------------------ phase

        // First segment of a phase: back to the (re-checked) start town with its market as captured, party and settings as the phase needs them.
        private static IEnumerable<ScenarioStep> StartPhase(Rig rig, Phase p)
        {
            IScenarioContext ctx = rig.Ctx;
            MobileParty party = MobileParty.MainParty;
            string k = p.Key;
            ctx.Log("===== longrun phase " + k + " (TradeLivestock " + (p.LivestockOn ? "on" : "off") + ") =====");

            // Out of the town of the previous phase.
            if (party.CurrentSettlement != null)
            {
                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }

            TownFixture.LeaveTownNow();
            if (!p.LivestockOn)
            {
                // Sixty days later the start town may be at war, besieged or occupied by an event; never throw, pick the nearest usable one.
                string problem = null;
                if (PlayerEncounter.Current != null || party.CurrentSettlement != null || party.MapEvent != null)
                {
                    problem = "the party is still in an encounter or map event after leaving";
                }
                else if (!StartUsable(rig.Start))
                {
                    Settlement alt = NearestTown(rig.Start, new List<Settlement>(), new HashSet<string>(StringComparer.Ordinal), true);
                    if (alt == null)
                    {
                        problem = "start town " + rig.Start.StringId + " no longer works (war, siege or map event) and no other town does";
                    }
                    else
                    {
                        ctx.Log("off: start town " + rig.Start.StringId + " no longer works (peace " + TownFixture.IsAtPeaceWithPlayer(rig.Start) + ", siege " + (rig.Start.SiegeEvent != null)
                            + ", map event " + (rig.Start.Party.MapEvent != null) + "), using the nearest town " + alt.StringId + " instead");
                        rig.SwitchStart(alt);
                    }
                }

                if (problem != null)
                {
                    ctx.Log("off: " + problem);
                    ctx.Check("off.premise", false, "a usable start town and a free party for phase off", problem);
                    LongRunState.Aborted = "phase off start: " + problem;
                    yield break;
                }
            }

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

            // EnterTown throws when the town cannot be entered; a yield cannot sit inside a try with a catch, so it is driven by hand.
            string enterError = null;
            IEnumerator<ScenarioStep> enter = TownFixture.EnterTown(rig.Start).GetEnumerator();
            while (true)
            {
                bool more;
                try
                {
                    more = enter.MoveNext();
                }
                catch (Exception e)
                {
                    enterError = e.GetType().Name + ": " + e.Message;
                    more = false;
                }

                if (!more)
                {
                    break;
                }

                yield return enter.Current;
            }

            if (enterError != null)
            {
                ctx.Check(k + ".premise", false, "the party enters the start town " + rig.Start.StringId, enterError);
                LongRunState.Aborted = "phase " + k + " start: entering " + rig.Start.StringId + " failed: " + enterError;
                yield break;
            }

            int men = party.Party.NumberOfAllMembers;
            int foot = party.Party.NumberOfMenWithoutHorse;
            ctx.Check(k + ".premise", men == rig.TargetMen && men >= 15 && Hero.MainHero.Gold == StartGold && foot >= men - 1 && !party.IsMoving && party.MapEvent == null,
                rig.TargetMen + " members (min of " + Men + " and the party size limit, at least 15; at most the hero mounted), " + StartGold + " gold, standing in the start town, no map event",
                "members " + men + ", on foot " + foot + ", gold " + Hero.MainHero.Gold + ", moving " + party.IsMoving + ", wage " + party.TotalWage + ", start town " + rig.Start.StringId);

            p.Day0 = ctx.Day;
            p.StartGold = Hero.MainHero.Gold;
            p.StartMen = men;
            p.MinMen = men;
            p.MinGold = Hero.MainHero.Gold;
            p.Here = rig.Start;
            p.PendingVisit = true;
            p.VisitOk = true;
        }

        // One segment: plays campaign days until the segment's day limit, the phase's end or the real-time budget. The loop state is in the phase.
        private static IEnumerable<ScenarioStep> PlaySegment(Rig rig, Phase p, int limit, Stopwatch watch, SegmentResult result)
        {
            IScenarioContext ctx = rig.Ctx;
            MobileParty party = MobileParty.MainParty;
            string k = p.Key;
            result.Stop = "day limit " + limit;

            while (true)
            {
                int days = ctx.Day - p.Day0;
                if (p.Aborted == null && watch.Elapsed.TotalSeconds >= SegmentBudgetSeconds)
                {
                    result.Stop = "time budget of " + SegmentBudgetSeconds.ToString("0", CultureInfo.InvariantCulture) + " s used at day " + days + ", the rest is left to later segments";
                    ctx.Log(k + " " + result.Stop);
                    break;
                }

                if (p.PendingVisit)
                {
                    p.PendingVisit = false;
                    if (p.VisitOk)
                    {
                        p.History.Add(p.Here);
                        foreach (ScenarioStep step in Visit(rig, p, p.Here, days))
                        {
                            yield return step;
                        }
                    }

                    if (days < TargetDays)
                    {
                        Settlement next = NextTown(p, p.Here);
                        if (next == null)
                        {
                            ctx.Log(k + " no next town from " + p.Here.StringId + ", phase ends early");
                            p.Aborted = "no next town from " + p.Here.StringId + " on day " + days;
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
                                p.Aborted = "still in an encounter after leaving " + p.Here.StringId + " on day " + days;
                            }
                            else
                            {
                                p.Target = next;
                                p.LegDays = 0;
                                float distance = MapDistance(p.Here, next);
                                party.SetMoveGoToSettlement(next, MobileParty.NavigationType.Default, false);
                                ctx.Log(k + " leg " + p.Legs++ + ": " + p.Here.StringId + " -> " + next.StringId + ", map distance " + distance.ToString("0.0", CultureInfo.InvariantCulture)
                                    + ", speed " + ModelSpeed(party).ToString("0.00", CultureInfo.InvariantCulture));
                            }
                        }
                    }
                }

                if (p.LastSampleDay != days)
                {
                    p.LastSampleDay = days;
                    Sample(rig, p, days, p.Target);
                }

                if (days >= limit || p.Aborted != null)
                {
                    if (p.Aborted != null)
                    {
                        result.Stop = "phase aborted";
                    }

                    break;
                }

                yield return ScenarioStep.Days(1);
                p.LegDays++;
                days = ctx.Day - p.Day0;
                Settlement target = p.Target;

                bool atTarget = party.CurrentSettlement == target || (PlayerEncounter.Current != null && PlayerEncounter.EncounterSettlement == target);
                if (party.MapEvent != null || (PlayerEncounter.Current != null && !atTarget))
                {
                    p.BattleDetail = "day " + days + ": map event " + (party.MapEvent != null) + ", encounter " + (PlayerEncounter.Current != null)
                        + ", settlement " + (party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "none") + ", target " + (target != null ? target.StringId : "none");
                    ctx.Log(k + " NOT A QUIET RUN: " + p.BattleDetail);
                    p.Aborted = "battle or foreign encounter (" + p.BattleDetail + ")";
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

                    p.Here = target;
                    p.PendingVisit = true;
                    p.VisitOk = TownFixture.IsInTownMenu();
                    if (!p.VisitOk)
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

                if (p.LegDays > MaxLegDays)
                {
                    p.StuckLegs++;
                    p.Aborted = "no arrival at " + target.StringId + " after " + p.LegDays + " days";
                    ctx.Log(k + " " + p.Aborted);
                }
            }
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

            // Grain the market has against the grain the reserve still needs: a run only counts for grain-reserve-held when the reserve was reachable.
            int reserve = rig.Settings.KeepGrainDays;
            double useBefore = Math.Max(0.0, -party.FoodChange);
            int grainBefore = party.ItemRoster.GetItemNumber(rig.Grain);
            int marketGrain = town.ItemRoster.GetItemNumber(rig.Grain);
            int grainNeeded = (int)Math.Ceiling(reserve * useBefore) - grainBefore;
            bool grainReachable = marketGrain >= Math.Max(0, grainNeeded);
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

            // Soft timeout like WaitForTownMenu: a slow open or a failed run is a failed visit, not a harness timeout.
            Stopwatch openWatch = Stopwatch.StartNew();
            yield return ScenarioStep.Until(
                () => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset) || openWatch.Elapsed.TotalSeconds >= OpenSoftSeconds,
                OpenHardSeconds, "inventory screen open, '" + CrashLogMarker + "' logged or " + OpenSoftSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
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
                List<Lot> lots;
                if (!p.Lots.TryGetValue(item, out lots))
                {
                    lots = new List<Lot>();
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

                    lots.Add(new Lot { Qty = q, Price = price, Trade = trade });
                }
                else
                {
                    soldNames.Add(item);
                    sellUnits += q;
                    sellGold += q * price;

                    // FIFO, but trade lots first: a sale consumes the oldest LivestockForTrade lots before herd lots of the same item.
                    int left = q;
                    foreach (bool tradePass in new[] { true, false })
                    {
                        for (int i = 0; i < lots.Count && left > 0; i++)
                        {
                            Lot lot = lots[i];
                            if (lot.Trade != tradePass)
                            {
                                continue;
                            }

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
                        }
                    }

                    lots.RemoveAll(l => l.Qty == 0);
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
            bool checkedRun = grainReachable && start.Success && startGold >= floor;
            if (checkedRun)
            {
                p.GrainRunsChecked++;
                if (grainDays < reserve)
                {
                    p.GrainViolations.Add("day " + days + " " + town.StringId + ": grain days " + ProofLines.Days(grainDays) + " < " + reserve + " (gold at start " + startGold + ", C " + floor
                        + ", weight " + WeightText(party) + ")");
                }
            }

            int men = party.Party.NumberOfAllMembers;
            int herd = Herd(party);
            NoteHerd(p, herd, men, days, "after the run at " + town.StringId);
            NoteWallet(p, men);
            ctx.Log(k + " visit " + p.Visits + " at " + town.StringId + " day " + days + ": gold " + (start.Success ? startGold.ToString(CultureInfo.InvariantCulture) : "?") + " -> " + Hero.MainHero.Gold
                + ", livestock bought " + buyUnits + " u/" + buyGold + " g (trade lines so far " + p.TradeBuyLines + "), sold " + sellUnits + " u/" + sellGold + " g, herd " + herd + "/" + men
                + ", grain " + grainNow + " (" + ProofLines.Days(grainDays) + " days, reserve " + reserve + ", market grain " + marketGrain + ", needed " + grainNeeded + ", reachable " + grainReachable + ", checked " + checkedRun + ")"
                + ", weight " + WeightText(party));
        }

        private static string WeightText(MobileParty party)
        {
            return party.TotalWeightCarried.ToString("0.0", CultureInfo.InvariantCulture) + "/" + party.InventoryCapacity.ToString("0.0", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ per day

        private static void Sample(Rig rig, Phase p, int days, Settlement target)
        {
            MobileParty party = MobileParty.MainParty;
            int men = party.Party.NumberOfAllMembers;
            int herd = Herd(party);
            NoteHerd(p, herd, men, days, "day sample");
            NoteWallet(p, men);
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
            rig.Ctx.Log("longrun " + p.Key + " day " + days + ": " + where + ", men " + men + " (limit " + party.Party.PartySizeLimit + ", morale "
                + party.Morale.ToString("0", CultureInfo.InvariantCulture) + "), herd " + herd + " (vanilla formula), grain " + grain + ", grain days " + ProofLines.Days(grainDays)
                + " (reserve " + rig.Settings.KeepGrainDays + "), gold " + Hero.MainHero.Gold + ", livestock since last line bought " + p.TodayBuyUnits + " u/" + p.TodayBuyGold
                + " g, sold " + p.TodaySellUnits + " u/" + p.TodaySellGold + " g, run net so far " + p.RunNet + ", livestock realized " + p.RealizedTrade + (starving ? ", STARVING" : string.Empty));
            p.TodayBuyUnits = 0;
            p.TodayBuyGold = 0;
            p.TodaySellUnits = 0;
            p.TodaySellGold = 0;
        }

        private static void NoteWallet(Phase p, int men)
        {
            p.MinGold = Math.Min(p.MinGold, Hero.MainHero.Gold);
            p.MinMen = Math.Min(p.MinMen, men);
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
            return NearestTown(origin, recent, p.Denied, false);
        }

        // The route rule: the nearest town by map distance that is not the origin, not recently visited, not denied, not besieged, without a map event and at peace.
        private static Settlement NearestTown(Settlement origin, ICollection<Settlement> recent, ICollection<string> denied, bool foreignOnly)
        {
            return Settlement.All
                .Where(s => s.IsTown && s != origin && !recent.Contains(s) && !denied.Contains(s.StringId) && Usable(s) && (!foreignOnly || s.OwnerClan != Clan.PlayerClan))
                .Select(s => new { Town = s, Distance = MapDistance(origin, s) })
                .Where(x => x.Distance > 0 && x.Distance < 100000f)
                .OrderBy(x => x.Distance).ThenBy(x => x.Town.StringId, StringComparer.Ordinal)
                .Select(x => x.Town).FirstOrDefault();
        }

        private static bool Usable(Settlement s)
        {
            return s.SiegeEvent == null && s.Party.MapEvent == null && TownFixture.IsAtPeaceWithPlayer(s);
        }

        private static bool StartUsable(Settlement s)
        {
            return s.IsTown && s.OwnerClan != Clan.PlayerClan && Usable(s);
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

            // Vanilla lets troops above the party size limit leave day by day, which would shrink the men the herd is compared with.
            rig.TargetMen = Math.Min(Men, party.Party.PartySizeLimit);
            int need = rig.TargetMen - party.Party.NumberOfAllMembers;
            if (need > 0)
            {
                rig.Troops = FixedTroops.AddMidTier(need);
                rig.Ctx.Log("added " + rig.Troops.Added + " x " + rig.Troops.TroopId + " -> members " + party.Party.NumberOfAllMembers + " (target " + rig.TargetMen
                    + " = min(" + Men + ", party size limit " + party.Party.PartySizeLimit + "))");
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
            string reason = p.Aborted != null ? ", aborted: " + p.Aborted : string.Empty;

            ctx.Check(k + ".noBattle", p.BattleDetail == null && p.StuckLegs == 0, "no map event or foreign encounter, every leg ended in a town",
                p.BattleDetail ?? (p.StuckLegs == 0 ? "none" : "stuck legs " + p.StuckLegs + ", " + p.Aborted));
            ctx.Check(k + ".days-reached", p.Days >= TargetDays, ">= " + TargetDays + " campaign days in the phase", p.Days + " days, " + p.Segments + " segment(s)" + reason);
            ctx.Check(k + ".visits", p.Visits >= MinVisits, ">= " + MinVisits + " town visits with an AutoTrader run", p.Visits + " visits, " + p.SkippedVisits + " skipped (denied), " + p.Reorders + " re-issued orders" + reason);
            ctx.Check(k + ".visits-ran", p.FailedRuns == 0, "every AutoTrader run opened and closed the screen and ended with a [run] end line", p.FailedRuns + " failed of " + p.Visits);
            ctx.Check(k + ".herd-le-men", p.HerdOver == 0 && p.MaxRatioWhen != null, "herd (pack + livestock + max(0, mounts - men without horse)) <= men on every day and after every run",
                "max herd/men " + p.MaxRatioWhen + ", violations " + p.HerdOver + (p.HerdOverDetail.Count > 0 ? ": " + string.Join("; ", p.HerdOverDetail.ToArray()) : string.Empty));
            ctx.Check(k + ".men-stable", p.MinMen >= p.StartMen && p.StartMen > 0, "men never below the start count (" + p.StartMen + "): no desertion, so herd-vs-men compares like with like",
                "min men " + p.MinMen + ", min gold " + p.MinGold + " (start " + p.StartGold + ")");
            ctx.Check(k + ".no-same-town-loop", p.SameTownViolations.Count == 0, "no livestock item both bought and sold in one town visit",
                p.SameTownViolations.Count == 0 ? "none" : string.Join("; ", p.SameTownViolations.ToArray()));
            ctx.Check(k + ".grain-reserve-held", p.GrainViolations.Count == 0 && p.StarvingDays == 0 && p.GrainRunsChecked >= MinGrainRuns,
                "grain days >= KeepGrainDays (" + rig.Settings.KeepGrainDays + ") after every run in a town whose market had the grain still needed while gold >= the cash floor, at least " + MinGrainRuns + " such runs, and never starving",
                "runs checked " + p.GrainRunsChecked + " (need >= " + MinGrainRuns + "), starving days " + p.StarvingDays + (p.StarvingDetail.Count > 0 ? " (" + string.Join(", ", p.StarvingDetail.ToArray()) + ")" : string.Empty)
                + (p.GrainViolations.Count > 0 ? "; violations: " + string.Join("; ", p.GrainViolations.Take(MaxViolationsShown).ToArray()) : string.Empty));

            // Mark to market of the remaining trade stock at the sell price of the last visited town (first-unit price: an upper bound for a large stock).
            Settlement last = p.History.Count > 0 ? p.History[p.History.Count - 1] : rig.Start;
            long remainingUnits = 0;
            long remainingCost = 0;
            long remainingValue = 0;
            foreach (KeyValuePair<string, List<Lot>> pair in p.Lots)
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
                    "realized livestock trade profit (sell revenue - FIFO cost of LivestockForTrade units, trade lots first) > 0 and realized + mark-to-market > 0",
                    "realized " + p.RealizedTrade + ", mark-to-market " + p.Mtm + " (" + remainingUnits + " u left), total " + total + ", trade buy lines " + p.TradeBuyLines);
            }
            else
            {
                ctx.Check("off.no-livestock-trade-buys", p.TradeBuyLines == 0, "no [buy] line with reason LivestockForTrade while TradeLivestock is off", p.TradeBuyLines + " line(s)");
            }
        }

        private static void CompareAndCheck(IScenarioContext ctx)
        {
            var results = new List<Phase>();
            if (LongRunState.On != null)
            {
                results.Add(LongRunState.On);
            }

            if (LongRunState.Off != null)
            {
                results.Add(LongRunState.Off);
            }

            bool ok = results.Count == 2 && results.All(p => p.Days > 0 && p.SpeedCount > 0 && p.Visits > 0);
            foreach (Phase p in results)
            {
                ctx.Log("compare " + p.Key + ": gold " + p.StartGold + " -> " + p.EndGold + " (" + (p.EndGold - p.StartGold >= 0 ? "+" : string.Empty) + (p.EndGold - p.StartGold) + "), AutoTrader run net " + p.RunNet
                    + ", livestock net realized " + p.RealizedTrade + " + mark-to-market " + p.Mtm + " = " + (p.RealizedTrade + p.Mtm) + ", days " + p.Days + ", visits " + p.Visits
                    + ", average party speed " + (p.SpeedCount > 0 ? (p.SpeedSum / p.SpeedCount).ToString("0.00", CultureInfo.InvariantCulture) : "n/a")
                    + ", max herd/men " + (p.MaxRatioWhen ?? "n/a") + ", starving days " + p.StarvingDays + ", min gold " + p.MinGold + ", min men " + p.MinMen
                    + ", towns " + string.Join(">", p.History.Select(s => s.StringId).ToArray()));
            }

            ctx.Check("compare.logged", ok, "both phases produced days, visits and speed samples (numbers are in the log lines 'compare on/off')",
                string.Join("; ", results.Select(p => p.Key + ": days " + p.Days + ", visits " + p.Visits + ", samples " + p.SpeedCount).ToArray()));
        }

        // ------------------------------------------------------------------ state

        // The state the 8 segment scenarios share (the scenario classes live in one assembly and one game session). Reset by on-1.
        private static class LongRunState
        {
            public static bool Started;
            public static string Aborted;
            public static Rig Rig;
            public static Phase On;
            public static Phase Off;

            public static void Reset()
            {
                Started = false;
                Aborted = null;
                Rig = null;
                On = null;
                Off = null;
            }

            // Null when a later segment can go on, else the reason it must not play.
            public static string Problem(bool on, bool first)
            {
                if (!Started || Rig == null)
                {
                    return "no state: an earlier segment failed or was skipped (on-1 sets the run up)";
                }

                if (Aborted != null)
                {
                    return "an earlier segment aborted the run: " + Aborted;
                }

                Phase needed = first && !on ? LongRunState.On : (on ? LongRunState.On : LongRunState.Off);
                if (needed == null)
                {
                    return "the phase data of the earlier segments is missing";
                }

                return null;
            }
        }

        private sealed class SegmentResult
        {
            public string Stop;
        }

        private sealed class Rig
        {
            public int TargetMen;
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
            public TradeStateBackup Backup;
            public readonly List<TradeStateBackup> ExtraBackups = new List<TradeStateBackup>();
            public int OriginalMembers;
            public int OriginalGold;
            public Dictionary<string, int> OriginalPartyItems;
            public Dictionary<string, object> OriginalSettings;
            public CampaignVec2 OriginalPosition;
            public bool WasIgnored;
            public bool Restored;

            // A new start town for phase off: the old one gets its captured market back at once, the new one is captured now and restored at the end.
            public void SwitchStart(Settlement town)
            {
                Start.ItemRoster.Clear();
                Start.ItemRoster.Add(StartItems);
                Start.Town.ChangeGold(StartTownGold - Start.Town.Gold);
                ExtraBackups.Insert(0, TradeStateBackup.Capture(town));
                Start = town;
                StartItems = new ItemRoster(town.ItemRoster);
                StartTownGold = town.Town.Gold;
            }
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
            public bool Done;
            public int Day0;
            public int Days;
            public int StartGold;
            public int EndGold;
            public int StartMen;
            public int MinMen = int.MaxValue;
            public int MinGold = int.MaxValue;
            public int Visits;
            public int SkippedVisits;
            public int FailedRuns;
            public int Legs;
            public int Reorders;
            public int StuckLegs;
            public int Segments;
            public string Aborted;
            public string BattleDetail;

            // Loop state carried from segment to segment.
            public Settlement Here;
            public Settlement Target;
            public bool PendingVisit;
            public bool VisitOk = true;
            public int LegDays;
            public int LastSampleDay = int.MinValue;

            public readonly List<Settlement> History = new List<Settlement>();
            public readonly HashSet<string> Denied = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<Lot>> Lots = new Dictionary<string, List<Lot>>(StringComparer.Ordinal);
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

    // Thin segment scenarios of one long run (the harness needs a public parameterless constructor per scenario id).
    public sealed class LivestockLongRunOn1 : LivestockLongRunScenario { public LivestockLongRunOn1() : base(true, 1) { } }

    public sealed class LivestockLongRunOn2 : LivestockLongRunScenario { public LivestockLongRunOn2() : base(true, 2) { } }

    public sealed class LivestockLongRunOn3 : LivestockLongRunScenario { public LivestockLongRunOn3() : base(true, 3) { } }

    public sealed class LivestockLongRunOn4 : LivestockLongRunScenario { public LivestockLongRunOn4() : base(true, 4) { } }

    public sealed class LivestockLongRunOff1 : LivestockLongRunScenario { public LivestockLongRunOff1() : base(false, 1) { } }

    public sealed class LivestockLongRunOff2 : LivestockLongRunScenario { public LivestockLongRunOff2() : base(false, 2) { } }

    public sealed class LivestockLongRunOff3 : LivestockLongRunScenario { public LivestockLongRunOff3() : base(false, 3) { } }

    public sealed class LivestockLongRunOff4 : LivestockLongRunScenario { public LivestockLongRunOff4() : base(false, 4) { } }
}
