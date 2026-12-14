# AutoTraderSpeed - Quest goods protection

Legend for vanilla claims: `[V-SRC]` read in the decompiled v1.5.7 source, `[A]` assumption,
`[OPEN]` must be checked before the step that depends on it.

## Problem

A trade run sells everything the sell rules allow, including goods the player is currently
collecting for a quest ("bring 40 grain to the headman", "deliver 5 horses to the lord"). The mod
has no notion of quests at all; the only protection is the manual inventory lock, which the player
has to remember per quest. Goods needed by a running quest must never be sold or moved into the
warehouse by the mod, without the player configuring anything.

## Kontext

- `AutoTrader/src/Trading/ItemFilter.cs:73` - `ItemFilter.IsFiltered`, the engine-free gate every
  item passes first; the lock rule sits at `:81`.
- `AutoTrader/src/AutoTraderLogicConnector.Items.cs:172` - `IsItemFiltered` builds `FilterItem` /
  `FilterSettings` from the current roster element and calls the gate.
- `AutoTrader/src/AutoTraderLogic.cs:217-261` - `Sell()`: the single sell loop; a filtered item is
  skipped at `:230` before any sell rule runs.
- `AutoTrader/src/AutoTraderLogic.cs:393-453` - `DepositUnsoldGoods()` only stores names from
  `_goldBlockedItems` / `_priceBlockedItems` (since the stack-key fix: `_goldBlockedStacks` /
  `_priceBlockedStacks`). Both lists are filled behind the filter, so an item the filter rejects
  can never reach the warehouse (`DepositItemToStash`, `AutoTraderLogicConnector.Warehouse.cs:50`).
  With protection switched off the filter lets a quest-flagged stack through; `DepositItemToStash`
  therefore refuses quest-flagged stacks itself.
- `AutoTrader/src/AutoTraderLogicConnector.cs:85` - `InitInventory()`, called once per trade run
  (`AutoTraderLogic.cs:94`).
- `AutoTrader/src/AutoTraderHelpers.cs:46` - `PrintDebugMessage` writes to `AutoTrader.log` only
  while `DebugMode` is on; `PrintMessage` (`:40`) always writes and shows on screen.
- `AutoTrader/src/AutoTraderMcmSettings.cs:45` - group `"3. Goods & Equipment"`; `Apply()` at `:300`.
- Tests: `tests/SpeedTradingTests` (xUnit, net10.0, compiles the engine-free files directly,
  `SpeedTradingTests.csproj:27-29`); in-game scenarios in
  `tests/InGame/AutoTraderSpeed.Scenarios` (discovered by reflection, `TownTradeScenario.cs` is the
  pattern).

Vanilla v1.5.7 `[V-SRC]` (`TaleWorlds.CampaignSystem.dll`, quest classes are nested in their
`*IssueBehavior`):

| Quest | Demanded item | Where the item lives |
|---|---|---|
| `HeadmanNeedsGrainIssueQuest` | grain | hard-coded `DefaultItems.Grain`, no field |
| `ArmyNeedsSuppliesIssueQuest` | grain (required), wine and livestock (optional) | hard-coded / `GetObject("wine")` / `HorseComponent.IsLiveStock`, no field |
| `GangLeaderNeedsWeaponsIssueQuest` | weapons of one class | field `_requestedWeaponClass` (`WeaponClass`) |
| `VillageNeedsToolsIssueQuest` | variable | field `_requestedTradeGood` (`ItemObject`) |
| `VillageNeedsCraftingMaterialsIssueQuest` | variable | field `_requestedItem` |
| `HeadmanVillageNeedsDraughtAnimalsIssueQuest` | animal | field `_requestedAnimal` |
| `HeadmanNeedsToDeliverAHerdIssueQuest` | livestock | field `_herdTypeToDeliver` |
| `LordNeedsHorsesIssueQuest` | mount | field `_mountObjectToBeDelivered` |
| `ArtisanOverpricedGoodsIssueQuest` | variable | field `_requestedTradeGood` |
| `ArtisanCantSellProductsAtAFairPriceIssueQuest` | goods handed over for delivery | field `_rawMaterialsToBeDelivered` |
| `LandLordTheArtOfTheTradeIssueQuest` | goods handed over to be sold at a profit | field `_selectedItemObject` |

- `QuestBase` has no item member and `JournalLog` carries no item reference: there is **no public
  API** for "this quest needs item X".
- `QuestManager.Quests` (`MBReadOnlyList<QuestBase>`) and `QuestBase.IsOngoing` are public.
- `DefaultItems.Grain` has StringId `"grain"`; the army quest resolves `"wine"` by id.
- The weapon quest matches on `item.WeaponComponent.PrimaryWeapon.WeaponClass`.
- Story items carry `EquipmentElement.IsQuestItem` (dragon banner pieces).
- Not inspected field by field: StoryMode and NavalDLC quests (grep for player-inventory access
  found no item demand).

## Ansatz + Architektur

**Decision: generic scan plus a two-entry table (variant A).** Once per trade run the connector
walks the ongoing quests and collects what they demand; the engine-free filter then keeps matching
items out of the sell path.

Sources of a demand, in the connector:

1. Every instance field of type `ItemObject` on the quest object (walking base types up to
   `QuestBase`) -> demand for that item id.
2. Every instance field of type `WeaponClass` -> demand for that weapon class.
3. A table keyed by the quest's type name for the two quests that hard-code their goods:
   `HeadmanNeedsGrainIssueQuest` -> grain; `ArmyNeedsSuppliesIssueQuest` -> grain, wine, any livestock.
4. `EquipmentElement.IsQuestItem` on the roster element itself -> always protected.

Rejected alternatives:

- **One adapter per quest type reading named fields** - would allow protecting only the demanded
  amount, but needs 11 adapters, breaks on every field rename and misses quests from other mods.
- **Matching quest title / journal text** - localized, inflected, false hits.
- **The Redux approach as is** (reflection plus `itemid` string heuristic plus three hard-coded
  types plus a fixed weapon-class set) - same idea; this design drops the string heuristic and
  reads the weapon class from the quest instead of a fixed set.

Design decisions:

- **D1 - the whole stack is protected, not just the demanded amount.** Amounts live in 10+
  differently named private fields, some quests count partial deliveries, some demand a group
  (livestock, weapon class). Cost is bounded by the quest duration (18-30 days in vanilla).
- **D2 - optional demands are protected too.** While the army supply quest runs, wine and all
  livestock stay unsold.
- **D3 - one on-screen line per run when something was held back** (`Kept for quests: Grain,
  Sheep`). Without it the player sees unsold goods and no reason, because the per-item reason only
  reaches the log in debug mode.
- **D4 - MCM switch "Protect quest goods", default on.** It is the kill switch if a game update or
  another mod's quest produces false hits.
- **Buying is untouched.** The filter rule applies to selling only.

Known false positives: superseded by `SPEC-QUEST-EXCLUSIONS.md`. The three non-demand fields
(`VillageNeedsToolsIssueQuest._exchangeItem`, `GangLeaderNeedsToOffloadStolenGoodsIssueQuest.
_stolenTradeGood`, `LandLordTheArtOfTheTradeIssueQuest._selectedItemObject`) are excluded by quest type
and field name. Every other quest good is still protected as a whole stack, not only the demanded amount.

Cut between the layers:

```csharp
// AutoTrader/src/Trading/QuestDemands.cs - engine-free
public enum QuestDemandKind { Item, AnyLivestock, WeaponClass }

public readonly struct QuestDemand
{
    public QuestDemand(QuestDemandKind kind, string key, string questTitle);
}

public sealed class QuestDemands
{
    public static readonly QuestDemands None;
    public QuestDemands(IEnumerable<QuestDemand> demands);
    public bool TryMatch(string itemId, bool isLivestock, string weaponClass, out string questTitle);
    public static IEnumerable<QuestDemand> Implicit(string questTypeName, string questTitle);
    public string Describe();
}
```

- `ItemFilter.cs`: `FilterItem` gets an optional last constructor parameter
  `string neededForQuest = null`; right after the lock rule:
  `if (!isBuying && item.NeededForQuest != null)` -> filtered, reason
  `"needed for quest: <title>"`.
- `AutoTraderLogicConnector.Quests.cs` (new partial): `RefreshQuestDemands()` builds the
  `QuestDemands` (sources 1-3, one `try/catch` per quest, `QuestDemands.None` when the option is
  off); `GetQuestNeed(ItemRosterElement)` checks `IsQuestItem` first, then `TryMatch`; it also
  remembers the names of items it held back for the on-screen line.
- `InitInventory()` calls `RefreshQuestDemands()`; `IsItemFiltered` passes `GetQuestNeed(...)` into
  `FilterItem`.
- No Harmony patch, nothing in the savegame, no new GameModel.

## Scope

In:

- Quest demand detection (sources 1-4) and the sell-side filter rule.
- Warehouse deposit is covered through the same rule (no separate code).
- MCM option, debug log line per run (`[quest] protecting: ...`), on-screen line (D3).
- Unit tests and one in-game scenario.

Out of scope:

- Protecting only the demanded amount (follow-up, needs per-quest adapters).
- Buying goods for quests, or avoiding the purchase of protected goods for resale.
- Quests from other mods that reference items by string id or category.
- Consignment sales from the warehouse (goods there were stored before the quest).
- The open question whether `ProcessTransaction` books gold when `InventoryLogic` rejects a
  transfer (separate ticket if confirmed).
- No sale below purchase price, buy ranking (next slices of T-0577).

Files: 10 production (2 new), 5 test (2 new). Above the ~10 target because six of them are
one- or two-line touches; no sensible split.

## Akzeptanzkriterien

- [x] AC1 An item referenced by an `ItemObject` field of an ongoing quest is neither sold nor
      stored in the warehouse; the debug log names the quest.
      (unit tests `QuestDemandsTests.TryMatch_ItemDemand_MatchesSameId`, `ItemFilterTests.Sell_NeededForQuest_IsFiltered`,
      `Sell_NeededForQuest_ReasonNamesQuest`; in-game scenario `autotrader.quest-goods` phase A, job
      `20261214-044529-7434`: `a.requested-kept`, `a.control-sold`, `a.log-protecting`, `a.log-filter-quest`)
      (not stored: in-game scenario `autotrader.warehouse-storage`, job `20261214-052222-7a3e`, player-owned town with 0 gold and
      warehouse mode "store what the merchant cannot afford", quest demanding `pottery` ongoing: the control good is stored
      (`a.control-stored`: 20 clay added to the stash, `a.control-left-party`, `a.log-stored`: `[warehouse] stored 20x Clay`), so the
      deposit path was live; `a.demanded-in-party` (10 pottery stay), `a.demanded-not-stored` (0 added to the stash),
      `a.log-demanded-protected` (`needed for quest: AutoTrader scenario delivery`), `a.log-no-store-demanded`; and with the
      party over its cargo quota, when the deposit also takes held goods (`b.held-stored`): `b.demanded-kept`)
- [x] AC2 With `HeadmanNeedsGrainIssueQuest` ongoing, grain is kept; with
      `ArmyNeedsSuppliesIssueQuest` ongoing, grain, wine and all livestock are kept.
      (unit tests `QuestDemandsTests.Implicit_HeadmanNeedsGrain_DemandsGrain`,
      `Implicit_ArmyNeedsSupplies_DemandsGrainWineLivestock`, `TryMatch_AnyLivestock_MatchesLivestockOnly`;
      unit tests only, the rig has no such quest)
- [x] AC3 With a weapon-class demand, weapons of that class are kept, other weapons are not.
      (unit tests `QuestDemandsTests.TryMatch_WeaponClass_MatchesClass`, `TryMatch_WeaponClass_NullWeaponClassMatchesNothing`;
      unit tests only)
- [x] AC4 Roster elements flagged `IsQuestItem` are never sold or stored.
      (in-game, job `20261214-044529-7434`: `setup.quest-item-flagged`, `a.quest-item-kept`, `b.quest-item-kept`:
      3 flagged linen stay in the party, also with protection off)
      (stored: in-game scenario `autotrader.warehouse-storage`, job `20261214-052222-7a3e`, same set-up as AC1 with the
      deposit live: `setup.quest-item-flagged`, `a.quest-item-in-party` (3 flagged linen stay), `a.quest-item-not-stored`
      (0 added to the stash), `a.log-quest-item-protected` (`needed for quest: quest item`), `a.log-no-store-quest-item`,
      and over the cargo quota: `b.quest-item-kept`)
- [x] AC5 Buying behaves exactly as before (same decisions with and without an ongoing quest).
      (unit tests `ItemFilterTests.Buy_NeededForQuest_IsNotFiltered`; the quest need is evaluated on the sell side
      only; not exercised in game, the scenario runs with goods buying off)
- [x] AC6 With "Protect quest goods" off, the run behaves exactly as before.
      (in-game phase B, job `20261214-044529-7434`: `b.requested-sold`, `b.log-protection-off`,
      `b.log-no-quest-filter`, `b.log-no-kept`, `b.summary-sold-booked`)
- [x] AC7 After the quest has ended, the goods are sold again in the next run.
      (in-game phase C, job `20261214-044529-7434`: `c.quest-ended`, `c.requested-sold`,
      `c.log-no-quest-filter`, `c.log-kept-without-x`)
- [x] AC8 A quest that throws while being inspected does not abort the run; the other quests are
      still honoured.
      (unit tests `QuestDemandsTests.Collect_ReaderThrows_OtherQuestsStillHonoured`, `Collect_ReaderThrows_ReportsTheError`;
      unit tests only)
- [x] AC9 When goods were held back, the run prints one line `Kept for quests: ...`; when nothing
      was held back, it prints none.
      (in-game, job `20261214-044529-7434`: `a.log-kept` (`Kept for quests: Pottery, Linen`), `d.log-kept`,
      `b.log-no-kept`, `c.log-kept-without-x`; unit tests `ItemFilterTests.IsKeptOnlyForQuest_*`)
- [x] AC10 No Harmony patch, no savegame data, all existing unit tests stay green.
      (unit tests 230 passed, 2 skipped on `556864e`; grep of `AutoTrader/src` for Harmony, `SaveableTypeDefiner`
      and `SyncData` finds nothing in the quest files, only the existing `SyncData` of `AutoTraderBehavior` and
      `WarehouseBehavior`)

## Umsetzungs-Schritte (TODOs)

1. [P] haengt ab von: - | betrifft: `tests/SpeedTradingTests/QuestDemandsTests.cs` (new),
   `tests/SpeedTradingTests/SpeedTradingTests.csproj`, `AutoTrader/src/Trading/QuestDemands.cs` (new) |
   Tests first (red): `TryMatch_ItemDemand_MatchesSameId`, `TryMatch_ItemDemand_IgnoresOtherId`,
   `TryMatch_AnyLivestock_MatchesLivestockOnly`, `TryMatch_WeaponClass_MatchesClass`,
   `None_MatchesNothing`, `Implicit_HeadmanNeedsGrain_DemandsGrain`,
   `Implicit_ArmyNeedsSupplies_DemandsGrainWineLivestock`, `Implicit_UnknownType_Empty`,
   `Describe_ListsQuestTitles`. Then implement `QuestDemands` as cut above and add the
   `<Compile Include>` to the test csproj.
2. [P] haengt ab von: - | betrifft: `tests/SpeedTradingTests/ItemFilterTests.cs`,
   `AutoTrader/src/Trading/ItemFilter.cs` | Tests first: `Sell_NeededForQuest_IsFiltered`,
   `Buy_NeededForQuest_IsNotFiltered`, `Sell_NeededForQuest_ReasonNamesQuest`. Then add
   `NeededForQuest` to `FilterItem` (optional last ctor parameter) and the rule after the lock rule.
3. [P] haengt ab von: - | betrifft: `AutoTrader/src/AutoTraderConfig.cs`,
   `AutoTrader/src/AutoTraderMcmSettings.cs` | Add `ProtectQuestGoodsValue` (default `true`), the
   MCM bool "Protect quest goods" in `GoodsGroup` with a hint text, and the line in `Apply()`.
   Check the four presets: the option stays on in all of them.
4. [S] haengt ab von: 1,2,3 | betrifft: `AutoTrader/src/AutoTraderLogicConnector.Quests.cs` (new),
   `AutoTrader/src/AutoTraderLogicConnector.Items.cs`, `AutoTrader/src/AutoTraderLogicConnector.cs`,
   `AutoTrader/src/AutoTrader.csproj` | Implement `RefreshQuestDemands()` and `GetQuestNeed(...)`;
   call the refresh from `InitInventory()`; pass the need into `FilterItem` in `IsItemFiltered`;
   write the `[quest] protecting: ...` debug line; add both new files to the csproj.
5. [S] haengt ab von: 4 | betrifft: `AutoTrader/src/ILogicConnector.cs`,
   `AutoTrader/src/AutoTraderLogic.cs`, `AutoTrader/src/AutoTraderLogicConnector.Quests.cs` |
   Add `string GetQuestKeptNote()` to the connector interface (null when nothing was held back) and
   print it with `PrintMessage` next to the trade summary (`AutoTraderLogic.cs:456`).
6. [S] haengt ab von: 5 | betrifft:
   `tests/InGame/AutoTraderSpeed.Scenarios/QuestGoodsScenario.cs` (new),
   `tests/InGame/AutoTraderSpeed.Scenarios/AutoTraderSpeed.Scenarios.csproj` | Scenario
   `autotrader.quest-goods`: a private `ScenarioDeliveryQuest : QuestBase` with
   `private ItemObject _requestedItem`; start it, put item X plus a control item into the party
   roster, trade as in `TownTradeScenario` (low sell threshold, `DebugMode` on). Assert: amount of
   X unchanged, control item sold, log contains `needed for quest`. Then cancel the quest, trade
   again, assert X is sold (AC7). `finally`: `CompleteQuestWithCancel()` and restore via
   `TradeStateBackup`. The quest must start and end inside one scenario step.
7. [S] haengt ab von: 6 | betrifft: - | Build, unit tests, then the in-game suite on the test rig.

Welle 1 (parallel): #1, #2, #3 - Welle 2: #4 - Welle 3: #5 - Welle 4: #6 - Welle 5: #7

## Verification

Pre (close before the step that depends on it):

- [V-SRC] closed 2026-12-13: after `CompleteQuestWithCancel` nothing holds a reference to the
  quest object (`QuestManager.OnQuestFinalized` removes it, journal entries store ids and text
  only), so no `SaveableTypeDefiner` is needed. A save while the quest runs is excluded: the
  harness never saves and the scenario requires autosave off (`setup.autosave-off`).
- Closed 2026-12-13: suite `AT` lists scenario ids explicitly
  (`BannerlordTestRig/runner/Invoke-TestRig.ps1`); the new id is added there (separate repo,
  separate commit).
- [V-SRC] `QuestBase.CompleteQuestWithCancel` is public; the scenario assembly builds against it.

Post:

```powershell
dotnet test tests\SpeedTradingTests\SpeedTradingTests.csproj
```

```powershell
& "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe" AutoTrader\src\AutoTrader.csproj /p:Configuration=Debug /p:Platform=x64
```

```powershell
..\BannerlordTestRig\runner\Invoke-TestRig.ps1 -Suite AT -Wait
```

AC1, AC4-AC9 are proven in game by the scenario (AC4 and AC8 by unit test where the scenario
cannot produce the state; the warehouse clauses of AC1 and AC4 by `autotrader.warehouse-storage`); AC2 and AC3 by unit tests on `Implicit` / `TryMatch` plus the decompiled
type names above.

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Yes, compare. (AutoTraderSpeed against AutoTrader Redux)

> Extend our own fork.

Finding that led here (T-0577): Redux protects quest goods, our fork has no quest code at all.

## Status

- Gate1: 2026-12-13 - problem confirmed by the comparison with AutoTrader Redux (T-0577)
- Gate2: 2026-12-13 - "Spec freigegeben" (D1-D4 as written)
- Mode: normal
- Welle 1: [x] #1 [x] #2 [x] #3
- Welle 2: [x] #4
- Welle 3: [x] #5
- Welle 4: [x] #6 (written, built and run in game)
- Welle 5: [x] #7 (build, unit tests and in-game suite `AT` done)
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-052222-7a3e on a59ed88: 10/10 scenarios, 232/232 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-053956-6f98 on ac16583 (after the review follow-ups a1bb79e and the fix ac16583): 10/10 scenarios, 238/238 checks; unit tests 231 passed, 2 skipped.
- AC: see above
- Notes: Design credit - the reflection idea follows AutoTrader Redux (Unknown-Won, MIT); no code
  copied.
- Notes (additions during implementation, all inside the approved scope):
  - `QuestDemands.Collect<TQuest>(quests, read, onError)` wraps the per-quest read in a
    `try/catch`, so AC8 is covered by a unit test instead of in game only.
  - `ItemFilter.IsKeptOnlyForQuest(item, settings)`: the on-screen line (D3) lists a good only
    when the quest rule is the sole reason it was not offered for sale - not when the category is
    off, the item is locked or it was bought in the same run.
  - The quest need is evaluated on the sell side only; merchant stock is never inspected.
  - A quest without a title falls back to its type name; a total failure to read the quests
    prints one on-screen message for that run (the goods are then not protected).
  - The scenario (#6) runs three trade runs in one town visit (phases A/B/C) and therefore keeps
    its quest alive across several scenario steps; it ends before phase C and at the latest in
    `finally`.
