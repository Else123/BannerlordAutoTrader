# AutoTraderSpeed - Mount logic: honest documentation and label

Legend for vanilla claims: `[V-SRC]` read in the decompiled v1.5.7 source, `[A]` assumption,
`[OPEN]` must be checked before the step that depends on it.

## Problem

The MCM option "Mount management" is labelled "Speed-optimal" and the docs say the rule was
"calibrated against DefaultPartySpeedCalculatingModel (v1.4.7)". In fact the mod does not compute any
map speed: it applies the heuristic "spare ridable mounts == foot soldiers". Checked against v1.5.7,
that heuristic is exact on the buy side, too aggressive on the sell side (it sheds mounts that cost
no speed), and it only describes land travel - with War Sails, mounts are plain cargo weight at sea.
Players reading "Speed-optimal" expect a speed calculation. This slice makes the claim honest
(docs, comments, label) and pins the real behaviour with tests. It does not change the trading logic.

## Kontext

- `AutoTrader/src/SpeedTrading/PartySpeedAdvisor.cs:5-16` - class comment ("calibrated v1.4.7", "every
  spare mount beyond the foot-soldier count is pure herd penalty"); `:66-70` `SpeedTarget` returns
  `FootTroopCount`; `:78-79` buy up to the target; `:81-87` comment on why ridable surplus is not
  capacity-guarded; `:89-93` sell everything above the target; `:23` `CapacityPerPackAnimal = 100`.
- `AutoTrader/src/SpeedTrading/README.md:13-22` (rule), `:40-43` (deliberate decisions); the `v1.4.7`
  claim is at `:13`.
- `AutoTrader/src/AutoTraderMcmSettings.cs:55` `MountModes = { "Off (manual toggles)", "Speed-optimal" }`,
  `:222-226` option "Mount management" and its hint, `:359` mapping `SelectedIndex == 1`. The dropdown
  stores the index, so a label change does not touch saved settings.
- `AutoTrader/src/AutoTraderLogicConnector.Party.cs:116-123` `GetNumFootTroops` =
  `PartyBase.NumberOfMenWithoutHorse`.
- Internal names `SpeedAwareMounts` (`AutoTraderConfig.cs:60-61`, `Trading/BuyGate.cs:42`,
  `Trading/ItemFilter.cs:7`, `SpeedTrading/MountRecommendation.cs:58`) stay: renaming them touches the
  trading core, which is edited elsewhere.
- Tests: `tests/SpeedTradingTests/PartySpeedAdvisorTests.cs` (helper `Snapshot(...)` at `:9-16`).
  In-game pattern: `tests/InGame/AutoTraderSpeed.Scenarios/QuestGoodsScenario.cs`.

Vanilla v1.5.7 `[V-SRC]` (`TaleWorlds.CampaignSystem.dll`):

| Member | Rule |
|---|---|
| `DefaultPartySpeedCalculatingModel.CalculateLandBaseSpeed` | `mounted = min(Party.NumberOfMenWithoutHorse, sum ItemRoster.NumberOfMounts)`; `herd = NumberOfPackAnimals + NumberOfLivestockAnimals + max(0, mounts - mounted)`; `men = MemberRoster.TotalManCount` (+ attached parties) |
| `GetMountedFootmenRatioModifier` | bonus = `0.15 * mounted / men` |
| `GetHerdingModifier` | `0` while `herd <= men`; else `max(-0.8, -0.3 * (herd - men) / men)` |
| `GetOverburdenedEffect` / `GetCargoEffect` | overburden `-0.4 * excess / capacity`; cargo within capacity at most `-0.02` |
| `DefaultInventoryCapacityModel` | spare mount `+20` (`SpareMountsFactor 2 * 10`), pack animal `+100` (`10 * 10`); `GetItemEffectiveWeight` is `0` for anything with a `HorseComponent` |
| `ItemRoster.NumberOfMounts` | counts `IsMount` only, pack animals are tested first |
| `NavalDLCPartySpeedCalculationModel.CalculateBaseSpeed` | `party.IsCurrentlyAtSea` -> `CalculateNavalBaseSpeed` (ship speeds, crew, overburden, fleet size): no cavalry, mounted-footmen or herd term at all |
| `NavalDLCInventoryCapacityModel.GetItemEffectiveWeight` (at sea) | mount `50`, pack animal `30`, livestock `20`; `CalculateTotalWeightCarried` adds `50` per troop horse |
| `DefaultInventoryCapacityModel.CalculateInventoryCapacity` (at sea) | no spare-mount and no pack-animal term |

Worked examples (both go into the README and into tests):

- Example 1 - heuristic sells for nothing: 100 men, 70 on foot, 10 pack animals, 10 livestock, 90 spare
  regular horses. Vanilla: `mounted = 70`, bonus `0.15 * 70 / 100 = +0.105`, `herd = 20 + (90 - 70) =
  40 < 100`, herding `0`. The advisor sells 20 horses: speed unchanged, `-400` capacity (20 x 20), plus
  the merchant spread.
- Example 2 - heuristic is right: 60 pack animals, 50 livestock, 90 horses. `herd = 110 + 20 = 130`,
  herding `-0.3 * 30 / 100 = -0.09`. After selling 20: `herd = 110`, `-0.03`. Gain `+0.06` of base speed.
- Pack rule check `[A]`: one pack animal above the herd limit costs `0.3 / men`; the 100 weight it
  carries, if missing, costs `0.4 * 100 / capacity` as overburden. Overburden dominates while
  `capacity < ~133 * men` (always true in practice), so "never sell pack animals into overburden" is correct.
- Buy side: a mount for a foot soldier never counts toward the herd and gives `+0.15 / men`; buying up
  to `FootTroopCount` is exact.
- `[OPEN]` `ItemRoster` incremental update (`AddToCounts`) counts only mounts without an `ItemModifier`,
  `CalculateCachedStats` counts all. The doc says "spare mounts"; the modifier edge case is not documented.
- `[OPEN]` the numeric sea overburden penalty (`NavalDLCPartySpeedCalculationModel.OverburdenedEffect = -1`)
  was not traced; the docs only say "mounts are cargo weight at sea".

## Ansatz + Architektur

**Option (1): keep the heuristic, correct the claim.** Rewrite the comments and the README to the
v1.5.7 facts above, rename the label to what it does, pin the behaviour with characterization tests.
No logic change, no new setting, no savegame data, no Harmony patch.

New label (English): `Mount infantry (land only)`. New hint: `Keeps one spare riding mount per foot
soldier (the vanilla mounted-footmen speed bonus on land) and sells the rest. At sea mounts are only
cargo weight; this setting does not look at ships. Off stops trading riding mounts for speed (selling
them then follows the manual toggle); pack animals and livestock keep their own settings below.`

Rejected alternatives:

- **(2) Rename only.** Leaves the false "every surplus mount is a penalty" claim in the comments and README.
- **(3) Real speed calculation through the game model.** `PartySpeedModel.CalculateBaseSpeed(MobileParty,
  bool, int additionalTroopOnFootCount, int additionalTroopOnHorseCount)` can simulate extra troops but
  not extra mounts or herd animals. A simulation would have to mutate `MobileParty.ItemRoster` (roster
  events, a trade inventory in flight) or copy the formula - the same drift as today. It would still
  ignore perks (`Riding.Shepherd`, `NomadicTraditions`), attached parties and weather. Gain: a few
  percent of speed in rare herd-sized parties. Not worth it.
- **Changing the sell side now** (keep free mounts up to the herd limit): see D1.

## Decisions

- **D1 - Should the sell side keep free spare mounts up to the herd limit?** (status: decided 2026-12-13 - recommended option)
  - (a) As today (**recommended**). In example 1 the 20 horses are sold without any speed gain; simple
    rule, one number (`FootTroopCount`).
  - (b) Keep them while `pack + livestock + excess mounts <= men`. The horses stay (20 capacity each, no
    spread loss, upgrade stock), but pack-animal buying must share the herd headroom
    (`PackAnimalsToBuy`, `PartySpeedAdvisor.cs:49`, would subtract the kept excess mounts) - a behaviour
    change with its own tests, a separate spec.
  - This spec is written for (a). With (b) the sell threshold at `:91` becomes
    `FootTroopCount + max(0, MemberCount - PackAnimals - Livestock)`, `PackAnimalsToBuy` changes, and
    the two characterization tests below flip (example 1 sells 0).

## Scope

In:

- Comments in `PartySpeedAdvisor.cs` (class summary, `:66`, `:81-87`, `:89`), `SpeedTrading/README.md`,
  MCM label and hint (`AutoTraderMcmSettings.cs:55`, `:222-226`).
- Two characterization tests in `PartySpeedAdvisorTests.cs`.
- Optional rig scenario `autotrader.speed-model` that guards the direction of the vanilla speed formula.

Out of scope:

- Any change of the buy/sell numbers (D1 option b), a sea-aware animal policy (see `SPEC-WARSAILS-CARGO.md`
  D1), renaming `SpeedAwareMounts`, translating the new label (`SPEC-LOCALIZATION-DE.md`, which runs after
  this spec because both touch `AutoTraderMcmSettings.cs`).

Files: 4 (`PartySpeedAdvisor.cs`, `SpeedTrading/README.md`, `AutoTraderMcmSettings.cs`, `PartySpeedAdvisorTests.cs`),
plus 2 for the optional scenario (new `SpeedModelScenario.cs`, the scenarios csproj).

## Akzeptanzkriterien

- [x] AC1 The `PartySpeedAdvisor` class comment states the v1.5.7 rules (mounted-footmen bonus, herd
      threshold = men, no penalty below it), says "land only", and no longer says `v1.4.7`.
- [x] AC2 `SpeedTrading/README.md` carries the corrected rule, both worked examples and a "War Sails"
      paragraph (at sea: no mounted/herd term, mounts weigh 50, pack 30, livestock 20).
- [x] AC3 The MCM label reads `Mount infantry (land only)` with the new hint; `Apply()` still maps
      `SelectedIndex == 1`; the settings `Id` stays `AutoTraderSpeed_v3`.
- [x] AC4 `grep -rni "speed-optimal\|v1.4.7" AutoTrader/src` finds nothing in the mount logic (the
      identifier `SpeedAwareMounts` is allowed). Narrowed after the build: the one remaining hit,
      `Warehouse/DESIGN.md:56`, records at which game version the warehouse anchors were decompiled; that
      is a true historical note of another feature and stays.
- [x] AC5 Test `Recommend_SparesWithinHerdLimit_AreStillSold_Documented` (100 men, 70 foot, 90 regular,
      10 pack, 10 livestock -> `SellRegular == 20`, `BuyRegular == 0`) is green.
- [x] AC6 Test `Recommend_SparesAboveHerdLimit_AreSold` (60 pack, 50 livestock, 90 regular, same men ->
      `SellRegular == 20`) is green; both tests cite the vanilla numbers in a comment.
- [x] AC7 No behaviour change: all existing unit tests stay green unmodified.
- [x] AC8 (optional) Scenario `autotrader.speed-model` passes on the rig: with herd `<= men`, speed with
      `foot + 20` spare mounts equals speed with `foot`; with herd `> men` it is lower; speed with `foot`
      is higher than with `foot - 10`.
      (rig job `20261214-183024-11ef`: `ac8.herd-within-men-equal`, `ac8.herd-above-men-lower`, `ac8.mounted-footmen-faster` green; first green run in job `20261214-182456-d55f`)

## Umsetzungs-Schritte (TODOs)

1. [P] haengt ab von: - | betrifft: `tests/SpeedTradingTests/PartySpeedAdvisorTests.cs` | Tests first:
   add `Recommend_SparesWithinHerdLimit_AreStillSold_Documented` and `Recommend_SparesAboveHerdLimit_AreSold`
   (examples 1 and 2, vanilla arithmetic in a comment). They pass at once because they document behaviour;
   they turn red if someone implements D1 option b without updating them.
2. [P] haengt ab von: - | betrifft: `AutoTrader/src/SpeedTrading/PartySpeedAdvisor.cs` | Rewrite the class
   summary (`:5-16`) to the v1.5.7 rules and "land only"; fix the `:81-87` comment ("scales far higher"
   holds only once the herd exceeds the party size); note at `:89` that surplus mounts below the herd limit
   are sold anyway (D1 a). Comments only.
3. [P] haengt ab von: - | betrifft: `AutoTrader/src/SpeedTrading/README.md` | Replace the `v1.4.7` rule
   (`:13-22`) with the table of rules, add the two worked examples and the War Sails paragraph; correct
   the `:40-43` decision text.
4. [P] haengt ab von: - | betrifft: `AutoTrader/src/AutoTraderMcmSettings.cs` | `MountModes[1]` ->
   `Mount infantry (land only)` (`:55`); replace the hint at `:223-224` with the text above.
5. [S] (optional) haengt ab von: 2,3,4 | betrifft: `tests/InGame/AutoTraderSpeed.Scenarios/SpeedModelScenario.cs`
   (new), `tests/InGame/AutoTraderSpeed.Scenarios/AutoTraderSpeed.Scenarios.csproj` | Scenario
   `autotrader.speed-model`: on the main party add pack animals and livestock to reach herd `<= men` and
   `> men`, vary spare regular mounts (`foot - 10`, `foot`, `foot + 20`), read
   `Campaign.Current.Models.PartySpeedCalculatingModel.CalculateBaseSpeed(MobileParty.MainParty).ResultNumber`,
   assert the AC8 relations; restore the roster through `TradeStateBackup`. The suite id is added to
   `BannerlordTestRig/runner/Invoke-TestRig.ps1` in the separate repo.
6. [S] haengt ab von: 1-4 | betrifft: - | Build, unit tests, grep for AC4.

Welle 1 (parallel): #1, #2, #3, #4 - Welle 2: #5 (optional) - Welle 3: #6

## Verification

Pre (close before the step that depends on it):

- `[V-SRC]` closed 2026-12-13: formulas and constants in the table above were read from
  `DefaultPartySpeedCalculatingModel`, `DefaultInventoryCapacityModel`, `NavalDLCPartySpeedCalculationModel`
  and `NavalDLCInventoryCapacityModel` of v1.5.7 + War Sails 1.3.7.
- `[OPEN]` before step 3: the `ItemModifier` edge case of `ItemRoster.NumberOfMounts` (decide: mention in
  the README or leave out).
- `[OPEN]` before step 5: the rig fixture can put pack animals and livestock into the main party and the
  party sits on land (`IsCurrentlyAtSea == false`).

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

(the last one only when step 5 is built).

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577 design analysis, item D): the label "Speed-optimal" is not a speed
calculation; the formula was only calibrated by comment against v1.4.7.

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended)
- Mode: normal
- Welle 1: [x] #1 [x] #2 [x] #3 [x] #4
- Welle 2: [ ] #5 (optional, deliberately not built)
- Welle 3: [x] #6
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped. No scenario in the suite covers AC8.
- 2026-12-14: rig suite AT job 20261214-052222-7a3e on a59ed88: 10/10 scenarios, 232/232 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-053956-6f98 on ac16583 (after the review follow-ups a1bb79e and the fix ac16583): 10/10 scenarios, 238/238 checks; unit tests 231 passed, 2 skipped.
- AC: see above
- Notes:
  - Run before `SPEC-LOCALIZATION-DE.md`: both edit `AutoTraderMcmSettings.cs`; the new label is then
    translated once.
  - `SPEC-WARSAILS-CARGO.md` D1 decides whether animals are handled differently when the cargo basis is
    "Fleet cargo only"; this spec only documents that mounts are ballast at sea.
  - Overlap with `SPEC-BUDGET-DAMPING.md` D2: its buffer keeps spare mounts within the band
    (`keepSpare = min(Band(target), herd room)`), which is a partial step towards D1 (b) here. Run this
    spec first. Its two characterization tests pin today's numbers; the budget-damping spec then
    updates them on purpose (example 1 with a 10 % buffer sells 13 instead of 20). D1 (b) in full
    (keep every free mount up to the herd limit) remains a separate spec because pack-animal buying
    must then share the herd room.
