using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AutoTrader;
using AutoTrader.Trading;
using Helpers;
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
    /// autotrader.early-game: an OBSERVATION, not a fix check. It reproduces what an early-game party sees:
    /// little gold, 20 low-tier troops (so a daily wage bill), little food and sellable stock. The player
    /// reports that with little gold the mod "blocks" (buys and sells nothing) although the party holds
    /// sellable stock. The scenario runs the live <c>autotrader_town</c> option three times in one town visit,
    /// variant A with 500 gold and variant B with 150 gold (no food surplus, only the low grain), and variant C with 500 gold plus a food surplus (does the mod sell surplus food once food days are above the floor?), all with the shipped default settings
    /// (a fresh <see cref="AutoTraderMcmSettings"/>) except DebugMode on, and logs the facts: gold before and
    /// after, the party's TotalWage, the wage reserve (KeepWages x TotalWage) and the gold left to spend,
    /// what changed hands per stack, food days before and after, and for every seeded stack the verdict lines of
    /// the mod log since the run's offset. The checks record that the scenario ran through and pass whatever
    /// the mod decided; only setup and restore problems fail. Seeded stock: tier 1/2 loot weapons and armor
    /// without purchase records, a trade good with a purchase record above the local price (loss-floor case), a
    /// trade good with a record well below the local price, a food surplus. Gold, party items, troops, MCM values,
    /// purchase records and the town's gold, market and stash are restored in the finally block; the campaign is
    /// never saved.
    /// </summary>
    public sealed class EarlyGameScenario : IScenario
    {
        private const string TownOptionId = "autotrader_town";
        private const int TroopCount = 20;
        private const int GoldA = 500;
        private const int GoldB = 150;

        private const int LootCount = 3;
        private const int TradeGoodCount = 15;
        private const int FoodSurplusCount = 40;
        private const int BaseGrainCount = 4;
        private const int RecordCount = 20;
        private const int MaxBlockLines = 30;
        private const int MaxLineLength = 240;

        private static readonly string[] LossGoodCandidates = { "pottery", "clay", "tools" };
        private static readonly string[] GainGoodCandidates = { "salt", "fur", "iron", "tools" };
        private static readonly string[] FoodSurplusCandidates = { "cheese", "butter", "fish", "meat" };
        private const string GrainId = "grain";

        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const double OpenTimeoutSeconds = 10;

        private const string FoundByKey = "Found by key: ";
        private const string CrashLogMarker = "Something terrible happened";
        private static readonly Regex SummaryLine = new Regex(@"AutoTrader: sold[^\r\n]*", RegexOptions.CultureInvariant);

        public string Id => "autotrader.early-game";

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

            SeedItems items = SeedItems.Pick();
            ctx.Check("setup.items", items.Missing == null, "all seed items found in MBObjectManager", items.Missing ?? items.Describe());
            if (trade == null || records == null || items.Missing != null)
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
            ctx.Log("seed items: " + items.Describe());

            TradeStateBackup backup = TradeStateBackup.Capture(town);
            ItemRoster townItems = new ItemRoster(town.ItemRoster);
            ItemRoster townStash = new ItemRoster(town.Stash);
            int townGold = town.Town.Gold;

            Dictionary<string, object> originalSettings = SettingsValues.Read(settings);
            FixedTroops troops = null;
            try
            {
                // Shipped defaults: every value of a fresh settings instance, then DebugMode on.
                Dictionary<string, object> defaults = SettingsValues.Read(new AutoTraderMcmSettings());
                string differing = SettingsValues.Describe(originalSettings, defaults);
                ctx.Log("settings: all values set to the defaults of a fresh AutoTraderMcmSettings, then DebugMode = true."
                    + " Values of the savegame's settings that differed (saved -> default): " + differing);
                SettingsValues.Write(settings, defaults);
                settings.DebugMode = true;
                AutoTraderMcmSettings.Apply();
                ctx.Log("effective: KeepWages " + settings.KeepWages + ", KeepFoodDays " + settings.KeepFoodDays
                    + ", KeepGrainsMax " + settings.KeepGrainsMax + ", NoLossSales " + settings.NoLossSales
                    + ", Resupply " + settings.Resupply + ", BuyGoods " + settings.BuyGoods + ", SellGoods " + settings.SellGoods
                    + ", SellUpToTier " + settings.SellUpToTier + ", SellArmor " + settings.SellArmor
                    + ", WeaponSellPolicy " + settings.WeaponSellPolicy.SelectedIndex + ", BuyWeapons " + settings.BuyWeapons
                    + ", BuyArmor " + settings.BuyArmor + ", MaxTotalCapacity " + settings.MaxTotalCapacity
                    + ", MinResaleProfit " + settings.MinResaleProfitGold + "/" + settings.MinResaleProfitPercent
                    + ", pricing " + (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds")
                    + " buy " + AutoTraderConfig.BuyThresholdValue + " sell " + AutoTraderConfig.SellThresholdValue);

                troops = FixedTroops.Add(TroopCount);
                ctx.Log("added " + troops.Added + " x " + troops.TroopId + ", members " + MobileParty.MainParty.Party.NumberOfAllMembers
                    + ", capacity " + MobileParty.MainParty.InventoryCapacity);

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                MenuContext menu = Campaign.Current.CurrentMenuContext;
                GameMenuOption option = menu.GameMenu.MenuOptions.FirstOrDefault(o => o.IdString == TownOptionId);
                ctx.Log("menu option " + TownOptionId + (option != null ? " present" : " missing"));

                bool okA = false;
                foreach (ScenarioStep step in RunVariant(ctx, "a", GoldA, false, town, townItems, townStash, townGold, items, records, settings, trade, menu, option, r => okA = r))
                {
                    yield return step;
                }

                bool okB = false;
                foreach (ScenarioStep step in RunVariant(ctx, "b", GoldB, false, town, townItems, townStash, townGold, items, records, settings, trade, menu, option, r => okB = r))
                {
                    yield return step;
                }

                bool okC = false;
                foreach (ScenarioStep step in RunVariant(ctx, "c", GoldA, true, town, townItems, townStash, townGold, items, records, settings, trade, menu, option, r => okC = r))
                {
                    yield return step;
                }

                ctx.Log("early-game summary: variant A (" + GoldA + " gold) " + (okA ? "ran" : "did not run through")
                    + ", variant B (" + GoldB + " gold) " + (okB ? "ran" : "did not run through")
                    + ", variant C (" + GoldA + " gold, food surplus) " + (okC ? "ran" : "did not run through"));

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }
            finally
            {
                SettingsValues.Write(settings, originalSettings);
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

        private static IEnumerable<ScenarioStep> RunVariant(IScenarioContext ctx, string variant, int gold, bool foodSurplus, Settlement town,
            ItemRoster townItems, ItemRoster townStash, int townGold, SeedItems items, PurchaseRecords records,
            AutoTraderMcmSettings settings, TradeBehavior trade, MenuContext menu, GameMenuOption option, Action<bool> completed)
        {
            string tag = "early." + variant;
            ctx.Log("===== variant " + variant.ToUpperInvariant() + ": gold " + gold + (foodSurplus ? ", with food surplus" : ", no food surplus") + " =====");

            // The same starting state for every variant: town as captured, party cargo and gold re-seeded.
            ResetTown(town, townItems, townStash, townGold);
            Seed(ctx, gold, foodSurplus, town, items, records);

            MobileParty party = MobileParty.MainParty;
            int wage = party.TotalWage;
            int reserve = settings.KeepWages * wage;
            int goldBefore = Hero.MainHero.Gold;
            int foodDaysBefore = party.GetNumDaysForFoodToLast();
            Dictionary<string, int> stacksBefore = SeedCounts(items);
            ctx.Log(tag + " before: gold " + goldBefore + ", TotalWage " + wage + ", wage reserve (KeepWages " + settings.KeepWages
                + " x TotalWage) " + reserve + ", available gold " + (goldBefore - reserve) + ", food days " + foodDaysBefore
                + ", weight " + party.TotalWeightCarried + " of capacity " + party.InventoryCapacity
                + ", town gold " + town.Town.Gold);
            ctx.Log(tag + " stacks before: " + Describe(stacksBefore));
            if (!foodSurplus && foodDaysBefore >= settings.KeepFoodDays)
            {
                ctx.Log(tag + " NOTE: food days " + foodDaysBefore + " are not below KeepFoodDays " + settings.KeepFoodDays
                    + " although only " + BaseGrainCount + " grain is seeded; the food-poor premise does not hold in this run");
            }
            else if (foodSurplus)
            {
                ctx.Log(tag + " food days " + foodDaysBefore + (foodDaysBefore >= settings.KeepFoodDays ? " are at or above" : " are still below")
                    + " KeepFoodDays " + settings.KeepFoodDays + " with the " + FoodSurplusCount + " x " + items.FoodSurplus.StringId + " surplus");
            }

            InventorySnapshot before = InventorySnapshot.Capture(town);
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
            InventorySnapshot after = InventorySnapshot.Capture(town);
            string log = ModLogFile.ReadSince(logOffset);

            IReadOnlyDictionary<string, int> delta = SnapshotDiff.CountDelta(before.PartyItems, after.PartyItems);
            Dictionary<string, int> stacksAfter = SeedCounts(items);
            int goldAfter = Hero.MainHero.Gold;
            ctx.Log(tag + " after: gold " + goldAfter + " (delta " + (goldAfter - goldBefore) + "), TotalWage " + party.TotalWage
                + ", food days " + party.GetNumDaysForFoodToLast() + " (before " + foodDaysBefore + ")"
                + ", town gold " + town.Town.Gold + " (delta " + (town.Town.Gold - before.TownGold) + ")");
            ctx.Log(tag + " stacks after: " + Describe(stacksAfter));
            ctx.Log(tag + " party delta (sold -, bought +): " + DeltaText.Describe(delta));
            Match summary = SummaryLine.Match(log);
            ctx.Log(tag + " mod summary line: " + (summary.Success ? summary.Value.Trim() : "none"));

            foreach (KeyValuePair<string, ItemObject> seed in items.All())
            {
                LogVerdicts(ctx, tag, seed.Key, seed.Value, log);
            }

            ctx.Check(tag + ".run-completed", opened && closed, "scenario ran through (screen opened and closed; the mod's decisions are only logged)",
                "opened " + opened + ", closed " + closed + ", gold " + goldBefore + " -> " + goldAfter);
            completed(opened && closed);
        }

        // Verdict lines of every pass over this stack: the block that starts at "Found by key: <name> == <key>" and
        // ends at the next such line or section marker.
        private static void LogVerdicts(IScenarioContext ctx, string tag, string role, ItemObject item, string log)
        {
            string key = StackKey.Of(item.StringId, null, false);
            string[] lines = log.Split('\n');
            int blocks = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].IndexOf(FoundByKey, StringComparison.Ordinal) < 0 || !lines[i].TrimEnd().EndsWith("== " + key, StringComparison.Ordinal))
                {
                    continue;
                }

                blocks++;
                ctx.Log(tag + " verdict [" + role + " " + item.StringId + "] block " + blocks + ":");
                int shown = 0;
                for (int j = i + 1; j < lines.Length && shown < MaxBlockLines; j++)
                {
                    string line = lines[j].Trim();
                    if (line.IndexOf(FoundByKey, StringComparison.Ordinal) >= 0 || line.StartsWith("#####", StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (line.Length > 0)
                    {
                        ctx.Log("    " + (line.Length > MaxLineLength ? line.Substring(0, MaxLineLength) + "..." : line));
                        shown++;
                    }
                }
            }

            if (blocks == 0)
            {
                ctx.Log(tag + " verdict [" + role + " " + item.StringId + "]: no '" + FoundByKey + "' block for key " + key + " in the run's log");
            }
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        private static void ResetTown(Settlement town, ItemRoster market, ItemRoster stash, int gold)
        {
            town.ItemRoster.Clear();
            town.ItemRoster.Add(market);
            town.Stash.Clear();
            town.Stash.Add(stash);
            town.Town.ChangeGold(gold - town.Town.Gold);
        }

        private static void Seed(IScenarioContext ctx, int gold, bool foodSurplus, Settlement town, SeedItems items, PurchaseRecords records)
        {
            ItemRoster cargo = MobileParty.MainParty.ItemRoster;

            // Everything but animals out (they carry the cargo quota): food from the savegame would hide the low food days.
            var goods = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < cargo.Count; i++)
            {
                ItemRosterElement element = cargo.GetElementCopyAtIndex(i);
                if (element.EquipmentElement.Item != null && !element.EquipmentElement.Item.IsAnimal)
                {
                    goods.Add(new KeyValuePair<EquipmentElement, int>(element.EquipmentElement, element.Amount));
                }
            }
            foreach (KeyValuePair<EquipmentElement, int> good in goods)
            {
                cargo.AddToCounts(good.Key, -good.Value);
            }

            Hero.MainHero.ChangeHeroGold(gold - Hero.MainHero.Gold);

            cargo.AddToCounts(items.Grain, BaseGrainCount);
            if (foodSurplus)
            {
                cargo.AddToCounts(items.FoodSurplus, FoodSurplusCount);
            }
            cargo.AddToCounts(items.LossGood, TradeGoodCount);
            cargo.AddToCounts(items.GainGood, TradeGoodCount);
            foreach (ItemObject loot in items.Loot)
            {
                cargo.AddToCounts(loot, LootCount);
                records.Put(loot, null);
            }

            int lossPrice = LocalPrice(town, items.LossGood);
            int gainPrice = LocalPrice(town, items.GainGood);
            int lossAverage = lossPrice + Math.Max(10, lossPrice / 2);
            int gainAverage = Math.Max(1, gainPrice / 2);
            records.Set(items.LossGood, lossAverage, RecordCount);
            records.Set(items.GainGood, gainAverage, RecordCount);
            ctx.Log("seeded: " + items.LossGood.StringId + " local price " + lossPrice + ", purchase record average " + lossAverage
                + " (above); " + items.GainGood.StringId + " local price " + gainPrice + ", purchase record average " + gainAverage
                + " (below); no records for " + string.Join(", ", items.Loot.Select(l => l.StringId)));
        }

        private static int LocalPrice(Settlement town, ItemObject item)
        {
            return town.Town.GetItemPrice(new EquipmentElement(item), MobileParty.MainParty, true);
        }

        private static Dictionary<string, int> SeedCounts(SeedItems items)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            ItemRoster cargo = MobileParty.MainParty.ItemRoster;
            foreach (KeyValuePair<string, ItemObject> seed in items.All())
            {
                int sum = 0;
                for (int i = 0; i < cargo.Count; i++)
                {
                    ItemRosterElement element = cargo.GetElementCopyAtIndex(i);
                    if (element.EquipmentElement.Item == seed.Value)
                    {
                        sum += element.Amount;
                    }
                }
                counts[seed.Key + ":" + seed.Value.StringId] = sum;
            }
            return counts;
        }

        private static string Describe(Dictionary<string, int> counts)
        {
            return string.Join(", ", counts.Select(p => p.Key + "=" + p.Value));
        }

        private sealed class SeedItems
        {
            public ItemObject Grain;
            public ItemObject FoodSurplus;
            public ItemObject LossGood;
            public ItemObject GainGood;
            public List<ItemObject> Loot = new List<ItemObject>();
            public string Missing;

            public IEnumerable<KeyValuePair<string, ItemObject>> All()
            {
                yield return new KeyValuePair<string, ItemObject>("grain", Grain);
                yield return new KeyValuePair<string, ItemObject>("food-surplus", FoodSurplus);
                yield return new KeyValuePair<string, ItemObject>("above-record", LossGood);
                yield return new KeyValuePair<string, ItemObject>("below-record", GainGood);
                foreach (ItemObject loot in Loot)
                {
                    yield return new KeyValuePair<string, ItemObject>("loot-" + loot.ItemType, loot);
                }
            }

            public string Describe()
            {
                return string.Join(", ", All().Select(p => p.Key + "=" + p.Value.StringId + " (tier " + p.Value.Tier + ", value " + p.Value.Value + ")"));
            }

            public static SeedItems Pick()
            {
                var items = new SeedItems();
                items.Grain = Find(new[] { GrainId });
                items.FoodSurplus = Find(FoodSurplusCandidates);
                items.LossGood = Find(LossGoodCandidates);
                items.GainGood = Find(GainGoodCandidates.Where(id => items.LossGood == null || id != items.LossGood.StringId).ToArray());

                foreach (ItemObject.ItemTypeEnum type in new[]
                {
                    ItemObject.ItemTypeEnum.OneHandedWeapon, ItemObject.ItemTypeEnum.Polearm,
                    ItemObject.ItemTypeEnum.BodyArmor, ItemObject.ItemTypeEnum.HeadArmor
                })
                {
                    ItemObject loot = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                        .Where(i => i.ItemType == type && i.Tier <= ItemObject.ItemTiers.Tier2 && i.Value > 0
                            // Vanilla swords and polearms are built from crafting templates (IsCraftedWeapon is true
                            // for them too), so only the player's own smithing is left out (rig job 20261215-150556-d50e).
                            && !i.NotMerchandise && !i.IsCraftedByPlayer)
                        .OrderBy(i => i.StringId, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (loot == null)
                    {
                        items.Missing = "no tier 1/2 item of type " + type;
                        return items;
                    }
                    items.Loot.Add(loot);
                }

                if (items.Grain == null || items.FoodSurplus == null || items.LossGood == null || items.GainGood == null)
                {
                    items.Missing = "grain " + Name(items.Grain) + ", food surplus " + Name(items.FoodSurplus) + ", loss good "
                        + Name(items.LossGood) + ", gain good " + Name(items.GainGood);
                }
                return items;
            }

            private static string Name(ItemObject item)
            {
                return item == null ? "not found" : item.StringId;
            }

            private static ItemObject Find(string[] candidates)
            {
                foreach (string id in candidates)
                {
                    ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(id);
                    if (item != null)
                    {
                        return item;
                    }
                }
                return null;
            }
        }

        /// <summary>The public settable int/bool/dropdown values of the settings page, by property name.</summary>
        private static class SettingsValues
        {
            public static Dictionary<string, object> Read(AutoTraderMcmSettings source)
            {
                var values = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (PropertyInfo p in Properties())
                {
                    object value = p.GetValue(source, null);
                    values[p.Name] = IsDropdown(p) ? (object)DropdownIndex(value) : value;
                }
                return values;
            }

            public static void Write(AutoTraderMcmSettings target, Dictionary<string, object> values)
            {
                foreach (PropertyInfo p in Properties())
                {
                    object value;
                    if (!values.TryGetValue(p.Name, out value))
                    {
                        continue;
                    }

                    if (IsDropdown(p))
                    {
                        object dropdown = p.GetValue(target, null);
                        dropdown.GetType().GetProperty("SelectedIndex").SetValue(dropdown, value, null);
                    }
                    else
                    {
                        p.SetValue(target, value, null);
                    }
                }
            }

            public static string Describe(Dictionary<string, object> saved, Dictionary<string, object> defaults)
            {
                string text = string.Join(", ", defaults.Where(d => !Equals(saved[d.Key], d.Value))
                    .Select(d => d.Key + " " + saved[d.Key] + " -> " + d.Value));
                return text.Length == 0 ? "none" : text;
            }

            private static IEnumerable<PropertyInfo> Properties()
            {
                return typeof(AutoTraderMcmSettings).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                        && (p.PropertyType == typeof(int) || p.PropertyType == typeof(bool) || IsDropdown(p)));
            }

            private static bool IsDropdown(PropertyInfo p)
            {
                return p.PropertyType.IsGenericType && p.PropertyType.Name.StartsWith("Dropdown", StringComparison.Ordinal);
            }

            private static int DropdownIndex(object dropdown)
            {
                return (int)dropdown.GetType().GetProperty("SelectedIndex").GetValue(dropdown, null);
            }
        }
    }
}
