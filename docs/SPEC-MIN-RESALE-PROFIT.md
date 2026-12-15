# AutoTraderSpeed - Minimum profit for a resale buy (T-0623)

## Problem

The buy loop buys one unit per pass and re-quotes the price each time. A plain resale buy (report reason
`ResaleProfit`) had no minimum quantity and no minimum profit. In one game a run bought a single Clay for
6 gold (net -6); other runs read "sold 1, bought 1, net +0" and "sold 1, bought 5, net +6". Each such run also
produces a trade report the player has to click away.

## Rule

Before the first unit of a resale stack is bought, the mod estimates what the whole stack would earn and
skips the stack when that is below a floor. Only the `ResaleProfit` path is checked; mounts, pack animals,
livestock, hardwood, smelt fodder, food restocking and quest goods are never skipped by this rule.

Formula (integer arithmetic, `AutoTrader/src/Trading/MinResaleProfit.cs`):

- profit per unit = floor(average price) - current buy price, at least 0 (a NaN or infinite average counts as 0 profit)
- units = min(merchant stack amount, room under the per-good share rule, free cargo capacity / unit weight,
  available gold / buy price)
- expected profit = profit per unit x units
- floor = max(MinGold, ceil(available gold x MinPercent / 100))
- skip when expected profit < floor; a profit equal to the floor buys. Both settings 0 = rule off.
- A stack with units 0 is never a floor skip: the other buy checks decide it.

The price is the current one and is not raised per unit, so the estimate is a simple upper bound of what the
price rules let through. The share room follows the idea of `AutoTraderSpecialRules.CheckBuyMaxCapacityRule` but is
an upper bound: it can only be too high (fewer skips), for example for animals on land, which weigh nothing there.
The estimate can be off by one unit from what the pass really buys (float cargo capacity, the pass buys only
while price < gold, animals follow their own weight rules).
The decision is taken once per stack, on its first unit, so later units of an accepted stack are not cut short.
It runs after `CheckBasicBuyRequirements` has approved the unit, so a stack that cannot be bought anyway (gold,
cargo, stock) is neither logged as a floor skip nor removed from "skipped profitable"; `_pendingReason` is set only
after the check.

## Defaults and MCM

Pricing group, after "Take profit at": "Minimum resale profit (gold)" 0-1000, default 25; "Minimum resale profit
(% of gold)" 0-10, default 0 (off). The effective default floor is therefore 25 gold. A percent default of 1 was
rejected in review: 1 % of 50k gold is a floor of 500 per stack and would skip ten stacks that earn 300 each. The two
defaults are `AutoTraderConfig.MinResaleProfitGoldValue` / `MinResaleProfitPercentValue` and the matching MCM
properties, so they are easy to flip. Upgrading players get the rule with a 25-gold floor (it is on for everybody;
set both sliders to 0 to switch it off). English hints and German strings added
(`AutoTrader_Mcm_MinResaleProfitGold_*`, `AutoTrader_Mcm_MinResaleProfitPercent_*`). Bridged to
`AutoTraderConfig.MinResaleProfitGoldValue` / `MinResaleProfitPercentValue` in `AutoTraderMcmSettings.Apply`.

## Logging and the "skipped profitable" figure

One debug line per skipped stack: ` - [buy] skip <item>: expected profit X below floor Y [stack <key>]`; the key
is the mod's `StackKey` (item id, modifier id, quest flag), so tests identify the stack without the display name.
A floor-skipped stack does not count in `[rank] pass end ... skipped profitable=<n>`: that figure signals
profitable goods that lost out to gold, cargo or price, i.e. missed opportunities. A floor skip is a
deliberate rule rejection like a `BuyVerdict.Skip`, so `_lastBuyVerdict` is set to `Skip` and
`BuyRanking.CountsAsSkippedProfitable` stays unchanged.

## Acceptance criteria

- [x] AC1 Below the floor skips, exactly at the floor buys (unit tests `BelowFloorSkips`, `AtFloorBuys`,
      `PercentFloorBoundaryIsExact`).
- [x] AC2 The percent term dominates with a lot of gold (`PercentTermDominatesWithLotsOfGold`).
- [x] AC3 Both 0 disables the rule (`BothZeroDisablesTheRule`).
- [x] AC4 Other purposes are unaffected (`OtherPurposesAreNeverSkipped`).
- [x] AC5 Quantity caps applied: merchant amount, share rule, cargo, gold (`MerchantAmountCapsTheUnits`,
      `ShareRuleCapsTheUnits`, `ShareRoomMatchesTheBuyRuleBoundary`, `FreeCargoCapsTheUnits`,
      `AffordableGoldCapsTheUnits`).
- [x] AC6 MCM options in English and German; `LocalizationKeysTests` green (full suite).
- [x] AC7 Edge cases: units 0 is no skip, price 0, non-positive amount, NaN/infinite/huge average, int.MaxValue
      gold with 10 % (`UnitsZeroIsNotAFloorSkip`, `PriceZeroHasNoGoldCap`, `NonPositiveMerchantAmountGivesNoUnits`,
      `NonFiniteAverageIsNoProfit`, `HugeAverageDoesNotOverflow`, `FloorDoesNotOverflowWithHugeGold`,
      `GoldCapIsTheBindingLimit`).
- [x] AC8 In game: `min-profit.small-skipped` and `min-profit.large-bought` in `autotrader.buy-ranking` (phase C
      seeds its own market and takes the floor from the mod's skip lines). Rig job `20261215-143432-903c`: small
      `clay` stack, expected profit 48, skipped at floor 1000; large `jewelry` stack bought (16 units) at floor 1000
      (the fallback branch: not skipped at 1000, so its profit is at least the floor); suite AT 13/13 scenarios,
      368/368 checks.
- [x] AC9 The shipped default floor is proven: the defaults are the constants `MinResaleProfit.DefaultMinGold` (25)
      and `DefaultMinPercent` (0), used by `AutoTraderConfig` and the MCM properties; unit tests use the constants,
      not literals: one clay unit at +6 is skipped (`ShippedDefault_SingleClayAtPlusSixIsSkipped`), 24 is skipped,
      exactly 25 buys, 26 buys (`ShippedDefault_ProfitOneBelowTheFloorIsSkipped`,
      `ShippedDefault_ProfitExactlyAtTheFloorBuys`, `ShippedDefault_ProfitOneAboveTheFloorBuys`), and the floor with
      50k gold is the gold term alone (`ShippedDefaultFloorIsTheGoldTermAlone`).

## Verification

`dotnet test tests/SpeedTradingTests/SpeedTradingTests.csproj`; rig scenario `autotrader.buy-ranking`.
