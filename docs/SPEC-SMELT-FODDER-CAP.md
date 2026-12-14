# AutoTraderSpeed - Smelt fodder purchases stop at the hardwood the party already has coming

Legend for vanilla claims: `[V-SRC]` read in the decompiled source, `[A]` assumption, `[OPEN]` must be
checked before the step that depends on it. Origin: T-0588 item 1.

Status: decided 2026-12-14 (Gate 2) - the recommended option in every decision. Built and verified
2026-12-14 (T-0588): unit tests, probe builds, rig suite AT job `20261214-183024-11ef`.

## Problem

With hardwood supply "Buy smeltable weapons" (or "Both"), the trader buys every cheap weapon whose smelt
yield is worth its price, unit by unit, as long as the hardwood **in stock** is below the target. Buying a
weapon does not change the stock - only smelting does - so within one pass the condition never turns
false: the pass buys cheap weapons until gold or cargo runs out. Across passes it is the same: the
weapons already carried for smelting are not counted, so a player who has not smelted yet gets more
fodder in every town. Example: target 50, stock 10, each weapon yields 1-2 hardwood - 40 weapons would
cover the gap, the trader buys all it can afford.

## Kontext

- `AutoTrader/src/Trading/BuyGate.cs:114-120` - the fodder rule: `HardwoodCount < HardwoodTarget` and
  `Price <= HardwoodSmeltYield * HardwoodUnitValue` -> `Buy`. `:129-132` the direct hardwood rule uses the
  same `HardwoodCount`.
- `AutoTrader/src/AutoTraderLogic.cs:405-421` - the per-unit loop calls `CanBuy` -> `BuyGate.Evaluate` for
  every unit; `BuildBuySettings` (`:823-841`) reads `GetHardwoodCount()` (stock only) each time.
- `AutoTrader/src/AutoTraderLogic.cs:335-336, 358-362` - `BuyRanking.PurposeFor` puts fodder in its own
  tier while `hardwoodCount < hardwoodTarget` (stock only, read once per pass).
- `AutoTrader/src/AutoTraderLogicConnector.Items.cs:145-154` - `GetCurrentItemHardwoodSmeltYield()`
  (`SmithingModel.GetSmeltingOutputForItem(item)[Wood]`); `AutoTraderLogicConnector.Party.cs:254-257`
  `GetHardwoodCount()`.
- Sell side (`Trading/SellGate.cs:181-188`) keeps cheap fodder while the stock is below the target; it is
  not part of this change (see Scope).
- `AutoTraderLogic.cs:657-686` `DecideSmeltablePurchase` is not called anywhere (dead code from before
  `BuyGate`).

## Decisions

- **D1 - What counts towards the hardwood target on the buy side?**
  - (a) **[recommended]** Stock plus the wood yield of the weapons the party carries (except weapons the
    player crafted), plus the yield of every weapon bought in the running pass. In play, the trader buys
    only as much fodder as is missing for the target and stops; weapons already carried (loot, fodder from
    earlier towns, kept higher-tier weapons) reduce the purchase. It can buy slightly less than needed when
    the party carries weapons the player does not intend to smelt.
  - (b) Stock plus the yield of fodder bought in the running pass only. In play, one pass never overshoots,
    but every town buys the gap again while the player has not smelted.
  - (c) A fixed number of fodder weapons per pass (new MCM setting). In play, simple to predict, but not
    related to the actual need.
- **D2 - Does the direct hardwood purchase use the same count?**
  - (a) **[recommended]** Yes. In play, carried fodder also reduces the hardwood bought directly, so the two
    supply routes ("Both") do not fill the same gap twice.
  - (b) No, direct hardwood keeps counting the stock only. In play, with "Both" the party can end up with
    target-worth of hardwood plus target-worth of fodder.

## Scope

In:

- `BuySettings` gets the count to compare with (the stock stays a separate value for the log); `BuyGate`
  fodder and hardwood rules and `BuyRanking.PurposeFor` compare it with the target.
- Connector: one call that sums the wood yield of the carried weapons (D1 a), read once per buy pass; the
  logic adds the yield of each fodder unit it buys during the pass.
- Unit tests in `BuyGateTests` / `BuyRankingTests`.
- Removal of the unused `DecideSmeltablePurchase` (superseded by `BuyGate`, now also wrong).

Out of scope:

- The sell side: carried fodder stays protected while the stock is below the target, as today. That is
  consistent with D1 (a): a weapon is only bought while the count is below the target, so nothing bought is
  later sold as "not needed".
- Smelting itself; the mod never smelts.

## Akzeptanzkriterien

- [x] AC1 Stock 10, target 50, carried weapons yielding 0 wood, merchant offers cheap fodder with yield 2:
      the gate buys while `10 + 2 * bought < 50` and skips from the 20th unit on (unit test).
      Proof: `BuyGateTests.SmeltFodderStopsWhenTheBoughtYieldCoversTheGap` - 20 units are bought (yield 40,
      reaching 50), the next one (`bought` = 20) is skipped; "20th unit" counted from 0.
- [x] AC2 Stock 10, target 50, carried weapons yielding 40 wood: no fodder and (D2 a) no hardwood is bought
      (unit test). Proof: `BuyGateTests.CarriedSmeltYieldThatCoversTheGapStopsFodderAndHardwood`,
      `HardwoodIsStillBoughtWhileStockPlusCarriedYieldIsShort`.
- [x] AC3 Player-crafted weapons do not count towards the yield (connector rule, code review; the unit tests
      cover the gate with the summed figure).
      (code review 2026-12-14: `GetCarriedSmeltHardwoodYield` skips `IsCraftedByPlayer` weapons)
- [x] AC4 The ranking puts fodder in its tier only while the count (not the stock) is below the target (unit
      test). Proof: `BuyRankingTests.SmeltFodder_TierFollowsStockPlusCarriedYield_NotTheStockAlone`,
      `Hardwood_TierAlsoCountsTheCarriedYield`.
- [x] AC5 Log: the `[buy]` decision line for fodder names stock, carried yield and target.
      (code: `AutoTraderLogic.CanBuy` `[buy]` line adds stock, carried yield and target; each pass logs `[hardwood] stock=.. carried yield=.. target=..`, seen in rig job `20261214-183024-11ef`)
- [x] AC6 Unit tests green, mod build exit 0.
      (probe builds of mod and scenarios exit 0, unit tests 259 passed / 2 skipped, 2026-12-14)

## Umsetzungs-Schritte (TODOs)

1. [S] `BuyGate`/`BuySettings`: compare the pending count; tests first (AC1, AC2, AC4).
2. [S] Connector `GetCarriedSmeltHardwoodYield()` (weapons in `MobileParty.MainParty.ItemRoster`, yield x
   amount, `IsPlayerCraftedWeapon` excluded); `AutoTraderLogic` reads it once per pass and adds the yield of
   each bought fodder unit; ranking and gate use it.
3. [S] Remove `DecideSmeltablePurchase`; build, tests.

## Verification

- Unit tests (`dotnet test tests/SpeedTradingTests/SpeedTradingTests.csproj`).
- No new in-game scenario: the pass wiring is the same loop the buy-ranking scenario already runs; the rig
  suite AT runs once for all T-0588 changes together.
