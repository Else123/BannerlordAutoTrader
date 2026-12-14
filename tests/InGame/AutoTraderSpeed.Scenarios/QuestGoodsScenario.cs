using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AutoTrader;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.LogEntries;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.quest-goods: "Protect quest goods" in a real town trade. A scenario-only quest asks for
    /// item X through a private <see cref="ItemObject"/> field, the way vanilla delivery quests do.
    /// Phase A (protection on, quest ongoing): X stays, the control good K is sold, a roster element
    /// flagged IsQuestItem stays, and the log names the quest and prints "Kept for quests:" (AC1, AC4, AC9).
    /// Phase B (protection off, quest ongoing): X is sold (AC6); the IsQuestItem element, which vanilla refuses
    /// to move, stays and the run books nothing for it. Phase C (protection on, quest cancelled,
    /// X refilled): X is sold and no "Kept for quests:" line names it (AC7, AC9).
    /// Phase D (exclusion list): a second scenario-only quest named like the vanilla VillageNeedsToolsIssueQuest
    /// holds K in _requestedTradeGood and X in _exchangeItem; X is sold, K stays, the log says "ignoring".
    /// The quest is started outside the town and cancelled before phase C at the latest in the finally
    /// block, which also removes the journal entries vanilla wrote for it, restores the changed MCM values,
    /// the hero's gold, the party's items and the town's gold, market and stash; the campaign is never saved.
    /// </summary>
    public sealed class QuestGoodsScenario : IScenario
    {
        private const string QuestId = "autotrader_scenario_delivery_quest";
        private const string QuestTitle = "AutoTrader scenario delivery";
        private const float QuestDays = 30f;

        // Phase D quest: scenario-only class that shares its Type.Name with a vanilla quest (see VanillaNames).
        private const string ExchangeQuestId = "autotrader_scenario_exchange_quest";
        private const string ExchangeQuestTitle = "AutoTrader scenario exchange";

        // X and K are both plain non-food trade goods, so the only rule that can keep X while K is sold is the
        // quest rule: neither is a smithing material (AutoTraderHelpers.IsSmithingMaterial lists only charcoal,
        // hardwood, iron ore and ingots), food (no food reserve or per-stack cap) or livestock (no herd policy),
        // and neither is locked in a fresh campaign. Pottery is the good AT-1 already sells; clay is cheap, so the
        // town can pay for every unit. Both are checked against these rules in setup, and phase B (protection
        // off) proves in game that nothing else holds X back.
        private const string RequestedItemId = "pottery";
        private const int RequestedCount = 10;
        private const string ControlItemId = "clay";
        private const int ControlCount = 20;

        // The IsQuestItem element must be an item the party does not carry yet: ItemRoster merges elements by
        // item and modifier only (EquipmentElement.IsEqualTo ignores IsQuestItem), so adding it to an existing
        // stack would not create a flagged element. The first candidate the party lacks is used.
        private static readonly string[] QuestItemCandidates = { "linen", "velvet", "leather", "jewelry" };
        private const int QuestItemCount = 3;

        private const int PlayerGold = 50000;
        private const int MinTownGold = 30000;
        private const int FixedThresholdsIndex = 1;

        // Lowest value of the MCM "Sell threshold (%)" range: every good with a positive price factor passes,
        // so the sale of K (and of X in phases B and C) does not depend on the town's prices.
        private const int SellThreshold = 0;

        // Longer than AutoTrader's 15-tick inventory display refresh: closing earlier breaks Gauntlet.
        private const int ScreenTicks = 30;
        private const int SettleTicks = 5;
        private const double OpenTimeoutSeconds = 10;

        private const string CrashLogMarker = "Something terrible happened";
        private const string KeptMarker = "Kept for quests:";
        private const string QuestFilterMarker = "needed for quest: ";
        private const string QuestItemNote = "quest item";
        private const string ProtectionOffMarker = "[quest] protection is off";
        private const string TransferRejectedMarker = "transfer rejected by the game";

        public string Id => "autotrader.quest-goods";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            TradeBehavior trade = Campaign.Current.GetCampaignBehavior<TradeBehavior>();
            ctx.Check("setup.trade-behavior", trade != null, "TradeBehavior registered", trade != null ? "ok" : "null");

            // The quest type has no SaveableTypeDefiner: a save while it is in QuestManager.Quests would fail.
            // The harness never saves and the rig agent sets AutoSaveInterval=-1; without that, do not start it.
            int autoSaveInterval = Campaign.Current.SaveHandler.AutoSaveInterval;
            ctx.Check("setup.autosave-off", autoSaveInterval == -1, "AutoSaveInterval == -1", autoSaveInterval.ToString());

            ItemObject requested = MBObjectManager.Instance.GetObject<ItemObject>(RequestedItemId);
            ItemObject control = MBObjectManager.Instance.GetObject<ItemObject>(ControlItemId);
            ctx.Check("setup.items", requested != null && control != null, RequestedItemId + " and " + ControlItemId + " exist",
                (requested != null ? "ok" : RequestedItemId + " missing") + ", " + (control != null ? "ok" : ControlItemId + " missing"));
            if (settings == null || trade == null || autoSaveInterval != -1 || requested == null || control == null)
            {
                yield break;
            }

            bool plainGoods = IsPlainTradeGood(requested) && IsPlainTradeGood(control);
            ctx.Check("setup.no-other-rule", plainGoods, "X and K: trade good, no food, no livestock, no smithing material",
                Describe(requested) + "; " + Describe(control));

            ItemRoster party = MobileParty.MainParty.ItemRoster;
            ItemObject questItemGoods = QuestItemCandidates
                .Select(id => MBObjectManager.Instance.GetObject<ItemObject>(id))
                .FirstOrDefault(item => item != null && item != requested && item != control && party.FindIndexOfItem(item) < 0);
            ctx.Check("setup.quest-item", questItemGoods != null, "one of " + string.Join("/", QuestItemCandidates) + " not in the party",
                questItemGoods != null ? questItemGoods.StringId : "none free");
            if (!plainGoods || questItemGoods == null)
            {
                yield break;
            }

            // Foreign and at peace, so the warehouse deposit stays out and the town grants trade access.
            Settlement town = TownFixture.FindTown(s => s.OwnerClan != Clan.PlayerClan && TownFixture.IsAtPeaceWithPlayer(s));
            if (town == null)
            {
                throw new InvalidOperationException("no foreign town at peace with the player");
            }

            Hero giver = PickQuestGiver(town);
            if (giver == null)
            {
                throw new InvalidOperationException("no living, untracked notable or owner in " + town.StringId + " to give the quest");
            }

            ctx.Log("trade town " + town.StringId + " (gold " + town.Town.Gold + "), quest giver " + giver.StringId
                + ", X " + requested.StringId + ", K " + control.StringId + ", quest item " + questItemGoods.StringId);
            ctx.Log("mod log " + ModLogFile.Path);

            TradeStateBackup backup = TradeStateBackup.Capture(town);

            int originalPricing = settings.PricingMode.SelectedIndex;
            int originalSell = settings.SellThreshold;
            bool originalDebug = settings.DebugMode;
            bool originalBuyGoods = settings.BuyGoods;
            bool originalSellGoods = settings.SellGoods;
            bool originalProtect = settings.ProtectQuestGoods;
            bool originalNoLoss = settings.NoLossSales;

            ScenarioDeliveryQuest quest = null;
            VanillaNames.VillageNeedsToolsIssueQuest exchangeQuest = null;
            HashSet<LogEntry> logsBefore = null;
            var questItem = new EquipmentElement(questItemGoods, null, null, true);
            try
            {
                settings.PricingMode.SelectedIndex = FixedThresholdsIndex;
                settings.SellThreshold = SellThreshold;
                settings.DebugMode = true;
                settings.SellGoods = true;
                // No trade-good purchases: X and K are trade goods, so buying could change their counts.
                settings.BuyGoods = false;
                // The scenario expects sales at the threshold price; the loss floor would hold some back.
                settings.NoLossSales = false;
                SetProtection(settings, true);
                ctx.Check("setup.config", AutoTraderConfig.SellThresholdValue == SellThreshold && !AutoTraderConfig.SimpleTradingAI
                        && AutoTraderConfig.DebugMode && AutoTraderConfig.SellGoodsValue && !AutoTraderConfig.BuyGoodsValue
                        && AutoTraderConfig.ProtectQuestGoodsValue,
                    "fixed thresholds, sell " + SellThreshold + ", debug, sell goods, no goods buying, protection on",
                    (AutoTraderConfig.SimpleTradingAI ? "rumours" : "thresholds") + ", sell " + AutoTraderConfig.SellThresholdValue
                        + ", debug " + AutoTraderConfig.DebugMode + ", sell goods " + AutoTraderConfig.SellGoodsValue
                        + ", buy goods " + AutoTraderConfig.BuyGoodsValue + ", protection " + AutoTraderConfig.ProtectQuestGoodsValue);

                Hero.MainHero.ChangeHeroGold(PlayerGold - Hero.MainHero.Gold);
                if (town.Town.Gold < MinTownGold)
                {
                    town.Town.ChangeGold(MinTownGold - town.Town.Gold);
                }

                party.AddToCounts(requested, RequestedCount);
                party.AddToCounts(control, ControlCount);
                party.AddToCounts(questItem, QuestItemCount);
                ctx.Check("setup.quest-item-flagged", CountQuestItems(party, questItemGoods) == QuestItemCount,
                    QuestItemCount + " " + questItemGoods.StringId + " flagged IsQuestItem", CountQuestItems(party, questItemGoods).ToString());

                // Start outside the town: StartQuest calls MapEventHelper.OnConversationEnd, which sets
                // PlayerEncounter.LeaveEncounter while a peaceful encounter is running.
                logsBefore = new HashSet<LogEntry>(Campaign.Current.LogEntryHistory.GameActionLogs);
                quest = new ScenarioDeliveryQuest(QuestId, giver, CampaignTime.DaysFromNow(QuestDays), requested);
                quest.StartQuest();
                bool started = quest.IsOngoing && Campaign.Current.QuestManager.Quests.Contains(quest);
                ctx.Check("quest.started", started, "ongoing and in QuestManager.Quests", quest.IsOngoing ? (started ? "ok" : "not listed") : "not ongoing");
                if (!started)
                {
                    yield break;
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                // Phase A: protection on, quest ongoing.
                int xBefore = Count(party, requested);
                int kBefore = Count(party, control);
                var round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "a", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                int xAfter = Count(party, requested);
                int kAfter = Count(party, control);
                ctx.Check("a.requested-kept", xAfter == xBefore, xBefore + " " + requested.StringId, xAfter.ToString());
                ctx.Check("a.control-sold", kAfter < kBefore, "< " + kBefore + " " + control.StringId, kAfter.ToString());
                int flagged = CountQuestItems(party, questItemGoods);
                ctx.Check("a.quest-item-kept", flagged == QuestItemCount, QuestItemCount + " flagged " + questItemGoods.StringId, flagged.ToString());
                CheckContains(ctx, "a.log-protecting", round.Log, "[quest] protecting: " + QuestTitle + " -> item " + requested.StringId);
                CheckContains(ctx, "a.log-filter-quest", round.Log, QuestFilterMarker + QuestTitle);
                // Vanilla InventoryLogic.TransferIsMovementValid refuses to move quest items anyway, so the
                // count alone does not prove the mod; the filter line does.
                CheckContains(ctx, "a.log-filter-quest-item", round.Log, QuestFilterMarker + QuestItemNote);
                List<string> kept = KeptLines(round.Log);
                bool keptNamesX = kept.Count == 1 && kept[0].Contains(requested.Name.ToString())
                    && !kept[0].Contains(control.Name.ToString());
                ctx.Check("a.log-kept", keptNamesX, "one '" + KeptMarker + "' line naming " + requested.Name + ", not " + control.Name,
                    kept.Count == 0 ? "none" : string.Join(" | ", kept));

                // Phase B (AC6): protection off, quest still ongoing. The IsQuestItem element stays in the party:
                // with protection off the mod tries to sell it, and vanilla refuses (TransferIsMovementValid: a
                // quest item without a banner effect; the candidates are plain trade goods). The mod must then
                // book nothing for it.
                SetProtection(settings, false);
                xBefore = Count(party, requested);
                Dictionary<ItemObject, int> unitsBefore = Snapshot(party);
                round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "b", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                xAfter = Count(party, requested);
                ctx.Check("b.quest-ongoing", quest.IsOngoing, "quest still ongoing", quest.IsOngoing ? "ongoing" : "ended");
                ctx.Check("b.requested-sold", xAfter < xBefore, "< " + xBefore + " " + requested.StringId, xAfter.ToString());
                CheckContains(ctx, "b.log-protection-off", round.Log, ProtectionOffMarker);
                CheckAbsent(ctx, "b.log-no-quest-filter", round.Log, QuestFilterMarker);
                CheckAbsent(ctx, "b.log-no-kept", round.Log, KeptMarker);

                // The refused transfer: the element is still there, the mod logged the refusal once (it does
                // not retry the element), and its summary counts only the units that really left the party.
                // The summary, not the hero's gold, is the observation: the gold delta would need the town's
                // prices per unit, while "sold N" must equal the units that vanished from the roster (every
                // unit the mod sells or buys moves through ProcessTransaction). Before the fix the three
                // refused units were booked as sold on top.
                flagged = CountQuestItems(party, questItemGoods);
                ctx.Check("b.quest-item-kept", flagged == QuestItemCount, QuestItemCount + " flagged " + questItemGoods.StringId, flagged.ToString());
                CheckContains(ctx, "b.log-transfer-rejected", round.Log, TransferRejectedMarker);
                int rejections = CountOccurrences(round.Log, TransferRejectedMarker);
                ctx.Check("b.log-rejected-once", rejections == 1, "exactly one '" + TransferRejectedMarker + "' line", rejections.ToString());
                int soldInSummary = SoldUnitsInSummary(round.Log);
                int soldInRoster = UnitsLeft(unitsBefore, party);
                ctx.Check("b.summary-sold-booked", soldInSummary == soldInRoster,
                    "summary 'sold N' == " + soldInRoster + " units that left the party", soldInSummary < 0 ? "no summary line" : soldInSummary.ToString());

                // Removed before phase C, as before: phase C checks the unflagged stacks only.
                party.AddToCounts(questItem, -flagged);

                // Phase C (AC7): protection on, quest ended, X refilled to the phase A amount.
                quest.CompleteQuestWithCancel();
                bool ended = !quest.IsOngoing && !Campaign.Current.QuestManager.Quests.Contains(quest);
                ctx.Check("c.quest-ended", ended, "not ongoing, not in QuestManager.Quests", quest.IsOngoing ? "ongoing" : (ended ? "ok" : "still listed"));
                SetProtection(settings, true);
                int refill = RequestedCount - Count(party, requested);
                if (refill > 0)
                {
                    party.AddToCounts(requested, refill);
                }

                xBefore = Count(party, requested);
                round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "c", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                xAfter = Count(party, requested);
                ctx.Check("c.requested-sold", xAfter < xBefore, "< " + xBefore + " " + requested.StringId, xAfter.ToString());
                CheckAbsent(ctx, "c.log-no-quest-filter", round.Log, QuestFilterMarker + QuestTitle);
                kept = KeptLines(round.Log);
                bool keptX = kept.Any(line => line.Contains(requested.Name.ToString()));
                ctx.Check("c.log-kept-without-x", !keptX, "no '" + KeptMarker + "' line naming " + requested.Name,
                    kept.Count == 0 ? "none" : string.Join(" | ", kept));

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("town.left", outside, "no encounter, party outside any settlement", outside ? "outside" : "still inside");

                // Phase D (exclusion list): a quest whose Type.Name is the vanilla "VillageNeedsToolsIssueQuest"
                // holds K in _requestedTradeGood (a demand) and X in _exchangeItem (a reward, excluded). Protection
                // on: K stays, X is sold, and the log says it ignored the field. Started outside the town, like
                // the first quest.
                SetProtection(settings, true);
                exchangeQuest = new VanillaNames.VillageNeedsToolsIssueQuest(ExchangeQuestId, giver,
                    CampaignTime.DaysFromNow(QuestDays), ExchangeQuestTitle, control, requested);
                exchangeQuest.StartQuest();
                bool startedD = exchangeQuest.IsOngoing && Campaign.Current.QuestManager.Quests.Contains(exchangeQuest);
                ctx.Check("d.quest-started", startedD, "ongoing and in QuestManager.Quests",
                    exchangeQuest.IsOngoing ? (startedD ? "ok" : "not listed") : "not ongoing");
                if (!startedD)
                {
                    yield break;
                }

                if (town.Town.Gold < MinTownGold)
                {
                    town.Town.ChangeGold(MinTownGold - town.Town.Gold);
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                int refillX = RequestedCount - Count(party, requested);
                if (refillX > 0)
                {
                    party.AddToCounts(requested, refillX);
                }

                int refillK = ControlCount - Count(party, control);
                if (refillK > 0)
                {
                    party.AddToCounts(control, refillK);
                }

                xBefore = Count(party, requested);
                kBefore = Count(party, control);
                round = new TradeRound();
                foreach (ScenarioStep step in RunTrade(ctx, trade, "d", round))
                {
                    yield return step;
                }

                if (!round.Completed)
                {
                    yield break;
                }

                xAfter = Count(party, requested);
                kAfter = Count(party, control);
                ctx.Check("d.exchange-item-sold", xAfter < xBefore, "< " + xBefore + " " + requested.StringId, xAfter.ToString());
                ctx.Check("d.requested-good-kept", kAfter == kBefore, kBefore + " " + control.StringId, kAfter.ToString());
                CheckContains(ctx, "d.log-ignoring", round.Log,
                    "[quest] ignoring VillageNeedsToolsIssueQuest._exchangeItem (not a demand)");
                CheckContains(ctx, "d.log-protecting", round.Log, "[quest] protecting: " + ExchangeQuestTitle + " -> item " + control.StringId);
                kept = KeptLines(round.Log);
                bool keptOnlyK = kept.Count == 1 && kept[0].Contains(control.Name.ToString())
                    && !kept[0].Contains(requested.Name.ToString());
                ctx.Check("d.log-kept", keptOnlyK, "one '" + KeptMarker + "' line naming " + control.Name + ", not " + requested.Name,
                    kept.Count == 0 ? "none" : string.Join(" | ", kept));

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("d.town-left", outside, "no encounter, party outside any settlement", outside ? "outside" : "still inside");
            }
            finally
            {
                // The quests first: nothing may keep a reference to the unregistered quest types.
                EndQuest(ctx, exchangeQuest, giver, logsBefore, "cleanup.exchange-quest-gone");
                EndQuest(ctx, quest, giver, logsBefore, "cleanup.quest-gone");

                settings.PricingMode.SelectedIndex = originalPricing;
                settings.SellThreshold = originalSell;
                settings.DebugMode = originalDebug;
                settings.BuyGoods = originalBuyGoods;
                settings.SellGoods = originalSellGoods;
                settings.ProtectQuestGoods = originalProtect;
                settings.NoLossSales = originalNoLoss;
                AutoTraderMcmSettings.Apply();

                // Cancel an open screen first: Cancel resets the rosters to its own backup.
                TownFixture.LeaveTownNow();
                backup.RestoreAndCheck(ctx);
            }
        }

        /// <summary>Outcome of one trade run; <see cref="Completed"/> is false when the screen did not open or close.</summary>
        private sealed class TradeRound
        {
            public bool Completed;
            public string Log = string.Empty;
        }

        // One AutoTrader run through TradeBehavior directly (AT-1 covers the menu wiring), closed with Done.
        private static IEnumerable<ScenarioStep> RunTrade(IScenarioContext ctx, TradeBehavior trade, string phase, TradeRound round)
        {
            long logOffset = ModLogFile.Length();
            trade.AutoTradeGoodsConsequence(null);

            // A crash in PerformAutoTrade means the screen never opens; stop waiting as soon as it is logged.
            yield return ScenarioStep.Until(() => ScreenFixture.IsInventoryOpen || HasCrashSince(logOffset), OpenTimeoutSeconds,
                phase + ": inventory screen open or '" + CrashLogMarker + "' logged");

            bool crashed = HasCrashSince(logOffset);
            ctx.Check(phase + ".no-crash", !crashed, "no '" + CrashLogMarker + "'", crashed ? "found" : "none");
            bool opened = ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-opened", opened, "inventory state active", opened ? "open" : "not open");
            if (!opened)
            {
                yield break;
            }

            yield return ScenarioStep.Ticks(ScreenTicks);

            foreach (ScenarioStep step in ScreenFixture.CloseInventory(false))
            {
                yield return step;
            }

            bool closed = !ScreenFixture.IsInventoryOpen;
            ctx.Check(phase + ".screen-closed", closed, "no inventory state", closed ? "closed" : "still open");
            if (!closed)
            {
                yield break;
            }

            // Let the town menu come back before the next run opens a screen again.
            yield return ScenarioStep.Ticks(SettleTicks);
            ctx.Log(phase + ": back on menu '" + CurrentMenuId() + "'");

            round.Log = ModLogFile.ReadSince(logOffset);
            round.Completed = true;
        }

        /// <summary>
        /// Cancels the quest if it still runs and removes the log entries vanilla wrote for it
        /// (JournalLogsCampaignBehavior: a JournalLogEntry plus IssueQuestStartLogEntry / IssueQuestLogEntry for
        /// the giver). Those hold only string ids and the giver, no reference to the quest object, but would
        /// otherwise stay in the quest journal of this session. Never throws.
        /// </summary>
        internal static void EndQuest(IScenarioContext ctx, QuestBase quest, Hero giver, HashSet<LogEntry> logsBefore, string checkName)
        {
            if (quest == null)
            {
                return;
            }

            try
            {
                if (quest.IsOngoing)
                {
                    quest.CompleteQuestWithCancel();
                }

                int removed = 0;
                if (logsBefore != null)
                {
                    // GameActionLogs is the history's own MBList (MBReadOnlyList<T> derives from List<T>).
                    var logs = (List<LogEntry>)Campaign.Current.LogEntryHistory.GameActionLogs;
                    removed = logs.RemoveAll(log => !logsBefore.Contains(log) && IsQuestLog(log, quest, giver));
                }

                QuestManager manager = Campaign.Current.QuestManager;
                bool gone = !manager.Quests.Contains(quest) && !manager.TrackedObjects.Values.Any(list => list.Contains(quest));
                ctx.Check(checkName, gone, "quest not in QuestManager.Quests or TrackedObjects",
                    (gone ? "ok" : "still referenced") + ", " + removed + " journal log entries removed");
            }
            catch (Exception e)
            {
                ctx.Check(checkName, false, "quest cancelled and its log entries removed", e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool IsQuestLog(LogEntry log, QuestBase quest, Hero giver)
        {
            var journal = log as JournalLogEntry;
            if (journal != null)
            {
                return journal.IsRelatedTo(quest);
            }

            var start = log as IssueQuestStartLogEntry;
            if (start != null)
            {
                return start.IssueGiver == giver;
            }

            var end = log as IssueQuestLogEntry;
            return end != null && end.IssueGiver == giver;
        }

        // A living notable of the trade town (deterministic for a fixed seed), else the owner clan's leader.
        // Not one that a quest already tracks: AfterFinalize removes the tracked object and its map tracker.
        internal static Hero PickQuestGiver(Settlement town)
        {
            QuestManager manager = Campaign.Current.QuestManager;
            Func<Hero, bool> usable = h => h != null && h.IsAlive && !manager.TrackedObjects.ContainsKey(h);
            Hero notable = town.Notables.FirstOrDefault(usable);
            if (notable != null)
            {
                return notable;
            }

            Hero leader = town.OwnerClan != null ? town.OwnerClan.Leader : null;
            return usable(leader) ? leader : null;
        }

        private static void SetProtection(AutoTraderMcmSettings settings, bool on)
        {
            settings.ProtectQuestGoods = on;
            AutoTraderMcmSettings.Apply();
        }

        private static bool IsPlainTradeGood(ItemObject item)
        {
            return AutoTraderHelpers.IsTradeGood(item) && !AutoTraderHelpers.IsConsumable(item)
                && !AutoTraderHelpers.IsLivestock(item) && !AutoTraderHelpers.IsSmithingMaterial(item)
                && !AutoTraderHelpers.IsHorse(item) && !AutoTraderHelpers.IsWeapon(item) && !AutoTraderHelpers.IsArmor(item);
        }

        private static string Describe(ItemObject item)
        {
            return item.StringId + ": trade " + AutoTraderHelpers.IsTradeGood(item) + ", food " + AutoTraderHelpers.IsConsumable(item)
                + ", livestock " + AutoTraderHelpers.IsLivestock(item) + ", smithing " + AutoTraderHelpers.IsSmithingMaterial(item);
        }

        // Units of the item in all stacks (any modifier), quest-flagged ones excluded.
        private static int Count(ItemRoster roster, ItemObject item)
        {
            int total = 0;
            foreach (ItemRosterElement element in roster)
            {
                if (element.EquipmentElement.Item == item && !element.EquipmentElement.IsQuestItem)
                {
                    total += element.Amount;
                }
            }

            return total;
        }

        // Units per item over all unflagged stacks.
        private static Dictionary<ItemObject, int> Snapshot(ItemRoster roster)
        {
            var units = new Dictionary<ItemObject, int>();
            foreach (ItemRosterElement element in roster)
            {
                ItemObject item = element.EquipmentElement.Item;
                if (item != null && !element.EquipmentElement.IsQuestItem)
                {
                    int known;
                    units.TryGetValue(item, out known);
                    units[item] = known + element.Amount;
                }
            }

            return units;
        }

        // Units that left the party since the snapshot. A good the run sold is never bought in the same run
        // (and the reverse), so summing only the decreases counts exactly the sold units.
        private static int UnitsLeft(Dictionary<ItemObject, int> before, ItemRoster roster)
        {
            Dictionary<ItemObject, int> after = Snapshot(roster);
            int left = 0;
            foreach (KeyValuePair<ItemObject, int> entry in before)
            {
                int now;
                after.TryGetValue(entry.Key, out now);
                if (entry.Value > now)
                {
                    left += entry.Value - now;
                }
            }

            return left;
        }

        // "sold N" of the run's summary line ("AutoTrader: sold N, bought M items, net G gold."); -1 if absent.
        private static int SoldUnitsInSummary(string log)
        {
            Match match = Regex.Match(log, @"AutoTrader: sold (\d+), bought \d+ items");
            return match.Success ? int.Parse(match.Groups[1].Value) : -1;
        }

        private static int CountOccurrences(string log, string text)
        {
            int count = 0;
            int index = log.IndexOf(text, StringComparison.Ordinal);
            while (index >= 0)
            {
                count++;
                index = log.IndexOf(text, index + text.Length, StringComparison.Ordinal);
            }

            return count;
        }

        private static int CountQuestItems(ItemRoster roster, ItemObject item)
        {
            int total = 0;
            foreach (ItemRosterElement element in roster)
            {
                if (element.EquipmentElement.Item == item && element.EquipmentElement.IsQuestItem)
                {
                    total += element.Amount;
                }
            }

            return total;
        }

        private static List<string> KeptLines(string log)
        {
            return log.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.IndexOf(KeptMarker, StringComparison.Ordinal) >= 0)
                .ToList();
        }

        private static void CheckContains(IScenarioContext ctx, string name, string log, string text)
        {
            bool found = log.IndexOf(text, StringComparison.Ordinal) >= 0;
            ctx.Check(name, found, "'" + text + "' in the run's log lines", found ? "found" : "missing");
        }

        private static void CheckAbsent(IScenarioContext ctx, string name, string log, string text)
        {
            bool found = log.IndexOf(text, StringComparison.Ordinal) >= 0;
            ctx.Check(name, !found, "no '" + text + "' in the run's log lines", found ? "found" : "none");
        }

        private static bool HasCrashSince(long logOffset)
        {
            return ModLogFile.ReadSince(logOffset).IndexOf(CrashLogMarker, StringComparison.Ordinal) >= 0;
        }

        private static string CurrentMenuId()
        {
            var context = Campaign.Current.CurrentMenuContext;
            return context == null || context.GameMenu == null ? "(none)" : context.GameMenu.StringId;
        }

        /// <summary>
        /// Scenario-only delivery quest: it asks for one item through a private ItemObject field, as vanilla
        /// delivery quests do, and has no dialogs, tasks, events or ticks. It has no SaveableTypeDefiner, so it
        /// must never be in QuestManager.Quests while the game saves (see setup.autosave-off).
        /// </summary>
        internal sealed class ScenarioDeliveryQuest : QuestBase
        {
            // Read by AutoTraderLogicConnector.ReadQuestDemands through reflection.
            private ItemObject _requestedItem;

            public ScenarioDeliveryQuest(string questId, Hero questGiver, CampaignTime duration, ItemObject requestedItem)
                : base(questId, questGiver, duration, 0)
            {
                _requestedItem = requestedItem;
            }

            public override TextObject Title => new TextObject(QuestTitle);

            public override bool IsRemainingTimeHidden => true;

            protected override void SetDialogs()
            {
            }

            protected override void InitializeQuestOnGameLoad()
            {
            }
        }
    }
}

// Own namespace on purpose: AutoTrader keys the exclusion list on Type.Name only, so this scenario-only
// class stands in for the vanilla quest of the same name without touching the game's own type.
namespace AutoTraderSpeed.Scenarios.VanillaNames
{
    /// <summary>
    /// Scenario-only quest named like the vanilla one: _requestedTradeGood is a demand, _exchangeItem is a
    /// reward the exclusion list skips. No dialogs, tasks or ticks; no SaveableTypeDefiner, so it must never
    /// be in QuestManager.Quests while the game saves.
    /// </summary>
    internal sealed class VillageNeedsToolsIssueQuest : QuestBase
    {
        private readonly string _title;

        // Read by AutoTraderLogicConnector.ReadQuestDemands through reflection.
        private ItemObject _requestedTradeGood;
        private ItemObject _exchangeItem;

        public VillageNeedsToolsIssueQuest(string questId, Hero questGiver, CampaignTime duration, string title,
            ItemObject requestedTradeGood, ItemObject exchangeItem)
            : base(questId, questGiver, duration, 0)
        {
            _title = title;
            _requestedTradeGood = requestedTradeGood;
            _exchangeItem = exchangeItem;
        }

        public override TextObject Title => new TextObject(_title);

        public override bool IsRemainingTimeHidden => true;

        protected override void SetDialogs()
        {
        }

        protected override void InitializeQuestOnGameLoad()
        {
        }
    }
}
