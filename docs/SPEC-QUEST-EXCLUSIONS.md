# AutoTraderSpeed - Quest goods: exclusion list and drift guard

Follow-up to `SPEC-QUEST-GOODS.md` (finished building block). Legend for vanilla claims: `[V-SRC]` read in
the decompiled v1.5.7 source, `[A]` assumption, `[OPEN]` must be checked before the step that depends on it.

## Problem

"Protect quest goods" keeps every `ItemObject` field of a running quest out of the sell path. Three of
those fields are not demands, so the mod wrongly holds the goods back: the reward item
`VillageNeedsToolsIssueQuest._exchangeItem`, the goods `GangLeaderNeedsToOffloadStolenGoodsIssueQuest.
_stolenTradeGood` that the player is meant to sell on, and `LandLordTheArtOfTheTradeIssueQuest.
_selectedItemObject` (the quest wants these goods sold at a profit). The player has to sell them by hand.
The fix must stay robust when a game update renames a field, and the project needs a way to notice such
a rename. Two larger ideas (protect only the demanded amount, buy quest goods) were evaluated and are
recorded here as rejected or deferred, with the data they depend on.

## Kontext

- `AutoTrader/src/AutoTraderLogicConnector.Quests.cs:19-20` `QuestFieldFlags` (DeclaredOnly), `:60-95`
  `ReadQuestDemands`: type-chain loop `:73`, field loop `:75`, `ItemObject` branch `:77-84`,
  `WeaponClass` branch `:85-92`; `quest.GetType().Name` is the key for `Implicit` (`:68`).
- `AutoTrader/src/Trading/QuestDemands.cs:120-136` `Implicit` (switch on `HeadmanNeedsGrainIssueQuest`,
  `ArmyNeedsSuppliesIssueQuest`), `:84` `TryMatch`.
- `docs/SPEC-QUEST-GOODS.md` "Known false positives (accepted)" - superseded by this spec for the
  three fields; its Out-of-scope entry "Protecting only the demanded amount" is answered below.
- Tests: `tests/SpeedTradingTests/QuestDemandsTests.cs` (17 tests, helpers `Of`, `ItemDemand`);
  `tests/SpeedTradingTests/SpeedTradingTests.csproj:30` already compiles `QuestDemands.cs`.
  In-game: `tests/InGame/AutoTraderSpeed.Scenarios/QuestGoodsScenario.cs` (phases A/B/C, scenario-only
  quest `ScenarioDeliveryQuest`).
- Quest classes are nested in their `*IssueBehavior`; `Type.Name` is the inner name, the same key
  `Implicit` already uses. `ilspycmd -t Outer+Inner` also prints the sibling `*Issue : IssueBase` class;
  the table below lists only fields declared in the `*IssueQuest : QuestBase` classes `[V-SRC]`.

Quest field table (`TaleWorlds.CampaignSystem.dll` v1.5.7, private fields of the quest class):

| Quest | Item / class field | Amount field | Progress field | Note |
|---|---|---|---|---|
| `GangLeaderNeedsWeaponsIssueQuest` | `_requestedWeaponClass` | `_requestedWeaponAmount` | `_collectedItemAmount` | group demand (class) |
| `VillageNeedsToolsIssueQuest` | `_requestedTradeGood` | `_numberOfRequestedGood` | - | reward: `_exchangeItem`, `_numberOfExchangeItem` |
| `VillageNeedsCraftingMaterialsIssueQuest` | `_requestedItem` | `_requestedItemAmount` | - | |
| `HeadmanVillageNeedsDraughtAnimalsIssueQuest` | `_requestedAnimal` | `_requestedAnimalAmount` | `_currentAnimalAmount` | |
| `HeadmanNeedsToDeliverAHerdIssueQuest` | `_herdTypeToDeliver` | `_animalCountToDeliver` | - | |
| `LordNeedsHorsesIssueQuest` | `_mountObjectToBeDelivered` | `_numMountsToBeDelivered` | `_numMountsInInventory` | counts the inventory, not deliveries |
| `ArtisanOverpricedGoodsIssueQuest` | `_requestedTradeGood` | `_requestedTradeGoodAmount` | `_givenTradeGoods` | |
| `ArtisanCantSellProductsAtAFairPriceIssueQuest` | `_rawMaterialsToBeDelivered` | `_amountOfRawGoodsToBeDelivered` | `_deliveredRawGoods` | |
| `LandLordTheArtOfTheTradeIssueQuest` | `_selectedItemObject` (**sell**) | `_selectedItemObjectCount` | `_soldCount` | wants the goods sold |
| `GangLeaderNeedsToOffloadStolenGoodsIssueQuest` | `_stolenTradeGood` (**sell**) | `_stolenTradeGoodAmount` | - | goods to offload `[A]` from the name and the earlier spec |
| `HeadmanNeedsGrainIssueQuest`, `ArmyNeedsSuppliesIssueQuest` | hard-coded | none | - | `Implicit` table |

## Ansatz + Architektur

**E1 - exclusion list keyed by quest type name plus field name** (kept generic scan, one data table):

- `QuestDemands` gets `public readonly struct QuestFieldRef { string QuestType; string Field; }`,
  `public static readonly IReadOnlyList<QuestFieldRef> NotADemand` with the three entries, and
  `public static bool IsNotADemand(string questTypeName, string fieldName)`; the `Implicit` type names move
  into `public static readonly IReadOnlyList<string> ImplicitQuestTypes` (the switch stays, a unit test keeps
  both in step). All LangVersion 7.3 compatible, engine-free.
- `ReadQuestDemands` skips a field when `QuestDemands.IsNotADemand(type.Name, field.Name)` before it looks at
  the field type, and writes the debug line `[quest] ignoring <Type>.<Field> (not a demand)` (log only).
- **Failure mode on a rename:** the exclusion no longer matches and the old false hit returns. That is the
  safe direction (over-protect, never sell a demanded good). Nothing breaks, nothing is shown to the player.
- **Drift guard (host test, skipped without a game install):** `GameDllFactAttribute : FactAttribute` sets
  `Skip` in its constructor when env var `BANNERLORD_PATH` is unset or the DLL is missing (xUnit 2.9.2 has
  no dynamic skip). `GameDriftTests` reads `<BANNERLORD_PATH>\bin\Win64_Shipping_Client\TaleWorlds.
  CampaignSystem.dll` with `System.Reflection.Metadata` (`PEReader`, `MetadataReader`; no game assembly is
  loaded) and asserts: every `NotADemand` entry names an existing type, a field of that name declared in
  it, of type `ItemObject`; every `ImplicitQuestTypes` entry exists. After a game update that renames a
  field, a developer with the game installed sees the test fail. This is the maintenance signal; there is no
  runtime warning on purpose.
- **In-game proof:** `QuestGoodsScenario` gets a phase D: a second scenario-only quest class named
  `VillageNeedsToolsIssueQuest` (own namespace, `Type.Name` is what counts) with a private
  `ItemObject _exchangeItem`; the good is sold, the log shows `ignoring`.

**E3 - protect only the demanded amount: deferred, not built.** Reasons:

1. Benefit is small: only the surplus of one stack for the quest duration (18-30 days in vanilla).
2. Fragile: ten differently named amount fields and six progress fields with different meanings (see
   table; `_numMountsInInventory` counts the inventory, others count deliveries); group demands (livestock,
   weapon class) have no per-item count; the army quest has no amount at all.
3. Wrong failure direction: a renamed field falls back to "protect the whole stack" (safe), but a field that
   keeps its name and changes meaning makes the mod sell units the quest needs and the quest fails.
Re-open when "never sell below purchase price" (T-0577) is in and this spec's drift guard exists; the guard
then also checks the amount fields.

**E2 - buy quest goods when the stock is below the demanded amount: rejected.** It needs the E3 table, a
price and budget override (the buy pipeline `BuyGate`/budgets has no "must buy" notion), and it spends gold
and capacity on quests the player may have dropped (quests stay ongoing until the timer). Manual buying in
the same town menu is cheap for the player.

Rejected for E1: an allowlist of demand fields (loses unknown and modded quests, the reason the generic scan
was chosen in `SPEC-QUEST-GOODS.md`); matching on a field-name pattern such as `exchange`/`stolen` (guessing
instead of data).

## Decisions

- **D1 - Exclude `LandLordTheArtOfTheTradeIssueQuest._selectedItemObject`?** (status: decided 2026-12-13 - recommended option)
  - (a) Exclude (**recommended**, as requested). The mod may sell the quest goods at its normal thresholds,
    possibly below the quest's profit target, because it does not know the target.
  - (b) Keep protected. Unchanged: the player sells by hand; the other two entries stay excluded.
  - This spec is written for (a). With (b), remove the third entry from `NotADemand` and its test row; the
    scenario (phase D uses `_exchangeItem`) is unaffected.
- **D2 - Build E3 (amount table) now?** (status: decided 2026-12-13 - recommended option)
  - (a) No, deferred (**recommended**). Quest goods stay fully protected for the quest duration.
  - (b) Yes, for the quests with an unambiguous amount field (about five of the ten). The surplus of those
    stacks is sold during the quest; a wrong or renamed field can make the mod sell demanded units.
  - This spec is written for (a); (b) needs its own spec on top of this guard.

## Scope

In:

- `NotADemand`, `IsNotADemand`, `ImplicitQuestTypes`, the skip in `ReadQuestDemands`, the debug line.
- Unit tests, drift-guard test, scenario phase D, update of the "Known false positives" paragraph in
  `docs/SPEC-QUEST-GOODS.md`.

Out of scope:

- E2, E3 (above), reward detection by pattern, a runtime warning for renamed fields, StoryMode and NavalDLC
  quest fields (not inspected field by field), any change of the on-screen "Kept for quests:" line.

Files: 6 (`QuestDemands.cs`, `AutoTraderLogicConnector.Quests.cs`, `QuestDemandsTests.cs`,
`GameDriftTests.cs` new, `QuestGoodsScenario.cs`, `docs/SPEC-QUEST-GOODS.md`).

## Akzeptanzkriterien

- [x] AC1 A quest of type `VillageNeedsToolsIssueQuest` no longer protects `_exchangeItem`; its
      `_requestedTradeGood` is still protected.
- [x] AC2 `GangLeaderNeedsToOffloadStolenGoodsIssueQuest._stolenTradeGood` produces no demand.
- [x] AC3 `LandLordTheArtOfTheTradeIssueQuest._selectedItemObject` produces no demand (D1 a).
- [x] AC4 The same field name in another quest type, and another field of an excluded type, are still
      protected (`IsNotADemand` is false for them); `null`/empty arguments return false.
- [x] AC5 An exclusion hit writes `[quest] ignoring <Type>.<Field> (not a demand)` to the debug log only;
      nothing extra on screen.
- [x] AC6 A renamed or unknown field behaves exactly as before this spec (protected, over-protect).
- [x] AC7 With a game install and `BANNERLORD_PATH` set, `GameDriftTests` is green: all `NotADemand`
      entries and `ImplicitQuestTypes` exist in `TaleWorlds.CampaignSystem.dll`; without it the tests are
      reported as skipped, not as passed.
- [x] AC8 `ImplicitQuestTypes` and `Implicit(...)` agree (unit test: every listed type yields a demand).
- [x] AC9 Scenario phase D: the good named by `_exchangeItem` is sold, the log contains `ignoring`; phases
      A-C of `autotrader.quest-goods` are unchanged.
      (in-game scenario `autotrader.quest-goods`, job `20261214-044529-7434`: `d.exchange-item-sold`,
      `d.log-ignoring`, `d.requested-good-kept`, `d.log-kept`; phases a, b, c all passed, 51/51 checks)
- [x] AC10 No Harmony patch, no savegame data, all existing unit tests stay green.

## Umsetzungs-Schritte (TODOs)

1. [S] haengt ab von: - | betrifft: `tests/SpeedTradingTests/QuestDemandsTests.cs`,
   `AutoTrader/src/Trading/QuestDemands.cs` | Tests first (red): `IsNotADemand_RewardFields_AreExcluded`
   (Theory over the three entries), `IsNotADemand_DemandField_IsNot`, `IsNotADemand_SameFieldOtherType_IsNot`,
   `IsNotADemand_OtherFieldOfExcludedType_IsNot`, `IsNotADemand_NullOrEmpty_IsFalse`,
   `ImplicitQuestTypes_EachYieldsDemand`. Then add `QuestFieldRef`, `NotADemand`, `IsNotADemand`,
   `ImplicitQuestTypes`.
2. [S] haengt ab von: 1 | betrifft: `AutoTrader/src/AutoTraderLogicConnector.Quests.cs` | In the field loop
   (`:75`) call `QuestDemands.IsNotADemand(type.Name, field.Name)` first; on a hit write the debug line and
   `continue`.
3. [P] haengt ab von: 1 | betrifft: `tests/SpeedTradingTests/GameDriftTests.cs` (new) | Add
   `GameDllFactAttribute` and `GameDriftTests` (metadata reader as described). `System.Reflection.Metadata`
   is part of the shared framework `[A]`; if it is not, add the package reference to
   `SpeedTradingTests.csproj`. Run once with `BANNERLORD_PATH` set to prove it is green, once without to
   prove "skipped".
4. [S] haengt ab von: 2 | betrifft: `tests/InGame/AutoTraderSpeed.Scenarios/QuestGoodsScenario.cs` | Phase D
   as described; cancel the quest in `finally` like `ScenarioDeliveryQuest`.
5. [S] haengt ab von: 2 | betrifft: `docs/SPEC-QUEST-GOODS.md` | Replace the "Known false positives" paragraph
   by a pointer to this spec (two fields excluded, third per D1) and keep the sentence that quest goods are
   protected as a whole stack.
6. [S] haengt ab von: 3,4,5 | betrifft: - | Build, unit tests, in-game suite `AT`.

Welle 1 (sequenziell): #1 - Welle 2 (parallel): #2, #3 - Welle 3 (parallel): #4, #5 - Welle 4: #6

## Verification

Pre (close before the step that depends on it):

- `[V-SRC]` closed 2026-12-13: the field table was read per `*IssueQuest : QuestBase` class; the three
  fields exist with type `ItemObject` (`VillageNeedsToolsIssueQuest` `:330`, `GangLeaderNeedsToOffload...
  IssueQuest` `:311`, `LandLordTheArtOfTheTradeIssueQuest` `:279` in the decompiled listing).
- Closed 2026-12-13: `_stolenTradeGood` is not a demand `[V-SRC]`: the quest never reads the player's
  inventory for it; the goods are added to the party roster only when the quest ends
  (`SucceedQuestByPayingAndKeepingTheGoods`, `FailQuestByKeepingTheGoods`), or given back without any roster
  change. The entry stays.
- Closed 2026-12-13: `System.Reflection.Metadata` is in the net10.0 shared framework; no package needed.
- `[OPEN]` before running phase D (only provable in game): the rig can start a scenario quest class that shares a `Type.Name` with a vanilla
  one (different namespace) without the quest manager complaining.

Post:

```powershell
dotnet test tests\SpeedTradingTests\SpeedTradingTests.csproj
```

```powershell
$env:BANNERLORD_PATH = "E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"; dotnet test tests\SpeedTradingTests\SpeedTradingTests.csproj --filter GameDriftTests
```

```powershell
& "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe" AutoTrader\src\AutoTrader.csproj /p:Configuration=Debug /p:Platform=x64
```

```powershell
..\BannerlordTestRig\runner\Invoke-TestRig.ps1 -Suite AT -Wait
```

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577 design analysis, item E): three known false hits of the quest protection,
and the question whether to protect only the demanded amount or to buy quest goods.

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended)
- Mode: normal
- Welle 1: [x] #1
- Welle 2: [x] #2 [x] #3
- Welle 3: [x] #4 [x] #5 (phase D written, built and run in game)
- Welle 4: [x] #6 (unit tests, mod and scenario builds green; in-game suite `AT` run)
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped.
- AC: see above
- Notes:
  - Step 2 edits `AutoTraderLogicConnector.Quests.cs`; the trading core is edited elsewhere in parallel,
    re-read the file before the step.
  - E2 and E3 are recorded as rejected/deferred (decisions D2); they are not TODOs.
