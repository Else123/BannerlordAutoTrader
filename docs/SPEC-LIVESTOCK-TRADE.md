# AutoTraderSpeed - Livestock as trade goods (T-0650 follow-up)

Legend: `[V-SRC]` read in this repo (file:member), `[A]` assumption not verified in code, `[OPEN]` must be checked before the step that depends on it.
Origin: livestock research T-0650 (rig scenario `autotrader.livestock-measure`, commit b0e5695). Ticket id of the build task not given `[A]`.

Status: requirements decided by the coordinator 2026-12-16 (binding, see "Requirements"); decisions D1-D9 taken at Gate 2; built and merged (main fddab7f), all acceptance criteria verified.

## Problem

AutoTrader never trades livestock for profit. The buy side filters it unless "Buy livestock" is on (`ItemFilter.IsFiltered`, "livestock not traded", `Trading/ItemFilter.cs:164-168`; the switch is `AutoTraderLogicConnector.Items.cs:210`), and then buys it only for the herd target (reason `LivestockForHerd`, `AutoTraderLogic.CanBuy` :1487-1511). The sell side sells herd surplus above the party size (`SellGate.cs:265-282`, `PartySpeedAdvisor.Recommend` :131-143) and keeps everything else when "Buy livestock" is on or the policy is "Keep".

Measured facts (coordinator, rig, game v1.5.7; not re-measured here):
- Livestock weighs 0 on land, capacity unchanged. Herd speed penalty is 0 while `herd <= men`, above it `max(-0.8, -0.3 * (herd - men) / men)` of base speed. Herd = `NumberOfPackAnimals + NumberOfLivestockAnimals + max(0, NumberOfMounts - NumberOfMenWithoutHorse)` `[V-SRC: tests/InGame/AutoTraderSpeed.Scenarios/LivestockMeasureScenario.cs:233, AutoTrader/src/SpeedTrading/README.md]`.
- Selling n animals in one town drops the sell price per unit (cow 159 -> 108 at the 12th unit; sheep 137 -> 66 at the 20th); the buy price barely moves (cow 81 -> 90 over 19 units; sheep/hog flat).
- Best town pairs keep 87-300 % net at 20 animals; the median of pairs with >= 10 % first-unit net keeps 23-64 %; the median over ALL pairs is thin (cow +1.6 %, sheep +9.8 %, hog -9 %). A rule that looks only at first-unit prices would lose money; selecting by impact-adjusted margin is the whole point.
- Vanilla slaughters livestock as food only when other food is gone; livestock meat counts in total food days.

## Requirements (binding, from the coordinator)

1. MCM switch "Trade livestock" (EN + DE), default ON.
2. Herd hard-capped at the number of men (speed penalty 0), counting existing livestock and herd animals as the vanilla penalty counts them; the cap holds across all buys of one run.
3. Buy only with an expected net margin after price impact and after a capital-binding cost for the travel days to the expected sell town; threshold is an MCM setting, default 10 %. Same profit rules as other goods (minimum resale profit).
4. Cash floor (T-0628) and grain reserve (T-0647) untouched; livestock respects the cash floor like any trade good and is never counted as or used for the grain reserve.
5. Sell side: trade livestock sells for profit like other goods; no fight with HerdSurplus, KeepLivestockReserve, BuyLivestock. Traded livestock under the cap is NOT surplus; define exactly what HerdSurplus sells afterwards.
6. Proof log lines for livestock buy and sell with reason, margin and `herd=H/M`; report reason(s) EN/DE.
7. Unit tests (engine-free) and one rig scenario with concrete checks.

## Goal

With "Trade livestock" on, AT buys cattle/sheep/hogs where a nearby town pays clearly more, keeps the herd at or below the number of men so the party never slows down, and sells the animals at a town that pays a profit - using the same minimum-profit and cash-floor machinery as every other trade good.

## Non-goals

- No routing: the mod never moves the party (as in SPEC-LOSS-FLOOR). The destination is an estimate, not a commitment.
- No caravan mode (`IsCaravan`): the herd figures read the main party `[A: caravan trades use another party; not verified]`.
- No change to pack animal, riding mount or food rules; no new chat line; no savegame data; no Harmony patch.
- No release of livestock by the cash-floor release pass (`CashFloor.IsReleasable` keeps excluding livestock).
- Sea (War Sails fleet basis) is not specially designed: animals keep their sea weight in `CheckBasicBuyRequirements` (`AutoTraderLogic.cs:1850-1876`), the herd term does not exist at sea (SPEC-SEA-ANIMALS), so the land cap is simply kept (conservative).

## Kontext (verified by reading)

- Pass order per run: `BuyProcess(RestockFilter)`, `BuyProcess(BuyFilter)`, `Sell()`, `ReleaseHeldGoods()`, `BuyProcess(BuyFilter)`, `DepositUnsoldGoods()` (`AutoTraderLogic.cs:234-240`). Livestock is bought in two passes; the cap must hold across both.
- `CanBuy` order for livestock today: `BuyGate.Evaluate` returns `CheckPrice` (no livestock rule, `BuyGate.cs:203-273`) -> generic price gate (`:1453-1485`) -> `CheckBuyCattleCondition` (`BuyLivestock && IsLivestock`, `AutoTraderSpecialRules.cs:20-23`) -> herd budget `_buyLivestockBudget` (`:1487-1511`), reason `LivestockForHerd`. Resale takes the last branch (`CheckBuyMaxCapacityRule`, `IsBelowMinResaleProfit` `:1548-1564`, reason `ResaleProfit`).
- Herd budgets are snapshots at run start (`ComputeMountBudgets` :717-790; `PartySpeedAdvisor.Recommend` :154-159: `buyLivestock = max(0, members - band - pack - buyPack - livestock - keptSpare)`), decremented per unit in `ConsumeBuyBudget` (:1615-1634).
- `SellGate` livestock branch: `JunkCattle` -> Sell; `budgets.Livestock > 0` -> Sell `HerdSurplus`; `KeepLivestock || BuyLivestock` -> Keep `NeededForHerd`; else falls to the price logic (`SellGate.cs:265-282`). Herd surplus = `max(0, pack + livestock - members)`, sellable `livestock - KeepLivestockReserve` (`PartySpeedAdvisor.cs:136-143`). Budgeted animal sales are never loss-vetoed (`SellRules.LossVetoApplies` :22-36).
- Sell price logic (`CanSell` :1762-1805, `SellRules.PriceAllowsSale` :58-87): rumours mode sells at >= 125 % of the average purchase price (`ProfitTakingPercent`) or `price / average > 1.2`; thresholds mode `price / average >= SellThreshold`. `CanSell` runs per unit with a live re-quote (`GetCostOfRosterElement`).
- Minimum profit: `MinResaleProfit.Floor` (gold / % of gold) and `Check` (`Trading/MinResaleProfit.cs:58,112`), applied only to `ResaleProfit` (`AutoTraderLogic.cs:1529`).
- Expected resale price for other goods: `GetAveragePrice()` = average of buy and sell prices of towns in `SearchRadius` (`AutoTraderLogic.cs:1947-1975`); `BuyRanking` uses it (SPEC-BUY-RANKING D2 a). A per-destination estimate exists too: `ILogicConnector.GetNearbySellOffers()` -> `MarketOffer(sellPrice, distance, townName)` = first-unit sell price and `MapDistanceModel.GetDistance` of every town in the radius (`AutoTraderLogicConnector.Market.cs:121-150`, used by the loss floor and the report).
- **AT has no travel-time estimate.** `GetPartySpeed()` (`MobileParty.Speed`, `AutoTraderLogicConnector.Party.cs:90-95`) is only written into the trade report. Distances and speed exist; days do not. New: `days = distance / (speed * 24)` `[A: GetDistance is in map units and MobileParty.Speed in map units per hour; verify, see Risks]`.
- Cash floor: buy gold is `_availablePlayerGold = initialGold - W` (`AutoTraderLogic.cs:171-172`), `SkipByReleaseBudget(reason, price)` (:366-377) runs in every `CanBuy` buy branch, food-only mode blocks non-food at the top of `CanBuy` (:1403-1408), `CashFloor.IsDiscretionary` covers only hardwood and riding mounts (`CashFloor.cs:291`).
- Grain reserve: `FoodReserve.GrainDays` counts grain units only (`GetGrainCount`); `IsConsumable = ItemObject.IsFood` is false for animals (`AutoTraderHelpers.cs:273-278`); `IsTradeGood` is true for `ItemType.Animal` (`:265-271`), so livestock also obeys "Buy/Sell trade goods" (`ItemFilter.cs:170`).
- Proof log: `ProofLines.Transaction` and `ProofTradeGrouper` merge consecutive units of one item, direction and reason into one `[buy]`/`[sell]` line (`Diagnostics/ProofLines.cs:30-35,224-271`); nothing is logged per skipped item.

## Terms

- `men` = `PartyBase.NumberOfAllMembers` (`GetNumPartyMembers`, the figure `ComputeMountBudgets` already uses) `[A: equals MemberRoster.TotalManCount, the "men" of the rig's M1 formula check; rig check AK2b]`.
- `herd` = `pack + livestock + max(0, mounts - foot)` read with the vanilla roster properties (`NumberOfPackAnimals`, `NumberOfLivestockAnimals`, `NumberOfMounts`, `PartyBase.NumberOfMenWithoutHorse`), exactly the expression the rig measured against the speed model. The existing snapshot counts pack animals and mounts by `HorseComponent` flags, so a new connector call `GetHerdFigures()` is added instead of reusing `PartySnapshot`.
- `band` = `TradeBuffer.Band(men, TradeBufferPercentValue)` (MCM "Buy-back buffer (%)", default 10); `stopAt = men - band`.
- `HerdLedger` (new, engine-free, run-local): `pack`, `livestock`, `excessMounts` taken from `GetHerdFigures()` at run start; `Bought(kind)` / `Sold(kind)` called in `ProcessTransaction` for livestock and pack animals. It does not depend on whether the party roster is live inside the trade screen `[A: not verified; rig check AK2b compares the ledger with the roster after the run]`.
- `reserved` = remaining `_buyPackBudget + _buyLivestockBudget` (animals the run is still entitled to buy for other reasons).
- `room = max(0, stopAt - ledger.herd - reserved)`. The hard cap is `men`: `ledger.herd + reserved <= men` always holds because `stopAt <= men`.
- `K` (herd keep) = `KeepLivestockReserve`, and with "Buy livestock" on `max(KeepLivestockReserve, HerdLivestockTarget)`, where `HerdLivestockTarget = max(0, men - band - pack - buyPack - keptSpare)` is the livestock count the herd budget aims for (new field of `MountRecommendation`, computed next to `buyLivestock`). Trade units are the livestock above `K`.
- `q` (queue position) = `max(0, ledger.livestock - K)` before the unit: how many animals will be sold into the destination before this one.
- `p` = live buy price of the next unit (`GetCostOfRosterElement`); `s` = first-unit sell price at a destination (`MarketOffer.SellPrice`).

## Decisions

Constants live as named `const` in `Trading/LivestockTrade.cs`; none is a setting except the margin.

- **D1 - Price impact model (sell price falling per unit).**
  - (a) **[recommended]** Power-law decay per queue position with a conservative exponent: the unit at position `q` sells for `floor(s * (1+q)^-0.28)` (`SellImpactExponent = 0.28`). The price falls steeply first, then flatter; the exponent is fitted to the M4 rig measurement of cow, sheep and hog (job 20261216-011020-a758): 0.27 keeps the lot revenue at or below every measured lot and 0.28 also every last unit (k=5/10/20), 0.28 keeps a small buffer. Against the first data points: cow q=11 -> 79 vs measured 108; sheep q=19 -> 59 vs measured 66, so the model is below the measurements (the earlier `0.96^q` model overestimated the high-price towns, measured/model revenue 0.82-0.93). No unit beyond `MaxLotUnits = 20` of one item per run (the measured range, no extrapolation). Buy impact for the lot plan: `BuyImpactPercentPerUnit = 1` (measured +0.6 %/unit cow, flat sheep/hog); the live per-unit gate uses the real quote, so this only sizes the plan. Fitted to the M4 lots of three animals; the proof log prints estimate and realized margin so the constants can be calibrated.
  - (b) Simulate the vanilla price model (`TradeItemPriceFactorModel.GetPrice` with supply/demand of the destination after n sales). Exact in principle, but it needs the destination's internal market data, a decompile check of v1.5.7 `[OPEN]`, and breaks with game updates (`GameDriftTests` exist for such drift). Rejected for now; (a) is replaceable by (b) behind the same `LivestockTrade.SellPriceAt(s, q)` function.
  - (c) First-unit net only, like other goods. Rejected: the measured median pairs keep 23-64 % at 20 units against >= 10 % first-unit, and the all-pairs median is thin.
  - (d) Learn the curve from observed sales. Rejected: needs savegame data (no savegame data is the rule of SPEC-LOSS-FLOOR AC10).
- **D2 - Which destination price is "expected".**
  - (a) **[recommended]** The second-best offer among `GetNearbySellOffers()` ranked by margin at the unit's queue position (the best one if only one town qualifies; none = no buy). Robust against the player not going to the single best town; uses the real per-destination first-unit price and distance.
  - (b) Best offer: optimistic, one stale or unreachable town drives the buy.
  - (c) `GetAveragePrice()` as for other goods: it averages buy and sell prices (biased low for animals) and has no destination, so neither impact nor travel days can be attached.
- **D3 - Where the margin gate sits.**
  - (a) **[recommended]** For trade livestock the margin gate IS the price gate: it replaces the generic price gate (buy threshold / category price factor), which only says "cheap compared with the average of towns". The herd path (`BuyLivestock`, reason `LivestockForHerd`) keeps the generic gate unchanged.
  - (b) Both in series: fewer buys, because rumours mode additionally demands the category price factor <= 80 % of its average.
- **D4 - Capital-binding cost.**
  - (a) **[recommended]** `capital = CapitalPercentPerDay * days / 100` with `CapitalPercentPerDay = 1.0` (named constant), `days = distance / (speed * HoursPerDay)`, `HoursPerDay = 24`, speed = `GetPartySpeed()`, falling back to the speed model's final speed (`PartySpeedCalculatingModel.CalculateFinalSpeed(party, CalculateBaseSpeed(party, true))`, the calls `LivestockMeasureScenario.MeasureHerdPenalty` already makes) when `Speed` is 0 inside a settlement; still <= 0 -> no trade buy. Net margin = relative profit minus `capital`. The rate is an uncalibrated heuristic `[A]` (like the loss-floor transport default) and is printed in the proof line (`days=`) so the first sessions can calibrate it.
  - (b) MCM slider for the rate: more surface for a value nobody can calibrate yet; can be promoted later without a format change.
  - (c) Reuse "Transport cost (% per 100 distance)" (`TransportPercentPer100DistanceValue`): no speed, would double count, and it is meant for the sell-side veto.
- **D5 - Cap envelope.**
  - (a) **[recommended]** Trade stops at `men - band`; the hard cap `men` is the invariant and trade reaches it only with the buffer set to 0 (then the herd fills to exactly `men`). Keeps the existing no-oscillation band (SPEC-BUDGET-DAMPING): a few casualties do not turn the herd into forced surplus sales.
  - (b) Stop at exactly `men`: literal reading of requirement 2; every casualty then creates HerdSurplus sales at whatever price. **Flagged for the coordinator**: (a) satisfies "never above men"; (b) is one parameter away (buffer 0).
- **D6 - Sell trigger for trade units.**
  - (a) **[recommended]** A trade unit (`ledger.livestock - 1 >= K`) goes to the price logic with its own trigger: sell while `price * 100 >= averagePurchase * (100 + minMargin)` (no capital cost: the capital is already spent). Without a purchase record (loot) the generic `SellRules.PriceAllowsSale` applies. The live re-quote per unit makes the sale stop by itself when the price has fallen below the margin, so the sell side needs no impact model. The loss-floor veto still runs (it cannot hold: price >= paid).
  - (b) Generic profit-taking (125 %): buy gate 10 % and sell trigger 25 % leave animals unsold, the herd stays at the cap and blocks all further buys. Rejected.
- **D7 - Keeping the herd and the reserve.**
  - (a) **[recommended]** By quantity: the first `K` animals never leave through the price logic (`Keep`, reason `NeededForHerd`, unit exact `ledger.livestock - 1 >= K`, as `FoodReserve.MayLeave` does for grain). Bought and looted animals are indistinguishable in a stack anyway.
  - (b) Tag units as "trade" or "herd": needs savegame data. Rejected.
  - (c) No floor: herd units would be sold and bought again, paying the spread twice (the defect SPEC-HERD-KEEP fixed).
  - New behaviour, gated: with "Trade livestock" off the old rule (`KeepLivestock || BuyLivestock` keeps all, otherwise price logic without a reserve) is byte-identical.
- **D8 - Policy.** "Trade livestock" is active only with the livestock policy "Sell surplus". "Keep" (no livestock sale possible, `SellLivestockValue` false) and "Sell all (junk)" (sells every animal in the same run, `ComputeMountBudgets` :750-756) switch trade buying off; one debug line says why. Alternative (trade overrides "Keep"): contradicts what the dropdown says.
- **D9 - Herd count source.** (a) **[recommended]** run-local `HerdLedger` (testable engine-free, independent of roster liveness). (b) Read the roster before every unit: simpler, but relies on `[A]` that the party roster is live inside the trade screen. The rig cross-checks (a) against the roster.

Not building: livestock stays untradeable; no risk, no feature. Reversibility of the chosen design: high - the switch off restores today's behaviour exactly; no saved data; new enum members are save-safe. Blast radius: livestock only.

## Rules

**Activation.** `AutoTraderConfig.TradeLivestockActive = TradeLivestockValue && SellLivestockValue && !JunkCattleValue && BuyGoodsValue` (a preset without trade goods does not trade animals), and not a caravan run. Items still pass `ItemFilter` (trade-goods switches apply).

**Buy (per unit, in `CanBuy`, after `BuyGate.Evaluate` returned `CheckPrice`, before the generic price gate).** Skipped when `BuyLivestockValue && _buyLivestockBudget > 0` (the herd path owns the unit). Otherwise:
1. `room >= 1`, else skip (`herd full`).
2. `q < MaxLotUnits`. `q` counts the units of this one item: `min(units of the item owned, max(0, ledger.livestock - K))` (per item, not all livestock above K; the price impact is per item). Room and lot limit are checked before the offers scan.
3. Offers = `GetNearbySellOffers()` once per livestock stack per pass (cached); per offer `days = distance / (speed * 24)`; the unit's net margin at that offer is `net = floor(s * (1+q)^-0.28) / p - 1 - capital(days)`.
3a. Offers whose `days` exceed `MaxOfferDays = 10.0` are ignored (rig premise accepts 0.1 to 15 days). A NaN, infinite or negative distance gives its own skip reason `no distance` (not `no speed`); an exception in the offers scan yields an empty offer list (`no offer`, logged at debug level), never an aborted run.
4. Reference = the second-best `net` (the best when only one offer exists). Buy only if `net(reference) >= minMargin / 100` (equality buys).
5. First trade unit of each stack key only (tracked per stack key and run, since a stack can switch from the herd path to the trade path mid-stack; as `IsBelowMinResaleProfit`): plan the lot - walk `i = 0..` with `q_i = q + i`, `p_i = p * 1.01^i`, stop at the first unit whose reference margin is below `minMargin`, or at room, merchant stock, gold (`BuyGold()`), `MaxLotUnits`; `expected profit = sum(floor(s * (1+q_i)^-0.28) - p_i) - sum(p_i) * capital`; skip the stack when it is below `MinResaleProfit.Floor(MinResaleProfitGoldValue, MinResaleProfitPercentValue, available gold)` (same rule and debug line as resale; both settings 0 = off).
6. `CheckBasicBuyRequirements`, then `SkipByReleaseBudget(ReportReason.LivestockForTrade, price)`, then `_pendingReason = LivestockForTrade`, `_pendingBuyBudget = None`, proof detail set.
Ranking unchanged (None tier, `BuyProcess` :968-981). The cap bounds the spend: at most `room` animals per run.

**Never stashed.** Livestock is never deposited to the town warehouse: the trade branch does not note an animal stack as price blocked (the held report line stays), and `DepositItemToStash` refuses animals (`LivestockTrade.MayStash`), so the kept herd can never be stored (animals weigh 0 on land, storing never helps the cargo quota).

**Cap across buys.** `ProcessTransaction` books every bought or sold livestock and pack animal into the `HerdLedger`; `reserved` keeps pack and herd budgets entitled, so a later pack animal or `LivestockForHerd` buy of the same run still fits under `men`.

**Sell (per unit, `SellGate` then `CanSell`).** Order in the livestock branch: `JunkCattle` -> Sell (unchanged); `budgets.Livestock > 0` -> Sell `HerdSurplus` (unchanged, price blind); then with trade active: `ledger.livestock - 1 >= K` -> `CheckPrice` (new reason text "livestock above the herd keep"), else Keep `NeededForHerd`; with trade off: the old rule. In `CanSell` a livestock `CheckPrice` verdict with trade active and a purchase record uses the D6 trigger instead of `SellRules.PriceAllowsSale`, reason `ProfitTargetReached`; then the unchanged loss-floor veto and `CheckBasicSellRequirements`. Animals bought in this run are not sold again in the same run (existing "already traded this run" filter, `_boughtItems`).

**HerdSurplus after this feature - exactly.** Formula unchanged: at run start `herdExcess = max(0, pack + livestock - men)`; budget `SellLivestock = min(herdExcess, max(0, livestock - KeepLivestockReserve))` (only with policy "Sell surplus"), consumed first, price blind, reason `HerdSurplus`, no loss veto (`PartySpeedAdvisor.cs:136-143` untouched). Trade buys stop at `men - band` and `reserved` stays free, so trade purchases never create surplus; surplus comes only from outside causes (casualties, loot, a pack animal bought for cargo beyond the reservation, more animals than men at start). Surplus units are sold before any trade unit of the same stack; the price rule then decides the rest.

**Interplay table.**

| Setting | Effect with "Trade livestock" on |
|---|---|
| "Buy livestock" off (default) | `K = KeepLivestockReserve`; trade room = `stopAt - herd`. |
| "Buy livestock" on | Herd budget first (reserved), `K = max(reserve, HerdLivestockTarget)`; the herd target fills the same envelope, so trade finds room only while the herd target is not reached; herd units are kept, never traded. |
| "Keep livestock (as food)" | Floor `K` for price sales (new, only with trade on) and the limit of HerdSurplus (as before). |
| Policy Keep / Sell all (junk) | Trade buying off, old behaviour. |
| "Buy-back buffer (%)" | `stopAt = men - band`; 0 = fill to exactly `men`. |

**Cash floor.** `LivestockForTrade` is not discretionary (like resale, allowed in every band); buys spend `BuyGold()` = gold minus W (wage reserve never spendable, `WageReserveSpendable` is food only); after a release only gold above 2C (`AllowedAfterRelease`); food-only mode blocks it; counted as non-food spend (`CountsAsNonFoodSpend`, animals are not consumable). No change in `CashFloor.cs` except a comment.

**Grain reserve.** No change in `FoodReserve`, the `BuyGate` food branches or the `CashFloor` food figures. Livestock is not food for them (`IsFood` false, `GrainDays` counts grain). Known side effect, unchanged from today: vanilla total food days include livestock meat, so the top-up and stopgap (`foodDays`) trigger later with a herd; the grain reserve `R` itself does not.

## Code places to change

| File | Member | Change |
|---|---|---|
| `AutoTrader/src/Trading/LivestockTrade.cs` (new, engine-free) + `AutoTrader/src/AutoTrader.csproj` (~:222) + `tests/SpeedTradingTests/SpeedTradingTests.csproj` (`Compile Include`, :22-55) | `LivestockTrade` (constants, `SellPriceAt`, `TravelDays`, `Margin`, `Reference`, `PlanLot`, `Decide`, `PriceAllowsSale`, `MayLeaveForPrice`), `HerdLedger` | all decision logic and figures |
| `AutoTrader/src/AutoTraderConfig.cs` (:68-102) | `TradeLivestockValue = true`, `LivestockMinMarginPercentValue = 10`, `TradeLivestockActive` | settings mirror |
| `AutoTrader/src/AutoTraderMcmSettings.cs` | properties after `KeepLivestockReserve` (:325-327); `Apply()` (:493-501); hints of `BuyLivestock` (:315-318) and `LivestockPolicy` (:320-323); new hint for `KeepLivestockReserve` | MCM |
| `AutoTrader/src/AutoTraderLogicConnector.Items.cs` | `IsItemFiltered` (:210) | buy side `AllowLivestock = BuyLivestockValue \|\| TradeLivestockActive` (`ItemFilter.cs` itself stays) |
| `AutoTrader/src/ILogicConnector.cs`, `AutoTraderLogicConnector.Party.cs` (near :133-153) | `GetHerdFigures()` | vanilla roster properties |
| `AutoTrader/src/SpeedTrading/PartySpeedAdvisor.cs` (:154-159), `MountRecommendation.cs` (ctor :37, `ForMountMode` :62-69) | `HerdLivestockTarget` | new field, forwarded by `ForMountMode` |
| `AutoTrader/src/Trading/SellGate.cs` | `SellSettings` (:91-175, three optional trailing args `TradeLivestock`, `LivestockUnits`, `LivestockKeep`), livestock branch (:265-282) | D6 / D7 |
| `AutoTrader/src/AutoTraderLogic.cs` | fields (:43-44); `ComputeMountBudgets` (:717-790: ledger, `K`, debug line); `CanBuy` (:1388-1545: new branch before :1453); `CanSell` (:1719-1806: livestock trigger); `ProcessTransaction` (:1246-1330: ledger, `_pendingProofDetail`); `BuildSellSettings` (:~1650-1675); helper for the cached offers | wiring |
| `AutoTrader/src/Report/ReportReason.cs` (:20-79, Bought group), `ReportTexts.cs` (:73) | `LivestockForTrade` | reason |
| `AutoTrader/ModuleData/Languages/DE/std_autotrader_strings_de.xml` | new keys | DE |
| `AutoTrader/src/Diagnostics/ProofLines.cs` | `Transaction` (:30-35), `ProofTradeGrouper.Add/Flush` (:224-271) | optional detail; `AutoTraderHelpers.ProofLine` unchanged |
| Docs | `docs/SPEC-HERD-KEEP.md` (one-line pointer), `AutoTrader/src/SpeedTrading/README.md` (Livestock row), `tests/InGame/README.md` (scenario row) | docs |

## MCM and localization

Group "5. Animals" (`AnimalsGroup`), after `KeepLivestockReserve` (Order 9):
- `TradeLivestock` bool, Order 10, default `true`. Keys `AutoTrader_Mcm_TradeLivestock_Name` "Trade livestock" / DE "Vieh handeln"; `AutoTrader_Mcm_TradeLivestock_Hint` EN: "Buys cattle and sheep where a nearby town pays enough more after the price drop of selling several, and sells them there. The herd (animals plus pack animals) never exceeds the number of men, so the party keeps its speed. Needs the livestock policy 'Sell surplus'." DE: translation of the same text in the style of the existing keys.
- `LivestockMinMargin` integer 0-200, Order 11, default 10. Keys `AutoTrader_Mcm_LivestockMinMargin_Name` "Minimum livestock margin (%)" / DE "Mindestmarge Vieh (%)"; `_Hint` EN: "Profit a livestock purchase must promise after the price drop of selling several animals and after the cost of tying up gold while travelling; also the least profit a traded animal is sold at." DE accordingly.
- Reworded hints (EN + DE): `AutoTrader_Mcm_BuyLivestock_Hint` ("herd for food; animals up to the herd target are kept, trading uses the room that is left"), `AutoTrader_Mcm_LivestockPolicy_Hint` (trade needs 'Sell surplus'), new `AutoTrader_Mcm_KeepLivestockReserve_Hint` ("animals that are never sold for price, also not traded").
- Report: `AutoTrader_Report_Reason_LivestockForTrade` "Livestock for resale" / DE "Vieh zum Weiterverkauf".
- `LocalizationKeysTests` checks every `{=AutoTrader_...}` id against the DE file and must stay green; the `[settings]` dump picks the two new properties up by reflection.

## Report and proof log

- `ReportReason.LivestockForTrade` (Bought group). Sales keep the price-logic reasons (`ProfitTargetReached`; surplus `HerdSurplus`); kept herd units keep `NeededForHerd` (already a reported keep). Reasons are stored by name (`TradeReportSerializer`), so the new member is save-safe and old reports read as before.
- `[buy]`/`[sell]` lines get an optional trailing detail (new `detail` argument of `ProofLines.Transaction` and `ProofTradeGrouper.Add`; the detail of the last unit of a merged group is written; no detail = format unchanged):
  - `[buy] Cow x8 @84 reason=LivestockForTrade (gold 5000->4328) herd=14/20 margin=+23% to=Sanala days=1.3` - `herd` = ledger herd after the last unit / men; `margin` = estimated net margin of the last (worst) unit of the group after impact and capital, from the reference offer; `to` = reference town; `days` = estimated travel days.
  - `[sell] Cow x6 @127 reason=ProfitTargetReached (gold 4328->5090) herd=8/20 margin=+31%` - `margin` = realized margin of the last unit against the average purchase price (`_pendingPurchasePrice`).
  - `[held] Sheep x5 why=NeededForHerd` (existing line) shows the kept herd units.
- Debug log (only with Debug logging): ` - [livestock] buy|skip <item> q=<q> price=<p> ref=<town> sell=<s> est=<unit sell> days=<d> margin=<m>% room=<r> herd=<h>/<men>`; skip reasons: `herd full`, `no offer`, `margin below minimum`, `lot beyond measured range`, `expected profit X below floor Y [stack key]`, `policy keep|junk`, `no speed`.

## Acceptance criteria

- [x] AK1 "Trade livestock" exists in MCM, default ON, EN and DE text (`new AutoTraderMcmSettings().TradeLivestock == true`; `LocalizationKeysTests`).
- [x] AK2 Hard cap: for any start state and any sequence of buys (trade, herd budget, pack animals; two passes) the ledger herd never exceeds `men`, and trade stops at `men - band` (buffer 0: exactly `men`). a) unit property test; b) rig: after each run the roster herd (vanilla formula) is `<= men` and equals the `herd=` figure of the last livestock `[buy]` line (the ledger agrees with the roster; closes the `[A]` on men and roster liveness).
- [x] AK3 Counting: existing livestock, pack animals and mounts beyond the foot soldiers count; pending pack and herd budgets are reserved (unit tests).
- [x] AK4 No buy without margin: a margin below the minimum buys nothing, exactly at it buys; no offer in range buys nothing (unit; rig B).
- [x] AK5 Impact: the unit at queue position `q` is valued `floor(s * (1+q)^-0.28)`; the lot stops at the first unit below the minimum margin, never beyond 20 units of one item; the model stays at or below the M4 measured last-unit prices and lot revenues of cow, sheep and hog (unit: `SellPriceAt_IsAtOrBelowTheM4HighPricePoints`, `LotRevenue_IsAtOrBelowTheM4MeasuredRevenue`; rig: `m4.model-conservative`).
- [x] AK6 Capital cost: `net = relative profit - 1 % x days`, `days = distance / (speed x 24)`; speed 0 falls back to the model speed, still 0 buys nothing (unit); the proof line shows `days=`.
- [x] AK7 Same profit rules: the planned lot must reach `MinResaleProfit.Floor`; both settings 0 turn it off; the skip is logged like a resale skip (unit).
- [x] AK8 Cash floor: the wage reserve is never spent (gold after the run >= W), after a release only gold above 2C, food-only mode buys no animal, not discretionary (unit `CashFloorTests`; rig G).
- [x] AK9 Grain reserve unaffected: a party holding trade livestock still buys grain up to `R` days from grain alone; no livestock line carries `GrainReserve`/`FoodStopgap`/`FoodReserveRestock`; `FoodReserve` and its tests unchanged and green (rig G).
- [x] AK10 Sell: trade units above `K` are sold at a town where the live per-unit price is >= average purchase x (1 + minimum margin), unit by unit, and the sale stops when the price falls below it; no sale below the margin (unit `SellGate`/`LivestockTrade`; rig D, E).
- [x] AK11 Herd keep: the first `K` animals never leave through the price logic (`NeededForHerd`), unit exact (unit).
- [x] AK12 HerdSurplus: formula unchanged, sold first and price blind, only for herd above `men`; trade purchases never create surplus; a party 5 over the cap sells exactly 5 (rig C, F).
- [x] AK13 Policy and switch: policy Keep or Junk buys no trade livestock; with "Trade livestock" off every existing livestock behaviour is unchanged (all existing `SellGateTests`, `BuyGateTests`, `PartySpeedAdvisorTests` and the scenario `autotrader.budget-damping` stay green unmodified).
- [x] AK14 Proof log: livestock `[buy]` and `[sell]` lines carry `reason=`, `herd=H/M`, `margin=`; other goods' lines are unchanged (`ProofLogTests`).
- [x] AK15 Report reason `LivestockForTrade` EN/DE, round trip through the history (`ATR3`), an unknown name still reads as `None`.
- [x] AK16 No savegame data, no Harmony patch, mod and scenario build exit 0, all unit tests green.

## Test plan

Unit tests (xunit, `tests/SpeedTradingTests`, engine-free files linked by `<Compile Include>`; tests first, red, then green):
- New `LivestockTradeTests.cs`: `HerdFigures_FollowTheVanillaFormula`, `Room_IsStopAtMinusHerdMinusReserved`, `Room_BufferZero_FillsToMenExactly`, `Room_NeverNegative`, `Cap_HoldsOverRandomBuySequences` (men 1-200, random pack/livestock/mounts/budgets, two passes; herd never above men), `SellPriceAt_IsBelowTheMeasuredCowAndSheepPoints` (159 at q 11 <= 108, 137 at q 19 <= 66), `SellPriceAt_IsAtOrBelowTheM4HighPricePoints`, `LotRevenue_IsAtOrBelowTheM4MeasuredRevenue`, `SellPriceAt_FirstUnitIsExact`, `Margin_SubtractsCapitalCostPerDay`, `Margin_FallsWithQueuePosition`, `Margin_ExactlyAtMinimumBuys_OneBelowSkips`, `Reference_IsSecondBest_OrTheOnlyOffer`, `NoOffers_NoBuy`, `TravelDays_DistanceOverSpeedTimes24`, `TravelDays_NoSpeed_NoBuy`, `QueueAtMaxLot_NoBuy`, `PlanLot_StopsAtFirstUnitBelowMargin`, `PlanLot_CappedByRoomStockGold`, `PlanLot_BelowMinProfitFloor_Skips`, `PlanLot_BothFloorsZero_RuleOff`, `SellTrigger_AtMargin_Sells_OneBelowKeeps`, `SellTrigger_NoRecord_UsesGenericRule`, `MayLeaveForPrice_IsUnitExact`, `WorkedExample_Cow81To159_Buys7Units`.
- `SellGateTests`: `Livestock_Trade_AboveKeep_GoesToPrice`, `Livestock_Trade_AtKeep_IsKept_NeededForHerd`, `Livestock_Trade_SurplusBudgetFirst`, `Livestock_Trade_JunkStillSells`, `Livestock_TradeOff_UnchangedFromMain` (the existing tests run with the new defaults `false`).
- `PartySpeedAdvisorTests`: `HerdLivestockTarget_IsMenMinusBandMinusPackMinusSpares`, `HerdLivestockTarget_ZeroWithoutBuyLivestock`, `ForMountMode_KeepsHerdLivestockTarget`.
- `ProofLogTests`: `Transaction_WithDetail_AppendsAfterTheGoldFigures`, `Grouper_DetailOfTheLastUnitWins`, `Grouper_WithoutDetail_FormatUnchanged`.
- `CashFloorTests`: `LivestockForTrade_IsNotDiscretionary`, `LivestockForTrade_AfterRelease_OnlyAboveTwoC`, `LivestockForTrade_NeverUsesTheWageReserve` (`Livestock_IsNeverReleasable` already exists).
- `TradeReportTests`/`ReportRobustnessTests`: `LivestockForTrade_RoundTripsThroughTheHistory`.

Worked example (illustrative arithmetic; speed and distance are inputs of the test, not measured): buy price 81, destination first-unit 159, distance 150, speed 5 -> days 1.25, capital 1.25 %. Unit `q` is bought while `159 * (1+q)^-0.28 >= 81 * 1.1125 = 90.1`, i.e. `q <= 6`: 7 units (q 0..6, q = 6 gives 92.2); q = 7 gives 88.8 and stops. With the plan's 1 %/unit buy impact the plan stops a unit or two earlier; the live gate then decides per unit.

In-game rig scenario `autotrader.livestock-trade` (`tests/InGame/AutoTraderSpeed.Scenarios/LivestockTradeScenario.cs`, registered in `AutoTraderSpeed.Scenarios.csproj`, scenario id added to suite `AT` in the rig repo as a separate commit). Patterns: `GrainReserveScenario` (live `autotrader_town` run, report and log checks, restore), `LivestockMeasureScenario` (pair picking, `EnsureMen`, `MarketPrice`, `Distance`), `BudgetDampingScenario` (`FixedTroops`, cap arithmetic). Settings: a fresh `AutoTraderMcmSettings` except `DebugMode` on, `SearchRadius` 900, buffer 10 % unless stated. Market seeding (`[A]`: market prices follow roster changes, the premise of the measured `m4.price-reacts` check): the buy town gets +80 cows (cheap), at least three other towns in range lose their cows (dear); their rosters are copied first and restored in `finally`, the used town through `TradeStateBackup`. One rig run covers all phases (rig runs are kept to the minimum).
- **A buys within the cap** (50 men, 30,000 gold, no pack, no livestock; `stopAt` 45): `a.premise` (>= 2 offers, reference first-unit sell / buy >= 1.5, days of nearest and farthest offer logged and within 0.1-15), `a.bought` (cow lines with reason `LivestockForTrade`, 1..45 units), `a.cap` (roster herd after <= 50 and <= 45), `a.ledger-matches-roster` (`herd=` of the last livestock `[buy]` line == roster herd), `a.proof-buy` (`[buy]` line with `reason=LivestockForTrade`, `herd=H/50`, `margin=+X%`, X >= 10), `a.cash-floor` (gold after >= W; `[run] end` present).
- **B no buy without margin**: same market, `LivestockMinMargin` = best margin seen in A plus 5: `b.nothing-bought` (no `LivestockForTrade` line), `b.skip-logged` (debug `[livestock] skip ... margin below minimum`).
- **C cap holds at the men count** (20 men, 8 pack animals, 3 sheep, buffer 0, margin 0 so every unit passes, market stock 80): `c.herd-equals-men` (roster herd after == 20 and never more across two consecutive runs), `c.second-run-buys-none`, `c.no-herd-surplus-line` (no `HerdSurplus` unit: traded animals under the cap are not surplus).
- **D sells at a profitable town**: after A enter a reference town (cows dear) with the A party: `d.sold` (cow lines Sold, profit > 0), `d.each-unit-margin` (every sold unit >= minimum margin over the purchase price), `d.stops-at-margin` (units remain when the price fell below the margin, or livestock after == `K`), `d.proof-sell` (`[sell]` line with `herd=` and `margin=`), `d.keep-floor` (livestock after >= `KeepLivestockReserve`).
- **E poor town**: enter a town where cows are cheap: `e.nothing-sold`, `e.kept-reported` (herd units `NeededForHerd` in `[held]`), herd unchanged.
- **F HerdSurplus first** (20 men, 25 cows from loot, trade on): `f.surplus-sold` (exactly 5 units with reason `HerdSurplus`, herd after == 20), `f.no-trade-buy` (room 0).
- **G cash floor and grain unaffected** (Resupply on, party without grain holding 15 cows; gold 20,000, then a second variant with gold near the wage need): `g.grain-from-grain` (grain days after >= `KeepGrainDays`, `GrainReserve` lines only for grain, no livestock line with a food-reserve reason), `g.wage-reserve-intact` (gold after >= W in both variants), `g.no-livestock-in-food-only` (the low-gold variant buys no animal when food-only mode holds).
- Common: `<phase>.run-completed`, no crash marker, restore checks (`cleanup.backup-purchase-records`, party items, troops, MCM values, the copied towns). Scenario build and run only after all unit tests are green.

Post-commands (as in the other specs): `dotnet test tests\SpeedTradingTests\SpeedTradingTests.csproj`; MSBuild `AutoTrader\src\AutoTrader.csproj /p:Configuration=Debug /p:Platform=x64`; `..\BannerlordTestRig\runner\Invoke-TestRig.ps1 -Suite AT -Wait`.

## Umsetzungs-Schritte (TODOs)

1. [P] `LivestockTrade`/`HerdLedger` + `LivestockTradeTests` + both `Compile Include` (tests first, red, then green).
2. [P] `MountRecommendation.HerdLivestockTarget` + `PartySpeedAdvisor` + advisor tests; `SellGate`/`SellSettings` + `SellGateTests`; `ProofLines` detail + `ProofLogTests`; `ReportReason`/`ReportTexts` + DE XML + `CashFloorTests` + report test.
3. [S] (depends on 1, 2) Config, MCM (switch, margin, hints), connector `GetHerdFigures`, `IsItemFiltered`, `AutoTraderLogic` wiring (`ComputeMountBudgets`, `CanBuy`, `CanSell`, `ProcessTransaction`, `BuildSellSettings`).
4. [S] (depends on 3) `LivestockTradeScenario`, scenario csproj, `tests/InGame/README.md`, SpeedTrading README, SPEC-HERD-KEEP pointer; builds, unit tests, one rig run suite AT.

## Risks

- **Model constants from few points.** Impact (exponent 0.28) is fitted to the M4 lots of cow, sheep and hog; the capital rate (1 %/day) and "second best" are heuristics. Mitigation: named constants, default margin 10 %, estimated vs realized margin in the proof log, the 20-unit lot limit.
- **Travel-day unit `[A]`.** If `GetDistance` and `Speed` are not map units and map units per hour, days are off by a constant factor and the capital cost mis-scales (small against 10 %). Checked in the rig (`a.premise` logs the days).
- **An estimate is not a plan.** The party may never reach the reference town and prices drift. The sell trigger needs a realized margin >= the minimum, so a poor town is skipped, but animals can stay in the herd; the cap bounds that to `men - band` animals.
- **Capital in animals is not releasable** (the cash-floor release excludes livestock); bounded by `men - band` times price.
- **Stacks cannot tell herd, loot and trade animals.** `K` by quantity can sell a looted animal and keep a bought one; the vanilla purchase average is per item and mixes them. Accepted (same limit as SPEC-LOSS-FLOOR).
- **Behaviour change on default ON.** Existing players start buying livestock after the update, and `KeepLivestockReserve` becomes a real floor for price sales while trade is on. Switch off = old behaviour exactly (AK13).
- **Trade-goods switches.** Livestock follows "Buy/Sell trade goods" (`IsTradeGood`), so presets with `BuyGoods = false` (Warlord) trade no animals; the same quirk already blocks `BuyLivestock` there (not changed).
- **Merchant gold at the destination** is not modelled; the sell side holds units a merchant cannot pay, as today.
- **Food days include livestock meat** (vanilla), so food top-up and stopgap trigger later; vanilla slaughters animals only when other food is gone, and the grain reserve guards that case (AK9).
- **Scan cost.** One `GetNearbySellOffers()` scan per livestock stack per buy pass (cached), the same order as the sell pass today.
- **Rig market seeding** assumes prices follow roster changes (premise of `m4.price-reacts`); a failed premise fails the scenario with a clear message instead of passing vacuously.

## Open questions (for the coordinator, decided at Gate 2)

1. D5: stop at `men - band` (recommended) or exactly at `men`? Requirement 2 is met either way; the band avoids forced HerdSurplus sales after casualties.
2. D3: margin gate replaces the generic price gate for trade livestock (recommended) or both in series?
3. D2: second-best destination as the conservative reference (recommended) or best / third?
4. D4: capital cost 1 %/day as a constant (recommended) or an MCM slider?
5. `[A]` distance and speed units (days); `[A]` `NumberOfAllMembers == TotalManCount`; `[A]` caravan runs excluded.
6. With "Buy livestock" on the herd target fills the same envelope, so trade finds almost no room: acceptable, since grain is the food basis now (T-0647) and "Buy livestock" defaults off?
7. Ticket number for the build task.

## Status

- Gate1: 2026-12-16 - requirements decided by the coordinator (problem and measurements T-0650).
- Gate2: 2026-12-16 - decided by the owner under the standing approval, all recommendations taken: (1) stop at `men - band`, hard cap `men`; (2) the margin gate replaces the generic price gate for trade livestock; (3) second-best destination as reference; (4) capital cost 1 %/day as a named constant; (5) the `[A]` points are checked in the rig (A premise, AK2b); (6) accepted; (7) ticket T-0650 (AK4 covers the build).
- 2026-12-16 T-0663: impact model changed to s*(1+q)^-0.28 after M4 showed 0.96^q overestimates high-price towns (measured/model 0.82-0.93)
- Mode: normal
- Welle 1: [x] #1 [x] #2 (1ffe162) - Welle 2: [x] #3 (aee5e05) - Welle 3: [x] #4 (b58428d; review fixes 88bf305, 87f3f66, fddab7f)
- Verified 2026-12-16: unit tests 703 passed, 2 skipped; rig ATLT 20261216-021348-a651 51/51 and AT 20261216-021625-08bc 457/457, both on fddab7f (before T-0663). T-0663 model on 963d232: ATLV 20261216-024014-5701 and ATLT 20261216-024629-89a5 passed; AT 20261216-024905-7d8f 505/508 (livestock-trade premises a and b red inside the AT suite), not merged.
