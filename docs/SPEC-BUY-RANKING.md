# AutoTraderSpeed - Buy order by profit per scarce resource

Legend for vanilla claims: `[V-SRC]` read in the decompiled v1.5.7 source, `[A]` assumption,
`[OPEN]` must be checked before the step that depends on it.

## Problem

A buy pass works through the merchant's goods in a ranked order and buys each one until a gate
says no, so whatever is ranked first gets the gold and the cargo space. Today's rank is a single
"profit" number that ignores how much gold and weight a unit uses. It also has a sign error: for any
good the player has bought before, a higher price here ranks it higher. And one purpose-driven
purchase, direct hardwood restocking, is not ranked ahead of resale goods. When gold or cargo space
runs out during a pass, the trader therefore fills it with the wrong goods.

## Kontext

Mod (working tree, trading core already on stack keys):

- `AutoTrader/src/AutoTraderLogic.cs:101-104` - pass order per run: restock food
  (`BuyProcess(RestockFilter)`), buy, sell, buy again.
- `AutoTrader/src/AutoTraderLogic.cs:279-367` - `BuyProcess`:
  - `:299` `GetItemPrice()` (buy price), `:300` `GetAveragePrice()`.
  - `:301-305` `profit = GetProjectedProfit(price)`; only when that equals the price (no purchase
    record) is it replaced by `averagePrice - price`.
  - `:311-316` purpose-driven ranks first (`float.MaxValue`): `IsHorse()` or smelt-fodder weapons
    when `BuySmeltablesForHardwoodValue` is on.
  - `:319` the list holds `GetCurrentStackKey()`; `:323` `List.Sort` (not stable) by profit,
    descending.
  - `:327-366` buy loop: `SetCurrentElementByKey`, unit by unit through `CanBuy` and
    `ProcessTransaction` (bool).
- `AutoTrader/src/AutoTraderLogic.cs:607-690` - `CanBuy`: `BuyGate.Evaluate` (`:617`), then the
  price gate per mode, the livestock rule (`:671-680`) and the per-good capacity cap (`:683`,
  `AutoTraderSpecialRules.cs:7-17`, `MaxSharePerGood` default 15 %).
- `AutoTrader/src/AutoTraderLogic.cs:877-902` - `CheckBasicBuyRequirements`: gold
  (`_availablePlayerGold`) and weight (`_availableInventoryCapacity`) per unit.
- `AutoTrader/src/Trading/BuyGate.cs:114-119` - smelt fodder `Buy`; `:128-131` direct hardwood
  restock `Buy` (not prioritised in `BuyProcess`); `:149-185` horses (riding mounts by budget, pack
  animals by budget).
- `AutoTrader/src/AutoTraderMcmSettings.cs:104` - `MaxTotalCapacity = 90` (%).
- Tests: `tests/SpeedTradingTests` (`BuyGateTests.cs` is the pattern); in-game scenarios in
  `tests/InGame/AutoTraderSpeed.Scenarios`, the mod log is readable through `ModLogFile`.

Vanilla v1.5.7 `[V-SRC]`:

- `TradeSkillCampaignBehavior.GetProjectedProfit(element, itemCost)` returns
  `itemCost - round(AveragePrice)` with a purchase record, `itemCost` without one and `0` for an
  element with an `ItemModifier`. Called with the buy price, it measures how much more this offer
  costs than the past purchases; ranking by it puts the most expensive offer first.

## Ansatz + Architektur

**One score for both resources, purpose tiers first.** Every candidate gets
`profit = averagePrice - price`. A unit consumes `price / gold` of the remaining gold and
`weight / capacity` of the remaining cargo space. The score is profit per share of the remaining
budget:

```
score = (expectedSellPrice - price) / (price / gold + weight / capacity)
```

With plenty of gold, the score tends to profit per weight; with plenty of space, to profit per gold.
In between it weighs both. Which resource binds does not have to be detected; the log names the
dominant term per candidate (`price / gold > weight / capacity` -> gold).

```csharp
// AutoTrader/src/Trading/BuyRanking.cs - engine-free
public enum BuyPurpose { None, SmeltFodder, Hardwood, PackAnimal, RidingMount }   // higher first

public readonly struct BuyCandidate
{
    public BuyCandidate(string stackKey, int price, float weight, float expectedSellPrice, BuyPurpose purpose);
}

public enum ScarceResource { None, Gold, Capacity }

public static class BuyRanking
{
    public static float Score(in BuyCandidate c, float gold, float capacity);
    public static ScarceResource Dominant(in BuyCandidate c, float gold, float capacity);
    // Purpose tiers first (RidingMount, PackAnimal, Hardwood, SmeltFodder), then score
    // descending; stable for equal keys.
    public static List<BuyCandidate> Order(IEnumerable<BuyCandidate> candidates, float gold, float capacity);
}
```

Rules inside `BuyRanking`:

- `gold <= 0` or `capacity <= 0`: the None tier keeps the input order; nothing in it is affordable
  except weightless animals, which are purpose-driven anyway.
- Denominator `<= 0` (price 0 and weight 0): a positive profit scores `float.MaxValue / 2`, otherwise
  the profit itself.
- Negative profit ranks after every non-negative one.

`BuyProcess` changes:

- Build a `BuyCandidate` per merchant stack. `expectedSellPrice = averagePrice` (decision D2); the
  `GetProjectedProfit` call leaves the buy ranking.
- `price` is the buy price (`:299`), `weight` comes from `GetItemWeight()`.
- Purpose mapping:
  - riding mount: horse, not a pack animal
  - pack animal
  - hardwood: `ResupplyHardwoodValue`, `IsItemHardwood()` and below `EffectiveHardwoodTarget`
  - smelt fodder: `BuySmeltablesForHardwoodValue` and `IsWeapon()`
- The budgets are a snapshot of `_availablePlayerGold` and `_availableInventoryCapacity` when the
  list is built.
- Gates are untouched: `CanBuy` still decides whether and how many units are bought.
- Log: one line per candidate (`[rank] score=<s> dominant=<Gold|Capacity> purpose=<p>`). After each
  pass, one line `[rank] pass end: gold left=<g> capacity left=<c> skipped profitable=<n>`; this
  line is also what shows whether the order mattered at all. `skipped profitable` counts only
  profitable candidates of which no unit was bought and that the buy rules did not reject
  outright (first `CanBuy` verdict not `Skip`), so it shows goods that lost out to gold, cargo or price.

Rejected alternatives:

- **Detect the binding resource first, then rank by profit/price or profit/weight**: needs a
  demand estimate before the price gates have run and switches abruptly between two orders; the
  combined score degrades smoothly.
- **Exact knapsack over all candidates**: the gates are per unit and depend on live state (food
  days, hardwood count, per-good cap), so an exact plan would be invalidated by the gates anyway.
- **Not building it**: the order matters only when gold or space runs out within a pass. The
  pass-end log line measures that; the sign error and the missing hardwood tier are defects
  regardless, so at least the simpler variant is needed.

Simpler variant: fix the sign (`averagePrice - price` for all), add the hardwood tier and sort by
profit per weight. That covers the common case where cargo space binds, but buys heavy cheap goods
first when gold is short.

## Decisions

Status: decided 2026-12-13 (Gate 2) - the recommended option in every decision.

- **D1 - Scope of the ranking.**
  - (a) **[recommended]** Full combined score. In play, the order is right whether gold or cargo
    space is short.
  - (b) Simpler variant only. In play, when gold is short the trader spends it on heavy cheap goods
    first. Change under (b): `Score = profit / weight` (weight 0 -> profit), no `gold` parameter,
    `Dominant` removed; tests `GoldBound_PrefersProfitPerGold` and `Mixed_BalancesBoth` are dropped.
- **D2 - Expected sell price.**
  - (a) **[recommended]** Today's average market price (`GetAveragePrice`). In play, no extra cost
    and the same basis as the buy price gate.
  - (b) Best net nearby offer from `SPEC-LOSS-FLOOR.md` (`GetNearbySellOffers` with the transport
    discount). In play, it is more consistent with the sell side, but costs a second town scan per
    merchant stack. Change under (b): depends on step #3 of the loss-floor spec; `BuyProcess` builds
    `expectedSellPrice` from the best net offer, falling back to the average when there is none.

## Scope

In:

- `BuyRanking` (engine-free) and its unit tests.
- `BuyProcess` builds candidates and orders them with `BuyRanking`; profit sign fixed; hardwood
  restock in the purpose tier; ranking and pass-end log lines.
- One in-game scenario.

Out of scope:

- Changing any buy gate, budget or amount (only the order changes).
- Food restock specifics (the restock pass keeps running first and uses the same score).
- Reworking the price gates per mode or `GetProjectedProfit` on the sell side
  (`SPEC-LOSS-FLOOR.md`).

Files: 2 production (1 new) plus the csproj, 4 test (2 new).

## Akzeptanzkriterien

- [x] AC1 Purpose-driven candidates always come before resale candidates, in the order riding
      mount, pack animal, hardwood restock, smelt fodder.
- [x] AC2 A hardwood stack the direct restock rule would buy (`BuyGate.cs:128`) is in the purpose
      tier.
- [x] AC3 Profit is `averagePrice - price` for every candidate; a purchase record for the same good
      no longer changes its rank.
- [x] AC4 With gold far above need, resale candidates are ordered by profit per weight; with cargo
      space far above need, by profit per gold; in between by the combined score.
      (unit tests `BuyRankingTests`: `CapacityBound_PrefersProfitPerWeight`,
      `GoldBound_PrefersProfitPerGold`, `Mixed_BalancesBoth`; in-game scenario `autotrader.buy-ranking`,
      job `20261214-044529-7434`: `A.descending` and `A.dominant` (11 of 11 Gold-bound), `B.descending`
      and `B.dominant` (11 of 11 Capacity-bound))
- [x] AC5 Candidates with equal tier and score keep the merchant roster order.
- [x] AC6 Each candidate logs score, dominant resource and purpose; each pass logs gold left,
      capacity left and the number of skipped candidates with positive profit.
      (in game, job `20261214-044529-7434`, `AutoTrader.log`: lines `[rank] score=... dominant=...
      purpose=...` and `[rank] pass end: gold left=... capacity left=... skipped profitable=...`;
      scenario checks `A.pass-end`, `B.pass-end`, `A.descending`, `B.descending` parse them)
- [x] AC7 For the same merchant stock and party state, the set of goods that pass `CanBuy` and the
      units each gate allows are unchanged; only the order differs.
- [x] AC8 No division by zero for zero weight, zero price or a non-positive budget; no savegame
      data; all existing unit tests stay green.

## Umsetzungs-Schritte (TODOs)

1. [P] haengt ab von: - | betrifft: `tests/SpeedTradingTests/BuyRankingTests.cs` (new),
   `tests/SpeedTradingTests/SpeedTradingTests.csproj`, `AutoTrader/src/Trading/BuyRanking.cs` (new) |
   Tests first (red): `PurposeTiers_AlwaysFirst_InTierOrder`, `HardwoodTier_BeforeProfitGoods`,
   `CapacityBound_PrefersProfitPerWeight`, `GoldBound_PrefersProfitPerGold`, `Mixed_BalancesBoth`,
   `NegativeProfit_RanksLast`, `EqualScores_KeepInputOrder`, `ZeroPriceZeroWeight_NoDivideByZero`,
   `NonPositiveBudget_KeepsInputOrder`, `Dominant_NamesLargerShare`. Then implement `BuyRanking` as
   cut above and add the `<Compile Include>`.
2. [S] haengt ab von: 1 | betrifft: `AutoTrader/src/AutoTraderLogic.cs`,
   `AutoTrader/src/AutoTrader.csproj` | In `BuyProcess` (`:279-367`) replace the
   `KeyValuePair` list and `List.Sort` with `BuyCandidate` and `BuyRanking.Order`; remove
   `GetProjectedProfit` from the ranking (`:301-305`); map the purpose (`:311-316` plus hardwood
   restock); keep `averagePrice` per stack for `CanBuy`; write the `[rank]` lines and count skipped
   profitable candidates (positive profit, zero units bought); add `Trading\BuyRanking.cs` to the
   csproj.
3. [S] haengt ab von: 2 | betrifft: `tests/InGame/AutoTraderSpeed.Scenarios/BuyRankingScenario.cs`
   (new), `tests/InGame/AutoTraderSpeed.Scenarios/AutoTraderSpeed.Scenarios.csproj` | Scenario
   `autotrader.buy-ranking`, thresholds mode with a high buy threshold, `DebugMode` on. Phase A:
   gold set to 2000, cargo empty. Phase B: gold 50000, cargo filled with ballast to just under the
   quota. Each phase: trade, read the `[rank]` lines of the profit pass from the mod log, assert
   that resale candidates are listed by descending score and that the dominant resource is gold in
   A and capacity in B. `finally`: remove the ballast, `TradeStateBackup`.
4. [S] haengt ab von: 3 | betrifft: - | Build, unit tests, then the in-game suite on the test rig
   (add the scenario id to suite `AT` in the rig repo, separate commit).

Welle 1: #1 - Welle 2: #2 - Welle 3: #3 - Welle 4: #4

## Verification

Pre (close before the step that depends on it):

- `[OPEN]` before #3: the town in the scenario must offer at least three resale goods that pass the
  price gate; the scenario checks this in its setup and fails with a clear message otherwise.
- `[A]` `GetItemWeight()` returns the per-unit weight that `CheckBasicBuyRequirements` uses, and 0
  for animals on land (as `PartySpeedAdvisor` documents).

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

AC1-AC5 and AC8 are proven by unit tests on `BuyRanking`; AC4 and AC6 in game by the scenario;
AC7 by review of the diff (gates untouched) and the unchanged `BuyGate` tests.

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577): design analysis of three trading improvements; this spec is
improvement B ("buy order by profit per scarce resource").

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended)
- Mode: normal
- Welle 1: [x] #1
- Welle 2: [x] #2
- Welle 3: [x] #3
- Welle 4: [x] #4
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped.
- AC: see above
- Notes:
  - The ranking is greedy: it fixes the order, not the amounts. Per-good caps and per-unit gates can
    still leave gold or space unused; the pass-end log line makes that visible.
  - If `SPEC-BUDGET-DAMPING.md` lands first, livestock purchases are bounded by a herd budget; they
    stay in the None tier here (price-driven).
