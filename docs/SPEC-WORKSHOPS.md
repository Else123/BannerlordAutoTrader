# SPEC: workshop output share (T-0629), slice 1 = shadow mode

## What slice 1 does

AutoTrader plans, for each workshop you own, how much of its trade-good output it would put into the town warehouse
instead of selling it to the town (the "output to warehouse" share of the clan screen). In this slice it **only logs the plan**
to the proof log. It never calls a setter (`SetStockProductionInWarehouseRatio`, `SetIsGettingInputsFromWarehouse`) and moves
no items. Inputs, pickup and restore are not part of this slice.

The option is the MCM switch **Manage my workshops** (group "6. Warehouse", default on). Off = nothing is evaluated and nothing
is logged; the saved ledger is kept.

## When it runs

- Daily tick (`TradeBehavior.OnDailyTick`): every owned workshop is evaluated once per campaign day. The band comes from the
  player's gold against the cash floor C of the last AT run in this session; before the first run the band is taken as
  Comfortable and the line says "band unknown".
- AT's own trade run in a town (not caravans): the visit is recorded in the ledger at the end of `PerformAutoTrade`, after
  `DepositUnsoldGoods`. No workshop is evaluated in the run.

## The rule (summary)

The rule lives in `AutoTrader/src/Trading/WorkshopPlanner.cs` (state and visit rhythm: `WorkshopLedger.cs`); this slice does not change it.

- `A = sum_c q_c (N_c (1 - h) - K_c) / sum_c q_c K_c`: the advantage of stocking over a town sale.
  `q_c` units per day, `K_c = min(1000, town price)` is the credit, `N_c` the best net sale price in another town within the search
  radius (transport 5 % per 100 distance by default), `h` the risk haircut.
- Constants: `h = 0.10`, +0.10 when the town's faction is not the player's; dead band +-5 %; EMA `Abar = 0.3 A + 0.7 Abar` at most
  once per day; share in steps of 0.25; 7-day hold between changes (forced changes skip it); stale after 2 x V_T days without a visit;
  V_T = EMA of the gaps between AT visits (default 7, clamped 3..30); capital guard (the workshop's own `InitialCapital` and
  `WorkshopModel.DailyExpense`, read from the engine); warehouse room (`WarehouseCapacity` minus the stored weight).
- A town AT has never visited counts as stale: share forced to 0, reason `NeverVisited` ("never visited").
- Only paid productions count: every input and output of the production is a trade good (vanilla credits and charges nothing
  otherwise). `q_c` = speed x count per output; the input cost `I` = the item price once per input entry and cycle (count does not multiply).
- `N_c` radius: unlimited when "use weighted value" is on or the search radius is above 999 (as the other market scans).
- Band: Short forces 0, Recovering never raises, Comfortable allows the rate.
- Representative item per output category: the cheapest producible item (vanilla `IsProducable`: not multiplayer, not
  `NotMerchandise`, not crafted by the player) of the category with culture none, `neutral_culture` or the town's culture, else the
  cheapest producible item of the category (`WorkshopRules.PickRepresentative`). Cached per campaign (reset with the ledger).
- Worked example (proposal, 3.1): K = 50, transport factor 0.925 at distance 150, h = 0.10. Break-even price is
  `1.05 x 50 / (0.925 x 0.9) = 63.06`. A sell price of 63 therefore does not enter; **the example enters at 64, not 63**.

## Proof lines

Written only with the Proof log setting on (`AutoTraderHelpers.Proof`). Formats: `Diagnostics/ProofLines.cs`.

```
[workshop] Brewery (Sargot): share 0% -> target 50% (held 50%), A +8.2%, Abar +6.0%, stock vs sell now +12/day, reason StockingPays: stocking pays after transport and risk, shadow
[workshops] day 412: 3 evaluated, 2 differ from vanilla, 1 new shadow changes, stock vs sell now +12/day, 0 foreign
[workshop] management off for this session (probe failed: ...)
```

- `share` is the vanilla share now, `target` what the planner wants, `held` what it holds after the 7-day hold, `A`/`Abar` the
  advantage and its average, `stock vs sell now` the expected profit per day of the target against selling everything to the town.
- `, N partial` (N towns whose price could not be read were left out of the best price elsewhere) and `, band unknown` stand before
  `, shadow`, in this order. `band unknown` shows while no AT run of this session has computed the cash floor.
- Daily total: `differ from vanilla` = the target share differs from the vanilla share now and the hold allows it; `new shadow changes`
  = the share AT holds in shadow mode changed today.
- A failure also writes one `[error]` line (`AutoTraderHelpers.LogError`). An unreadable town price and an unreadable workshop log once per
  session; the unreadable workshop is skipped, its ledger entry kept, and the feature stays on.

## Save data and removability

- SyncData key `AutoTraderSpeed_Workshops` in `TradeBehavior`: one plain string, header `ATW1`, ints and strings only
  (`WorkshopLedger.Serialize` / `Parse`), like the trade report history.
- Per workshop (`settlementStringId/tag`): the workshop type StringId, smoothed advantage, last evaluation day, held share, last change day.
  Per town: last visit day, V_T. A stored state of another type counts as none (Fresh); at each daily evaluation the entries of workshops no
  longer owned are removed. The format ATW1 was extended in place (not released yet).
- Session state (day guard, cached items, cash floor) is reset when `TradeBehavior` is created (new campaign or load); a day earlier than the last
  evaluated one is evaluated again. A trade run books its visit in the ledger also while the MCM switch is off.
- Damaged or unknown data loads as an empty ledger; `DroppedReason` is logged once. Without the mod the key is ignored. Nothing in
  the game is changed by this slice, so removing the mod leaves vanilla settings as they were.

## The probe

Once per session, with the first owned workshop: `Campaign.Current.GetCampaignBehavior<IWorkshopWarehouseCampaignBehavior>()` is not
null and the getters (`GetStockProductionInWarehouseRatio`, `IsGettingInputsFromWarehouse`, `GetWarehouseItemRosterWeight`) succeed.
On a failure, or any exception later in the workshop code, AT logs one error and one proof line, switches workshop management off for the
session, and never aborts the trade run. Without an owned workshop the probe is tried again on the next day.

## Slice 2 (later): applying the share, inputs, pickup

Applying the share through the setters (when the trade run is booked), delivering inputs with the inputs flag, picking stocked goods up,
the basis ledger, restore when the switch is off, and the override check. Slice 2 starts only after shadow data shows how often
stocking beats a town sale.
