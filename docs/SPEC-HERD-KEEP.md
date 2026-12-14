# AutoTraderSpeed - Livestock inside the herd room is not sold for price

Legend: `[V-SRC]` read in the decompiled source, `[A]` assumption, `[OPEN]` must be checked first.
Origin: T-0588 item 2.

Status: decided 2026-12-14 (Gate 2) - the recommended option in every decision. Built and verified
2026-12-14 (T-0588): unit tests, probe builds, rig suite AT job `20261214-183024-11ef`.

## Problem

With "Buy livestock" on, the trader buys livestock up to the herd target (party size minus the buy-back
band, `docs/SPEC-BUDGET-DAMPING.md`). Livestock above the party size is sold as herd surplus. Livestock
inside the herd room, however, falls through to the ordinary price logic, so the herd the trader just
bought is sold again in the next town that pays well, and then bought again - the spread is paid twice.
In rig run `20261214-044529-7434` only the loss floor kept the sheep (`[floor] Hold here=46 paid=50`);
with the floor off or a better price the herd would have gone.

A related point: with the livestock policy "Keep" the sell gate has no livestock rule of its own.
Correction from the code review (2026-12-14): the policy already keeps livestock, one step earlier - with
"Keep" `SellLivestockValue` is false and the item filter drops livestock from the sell pass ("livestock not
traded", `Trading/ItemFilter.cs:149`, `AutoTraderLogicConnector.Items.cs:200`). D2 (a) therefore only adds
a second line of defence in `SellGate`; it does not change what the player sees.

## Kontext

- `AutoTrader/src/Trading/SellGate.cs:214-224` - livestock: `JunkCattle` -> `Sell`; herd-surplus budget
  > 0 -> `Sell` (budget `Livestock`); otherwise no rule -> `CheckPrice` (`:234`).
- `AutoTrader/src/SpeedTrading/PartySpeedAdvisor.cs:131-156` - sell budget only above the party size
  (`herdExcess`, above `KeepLivestockReserve`, policy "Sell surplus" only); buy budget up to
  `members - band - pack - buyPack - livestock - keptSpare`.
- `AutoTrader/src/AutoTraderMcmSettings.cs:287-298` - "Buy livestock" (default off), policy dropdown
  `Keep` / `Sell surplus` (default) / `Sell all (junk)` (`:63`), "Keep livestock (food reserve)".
- `AutoTrader/src/AutoTraderLogic.cs:226-231` - with "Sell all (junk)" the trader buys no livestock.
- `SellSettings` (`SellGate.cs:84-130`) has `JunkCattle` but neither "Buy livestock" nor the policy.
- In-game: `autotrader.budget-damping` run 2 expects a livestock block with `[sell] CheckPrice` and the
  price-threshold line (`run2.price-path-closed`, tests/InGame/README.md) - this changes with the fix.

## Decisions

- **D1 - Which livestock inside the herd room is kept from price sales?**
  - (a) Every animal, whatever the settings. In play, livestock is never traded for profit any more, also
    not loot cattle of a player who does not want a herd.
  - (b) **[recommended]** Every animal while "Buy livestock" is on (the trader maintains the herd). In
    play, the herd the trader buys stays until the party shrinks below it (then the surplus rule sells the
    excess); with "Buy livestock" off, livestock trades for price as today. Loot animals of the same kind
    join the herd - stacks cannot tell bought and looted animals apart.
  - (c) Only kinds of livestock with a vanilla purchase record. In play, close to (b), but a looted cow
    beside bought sheep is still sold for price, and the outcome depends on a record the player cannot see.
- **D2 - Does the policy "Keep" keep livestock?**
  - (a) **[recommended]** Yes: with "Keep" no livestock is sold for price either (herd surplus is not sold
    with "Keep" already). In play, the dropdown means what it says; "Sell surplus" with "Buy livestock" off
    keeps today's behaviour.
  - (b) No, unchanged. In play, "Keep" only switches off the herd-surplus sale, and animals still leave for
    a good price.

With D1 b and D2 a the rule is: livestock that is not herd surplus is kept when the policy is "Keep", or
when "Buy livestock" is on and the policy is "Sell surplus". "Sell all (junk)" stays as it is.

## Scope

In: `SellSettings` gets the two inputs, `SellGate` the keep rule with its own log reason ("livestock within
the herd room"), unit tests in `SellGateTests`, the MCM hints of "Buy livestock" and the policy (English and
German) state the behaviour, `autotrader.budget-damping` run 2 expects `[sell] Keep: livestock within the
herd room` for the livestock blocks instead of the price-path line (the check id is renamed accordingly),
`tests/InGame/README.md`, `docs/SPEC-BUDGET-DAMPING.md` note.

Out of scope: the buy side; the food reserve setting; pack animals and mounts.

## Akzeptanzkriterien

- [x] AC1 "Buy livestock" on, policy "Sell surplus", surplus budget 0: livestock -> `Keep` (unit test `Livestock_BuyOn_SurplusZero_IsKept`).
- [x] AC2 Same with surplus budget > 0: `Sell` with budget `Livestock` (unit test `Livestock_BuyOn_SurplusBudget_IsSold`).
- [x] AC3 "Buy livestock" off, policy "Sell surplus": `CheckPrice` (unit test `Livestock_BuyOff_SellSurplusPolicy_GoesToPrice`).
- [x] AC4 Policy "Keep" (either buy setting): `Keep` (unit test `Livestock_KeepPolicy_IsKept`, both buy settings).
- [x] AC5 Policy "Sell all (junk)": `Sell` (unit test `Livestock_JunkPolicy_IsSold`).
- [x] AC6 In-game `autotrader.budget-damping`: run 2 sells no livestock and logs the keep reason for it.
      (rig job `20261214-183024-11ef`: `run2.herd-room-kept` "1 livestock block(s) for [Sheep], 1 with the keep line"; `run2.no-livestock-sold` green)
- [x] AC7 Unit tests green, mod and scenario build exit 0, rig suite AT green.
      (rig job `20261214-183024-11ef`: 11/11 scenarios, 260/260 checks; probe builds of mod and scenarios exit 0, unit tests 259 passed / 2 skipped, 2026-12-14)

## Umsetzungs-Schritte (TODOs)

1. [S] `SellGate` rule + `SellSettings` fields; tests first (AC1-AC5).
2. [S] `AutoTraderLogic.BuildSellSettings` passes the two values; MCM hints EN/DE.
3. [S] Scenario check, README, SPEC-BUDGET-DAMPING note; builds; rig run together with the other T-0588
   changes.

## Verification

Unit tests; rig suite AT (`autotrader.budget-damping`).
