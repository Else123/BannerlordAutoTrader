# SPEC: Grain is the food basis (T-0647, slice 1)

Status: decided by the coordinator 2026-12-15. Slice 1 of the food rework; builds on [SPEC-CASH-FLOOR](SPEC-CASH-FLOOR.md).

## Problem
The player wants the food supply to be based on grain (the cheapest food), always with a reserve of a few days, and
expensive trade foods must not be used up as food. Before this slice (verified in the code):
- Vanilla eats uniformly at random over all food stacks (`IsFood`); wine is not food. So fish, cheese, meat and beer in the
  inventory are eaten like grain.
- The food restock (`RestockFilter`, `BuyGate`) bought *any* consumable as "Food reserve" while the days of all food were
  below `KeepFoodDays`, ranked by profit score, so beer could be bought before grain.
- `SellGate` kept *all* food while the food days were at or below `KeepFoodDays`.
- The per-stack caps (`KeepGrainsMax`, `KeepConsumablesMax`) blocked buys even below the reserve, although the MCM hint said
  "only above the food reserve".
- The cash floor `F` assumed five food days at the cheapest food price on sale (a hard-coded constant).

## Terms
- `u` = daily food use of the party = `-MobileParty.FoodChange` (items per day, one item is one food unit).
- `foodDays` = the game's `GetNumDaysForFoodToLast` (all food, livestock meat included).
- `grainDays = floor(grain units / u)` (`FoodReserve.GrainDays`); grain is `DefaultItems.Grain`, counted over the main party roster.
- `KeepGrainDays` (new, default 5) = the grain reserve; `KeepFoodDays` (default 14, key unchanged) = the Comfortable top-up target.
- Grain reserve `R` = `KeepGrainDays`, the same in every gold band (a floor, see Player clarification). The total food top-up
  target is `KeepFoodDays`, used only in the Comfortable band (the run's band, `CashFloor.RunBand`).

## Rules
1. **Restock** buys grain while `grainDays < R` (reason `GrainReserve`). Gate: the "Restock food automatically" switch
   (`Resupply`) exactly as before; off = no reserve buying at all, no stopgap, no top-up.
2. **Top-up** (`FoodReserve.TopUpWanted`): Resupply on, band Comfortable, `foodDays < KeepFoodDays`: the cheapest food per unit
   is bought, grain first (reason `FoodReserveRestock`, as on main). Other food only when the merchant has no grain on sale. Below
   Comfortable only `R` applies.
3. **Stopgap.** Only if the merchant has no grain on sale and `foodDays < R`: other food is bought by unit price ascending
   (reason `FoodStopgap`). There is no allowance frozen at the run start: the shortfall is read live from the current total food
   days on every unit (`FoodReserve.StopgapAllowed`), so a buy pass after a sale of the same run still covers it.
4. **Urgent rule unchanged**: `foodDays < 3` puts food first at any gold. The food tier of the buy order (`FoodReserve.InFoodTier`)
   holds grain (while food is first, the reserve or the top-up wants it) and other food only while the stopgap, or the top-up
   without grain on sale, allows it; all other food, and grain above the wanted amount, keep the normal ranking. Inside the tier:
   grain first, then unit price ascending (`BuyRanking`). The band rule (`Short`/`Recovering`) uses `grainDays < R`
   (`CashFloor.FoodFirst`).
5. **Grain cap** = `max(KeepGrainsMax, ceil(R x u))` (`FoodReserve.GrainCap`), raised **only while Resupply is on**; with it off the
   cap is `KeepGrainsMax` as on main (buy and sell side). `KeepConsumablesMax` is the anti-hoarding cap of non-grain food.
6. **Sell side** (`FoodReserve.MayLeave`, per unit, figures live, unit-exact: the unit is measured after it is gone). Grain is a
   floor: a grain unit may leave only if `grainUnits - 1 >= ceil(R x u)` (reason `FoodReserve` otherwise). Grain above `R` is an
   ordinary trade good: normal price logic, the per-stack cap sells what exceeds it. Other food is ordinary resale too, but a unit
   may leave only while `grainUnits >= ceil(R x u)`, or all food still covers it after the unit is gone
   (`totalFoodUnits - 1 >= ceil(R x u)`, `totalFoodUnits` = `ItemRoster.TotalFood`); otherwise it is kept (reason `FoodReserve`).
   With no daily use (`u = 0`) nothing is eaten and food is ordinary resale. With Resupply off the main rule holds in addition: all
   food is kept while `foodDays <= KeepFoodDays`. If reading `u` failed this run (exception, not a real 0) all food is kept on the
   sell side, in the release and in the warehouse deposit (fail-closed).
7. **Release pass** (`CashFloor.IsReleasable`): food counts as a trade good; the sell gate verdict and a per-unit check of the
   release loop (`MayLeave`, `ReleaseMarket.SellUnit`) keep the grain floor and the other-food rule of rule 6. The warehouse deposit
   obeys the same rule for a whole stack (`FoodReserve.LeavableUnits`, Review decision Re-review K-1).
8. **F** = `max(0, R - grainDays) x u x grain price here` (`CashFloor.FoodNeed`); with no grain on sale the cheapest food price
   (`FoodReserve.ReservePrice`). Same in `CashFloorApi`. `C` equals the old `C` only for a grain-only stock at equal prices: with
   trade food held, `F` counts the missing grain days (the old figure counted all food days). The grain reserve alongside trade food
   is intended (grain is the basis). After a release, the food reserve buys (`GrainReserve`, `FoodStopgap`, `FoodReserveRestock`)
   are free while `grainDays < R` (`AllowedAfterRelease`, `WageReserveSpendable`).

## Capacity (T-0663)
Reserve buys (`GrainReserve`) may use up to 100 % of the carrying capacity (never more,
so the party is not overloaded). The food stopgap (`FoodStopgap`) is not part of this: it keeps the resale budget, like
resale and the total-food top-up (`FoodReserveRestock`), the MCM budget
"MaxTotalCapacity" (default 90 %). Why: in rig long run 20261216-155950-8474 the party at Myzea carried 570 of 630; the 90 %
budget was -3, so no grain fitted although 60 weight units were free and the reserve was short. `BuyGate.AvailableCapacity`
and `BuyGate.UsesFullCapacity` hold the rule.
The over-quota judgement (loss floor "Overloaded", warehouse `OverCargoQuota`) leaves out the reserve grain
(min(grain held, reserve units) x unit weight, only while the restock is on and the daily food use is known), so reserve grain
in the 90-100 % band never triggers loss sales or storing. A real overload (total weight above 100 % of the capacity) always
counts as over quota, whatever the reserve. Stopgap food is not exempt, so it is kept out of the 90-100 % band.
`BuyGate.OverCargoQuota` holds the rule. The pack-animal advisor (`SpeedTrading/PartySpeedAdvisor`) still judges the raw weight
including reserve grain; this is intentional, since more capacity helps.

## MCM (Supplies)
- New "Grain reserve (days)" (`KeepGrainDays`, 0-30, default 5, Order 3). 0 turns the reserve off.
- "Keep food for (days)" (`KeepFoodDays`): the total food top-up target while the gold is Comfortable (grain first); hint reworded.
- "Max grain per stack" and "Max other food per stack": hints reworded to the real behaviour (the old "only above the food
  reserve" was wrong for the buy side).

## Report and chat
- `ReportReason.GrainReserve` ("Grain reserve") and `FoodStopgap` ("Food stopgap, no grain"). Reasons are stored by enum name
  (`TradeReportSerializer`: `Reason.ToString()` / `Enum.TryParse`, unknown names become `None`), so adding members is save-safe;
  `FoodReserveRestock` is the total food top-up reason again (the Comfortable top-up to `KeepFoodDays`); stored reports still read.
- Summary row "Grain reserve (days)" shows `grainDays / R` after the run (prefab `GUI/Prefabs/AutoTraderSpeedTradeReport.xml`,
  `TradeReportVM`, `TradeReportPresenter`). History format `ATR3` adds two tokens per report; `ATR1` and `ATR2` are still read.
  Downgrading to an earlier mod version empties the history (like the cash floor change).
- Chat, at most one line per run, only when the reserve was bought or a stopgap happened (stopgap wins if both):
  `Grain reserve: bought 15 grain (6 days now).` / `No grain on sale here: bought 8 Fish as a stopgap (grain reserve 2 of 5 days).`
  (the "of N" is `KeepGrainDays`). DE texts in `std_autotrader_strings_de.xml`.
- Log: no food line of its own. Every food unit is in the `[buy]`/`[sell]` lines with its reason (`GrainReserve`, `FoodStopgap`,
  `FoodReserveRestock`, `FoodReserve` in `[held]`), and `[run] start`/`[run] end` carry `grain=<grainDays>/<R>d food=<foodDays>d`
  before and after the run (see Proof log).

## Edge cases
- `u = 0` (no daily use): `grainDays` is "never short", no grain buying, the report row stays a dash.
- No grain on sale and no other food: nothing to buy; F falls back to 0 (no price).
- `KeepGrainDays = 0`: no reserve buying; grain kept only while `grainDays <= R = 0`.
- A merchant that sells out of grain during the run: the stopgap becomes possible for the rest of the run (grain on sale is
  re-read after each grain stack); the shortfall is read live.
- Daily food use unknown (the read fails or returns 0): the reserve is skipped for the run and one proof line
  `[food] daily food use unknown - grain reserve skipped this run` is written.
- Quest grain (`HeadmanNeedsGrainIssueQuest`, `ArmyNeedsSuppliesIssueQuest`): with "Protect quest goods" on, the grain stack is
  filtered on the sell side before the gates (never sold, never released) and the buy side is not filtered; the quest need is
  not deducted from the reserve, so quest grain counts as food like it does for vanilla. Unchanged by this slice.

## Implementation notes (as built)
- New engine-free `Trading/FoodReserve.cs` (figures) and `Trading/FoodRunLog.cs` (log and chat tallies); both are linked into
  `tests/SpeedTradingTests`. `CashFloor.MinFoodDays` is gone: `FoodNeed`, `FoodFirst`, `FoodKeepDays`, `AllowedAfterRelease`,
  `WageReserveSpendable` take the grain figures as parameters; `IsReleasable` got `isGrain`.
- `BuySettings`/`SellSettings` carry `GrainDays`, `GrainTarget` (+ `KeepGrainDays`, `DailyFoodUse`, `GrainOnSale`,
  `StopgapUnitsLeft` for buys) instead of `KeepFoodDays`.
- Connector: `GetGrainCount`, `GetGrainPrice` (0 = none on sale), `GetHeldFood`; `u` is read once per run in the first cash floor
  computation.
- Tests changed deliberately: `CashFloorTests` (new signatures; `FoodKeepDays_...` rewritten; the rig variant B expectation that
  food-first buys up to 14 days became "Short band: T = 5"), `BuyGateTests` (food tests replaced by grain/stopgap tests),
  `SellGateTests` (food tests replaced), `TradeReportTests` (constructor arguments). New: `GrainReserveTests`.
- Detailed logging finding: `PrintDebugMessage` writes only when `AutoTraderConfig.DebugMode` (MCM "Debug logging", default off).
  `PrintMessage` shows a chat line and writes it to the log, except chat lines the proof lines already say (`coveredByProofLog`:
  the run summary, the grain reserve and stopgap lines, "Sold ... to cover wages"): those are written only when the Proof log
  is off or Debug logging is on (the full trace), see Proof log. The old log header claimed detailed logging was on by
  default in a test build; it now says it is a setting, and the real state is logged once the settings are applied.

## Proof log

The reviewer's contract: after a play session `AutoTrader.log` must show per feature whether it was proven, not seen or wrong.
Written through `AutoTraderHelpers.Proof` / `ProofLine` when the MCM switch "Proof log" is on (`AutoTraderConfig.ProofLog`, default on until
the public release), independent of "Debug logging" (the verbose trace, off by default, unchanged). Formats live in `Diagnostics/ProofLines.cs`
(unit-tested in `ProofLogTests`). Nothing is logged twice: a chat line that a proof line already says (run summary, grain reserve, stopgap, sold to cover wages) reaches the log only with the Proof log off or Debug logging on; the food tally is not a line of its own (`[buy]`/`[sell]` carry the units, `[run]` the grain and food days). Nothing is logged per filter check, per skipped item or per unit; no user name (paths in exception text keep `<user>` in place of the name; a user name in any text is replaced by `<user>`). The file is moved to `AutoTrader.previous.log` at 20 MB and continues with the session header again (`[session]`/`[settings]` only when the Proof log is on). The current log is deleted only after the previous-log save succeeded; one failed rotation switches rotation off for the session with one `[error]` line. Writes and the rotation state sit behind one lock.

| Tag | When | Format |
|---|---|---|
| `[session]` | once per campaign load, after the settings are applied | `[session] AutoTrader <ModVersion>+<git short hash>[-dirty\|unknown] game=<game version> Proof log=<on\|off> Debug logging=<on\|off>` (the MCM names) |
| `[settings]` | right after `[session]`; every public setting of the MCM page by reflection (dropdowns as selected index; not the two log switches, they are in `[session]`), split at ~220 characters | `[settings] Name=value Name=value ...` |
| `[run]` start | per run, after the cash floor is computed | `[run] start town=<name> gold=<g> band=<Short\|...> C=<c> grain=<x>/<R>d food=<n>d` (`-` = party eats nothing) |
| `[buy]`, `[sell]` | per transaction, consecutive units of one item, direction and reason merged | `[buy] <item> x<qty> @<average unit price> reason=<ReportReason> (gold <before>-><after>)` |
| `[floor]` | cash floor decisions (SPEC-CASH-FLOOR.md) | `[floor] release start gold=<g> C=<c> target=<2C>`, `[floor] release stop gold=<g> C=<c> sold=<units>`, `[floor] food-only gold=<g> F=<f> (nothing more to release)`; the forced sales themselves are `[sell] ... reason=SoldToCoverWages` between start and stop |
| `[store]` | the warehouse took units because the merchant was out of gold | `[store] units=<n> (merchant out of gold)` |
| `[food]` | only when the party's daily food use could not be read (W6) | `[food] daily food use unknown - grain reserve skipped this run` |
| `[held]` | per run, only when something was kept; at most 10 stacks, then `; and N more` | `[held] <item> x<units kept> why=<ReportReason>; ...` (units = the stack amount when the rule applied; the report line itself shows a dash) |
| `[run]` end | per run, also after a failed run | `[run] end sold=<units> bought=<units> net=<+/-gold> gold <before>-><after> grain=<x>/<R>d food=<n>d[ aborted]` (grain and food days after the run, `-` = the party eats nothing; the same figures as `[run] start` have before) |
| `[ui]` | trade report window and clicks | `[ui] click open-report button`, `[ui] report opened runs=<n> pending=<bool>`, `[ui] click tab <bought\|sold\|kept> -> run <i>/<n> rows=<r>`, `[ui] click newer run -> run <i>/<n>` (also `older`), `[ui] click close/done`, `[ui] report closed`, `[ui] report open failed: <reason>`, `[ui] report auto-open requested`, `[ui] click menu option autotrade (<menu id>)`, `[ui] click caravan dialog autotrade` |
| `[day]` | once per in-game day, only when a run happened since the last `[day]` | `[day] gold=<g> band=<b> C=<c> food=<n>d runs=<r> net=<+/-gold> forcedSales=<units> stopgaps=<units>` (state at the day's end, totals of the day's runs) |
| `[error]` | every swallowed exception, always (also with both switches off); the history parser and the report guard use the text form | `[error] <Class.Method>: <ExceptionType>: <message, one line, max 300 characters>` |

Version stamp: `AutoTrader.csproj` target `StampVersion` writes `obj\<platform>\<config>\VersionStamp.g.cs` before compiling with
`AssemblyVersion("<ModVersion>.0")` and `AssemblyInformationalVersion("<ModVersion>+<git rev-parse --short HEAD>")`, `-dirty` appended when
`git diff --quiet HEAD` fails, `unknown` when git is not available. `<ModVersion>` (csproj property) must match `SubModule.xml`.

## Review decisions (adopted per standing approval)

- **K1** A party must not starve via non-grain food. (a) Sell side and release: a non-grain food unit may leave only while the
  grain alone covers `R` days or all food still lasts `R` days after it (`FoodReserve.MayLeave`, used by `SellGate` and per unit by
  the release loop); the release verdict goes through `SellGate` too. Example, 60 Fish, u=10, no grain: 10 units may go, 50 stay.
  (b) The stopgap allowance frozen at the run start (`_stopgapUnitsLeft`, `FoodReserve.StopgapUnits`) is gone: the shortfall is
  read live from the current total food days. Tests: `GrainReserveTests` (60-fish loop, sell-then-stopgap sequence, release floor).
- **W1** Grain reserve alongside trade food stays as built; the claim "C is unchanged" is corrected (rule 8, README).
- **W2** The food tier flag no longer lifts all consumables on "food first": grain, or other food only while the stopgap (or top-up
  without grain) allows it (`FoodReserve.InFoodTier`, tested).
- **W3** Log rotation deletes the current log only after the previous-log save returned `SaveResult.Success`; a failure logs one
  `[error]`, resets the size counter and disables rotation for the session (no retry per line, no data loss when the file is locked).
- **W4** `LogSessionHeader` is wrapped (`[error]` on failure); `DumpValues` guards each property, a bad getter reads `?`.
- **W5** The grain cap raise (buy and sell) applies only while Resupply is on; off = `KeepGrainsMax` as on main (tested).
- **W6** Unknown or zero daily food use writes `[food] daily food use unknown - grain reserve skipped this run` once per run.
- **V1** The rotation re-writes `[session]`/`[settings]` only when the Proof log is on. **V2** One private lock around `Write`
  and the rotation state. **V3** Wording "no user name" (see Proof log).
- **Polish** `[run] start` shows the grain reserve `R` (rig: `grain=0/5d` was shown while `[food]` said 14/14; now both show `R`).
- **Player clarification** (binding): grain is the party's food reserve, a floor that is never undercut; grain above it is an
  ordinary trade good (bought for resale and sold by the normal price logic under the same switches as other trade food).
  `R = KeepGrainDays` in every band; `KeepFoodDays` is the total food top-up as on main (Comfortable, Resupply on, cheapest food,
  grain first, `FoodReserveRestock`); the `[run] start`/`[run] end` and the report row show `R`. The single grain target `T` and
  `CashFloor.FoodKeepDays` are gone. Other food may leave only per K1. Slice 2 (swap-back guard) is cancelled.
- **Rig finding A** `[held]` printed `x0` for every kept stack (kept report lines have no quantity): the units now travel in
  `ReportLine.KeptUnits` (not shown, not stored in the history); test `Held_PrintsTheUnitsKept_...`.
- **Re-review K-1 (critical)** The warehouse deposit moved the whole food stack after the first unit passed the sell gate (merchant
  out of gold or price too poor), so the grain reserve could leave the party (own town, grain 6 days at `R = 5`: all grain stored;
  same for beer as the only food). Now `DepositUnsoldGoods`/`StoreItem` pass `FoodReserve.LeavableUnits(isGrain, stackUnits,
  grainUnits, totalFoodUnits, u, R)` into `DepositItemToStash(stackKey, foodLeavable, out name)`; the connector deposits at most that
  many units of a food stack (grain: `max(0, grainUnits - ceil(R x u))`; other food: the whole stack while the grain covers `R`,
  else `max(0, totalFoodUnits - ceil(R x u))`), other items whole as before. The figures are read live right before the deposit.
  Tests: `GrainReserveTests.LeavableUnits_*` (grain 6 days, beer as the only food, u = 0.05, agreement with `MayLeave` unit by unit).
- **Re-review K-2 (critical)** Off-by-one below one unit a day: the grain days were measured before the unit left, so with
  `u = 0.05` grain 2 went to 0 and with `u = 0.5` grain 3 (6 days) went to 2 (4 days). The reserve is now unit-exact:
  `FoodReserve.ReserveUnits = ceil(R x u)`, a grain unit may leave only if `grainUnits - 1 >= ReserveUnits`; the release loop uses the
  same `MayLeave` (it now takes grain units, `SellSettings.GrainUnits`). Tests: `MayLeave_GrainIsMeasuredAfterTheUnit_*` (u = 0.05, 0.5,
  10) and `SellingGrainUnitByUnit_NeverEndsBelowTheReserveUnits`.
- **Re-review W-1** A failed daily food use read (exception) sets `_foodUseUnknown`: all food stays on the sell side
  (`SellSettings.FoodUseUnknown`), in the release (`ReserveAllowsRelease`) and in the deposit for the run (fail-closed). A real `u = 0`
  is unchanged (nothing eaten, free). The one `[food]` proof line (unknown use) stays. Test: `UnreadableDailyFoodUse_KeepsAllFood_FailClosed`.
- **Re-review W-2** With Resupply off the sell side behaves as on main (all food kept while `foodDays <= KeepFoodDays`,
  `SellSettings.FoodDaysRemaining/KeepFoodDays`, read only with the restock off) plus the grain floor; Resupply on uses rule 6 only.
  Tests: `RestockOff_*` in `SellGateTests`.
- **Re-review W-3** Accepted and documented: a second `BuyProcess` in the same run re-ranks from the live figures, so its order may
  differ from the first pass; nothing frozen at the run start (see rule 3).
- **Re-review V (lock)** `LogSessionHeader` builds the `[session]`/`[settings]` lines before taking `logLock` (reading MCM values runs
  outside the lock); the lock covers only the state swap and the writing. `Rotate` documents the delete failure: the previous log
  already holds a full copy, the current log stays and keeps growing without rotation (nothing lost, nothing doubled). Comments in
  `TradeRunReport`/`TradeReportRecorder` say "grain reserve R" instead of "grain target T".
- **Rig finding B** Scenario `early.d.pottery-held` failed on a normal loss-floor sale; it now asserts that no unit left with reason
  `SoldToCoverWages` and no cash-floor release ran, and prints the actual `[sell]` lines (normal market sales are allowed).
