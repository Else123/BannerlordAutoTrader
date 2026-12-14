# AutoTraderSpeed - Damping of per-run budgets (no buy-back oscillation)

Legend for vanilla claims: `[V-SRC]` read in the decompiled v1.5.7 source, `[A]` assumption,
`[OPEN]` must be checked before the step that depends on it.

## Problem

Several animal and supply targets are computed once per trade run from the party's state. When the
buy side aims at one number and the sell side releases at a different or identical number, the
trader can buy goods in one run and sell them again in the next, paying the merchant's spread each
time. The player wants this oscillation gone without the mod keeping any state in the savegame. The
analysis below shows which budgets really oscillate. Livestock does, every run, in the Merchant
preset. Hardwood does in one opt-in combination. Riding mounts only follow real party changes with
no slack. Pack animals and food do not oscillate and stay unchanged.

## Kontext

Mod (working tree):

- `AutoTrader/src/AutoTraderLogic.cs:88` - `ComputeMountBudgets()` runs once per trade run; body
  `:172-220` builds a `PartySnapshot` and copies `PartySpeedAdvisor.Recommend(...).ForMountMode(...)`
  into the per-run budgets.
- `AutoTrader/src/SpeedTrading/PartySpeedAdvisor.cs`:
  - `:47-64` `PackAnimalsToBuy`; `:67-70` `SpeedTarget` = foot soldiers.
  - `:79` `buyRegular = max(0, target - ridable)`; `:91-103` sell surplus `ridable - target`
    (regular, then war above reserve, then noble).
  - `:105-123` herd: `herdExcess = pack + livestock - members`, livestock sold first (above
    `KeepLivestockReserve`), pack animals only within spare capacity.
- `AutoTrader/src/SpeedTrading/MountRecommendation.cs:34-65` - fields, constructor, `ForMountMode`
  (keeps pack and livestock when mount management is off).
- `AutoTrader/src/AutoTraderSpecialRules.cs:20-28` - `CheckBuyCattleCondition` (`BuyLivestockValue`
  and livestock) and `CheckBuyCattleRule`: buy while `members >= livestock`, which ignores pack
  animals and stops only at `members + 1`.
- `AutoTrader/src/AutoTraderLogic.cs:671-680` - the livestock branch in `CanBuy`, after the price
  gate.
- `AutoTrader/src/Trading/SellGate.cs`: `:191-203` food (keep while days <= reserve, sell above the
  per-stack cap); `:205-215` livestock (sell within budget, no price check); `:217-220` hardwood kept
  below target only when `CollectSmeltFodder` is on.
- `AutoTrader/src/Trading/BuyGate.cs`: `:128-131` direct hardwood restock below target, without a
  price check; `:133-144` food (skip at the per-stack cap, restock below the reserve).
- `AutoTrader/src/AutoTraderHelpers.cs:110-113` - hardwood is a smithing material;
  `AutoTrader/src/Trading/ItemFilter.cs:114-118` filters smithing materials from selling unless
  `SellSmithingMaterials` is on.
- `AutoTrader/src/AutoTraderLogicConnector.Party.cs:103-123` - members `NumberOfAllMembers`,
  livestock `ItemRoster.NumberOfLivestockAnimals`, foot troops `NumberOfMenWithoutHorse`.
- `AutoTrader/src/AutoTraderMcmSettings.cs`:
  - `:44` `BudgetGroup`; `:182` `KeepFoodDays = 14`.
  - `:197` `HardwoodSupply` default index 3 (both routes); `:218` `SellSmithing = false`.
  - `:260` `BuyLivestock = false`; `:265` `LivestockPolicy` default index 1 (manage herd);
    `:269` `KeepLivestockReserve = 5`; `:399-409` Merchant preset sets `BuyLivestock = true`.
  - `:306` `Apply()`.
- `AutoTrader/src/SpeedTrading/README.md:60-64` - "Open: optional hysteresis", noted as not needed
  so far.
- Tests: `tests/SpeedTradingTests/PartySpeedAdvisorTests.cs`, `SellGateTests.cs` (settings helper
  `Settings(...)` at `:8-14`).

Vanilla v1.5.7 `[V-SRC]`:

- `DefaultPartySpeedCalculatingModel.AddCargoStats` adds pack animals and livestock to the herd;
  the caller adds `max(0, mounts - <men on foot>)`. `[A]` the subtracted count is the foot-soldier
  count, as `PartySpeedAdvisor` documents.
- `DefaultPartySpeedCalculatingModel.GetHerdingModifier(totalMen, herd)`: no penalty while
  `herd <= totalMen`, otherwise `max(-0.8, -0.3 * (herd - totalMen) / totalMen)`. Spare mounts are
  therefore free as long as the herd stays within the party size.
- `PartyBase.NumberOfMenWithoutHorse` = `NumberOfAllMembers - NumberOfMenWithHorse`.

Per-budget analysis (the question "can it oscillate?"):

| Budget | Oscillates? | Why / example |
|---|---|---|
| Livestock | **Yes, every run** | Merchant preset (`BuyLivestock` on, policy "manage herd"), 50 members, 10 pack animals, reserve 5. Run 1: herd excess 0, the buy rule buys cows until livestock = 51. Run 2: excess `10 + 51 - 50 = 11`, 11 cows are sold without a price check; the later buy pass buys 11 sheep (only the sold item is filtered). Run 3 repeats. Root cause: two different targets (`livestock <= members` vs `pack + livestock <= members`). |
| Hardwood | Only with `SellSmithing` on and supply "buy directly" | The keep rule needs `CollectSmeltFodder`, which is off in that combination: the price logic may sell down to 0, the next run buys back to the target (e.g. 150) at any price. With both routes on, amplitude is 1 unit. |
| Riding mounts | No logic oscillation; tracks party changes with no slack | Target = foot soldiers for buying and selling. 40/40, a battle kills 6 foot soldiers -> 6 mounts sold; 6 recruits -> 6 bought. A slack band costs no speed while the herd stays within the party size. |
| Pack animals | No | Bought only while `pack + livestock < members`, sold only while `> members`: disjoint. |
| Food reserve | No | Buying never exceeds the per-stack cap; selling needs days > reserve and amount > cap. Worst case for a very small party: one unit swapped per run. |

## Ansatz + Architektur

**One stateless buffer, applied where the targets meet.** A single percentage turns each affected
target into a band computed from the run's snapshot, so nothing is stored.

```csharp
// AutoTrader/src/Trading/TradeBuffer.cs - engine-free
public static class TradeBuffer
{
    // ceil(baseCount * percent / 100); 0 for non-positive inputs
    public static int Band(int baseCount, int percent);
}
```

Livestock (consistency fix plus band), in `PartySpeedAdvisor`:

- New constructor parameters `bool buyLivestock = false, int bufferPercent = 0` (defaults keep
  today's tests valid).
- The mount surplus is computed first. Then
  `LivestockToBuy = max(0, members - Band(members) - pack - livestock - keptSpareMounts)` when
  `buyLivestock` is on, otherwise 0.
- New field `MountRecommendation.BuyLivestock`, carried through `ForMountMode` and `HasAction`.
- The sell side stays at `pack + livestock > members`. The band
  `[members - band, members]` is where nothing happens.
- `AutoTraderLogic` keeps a `_buyLivestockBudget`. The livestock branch in `CanBuy` (`:671-680`)
  uses it instead of `CheckBuyCattleRule`: buy one unit while the budget is > 0 and the basic
  requirements pass, then decrement. This is the same pattern as `ConsumeBuyBudget`.
  `CheckBuyCattleRule` is deleted (orphaned by this change).

Riding mounts (band on the sell side only), in `PartySpeedAdvisor.Recommend`:

- `keepSpare = min(Band(target), max(0, members - pack - livestock))`. A kept spare mount never
  pushes the herd over the party size, so there is no speed penalty.
- `surplus = max(0, ridable - target - keepSpare)`. Buying still fills up to the foot-soldier count.

Hardwood (consistency fix plus band), in `SellGate`:

- `SellSettings` gets `bool HardwoodTargetActive` (`ResupplyHardwoodValue || BuySmeltablesForHardwoodValue`)
  and `int BufferPercent`.
- The keep rule (`:217`) becomes
  `item.IsHardwood && s.HardwoodTargetActive && s.HardwoodCount < s.HardwoodTarget + Band(target)`.
- Buying still stops at the target (`BuyGate.cs:128`), so the band is `[target, target + band)`.

MCM, group `2. Budget & Capacity`: `Buy-back buffer (%)` (0-50, default `10`), mapped to
`AutoTraderConfig.TradeBufferPercentValue` and passed to the advisor and `SellSettings`.

Rejected alternatives:

- **Remembering the last action per good** (true hysteresis with state): needs savegame data or
  is lost on reload; the band achieves the same from the snapshot.
- **A band for pack animals and food**: they do not oscillate (table above); adding one would only
  change working behaviour.
- **Separate buffer settings per budget**: three numbers for one idea; one percentage is enough
  until play shows otherwise.

Simpler variant: only fix the livestock buy target to `pack + livestock < members`. That removes
the one real every-run oscillation, without bands for mounts and hardwood.

## Decisions

Status: decided 2026-12-13 (Gate 2) - the recommended option in every decision.

- **D1 - Buffer size.**
  - (a) **[recommended]** 10 %. In play, buy-backs stop after small party changes; the herd stays
    about 10 % below the party size when livestock is bought.
  - (b) 0 %. In play, only the consistency fixes (livestock target, hardwood keep rule) apply;
    mounts still follow every party change. Change under (b): default 0; AC3 expects today's
    mount sales.
  - (c) 20 %. In play, there are even fewer trades, the livestock herd is visibly smaller and more
    spare mounts are kept. Change under (c): default 20; the AC numbers scale.
- **D2 - Band for riding mounts?**
  - (a) **[recommended]** Yes. In play, fewer horse sales and buy-backs after battles and
    recruiting, at no speed cost while the herd fits the party.
  - (b) Only livestock and hardwood. In play, mounts are still sold and rebought with every party
    change. Change under (b): the mount surplus stays `ridable - target`; AC3 and AC4 are dropped,
    `keepSpareMounts` is 0 in the livestock formula.

## Scope

In:

- `TradeBuffer`, the livestock budget in `PartySpeedAdvisor` / `MountRecommendation`, the mount
  sell band, the hardwood keep band and route fix, one MCM option.
- Unit tests and one in-game scenario.

Out of scope:

- Pack animals and food (no oscillation, see the table).
- Refunding or limiting forced livestock sales by price.
- Smelt-fodder buying limits (see Notes).
- Buy ranking and the loss floor (`SPEC-BUY-RANKING.md`, `SPEC-LOSS-FLOOR.md`).

Files: 9 production (1 new), 6 test (2 new). Above the ~10 target because the csproj, config and
MCM changes are one-line touches and the three bands share one helper; splitting by budget would
touch the same files three times.

## Akzeptanzkriterien

- [x] AC1 (unit tests; in-game scenario `autotrader.budget-damping` passed, job `20261214-052222-7a3e`, 16/16 checks: `run1.bought-livestock` (24), `run1.within-cap` (24 of 35), `run2.no-livestock-sold` (24), `run2.within-cap`, `run2.no-herd-surplus-line`, `run2.price-path-closed`; see the note in Status) Livestock, buffer 10 %, 50 members, 10 pack animals, 0 livestock, `BuyLivestock` on: one
      run buys at most 35 livestock; the next run with the same party sells none.
- [x] AC2 Buying livestock never raises `pack + livestock + kept spare mounts` above
      `members - band`.
- [x] AC3 Mounts, buffer 10 %, 60 members, 10 pack animals, 40 foot soldiers: with 42 ridable
      mounts none is sold; with 45 exactly one is sold. Buying still fills up to the foot-soldier
      count.
- [x] AC4 A kept spare mount never makes `pack + livestock + kept spares` exceed the party size.
- [x] AC5 Hardwood, `SellSmithing` on, supply "buy directly", target 150, buffer 10 %: 160 are
      kept; with 170 the stock is sold down to no less than 164; buying happens only below 150.
- [x] AC6 Buffer 0: mounts behave exactly as today; hardwood is kept below the target on either
      route; livestock is bought up to `members - pack - livestock`.
- [x] AC7 Pack animals and food behave exactly as today.
- [x] AC8 Nothing is stored in the savegame; every band is derived from the run's snapshot; all
      existing unit tests stay green.

## Umsetzungs-Schritte (TODOs)

1. [P] haengt ab von: - | betrifft: `tests/SpeedTradingTests/TradeBufferTests.cs` (new),
   `tests/SpeedTradingTests/SpeedTradingTests.csproj`, `AutoTrader/src/Trading/TradeBuffer.cs` (new) |
   Tests first: `Band_RoundsUp`, `Band_ZeroPercent_IsZero`, `Band_NonPositiveBase_IsZero`. Then
   implement `TradeBuffer.Band` and add the `<Compile Include>`.
2. [P] haengt ab von: - | betrifft: `AutoTrader/src/AutoTraderConfig.cs`,
   `AutoTrader/src/AutoTraderMcmSettings.cs` | Add `TradeBufferPercentValue` (10), the MCM integer
   `Buy-back buffer (%)` in `BudgetGroup` (Order 4, hint text naming livestock, spare mounts and
   hardwood) and its line in `Apply()` (`:306`). Presets keep the default.
3. [S] haengt ab von: 1 | betrifft: `tests/SpeedTradingTests/PartySpeedAdvisorTests.cs`,
   `AutoTrader/src/SpeedTrading/PartySpeedAdvisor.cs`,
   `AutoTrader/src/SpeedTrading/MountRecommendation.cs` | Tests first:
   `LivestockBuy_StopsAtMembersMinusBandMinusPack`, `LivestockBuy_ZeroWhenOff`,
   `TwoRunSimulation_NoLivestockSoldAfterBuying`, `MountSurplusWithinBand_NotSold`,
   `MountSurplusBeyondBand_SellsOnlyExcess`, `KeptSpareMounts_NeverExceedHerdRoom`,
   `BufferZero_MountsMatchOldBehaviour`, `ForMountModeOff_KeepsLivestockBudget`. Then add the
   constructor parameters, `keepSpare`, `LivestockToBuy`, `MountRecommendation.BuyLivestock`
   (constructor, `ForMountMode`, `HasAction`, reason text).
4. [S] haengt ab von: 1 | betrifft: `tests/SpeedTradingTests/SellGateTests.cs`,
   `AutoTrader/src/Trading/SellGate.cs` | Tests first: `Hardwood_KeptBelowTargetPlusBand_DirectRouteOnly`,
   `Hardwood_SoldAboveTargetPlusBand`, `Hardwood_NotKept_WhenNoRouteActive`. Then add
   `HardwoodTargetActive` and `BufferPercent` to `SellSettings`, change the rule at `:217`, and extend
   the test helper `Settings(...)` (`SellGateTests.cs:8-14`) with defaults that keep existing tests
   unchanged.
5. [S] haengt ab von: 2,3,4 | betrifft: `AutoTrader/src/AutoTraderLogic.cs`,
   `AutoTrader/src/AutoTraderSpecialRules.cs`, `AutoTrader/src/AutoTrader.csproj` | Pass
   `BuyLivestockValue` and `TradeBufferPercentValue` into the advisor (`:203-208`), store
   `_buyLivestockBudget` (`:212-218`), use it in the livestock branch of `CanBuy` (`:671-680`),
   delete `CheckBuyCattleRule`, pass the two new values into `BuildSellSettings`, log the livestock
   budget in the mount plan line, add `Trading\TradeBuffer.cs` to the csproj.
6. [S] haengt ab von: 5 | betrifft:
   `tests/InGame/AutoTraderSpeed.Scenarios/BudgetDampingScenario.cs` (new),
   `tests/InGame/AutoTraderSpeed.Scenarios/AutoTraderSpeed.Scenarios.csproj` | Scenario
   `autotrader.budget-damping` in a town whose market lists livestock:
   - Setup: remove the party's livestock, set pack animals to 10 (`AddToCounts`), `BuyLivestock` on,
     policy "manage herd", buffer 10, price gate open, `DebugMode` on.
   - Run 1: assert `livestock <= members - band - pack`.
   - Run 2 (same visit): assert no livestock was sold (roster count not lower, no livestock in the
     sold summary).
   - `finally`: restore animals and `TradeStateBackup`.
7. [S] haengt ab von: 6 | betrifft: - | Build, unit tests, then the in-game suite on the test rig
   (add the scenario id to suite `AT` in the rig repo, separate commit).

Welle 1 (parallel): #1, #2 - Welle 2 (parallel): #3, #4 - Welle 3: #5 - Welle 4: #6 - Welle 5: #7

## Verification

Pre (close before the step that depends on it):

- `[A]` before #3: the herd term in `DefaultPartySpeedCalculatingModel` subtracts the foot-soldier
  count from the mounts (decompiled local `num10`, not named). Confirm by reading the assignment of
  that local before relying on AC4's "no speed cost".
- `[OPEN]` before #6: a town that sells livestock is reachable for the rig, and members, pack
  animals and the band leave room for at least one livestock purchase; the scenario checks this in
  its setup.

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

AC1-AC6 are proven by unit tests (advisor, sell gate, buffer); AC1 also in game by the scenario;
AC7 by the unchanged pack-animal and food tests; AC8 by review.

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577): design analysis of three trading improvements; this spec is
improvement C ("damping of the budgets").

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended)
- Mode: normal
- Welle 1: [x] #1 [x] #2
- Welle 2: [x] #3 [x] #4
- Welle 3: [x] #5
- Welle 4: [x] #6 (built and run in game, see the 2026-12-14 line)
- Welle 5: [x] #7 (build, unit tests and rig run done)
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-052222-7a3e on a59ed88: 10/10 scenarios, 232/232 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-053956-6f98 on ac16583 (after the review follow-ups a1bb79e and the fix ac16583): 10/10 scenarios, 238/238 checks; unit tests 231 passed, 2 skipped.
- AC: see above
- Notes:
  - 2026-12-14 (SPEC-HERD-KEEP): the sell gate now keeps livestock inside the herd room while "Buy livestock" is on,
    so in run 2 the livestock blocks carry `[sell] Keep: livestock within the herd room` instead of reaching the
    price check; the scenario check `run2.price-path-closed` became `run2.herd-room-kept` (not yet run in game).
  - In-game evidence for AC1 (job `20261214-052222-7a3e`): the scenario now runs with the loss floor off and
    sell threshold 300, so the ordinary price path never sells and the loss floor holds nothing. Run 1 bought
    24 livestock (`run1.bought-livestock`, `run1.within-cap`); the town offered fewer than the cap of 35, so
    the cap itself is still proven by the unit tests only. Run 2 sold none (`run2.no-livestock-sold`: 24),
    stayed within the cap, and its log has no `livestock herd surplus` line (`run2.no-herd-surplus-line`) but has
    `do not sell because price factor is less than sell threshold` (`run2.price-path-closed`), so the livestock
    reached the price check and was turned down there, not by the loss floor. Livestock inside the herd room
    remains subject to ordinary price selling (existing behaviour, out of scope of this spec).
  - Found during the analysis (not in scope): smelt-fodder weapons may be bought without limit.
    `BuyGate.cs:114` buys cheap fodder while the hardwood count is below the target. The count rises
    only when the player actually smelts, so every run in every town buys all cheap fodder again,
    bounded only by gold, stock and weight. Likely, not yet observed in game; candidate for its own
    ticket (count the hardwood yield of fodder already carried).
  - Update `SpeedTrading/README.md:60-64` ("Open: optional hysteresis") when this lands.
  - Run after `SPEC-MOUNT-LOGIC-DOCS.md`: its two characterization tests in
    `PartySpeedAdvisorTests.cs` pin today's mount sales; D2 (a) here changes those numbers on purpose
    and updates the tests in the same step.
