using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AutoTrader;
using AutoTrader.Report;
using AutoTrader.Trading;
using TaleWorlds.CampaignSystem;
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
    /// autotrader.grain-reserve: grain is the food basis (T-0647, docs/SPEC-GRAIN-RESERVE.md). One town visit, the live
    /// <c>autotrader_town</c> option run three times with the shipped default settings (a fresh <see cref="AutoTraderMcmSettings"/>)
    /// except DebugMode on, each from the same re-seeded party and market, 20 mid-tier troops, Comfortable gold (20,000):
    /// G1 grain town (party without food; the market sells grain, beer and cheese): only grain is bought for the reserve
    /// (reason GrainReserve), grain days after reach KeepGrainDays, exactly one GrainReserve chat line, the report holds the
    /// grain reserve figures. G2 no-grain town (grain removed from the market, only fish, beer and cheese on sale; party without
    /// food): the stopgap buys the cheapest food only (reason FoodStopgap), no more than the shortfall, one FoodStopgap chat
    /// line. G3 trade food is not hoarded (party holds KeepGrainDays of grain plus 20 beer, the market has no beer): beer is
    /// not kept with reason FoodReserve and the grain stays at or above the reserve.
    /// Checks read the newest trade report (reasons, lines, grain figures) and the party roster; the two chat lines are counted in
    /// the run's mod log (PrintMessage writes every chat line there), which is the only log-based part. Gold, party items, troops,
    /// MCM values, purchase records and the town's gold, market and stash are restored in the finally block; the campaign is never saved.
    /// </summary>
    public sealed class GrainReserveScenario : IScenario
    {
        private const string TownOptionId = "autotrader_town";
        private const int TroopCount = 20;
        private const int ComfortableGold = 20000;
        private const int MarketStock = 300;
        private const int BeerCount = 20;
        private const string CrashLogMarker = "Something terrible happened";
        private const double OpenTimeoutSeconds = 10;
        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;

        // The chat texts (AutoTrader_Msg_GrainReserve / _FoodStopgap), English; PrintMessage also writes them to the mod log.
        private static readonly Regex GrainChatLine = new Regex(@"Grain reserve: bought \d+ grain", RegexOptions.CultureInvariant);
        private static readonly Regex StopgapChatLine = new Regex(@"as a stopgap \(grain reserve", RegexOptions.CultureInvariant);

        public string Id => "autotrader.grain-reserve";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            if (settings == null)
            {
                yield break;
            }

            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");

            string recordProblem;
            PurchaseRecords records = PurchaseRecords.Open(out recordProblem);
            ctx.Check("setup.purchase-records", records != null, "vanilla purchase records reachable", records != null ? "ok" : recordProblem);

            Foods foods = Foods.Pick();
            ctx.Check("setup.items", foods.Missing == null, "grain, beer, cheese and fish found in MBObjectManager", foods.Missing ?? foods.Describe());
            if (trade == null || records == null || foods.Missing != null)
            {
                yield break;
            }

            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            if (town == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            ctx.Log("trade town " + town.StringId + " (gold " + town.Town.Gold + ")");
            ctx.Log("mod log " + ModLogFile.Path);
            ctx.Log("food items: " + foods.Describe());

            TradeStateBackup backup = TradeStateBackup.Capture(town);
            ItemRoster townItems = new ItemRoster(town.ItemRoster);
            ItemRoster townStash = new ItemRoster(town.Stash);
            ItemRoster partyItems = new ItemRoster(MobileParty.MainParty.ItemRoster);
            int townGold = town.Town.Gold;

            Dictionary<string, object> originalSettings = EarlyGameScenario.SettingsValues.Read(settings);
            FixedTroops troops = null;
            try
            {
                Dictionary<string, object> defaults = EarlyGameScenario.SettingsValues.Read(new AutoTraderMcmSettings());
                ctx.Log("settings: all values set to the defaults of a fresh AutoTraderMcmSettings, then DebugMode = true."
                    + " Values of the savegame's settings that differed (saved -> default): " + EarlyGameScenario.SettingsValues.Describe(originalSettings, defaults));
                EarlyGameScenario.SettingsValues.Write(settings, defaults);
                settings.DebugMode = true;
                AutoTraderMcmSettings.Apply();
                ctx.Log("effective: KeepGrainDays " + settings.KeepGrainDays + ", KeepFoodDays " + settings.KeepFoodDays
                    + ", KeepGrainsMax " + settings.KeepGrainsMax + ", KeepConsumablesMax " + settings.KeepConsumablesMax
                    + ", Resupply " + settings.Resupply + ", BuyGoods " + settings.BuyGoods + ", SellGoods " + settings.SellGoods);

                troops = FixedTroops.AddMidTier(TroopCount);
                ctx.Log("added " + troops.Added + " x " + troops.TroopId + ", TotalWage " + MobileParty.MainParty.TotalWage
                    + ", members " + MobileParty.MainParty.Party.NumberOfAllMembers + ", capacity " + MobileParty.MainParty.InventoryCapacity);

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                MenuContext menu = Campaign.Current.CurrentMenuContext;
                GameMenuOption option = menu.GameMenu.MenuOptions.FirstOrDefault(o => o.IdString == TownOptionId);
                ctx.Log("menu option " + TownOptionId + (option != null ? " present" : " missing"));

                var done = new List<string>();
                foreach (string key in new[] { "g1", "g2", "g3" })
                {
                    var run = new RunResult();
                    foreach (ScenarioStep step in RunVariant(ctx, key, run, town, townItems, townStash, partyItems, townGold, foods, settings, trade, menu, option))
                    {
                        yield return step;
                    }
                    done.Add(key.ToUpperInvariant() + (run.Completed ? " ran" : " did not run through"));
                }

                ctx.Log("grain-reserve summary: " + string.Join(", ", done));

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
                if (troops != null)
                {
                    ctx.Log(troops.Remove());
                }
            }
        }

        private sealed class RunResult
        {
            public bool Completed;
        }

        private static IEnumerable<ScenarioStep> RunVariant(IScenarioContext ctx, string key, RunResult result, Settlement town,
            ItemRoster townItems, ItemRoster townStash, ItemRoster partyItems, int townGold, Foods foods,
            AutoTraderMcmSettings settings, TradeBehavior trade, MenuContext menu, GameMenuOption option)
        {
            string tag = key;
            ctx.Log("===== variant " + key.ToUpperInvariant() + " =====");

            // The same starting state for every variant: town as captured, party cargo and gold re-seeded.
            ResetTown(town, townItems, townStash, townGold);
            MobileParty party = MobileParty.MainParty;
            party.ItemRoster.Clear();
            party.ItemRoster.Add(partyItems);
            RemoveFood(party.ItemRoster);

            EnsureStock(town, foods.Grain, key == "g2" ? 0 : MarketStock);
            if (key == "g2")
            {
                // Only fish, beer and cheese on sale: all other food (animals included) leaves the market.
                var keep = new HashSet<ItemObject> { foods.Fish, foods.Beer, foods.Cheese };
                RemoveFoodExcept(town.ItemRoster, keep);
            }
            EnsureStock(town, foods.Cheese, MarketStock);
            EnsureStock(town, foods.Fish, MarketStock);
            // G3: a market without beer, so the held beer sells at a good price.
            EnsureStock(town, foods.Beer, key == "g3" ? 0 : MarketStock);

            Hero.MainHero.ChangeHeroGold(ComfortableGold - Hero.MainHero.Gold);

            double use = -party.FoodChange;
            int keepGrainDays = settings.KeepGrainDays;
            if (key == "g3")
            {
                int grainUnits = (int)Math.Ceiling(keepGrainDays * use) + 1;
                party.ItemRoster.AddToCounts(foods.Grain, grainUnits);
                party.ItemRoster.AddToCounts(foods.Beer, BeerCount);
            }

            int floor = CashFloorApi.CurrentCashFloorGold;
            int grainBefore = CountOf(foods.Grain);
            int beerBefore = CountOf(foods.Beer);
            int foodDaysBefore = party.GetNumDaysForFoodToLast();
            int grainDaysBefore = FoodReserve.GrainDays(grainBefore, use);
            ctx.Log(tag + " before: gold " + Hero.MainHero.Gold + ", cash floor C " + floor + ", daily food use " + use
                + ", grain " + grainBefore + " (" + grainDaysBefore + " days), beer " + beerBefore + ", food days " + foodDaysBefore
                + ", market stock grain " + town.ItemRoster.GetItemNumber(foods.Grain) + ", beer " + town.ItemRoster.GetItemNumber(foods.Beer)
                + ", cheese " + town.ItemRoster.GetItemNumber(foods.Cheese) + ", fish " + town.ItemRoster.GetItemNumber(foods.Fish)
                + ", unit prices grain " + Price(town, foods.Grain) + ", fish " + Price(town, foods.Fish) + ", beer " + Price(town, foods.Beer)
                + ", cheese " + Price(town, foods.Cheese));
            ctx.Check(tag + ".premise", use > 0 && Hero.MainHero.Gold >= 2 * floor
                && (key == "g3" ? grainDaysBefore >= keepGrainDays : foodDaysBefore < keepGrainDays),
                key == "g3" ? "daily use > 0, Comfortable gold (>= 2C), grain days before >= KeepGrainDays (" + keepGrainDays + ")"
                    : "daily use > 0, Comfortable gold (>= 2C), food days before < KeepGrainDays (" + keepGrainDays + ")",
                "use " + use + ", gold " + Hero.MainHero.Gold + ", C " + floor + ", food days " + foodDaysBefore + ", grain days " + grainDaysBefore);

            // The cheapest of fish, beer and cheese by the unit price before the run (G2's stopgap order).
            ItemObject cheapest = new[] { foods.Fish, foods.Beer, foods.Cheese }.OrderBy(i => Price(town, i)).First();
            int cheapestPrice = Price(town, cheapest);

            // By reference, not by count: the history is capped, so the count stops growing.
            TradeRunReport newestBefore = trade.TradeReports.Count > 0 ? trade.TradeReports[0] : null;
            long logOffset = ModLogFile.Length();
            bool usable = option != null && option.GetConditionsHold(Game.Current, menu);
            if (usable)
            {
                option.RunConsequence(menu);
            }
            else
            {
                ctx.Log(tag + " menu option unusable, trading through TradeBehavior.AutoTradeGoodsConsequence");
                trade.AutoTradeGoodsConsequence(null);
            }

            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                "inventory screen open or '" + CrashLogMarker + "' logged");

            bool opened = ScreenFixture.IsInventoryOpen;
            ctx.Log(tag + " screen " + (opened ? "opened" : "did not open") + ", crash marker " + (HasCrashSince(logOffset) ? "found" : "none"));
            if (opened)
            {
                yield return ScenarioStep.Ticks(ScreenTicks);
                foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
                {
                    yield return step;
                }
            }

            bool closed = !ScreenFixture.IsInventoryOpen;
            string log = ModLogFile.ReadSince(logOffset);
            TradeRunReport report = trade.TradeReports.Count > 0 && !ReferenceEquals(trade.TradeReports[0], newestBefore) ? trade.TradeReports[0] : null;
            int grainAfter = CountOf(foods.Grain);
            int beerAfter = CountOf(foods.Beer);
            int grainDaysAfter = FoodReserve.GrainDays(grainAfter, use);
            int grainChat = GrainChatLine.Matches(log).Count;
            int stopgapChat = StopgapChatLine.Matches(log).Count;
            ctx.Log(tag + " after: gold " + Hero.MainHero.Gold + ", grain " + grainAfter + " (" + grainDaysAfter + " days), beer " + beerAfter
                + ", food days " + party.GetNumDaysForFoodToLast() + "; chat lines: grain reserve " + grainChat + ", stopgap " + stopgapChat);
            ctx.Log(tag + " report lines: " + (report == null ? "no new report" : string.Join("; ", report.Lines
                .Where(l => IsFoodLine(foods, l)).Select(l => l.Action + " " + l.ItemId + " x" + l.Quantity + " (" + l.Reason + ")"))));

            ctx.Check(tag + ".run-completed", opened && closed && report != null, "screen opened and closed, and a new trade report exists",
                "opened " + opened + ", closed " + closed + ", report " + (report != null));
            result.Completed = opened && closed;
            if (report == null)
            {
                yield break;
            }

            List<ReportLine> bought = report.Lines.Where(l => l.Action == ReportAction.Bought).ToList();
            List<ReportLine> grainReserve = bought.Where(l => l.Reason == ReportReason.GrainReserve).ToList();
            List<ReportLine> stopgap = bought.Where(l => l.Reason == ReportReason.FoodStopgap).ToList();

            switch (key)
            {
                case "g1":
                {
                    bool onlyGrain = grainReserve.Count > 0 && grainReserve.All(l => IsItem(l, foods.Grain)) && stopgap.Count == 0;
                    ctx.Check("g1.only-grain-reserve", onlyGrain,
                        "grain bought with reason GrainReserve; no beer, cheese or other food bought with GrainReserve/FoodStopgap",
                        "GrainReserve lines: " + Describe(grainReserve) + "; FoodStopgap lines: " + Describe(stopgap));
                    ctx.Check("g1.grain-days", grainDaysAfter >= keepGrainDays, "grain days after >= KeepGrainDays (" + keepGrainDays + ")",
                        "grain " + grainBefore + " -> " + grainAfter + ", " + grainDaysAfter + " days at " + use + " per day");
                    ctx.Check("g1.chat-line", grainChat == 1 && stopgapChat == 0,
                        "exactly one 'Grain reserve: bought N grain' chat line (mod log) and no stopgap line", grainChat + " grain line(s), " + stopgapChat + " stopgap line(s)");
                    ctx.Check("g1.report-row", report.GrainDays.HasValue && report.GrainTarget.HasValue
                        && report.GrainDays.Value >= keepGrainDays && report.GrainTarget.Value >= keepGrainDays,
                        "the newest report holds GrainDays and GrainTarget, both >= KeepGrainDays (" + keepGrainDays + ")",
                        "GrainDays " + (report.GrainDays.HasValue ? report.GrainDays.Value.ToString() : "null")
                        + ", GrainTarget " + (report.GrainTarget.HasValue ? report.GrainTarget.Value.ToString() : "null"));
                    break;
                }

                case "g2":
                {
                    int stopgapUnits = stopgap.Sum(l => l.Quantity);
                    // One unit of rounding slack: the allowance is ceil((KeepGrainDays - foodDays) x u), the food days are floored.
                    int allowance = (int)Math.Ceiling(keepGrainDays * use) + 1;
                    ctx.Check("g2.stopgap-cheapest", stopgap.Count > 0 && stopgap.All(l => IsItem(l, cheapest)),
                        "the stopgap bought only the cheapest food on sale (" + cheapest.StringId + " at " + cheapestPrice + " before the run), no beer unless it is cheapest",
                        "FoodStopgap lines: " + Describe(stopgap) + "; all bought lines: " + Describe(bought));
                    ctx.Check("g2.shortfall-only", stopgapUnits > 0 && stopgapUnits <= allowance,
                        "stopgap units <= ceil(KeepGrainDays x daily use) + 1 = " + allowance + " (and > 0)", stopgapUnits + " unit(s), use " + use);
                    ctx.Check("g2.reason", stopgap.Count > 0 && grainReserve.Count == 0,
                        "the new report has FoodStopgap bought lines and no GrainReserve line", "FoodStopgap " + stopgap.Count + ", GrainReserve " + grainReserve.Count);
                    ctx.Check("g2.chat-line", stopgapChat == 1 && grainChat == 0,
                        "exactly one 'No grain on sale here: bought .. as a stopgap' chat line (mod log) and no grain reserve line", stopgapChat + " stopgap line(s), " + grainChat + " grain line(s)");
                    break;
                }

                case "g3":
                {
                    List<ReportLine> beerFoodReserve = report.Lines.Where(l => IsItem(l, foods.Beer) && l.Reason == ReportReason.FoodReserve).ToList();
                    ctx.Check("g3.beer-not-reserve", beerFoodReserve.Count == 0 && grainDaysAfter >= keepGrainDays,
                        "no beer line with reason FoodReserve (sold, or held for price reasons), and grain days after >= KeepGrainDays (" + keepGrainDays + ")",
                        "beer " + beerBefore + " -> " + beerAfter + ", beer lines: " + Describe(report.Lines.Where(l => IsItem(l, foods.Beer)))
                        + "; grain " + grainBefore + " -> " + grainAfter + " (" + grainDaysAfter + " days)");
                    break;
                }
            }
        }

        private static bool IsItem(ReportLine line, ItemObject item)
        {
            return line.ItemId == item.StringId || line.ItemName == item.Name.ToString();
        }

        private static bool IsFoodLine(Foods foods, ReportLine line)
        {
            return IsItem(line, foods.Grain) || IsItem(line, foods.Beer) || IsItem(line, foods.Cheese) || IsItem(line, foods.Fish)
                || line.Reason == ReportReason.GrainReserve || line.Reason == ReportReason.FoodStopgap;
        }

        private static string Describe(IEnumerable<ReportLine> lines)
        {
            string text = string.Join(", ", lines.Select(l => l.Action + " " + l.ItemId + " x" + l.Quantity + " (" + l.Reason + ")"));
            return text.Length == 0 ? "none" : text;
        }

        private static int Price(Settlement town, ItemObject item)
        {
            return town.Town.GetItemPrice(new EquipmentElement(item), MobileParty.MainParty, false);
        }

        private static int CountOf(ItemObject item)
        {
            ItemRoster cargo = MobileParty.MainParty.ItemRoster;
            int sum = 0;
            for (int i = 0; i < cargo.Count; i++)
            {
                ItemRosterElement element = cargo.GetElementCopyAtIndex(i);
                if (element.EquipmentElement.Item == item)
                {
                    sum += element.Amount;
                }
            }
            return sum;
        }

        private static void RemoveFood(ItemRoster roster)
        {
            RemoveFoodExcept(roster, new HashSet<ItemObject>());
        }

        // Removes every food stack (animals only where the item is food) that is not in the keep set.
        private static void RemoveFoodExcept(ItemRoster roster, HashSet<ItemObject> keep)
        {
            var remove = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement element = roster.GetElementCopyAtIndex(i);
                ItemObject item = element.EquipmentElement.Item;
                if (item != null && item.IsFood && !keep.Contains(item))
                {
                    remove.Add(new KeyValuePair<EquipmentElement, int>(element.EquipmentElement, element.Amount));
                }
            }
            foreach (KeyValuePair<EquipmentElement, int> stack in remove)
            {
                roster.AddToCounts(stack.Key, -stack.Value);
            }
        }

        // Brings the market stock of an item to exactly the given count (0 removes it).
        private static void EnsureStock(Settlement town, ItemObject item, int count)
        {
            int have = town.ItemRoster.GetItemNumber(item);
            if (have != count)
            {
                town.ItemRoster.AddToCounts(item, count - have);
            }
        }

        private static void ResetTown(Settlement town, ItemRoster market, ItemRoster stash, int gold)
        {
            town.ItemRoster.Clear();
            town.ItemRoster.Add(market);
            town.Stash.Clear();
            town.Stash.Add(stash);
            town.Town.ChangeGold(gold - town.Town.Gold);
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        private sealed class Foods
        {
            public ItemObject Grain;
            public ItemObject Beer;
            public ItemObject Cheese;
            public ItemObject Fish;
            public string Missing;

            public string Describe()
            {
                return Name(Grain) + ", " + Name(Beer) + ", " + Name(Cheese) + ", " + Name(Fish);
            }

            public static Foods Pick()
            {
                var foods = new Foods
                {
                    Grain = Find("grain"),
                    Beer = Find("beer"),
                    Cheese = Find("cheese"),
                    Fish = Find("fish")
                };
                if (foods.Grain == null || foods.Beer == null || foods.Cheese == null || foods.Fish == null)
                {
                    foods.Missing = foods.Describe();
                }
                return foods;
            }

            private static string Name(ItemObject item)
            {
                return item == null ? "not found" : item.StringId + " (value " + item.Value + ")";
            }

            private static ItemObject Find(string id)
            {
                return MBObjectManager.Instance.GetObject<ItemObject>(id);
            }
        }
    }
}
