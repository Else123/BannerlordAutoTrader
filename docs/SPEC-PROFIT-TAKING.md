# AutoTraderSpeed - Adjustable profit-taking threshold

Legend: `[V-SRC]` read in the decompiled source, `[A]` assumption, `[OPEN]` must be checked first.
Origin: T-0588, request "take small profits" (early game without income every small profit counts).

Status: decided 2026-12-14 (Gate 2) - the recommended option in every decision. Built and verified
2026-12-14 (T-0588): unit tests, probe builds, rig suite AT job `20261214-183024-11ef`.

## Problem

In the default pricing mode ("Trade rumours") a good the trader bought is sold once it fetches 25 % over
its average purchase price, or more than 1.2 times the market average (`docs/SPEC-LOSS-FLOOR.md`, D2 a).
The 25 % is fixed. Early in a campaign, without fiefs or caravans, a 5-15 % profit per trip is worth
taking, but the trader carries such goods on until some town pays +25 %.

## Kontext

- `AutoTrader/src/Trading/SellRules.cs:38-49` `PriceAllowsSale`: rumours mode
  `profitTaking = averagePurchase > 0 && price >= averagePurchase * 1.25f`, or `priceFactor > 1.2f`.
  Thresholds mode: `priceFactor >= sellThresholdPercent / 100` (no purchase-price trigger).
- `AutoTrader/src/AutoTraderLogic.cs:961-975` calls it in rumours mode with `sellThresholdPercent = 0`;
  the comment there names the 25 %.
- Loss floor (`Trading/LossFloor.cs`, MCM "Never sell below purchase price", "Margin over purchase price")
  is a veto that only holds sales back; it does not trigger one. Unchanged.
- MCM group Pricing (`AutoTraderMcmSettings.cs:74-113`), bridge to `AutoTraderConfig` (`:340-360`),
  localization `std_autotrader_strings_de.xml` (every MCM text has a German entry, checked by
  `LocalizationKeysTests`), example profile `docs/examples/example-profile.json` (`ExampleProfileTests`).
- Tests: `tests/SpeedTradingTests/SellRulesTests.cs` (`Rumours_ProfitTaking_SellsAt125PercentOfPaid`).

## Decisions

- **D1 - How is the threshold set?**
  - (a) **[recommended]** A new MCM slider "Take profit at (% of purchase price)", 101-200, default 125.
    In play, nothing changes until the player lowers it; at 110 every bought good sells as soon as a town
    pays 10 % over what it cost.
  - (b) The same slider with a lower default (e.g. 110) for everybody. In play, all players get more,
    smaller sales and the trader turns its cargo over faster; existing players notice a change.
  - (c) No slider; the threshold drops automatically while the party is poor (e.g. below some gold amount).
    In play, small profits early and +25 % later without touching settings, but the trader's behaviour then
    depends on a hidden rule that is hard to predict and to test.
- **D2 - Which pricing mode uses it?**
  - (a) **[recommended]** Only "Trade rumours", where the purchase-price trigger exists today. In play,
    "Fixed thresholds" keeps working only from its two sliders, as its hint promises.
  - (b) Both modes: thresholds mode also sells a bought good at the profit-taking percentage. In play, a
    good bought far below average can be sold before the sell threshold is reached; the mode stops being
    "just the two sliders".

The 1.2-times-market-average trigger for goods without a purchase record stays as it is (both options).

## Scope

In: the slider (name, hint, English and German text), config bridge, `SellRules.PriceAllowsSale` takes the
percentage instead of the constant, the logic passes it and its log line names it, unit tests, README
settings table if it lists the Pricing options, example profile only if `ExampleProfileTests` requires every
option.

Out of scope: the buy side, the loss floor, trade rumours as a price source.

## Akzeptanzkriterien

- [x] AC1 Default 125: every existing `SellRulesTests` case gives the same result (unit tests unchanged; the new parameter defaults to 125).
- [x] AC2 Threshold 110, purchase 100: price 110 sells, price 109 does not (when the market-average trigger
      does not fire) (unit test `Rumours_ProfitTakingPercent_SetsThePurchaseTrigger`).
- [x] AC3 Thresholds mode ignores the setting (D2 a) (unit test `Thresholds_IgnoresProfitTakingPercent`).
- [x] AC4 The MCM option exists in English and German; `LocalizationKeysTests` green (full suite run).
- [x] AC5 The sell log line in rumours mode names the threshold used.
      (code: `AutoTraderLogic.CanSell` rumours branch logs `profitTakingPercent: <n>`; no rig scenario runs the rumours mode, so not seen in a log)
- [x] AC6 Unit tests green, mod build exit 0.
      (probe builds of mod and scenarios exit 0, unit tests 259 passed / 2 skipped, 2026-12-14); review finding W2 fixed (integer comparison, test `Rumours_ProfitTakingPercent_ExactHitSells`)

## Umsetzungs-Schritte (TODOs)

1. [S] `SellRules.PriceAllowsSale(..., int profitTakingPercent)`; tests first (AC1-AC3).
2. [S] MCM slider + config + German text; `AutoTraderLogic` passes the value and logs it.
3. [S] Docs (README settings section if present), build, tests.

## Verification

Unit tests; MCM text by `LocalizationKeysTests`; the German MCM page is part of the maintainer's pending sight check
(T-0577). No in-game scenario: the trigger is engine-free and the call site is one argument.
