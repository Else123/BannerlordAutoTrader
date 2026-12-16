using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AutoTrader;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.workshops-shadow: shadow mode of the workshop output share (T-0629 slice 1, docs/SPEC-WORKSHOPS.md,
    /// AutoTrader/src/Trading/WorkshopShadow.cs). The main hero is given three workshops in different towns at peace (preferably a
    /// brewery, a smithy and a wood workshop) with <c>ChangeOwnerOfWorkshopAction.ApplyByDeath</c>: the action with the fewest side
    /// effects (no gold moves, no type change, the capital is kept; it fires <c>OnWorkshopOwnerChanged</c>, which makes vanilla's
    /// warehouse behaviour create the workshop data the AutoTrader getters read). MCM: defaults of a fresh settings object plus
    /// DebugMode, <c>ManageWorkshops</c> on.
    /// Variant A (3 x <c>Days(1)</c>): per day exactly one <c>[workshop]</c> line per owned workshop (matched by type and town), one
    /// <c>[workshops] day</c> line whose "evaluated" equals the number of workshops, every workshop's share and inputs flag unchanged
    /// (shadow), no "management off for this session" line, the logged current share is 0/25/50/75/100 and equals the getter x 100.
    /// Every <c>[workshop]</c> line is logged verbatim (shadow data). Variant B (1 day, <c>ManageWorkshops</c> off): no
    /// <c>[workshop]</c> line. Owner, type and capital of the three workshops, MCM values, hero gold, party items and purchase
    /// records are restored in the finally block; the campaign is never saved.
    /// </summary>
    public sealed class WorkshopsShadowScenario : IScenario
    {
        private const int WantedWorkshops = 3;
        private const int DaysA = 3;
        private static readonly string[] PreferredTypes = { "brewery", "smithy", "wood_workshop" };
        private static readonly int[] Scale = { 0, 25, 50, 75, 100 };

        // "[workshop] Brewery (Sargot): share 0% -> target 50% (held 50%), ..." (ProofLines.Workshop); "[workshops] day" does not match.
        private static readonly Regex WorkshopLine = new Regex(
            @"^\[workshop\] (?<type>.*) \((?<town>[^()]*)\): share (?<cur>\d+)% -> target (?<target>\d+)% \(held (?<held>\d+)%\)",
            RegexOptions.CultureInvariant | RegexOptions.Multiline);
        // "[workshops] day 412: 3 evaluated, 2 differ from vanilla, 1 new shadow changes, ..." (ProofLines.WorkshopsDay)
        private static readonly Regex DayLine = new Regex(
            @"^\[workshops\] day (?<day>\d+): (?<evaluated>\d+) evaluated", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex OffLine = new Regex(@"^\[workshop\] management off for this session", RegexOptions.CultureInvariant | RegexOptions.Multiline);

        public string Id => "autotrader.workshops-shadow";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            IWorkshopWarehouseCampaignBehavior warehouse = Campaign.Current.GetCampaignBehavior<IWorkshopWarehouseCampaignBehavior>();
            ctx.Check("setup.warehouse-behavior", warehouse != null, "IWorkshopWarehouseCampaignBehavior registered", warehouse != null ? "ok" : "null");
            string recordProblem;
            PurchaseRecords records = PurchaseRecords.Open(out recordProblem);
            ctx.Check("setup.purchase-records", records != null, "vanilla purchase records reachable", records != null ? "ok" : recordProblem);
            if (settings == null || warehouse == null || records == null)
            {
                yield break;
            }

            List<Entry> entries = PickWorkshops(ctx);
            ctx.Check("setup.workshops", entries.Count == WantedWorkshops, WantedWorkshops + " foreign workshops in different towns at peace found",
                entries.Count + " found: " + string.Join(", ", entries.Select(e => e.Key)));
            if (entries.Count == 0)
            {
                yield break;
            }

            ctx.Log("mod log " + ModLogFile.Path);
            TradeStateBackup backup = TradeStateBackup.Capture(entries[0].W.Settlement);
            int heroGold = Hero.MainHero.Gold;
            Dictionary<string, object> originalSettings = EarlyGameScenario.SettingsValues.Read(settings);
            try
            {
                Dictionary<string, object> defaults = EarlyGameScenario.SettingsValues.Read(new AutoTraderMcmSettings());
                ctx.Log("settings: all values set to the defaults of a fresh AutoTraderMcmSettings, then DebugMode = true, ManageWorkshops = true."
                    + " Values of the savegame's settings that differed (saved -> default): " + EarlyGameScenario.SettingsValues.Describe(originalSettings, defaults));
                EarlyGameScenario.SettingsValues.Write(settings, defaults);
                settings.DebugMode = true;
                settings.ManageWorkshops = true;
                AutoTraderMcmSettings.Apply();

                // The ownership change. ApplyByDeath(workshop, newOwner) keeps type and capital and moves no gold (cost 0); the others
                // reset the capital to the initial one (ApplyByWar/ByFree/ByBankruptcy) or charge the player (ApplyByPlayerBuying).
                foreach (Entry e in entries)
                {
                    e.ReadBefore(warehouse);
                    ctx.Log("before " + e.Key + " [" + e.W.WorkshopType.StringId + "]: owner " + e.PrevOwner.StringId + ", capital " + e.PrevCapital
                        + ", warehouse getters before the change: " + e.PreRead);
                    ChangeOwnerOfWorkshopAction.ApplyByDeath(e.W, Hero.MainHero);
                    e.Transferred = true;
                    e.ReadBaseline(warehouse);
                    ctx.Log("after change " + e.Key + ": owner " + e.W.Owner.StringId + ", capital " + e.W.Capital + ", share " + e.BaseShare
                        + ", inputs from warehouse " + e.BaseInputs);
                }

                List<Workshop> owned = Hero.MainHero.OwnedWorkshops.ToList();
                bool premise = entries.All(e => e.W.Owner == Hero.MainHero && owned.Contains(e.W));
                ctx.Check("ws.premise", premise && entries.Count == WantedWorkshops,
                    WantedWorkshops + " workshops owned by the player (" + string.Join(", ", entries.Select(e => e.Key)) + "); the hero owns " + owned.Count + " in total",
                    premise ? "owned" : "not all owned");

                // Expected line count per day and key: every workshop the hero owns (it may own others from the savegame).
                var expected = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Workshop w in owned)
                {
                    if (w.Settlement == null || w.WorkshopType == null)
                    {
                        continue;
                    }
                    string key = KeyOf(w);
                    expected[key] = (expected.ContainsKey(key) ? expected[key] : 0) + 1;
                }
                int ownedCount = expected.Values.Sum();

                // ---- Variant A ----
                ctx.Log("===== variant A: ManageWorkshops on, " + DaysA + " days =====");
                long offsetA = ModLogFile.Length();
                int dayBeforeA = ctx.Day;
                for (int i = 0; i < DaysA; i++)
                {
                    yield return ScenarioStep.Days(1);
                }
                string logA = ModLogFile.ReadSince(offsetA);
                ctx.Log("variant A: day counter " + dayBeforeA + " -> " + ctx.Day);
                CheckVariantA(ctx, logA, expected, ownedCount, entries);

                // ---- Variant B ----
                ctx.Log("===== variant B: ManageWorkshops off, 1 day =====");
                settings.ManageWorkshops = false;
                AutoTraderMcmSettings.Apply();
                long offsetB = ModLogFile.Length();
                int dayBeforeB = ctx.Day;
                yield return ScenarioStep.Days(1);
                string logB = ModLogFile.ReadSince(offsetB);
                int linesB = WorkshopLine.Matches(logB).Count + DayLine.Matches(logB).Count;
                ctx.Log("variant B: day counter " + dayBeforeB + " -> " + ctx.Day + ", workshop lines " + WorkshopLine.Matches(logB).Count
                    + ", day lines " + DayLine.Matches(logB).Count);
                ctx.Check("ws.off-silent", ctx.Day > dayBeforeB && linesB == 0,
                    "with ManageWorkshops off a day passes and the mod log gains no [workshop] and no [workshops] line",
                    "days " + dayBeforeB + " -> " + ctx.Day + ", " + linesB + " line(s)");
            }
            finally
            {
                EarlyGameScenario.SettingsValues.Write(settings, originalSettings);
                AutoTraderMcmSettings.Apply();

                // Reverse order; every workshop on its own, a failure of one does not skip the others.
                foreach (Entry e in entries.AsEnumerable().Reverse())
                {
                    ctx.Log(e.Restore());
                }
                backup.RestoreAndCheck(ctx);

                bool ownersBack = entries.All(e => e.W.Owner == e.PrevOwner && !Hero.MainHero.OwnedWorkshops.Contains(e.W));
                ctx.Check("cleanup.workshop-owners", ownersBack, "every workshop owned by its previous owner again and none left with the player",
                    string.Join(", ", entries.Select(e => e.Key + " -> " + (e.W.Owner != null ? e.W.Owner.StringId : "none"))));
                bool shapeBack = entries.All(e => e.W.WorkshopType == e.PrevType && e.W.Capital == e.PrevCapital);
                ctx.Check("cleanup.workshop-type-capital", shapeBack, "type and capital of every workshop as before",
                    string.Join(", ", entries.Select(e => e.Key + " " + e.W.WorkshopType.StringId + "/" + e.W.Capital + " (was " + e.PrevType.StringId + "/" + e.PrevCapital + ")")));
                ctx.Check("cleanup.hero-gold", Hero.MainHero.Gold == heroGold, "hero gold as before (" + heroGold + ")",
                    Hero.MainHero.Gold.ToString(CultureInfo.InvariantCulture));
                Dictionary<string, object> settingsNow = EarlyGameScenario.SettingsValues.Read(settings);
                bool sameSettings = originalSettings.Count == settingsNow.Count
                    && originalSettings.All(kv => settingsNow.ContainsKey(kv.Key) && Equals(kv.Value, settingsNow[kv.Key]));
                ctx.Check("cleanup.mcm", sameSettings, "MCM values as before the scenario", sameSettings ? "same" : "differ");
            }
        }

        private static void CheckVariantA(IScenarioContext ctx, string log, Dictionary<string, int> expected, int ownedCount, List<Entry> entries)
        {
            // Walk the log in order: the [workshops] day line closes the day, the [workshop] lines before it belong to that day.
            var days = new List<DayGroup>();
            var current = new DayGroup();
            foreach (string raw in log.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                Match w = WorkshopLine.Match(line);
                Match d = DayLine.Match(line);
                if (w.Success)
                {
                    current.Lines.Add(new ParsedLine { Text = line, Key = w.Groups["type"].Value + "|" + w.Groups["town"].Value, Current = int.Parse(w.Groups["cur"].Value, CultureInfo.InvariantCulture) });
                    ctx.Log("workshop line: " + line);
                }
                else if (d.Success)
                {
                    current.DayLine = line;
                    current.Day = int.Parse(d.Groups["day"].Value, CultureInfo.InvariantCulture);
                    current.Evaluated = int.Parse(d.Groups["evaluated"].Value, CultureInfo.InvariantCulture);
                    ctx.Log("day line: " + line);
                    days.Add(current);
                    current = new DayGroup();
                }
            }
            bool trailing = current.Lines.Count > 0;

            // ws.line-per-workshop-day
            var problems = new List<string>();
            foreach (DayGroup day in days)
            {
                foreach (KeyValuePair<string, int> want in expected)
                {
                    int have = day.Lines.Count(l => l.Key == want.Key);
                    if (have != want.Value)
                    {
                        problems.Add("day " + day.Day + " " + want.Key + ": " + have + " line(s), expected " + want.Value);
                    }
                }
                foreach (string stray in day.Lines.Select(l => l.Key).Distinct().Where(k => !expected.ContainsKey(k)))
                {
                    problems.Add("day " + day.Day + " line for unowned " + stray);
                }
            }
            if (trailing)
            {
                problems.Add(current.Lines.Count + " workshop line(s) without a closing [workshops] day line");
            }
            ctx.Check("ws.line-per-workshop-day", days.Count == DaysA && problems.Count == 0,
                DaysA + " days, each with exactly one [workshop] line per owned workshop (type + town: " + string.Join(", ", expected.Keys) + ")",
                days.Count + " day(s)" + (problems.Count == 0 ? ", all as expected" : ": " + string.Join("; ", problems)));

            // ws.day-total
            bool totals = days.Count == DaysA && days.All(d => d.Evaluated == ownedCount) && days.Select(d => d.Day).Distinct().Count() == days.Count;
            ctx.Check("ws.day-total", totals, DaysA + " [workshops] day lines on different days, each with evaluated = " + ownedCount,
                string.Join("; ", days.Select(d => "day " + d.Day + " evaluated " + d.Evaluated)));

            // ws.shadow-unchanged
            IWorkshopWarehouseCampaignBehavior warehouse = Campaign.Current.GetCampaignBehavior<IWorkshopWarehouseCampaignBehavior>();
            var changed = new List<string>();
            foreach (Entry e in entries)
            {
                float share = warehouse.GetStockProductionInWarehouseRatio(e.W);
                bool inputs = warehouse.IsGettingInputsFromWarehouse(e.W);
                if (share != e.BaseShare || inputs != e.BaseInputs)
                {
                    changed.Add(e.Key + ": share " + e.BaseShare + " -> " + share + ", inputs " + e.BaseInputs + " -> " + inputs);
                }
            }
            ctx.Check("ws.shadow-unchanged", changed.Count == 0,
                "every workshop's GetStockProductionInWarehouseRatio and IsGettingInputsFromWarehouse as after the ownership change (taken before the days)",
                changed.Count == 0 ? entries.Count + " workshops unchanged" : string.Join("; ", changed));

            // ws.no-probe-failure
            int off = OffLine.Matches(log).Count;
            ctx.Check("ws.no-probe-failure", off == 0, "no '[workshop] management off for this session' line", off + " line(s)");

            // ws.share-scale
            var scale = new List<string>();
            foreach (Entry e in entries)
            {
                int getter = (int)Math.Round(e.BaseShare * 100.0);
                List<ParsedLine> mine = days.SelectMany(d => d.Lines).Where(l => l.Key == e.LineKey).ToList();
                if (mine.Count == 0)
                {
                    scale.Add(e.Key + ": no line");
                }
                foreach (ParsedLine l in mine)
                {
                    if (!Scale.Contains(l.Current) || l.Current != getter)
                    {
                        scale.Add(e.Key + ": logged " + l.Current + "%, getter " + e.BaseShare + " (" + getter + "%)");
                    }
                }
            }
            ctx.Check("ws.share-scale", scale.Count == 0, "logged current share in {0,25,50,75,100} and equal to the getter x 100",
                scale.Count == 0 ? "all " + days.Sum(d => d.Lines.Count) + " line(s) match" : string.Join("; ", scale));
        }

        private static string KeyOf(Workshop w)
        {
            return w.WorkshopType.Name + "|" + w.Settlement.Name;
        }

        // Three foreign workshops in three different towns at peace; the preferred types first, then other types, then anything.
        private static List<Entry> PickWorkshops(IScenarioContext ctx)
        {
            var candidates = new List<Workshop>();
            foreach (Town town in Town.AllTowns)
            {
                Settlement settlement = town.Settlement;
                if (settlement == null || !TownFixture.IsAtPeaceWithPlayer(settlement))
                {
                    continue;
                }
                foreach (Workshop w in town.Workshops)
                {
                    if (w != null && w.Owner != null && w.Owner != Hero.MainHero && w.WorkshopType != null)
                    {
                        candidates.Add(w);
                    }
                }
            }
            ctx.Log(candidates.Count + " foreign workshops in towns at peace");

            var picked = new List<Workshop>();
            Action<Func<Workshop, bool>> take = accept =>
            {
                foreach (Workshop w in candidates)
                {
                    if (picked.Count < WantedWorkshops && !picked.Contains(w) && picked.All(p => p.Settlement != w.Settlement) && accept(w))
                    {
                        picked.Add(w);
                    }
                }
            };
            foreach (string typeId in PreferredTypes)
            {
                string id = typeId;
                take(w => w.WorkshopType.StringId == id && picked.All(p => p.WorkshopType != w.WorkshopType));
            }
            take(w => picked.All(p => p.WorkshopType != w.WorkshopType));
            take(w => true);

            var entries = new List<Entry>();
            foreach (Workshop w in picked)
            {
                entries.Add(new Entry(w));
            }
            return entries;
        }

        private sealed class ParsedLine
        {
            public string Text;
            public string Key;
            public int Current;
        }

        private sealed class DayGroup
        {
            public readonly List<ParsedLine> Lines = new List<ParsedLine>();
            public string DayLine;
            public int Day;
            public int Evaluated;
        }

        // One workshop with everything needed to put it back.
        private sealed class Entry
        {
            public readonly Workshop W;
            public readonly Hero PrevOwner;
            public readonly WorkshopType PrevType;
            public readonly int PrevCapital;
            public readonly string Key;
            public readonly string LineKey;
            public bool Transferred;
            public string PreRead = "not read";
            public float BaseShare;
            public bool BaseInputs;

            public Entry(Workshop w)
            {
                W = w;
                PrevOwner = w.Owner;
                PrevType = w.WorkshopType;
                PrevCapital = w.Capital;
                Key = w.WorkshopType.Name + " (" + w.Settlement.Name + ")";
                LineKey = KeyOf(w);
            }

            // The getters of vanilla's warehouse behaviour may not know a workshop the player does not own: logged, not asserted.
            public void ReadBefore(IWorkshopWarehouseCampaignBehavior warehouse)
            {
                try
                {
                    PreRead = "ratio " + warehouse.GetStockProductionInWarehouseRatio(W) + ", inputs " + warehouse.IsGettingInputsFromWarehouse(W);
                }
                catch (Exception e)
                {
                    PreRead = "not readable (" + e.GetType().Name + ")";
                }
            }

            public void ReadBaseline(IWorkshopWarehouseCampaignBehavior warehouse)
            {
                BaseShare = warehouse.GetStockProductionInWarehouseRatio(W);
                BaseInputs = warehouse.IsGettingInputsFromWarehouse(W);
            }

            // ApplyByDeath back to the previous owner (fires the event, vanilla drops its workshop data), then Workshop.ChangeOwnerOfWorkshop
            // with the same owner and type to put the capital back (the daily income changed it; the capital has no public setter).
            public string Restore()
            {
                if (!Transferred)
                {
                    return "workshop " + Key + " was never transferred, nothing to restore";
                }
                try
                {
                    if (W.Owner != PrevOwner)
                    {
                        ChangeOwnerOfWorkshopAction.ApplyByDeath(W, PrevOwner);
                    }
                    if (W.Capital != PrevCapital || W.WorkshopType != PrevType)
                    {
                        W.ChangeOwnerOfWorkshop(PrevOwner, PrevType, PrevCapital);
                    }
                    return "restored workshop " + Key + ": owner " + PrevOwner.StringId + ", capital " + PrevCapital;
                }
                catch (Exception e)
                {
                    return "restoring workshop " + Key + " failed: " + e.GetType().Name + ": " + e.Message;
                }
            }
        }
    }
}
