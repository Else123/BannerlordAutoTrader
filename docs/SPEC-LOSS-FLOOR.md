# AutoTraderSpeed - No sale below purchase price while a better market is near

Legend for vanilla claims: `[V-SRC]` read in the decompiled v1.5.7 source, `[A]` assumption,
`[OPEN]` must be checked before the step that depends on it.

## Problem

The trader can sell a good it bought earlier for less than it paid, although a town within reach
pays more. In the fixed-thresholds pricing mode there is no purchase-price check at all. In the
default rumours mode the opposite happens: a bought good is only ever sold at 125 % of its purchase
price or more, with no way out, so a good whose market collapsed stays in the cargo forever. The
player wants one rule for both modes: do not realise a loss that a known nearby market would
avoid, and let the good go when no such market exists.

## Kontext

Mod (working tree, trading core already on stack keys):

- `AutoTrader/src/AutoTraderLogic.cs:222-277` - `Sell()`: iterates `GetPlayerItemRosterKeys()`
  (`:231`), selects each stack with `SetCurrentElementByKey` (`:234`), computes the average market
  price once per stack (`:256`), then sells unit by unit through `CanSell` and
  `ProcessTransaction` (bool, `:267`).
- `AutoTrader/src/AutoTraderLogic.cs:808-875` - `CanSell`: `SellGate.Evaluate` (`:817`) decides
  Keep / Sell / CheckPrice; the price logic follows.
  - Rumours mode (`AutoTraderConfig.SimpleTradingAI`, `:836-860`):
    `weighted_profit = price - GetProjectedProfit(price)` (`:838`) is exactly the average purchase
    price (0 without a record). Without a record (`:841-852`) it sells only when
    `price / average > 1.2`. With a record (`:853-858`) it blocks while
    `avgPurchase > 0.8 * price`, i.e. it sells only at `price >= 1.25 * avgPurchase`, regardless of
    any market. The log text "no trade rumours" is wrong: the mod does not read `TradeRumor` anywhere.
  - Thresholds mode (`:861-872`): `price / average >= SellThreshold / 100`, no purchase check.
- `AutoTrader/src/AutoTraderLogic.cs:403-410` - `NotePriceBlocked()` records the stack key in
  `_priceBlockedStacks`; `DepositUnsoldGoods()` (`:419-469`) stores those in an owned town while
  `_availableInventoryCapacity < 0f` (`:432`, over the cargo quota).
- `AutoTrader/src/AutoTraderLogic.cs:123-140` - `_availableInventoryCapacity` = capacity x
  `UseInventorySpaceValue` % minus current weight.
- `AutoTrader/src/AutoTraderLogic.cs:935-970` - `ScanSettlements` (radius convention:
  `SearchRadiusValue > 999` = unlimited); `GetAveragePrice()` at `:972` averages buy and sell prices
  of towns (and villages for trade goods).
- `AutoTrader/src/AutoTraderLogicConnector.Market.cs:71-77` - `GetProjectedProfit` via
  `IPlayerTradeBehavior`; `:119-126` `IsTownInRange` via `MapDistanceModel.GetDistance`;
  `:138-143` `GetTownItemPrice` via `MarketData.GetPrice(item, party, isSelling)`.
- `AutoTrader/src/ILogicConnector.cs:91`, `:99`, `:101` - the matching interface members.
- `AutoTrader/src/AutoTraderConfig.cs:19` - `SimpleTradingAI = true` (rumours mode is the default);
  `AutoTrader/src/AutoTraderMcmSettings.cs:43` `PricingGroup`, `:72` `PricingMode` default index 0,
  `:92` `SearchRadius = 300`, `:306` `Apply()`, `:399` Merchant preset uses thresholds mode.
- Tests: `tests/SpeedTradingTests` (xUnit, net10.0, compiles engine-free files via
  `<Compile Include>`, `SpeedTradingTests.csproj:22-33`); in-game scenarios in
  `tests/InGame/AutoTraderSpeed.Scenarios` (`QuestGoodsScenario.cs` is the newest pattern,
  `TradeStateBackup.cs` restores gold and stock).

Vanilla v1.5.7 `[V-SRC]` (`TaleWorlds.CampaignSystem.dll`):

- `TradeSkillCampaignBehavior.ItemsTradeData` - private
  `Dictionary<ItemObject, ItemTradeData>`; `ItemTradeData` is an internal struct with
  `AveragePrice` (float) and `NumItemsPurchased` (int). One entry per `ItemObject`, not per stack.
- `TradeSkillCampaignBehavior.SyncData` saves it as `"ItemsTradeData"`: the data is already in every
  savegame; the mod writes nothing.
- `TradeSkillCampaignBehavior.RecordPurchases` keeps a weighted average; `RecordSales` lowers
  `NumItemsPurchased` and removes the entry at 0; `ProcessPurchases` / `ProcessSales` skip every
  element with an `ItemModifier`.
- The data changes only on `CampaignEvents.PlayerInventoryExchangeEvent`, raised from
  `InventoryLogic.DoneLogic` with the session's bought and sold lists: a trade run's purchases are
  recorded when the trade screen is confirmed.
- `TradeSkillCampaignBehavior.GetProjectedProfit(element, itemCost)` (`IPlayerTradeBehavior`) returns
  `itemCost - round(AveragePrice)`, `itemCost` when there is no entry, `0` for an element with an
  `ItemModifier`. Hence `-GetProjectedProfit(element, 0)` is the average purchase price, 0 when none.
- `NumItemsPurchased` is reachable only by reflection.
- `TradeRumor` has `Settlement`, `ItemCategory` (an `ItemObject`), `BuyPrice`, `SellPrice`,
  `RumorEndTime`; `ITradeRumorCampaignBehavior.TradeRumors` lists them.
  `TradeRumorsCampaignBehavior.OnSettlementEntered` creates rumours for trade goods with a life of
  10 days, `AddDailyTradeRumors` 10-19 days.
- Goods without a purchase price: loot, workshop or caravan output, quest rewards have no entry.
  A stack mixing loot and bought units gets the bought average for all units (vanilla itself counts
  profit only for `min(NumItemsPurchased, amount)`).
- `[A]` Vanilla has no food spoilage; food is consumed, so stored food does not rot in the cargo.

## Ansatz + Architektur

**A veto on top of each mode's own sell trigger.** The pricing modes keep deciding whether the
price here is good. A new engine-free rule, `LossFloor`, can only veto a sale: it holds a stack whose
price here is below its purchase price while a town within the search radius pays at least the
purchase price after a transport discount. Everything else releases the stack to the normal logic,
which is what keeps goods from lying around forever.

```csharp
// AutoTrader/src/Trading/LossFloor.cs - engine-free
public readonly struct MarketOffer
{
    // price a town pays the player, map distance, town display name (for the held-goods note)
    public MarketOffer(int sellPrice, float distance, string townName);
}

public readonly struct LossFloorSettings
{
    public LossFloorSettings(bool enabled, int marginPercent, int transportPercentPer100Distance);
}

public enum LossFloorVerdict { Disabled, NoBasis, AboveFloor, Overloaded, NoBetterMarket, Hold }

public static class LossFloor
{
    // floor = avgPurchase * (100 + margin) / 100
    // net(offer) = offer.SellPrice * max(0, 1 - transport / 100 * offer.Distance / 100)
    // Hold iff enabled, avgPurchase > 0, priceHere < floor, !overCargoQuota,
    //          and some offer has net >= floor.
    public static LossFloorVerdict Evaluate(int priceHere, int avgPurchase,
        IReadOnlyList<MarketOffer> offers, bool overCargoQuota, in LossFloorSettings s,
        out MarketOffer bestOffer);
}
```

Where it applies, in `CanSell`:

- `SellVerdict.CheckPrice`, both modes: after the mode trigger said "sell", ask `LossFloor`; on
  `Hold` call `NotePriceBlocked()` and return false.
- `SellVerdict.Sell` for armor and weapons (tier rule): same veto. Loot has no record and is not
  affected; only gear the trader bought is.
- Never for budgeted animal sales (`SellBudget != None`) or food above the per-stack cap: those
  sales serve speed, herd size and anti-hoarding, not profit.

Rumours mode trigger (replaces `AutoTraderLogic.cs:838-858`, decision D2): a stack sells when
`price >= 1.25 * avgPurchase` (record only, today's profit-taking rule) **or** when
`price / average > 1.2` (today's no-record rule, now for every stack). The purchase price is read
through the new connector call, so the misnamed "rumours" log text goes away. The thresholds-mode
trigger stays unchanged.

Connector:

- `int GetAveragePurchasePrice()` - `-IPlayerTradeBehavior.GetProjectedProfit(current, 0)`; 0 for
  no entry and for modifier stacks.
- `IReadOnlyList<MarketOffer> GetNearbySellOffers()` - every town except the current one within
  `SearchRadiusValue` (same distance call and radius convention as the average scan), price
  `MarketData.GetPrice(item, MainParty, isSelling: true)`.
- `Sell()` asks both once per stack, and the offers only when the stack has a record and the option
  is on. No price scan for loot.

MCM, group `1. Pricing`:

- `Never sell below purchase price` (bool, default `true`)
- `Margin over purchase price (%)` (0-100, default `0`)
- `Transport cost (% per 100 distance)` (0-50, default `5`; `[A]` to be calibrated in play)

Debug log per veto decision: `[floor] <verdict> here=<p> paid=<avg> best=<price>@<distance>`.

Rejected alternatives:

- **Vanilla trade rumours as the "known market"** (`ITradeRumorCampaignBehavior.TradeRumors`):
  real player knowledge and saved by vanilla, but only trade goods, prices up to 19 days old, and
  the rest of the mod already prices from live market data. Kept as a possible follow-up.
- **Placing the rule in `SellGate`**: `SellGate` is deliberately market-free and runs before any
  price; the veto needs the purchase price and town prices.
- **Holding until a maximum age**: needs the purchase date per stack, which vanilla does not keep;
  storing it would add savegame data.
- **Reading `NumItemsPurchased` by reflection** to release loot units in mixed stacks: fragile
  against game updates for a rare case.

Simpler variant (not chosen): copy today's rumours-mode purchase check into thresholds mode. Small,
but it keeps the no-exit behaviour that strands goods.

## Decisions

Status: decided 2026-12-13 (Gate 2) - the recommended option in every decision.

- **D1 - When does a nearby market count as better?**
  - (a) **[recommended]** It pays at least the purchase price (plus margin) after transport. In
    play, a good is only held when the loss can actually be avoided; otherwise it flows out.
  - (b) It pays more than here after transport. In play, goods are held longer and the loss is only
    made smaller. Change under (b): `LossFloor` holds when `net > priceHere` instead of
    `net >= floor`; the test `Hold_WhenNearbyMarketCoversCost` becomes
    `Hold_WhenNearbyMarketPaysMoreThanHere`.
- **D2 - What happens to the rumours-mode 125 % rule?**
  - (a) **[recommended]** Keep it as a profit-taking trigger and add the average trigger for stacks
    with a record, plus the shared veto. In play, bought goods still sell at +25 % as today and no
    longer get stuck when no nearby market covers their cost.
  - (b) Drop it; every stack uses only the average trigger. In play, one rule for all goods; bought
    goods no longer sell merely because they reached +25 %. Change under (b): the `price >= 1.25 *
    avgPurchase` clause is removed from the rumours trigger; AC5 is dropped.

## Scope

In:

- `LossFloor` (engine-free) and its unit tests.
- Two connector calls, the veto in `CanSell`, the rumours-mode trigger rewrite, three MCM options.
- One in-game scenario.

Out of scope:

- Vanilla trade rumours as a price source; villages as offers (towns only).
- Routing the party to the better market; the mod never moves the party.
- Per-unit cost for mixed loot and bought stacks.
- Caching the town scan across stacks (one scan per stack with a record is accepted).
- Buy ranking and budget damping (`SPEC-BUY-RANKING.md`, `SPEC-BUDGET-DAMPING.md`).

Files: 7 production (1 new), 4 test (2 new). Slightly above the ~10 target because the config,
MCM and csproj changes are one- or two-line touches.

## Akzeptanzkriterien

- [x] AC1 A stack with average purchase price P, a price here below P and a town within the search
      radius paying at least P after the transport discount is not sold; it is recorded as
      price-blocked, and the debug log shows `[floor] Hold` with the best town price and distance.
      (unit test `LossFloorTests.Hold_WhenNearbyMarketCoversCost`; in-game scenario
      `autotrader.loss-floor` phase A, job `20261214-044529-7434`: `a.good-kept`, `a.log-hold`, log line
      `[floor] Hold here=207 paid=653 best=1236@219.9733`)
      (recorded as price-blocked: in-game scenario `autotrader.warehouse-storage` run A, job `20261214-052222-7a3e`:
      `a.log-hold` (`[floor] Hold ... paid=170`), `a.held-in-party` (10 hides stay, 0 added to the stash), and
      `a.price-blocked` (the `[warehouse] owned town:` line reports `priceBlocked 1`, the count `NotePriceBlocked`
      feeds; `a.log-owned-town`, `a.within-quota`: not over the cargo quota))
- [x] AC2 The same stack is not vetoed when no town in the radius pays at least P after the
      discount; the mode's trigger decides.
      (unit tests `LossFloorTests.NoBetterMarket_WhenTransportEatsMargin`, `NoBetterMarket_WhenOffersEmpty`;
      in-game phase B, job `20261214-044529-7434`: `b.good-sold`, `b.log-no-better-market`, `b.log-no-held-note`)
- [x] AC3 The same stack is not vetoed while the party is over its cargo quota.
      (unit test `LossFloorTests.Overloaded_NeverHolds`; in-game phase C, job `20261214-044529-7434`:
      `c.good-sold`, `c.log-overloaded`)
- [x] AC4 Stacks without a purchase record (loot, production, quest rewards, modifier stacks) are
      decided exactly as today's no-record path in rumours mode and as today in thresholds mode.
      (unit tests `LossFloorTests.NoBasis_WhenAveragePurchaseIsZero`, `SellRulesTests.Veto_NotWithoutPurchaseRecord`,
      `Rumours_WithoutRecord_UsesAverageOnly`, `Thresholds_ComparesToAverageOnly`)
      Engine side by decompile (v1.5.7, `TradeSkillCampaignBehavior`): `GetAveragePriceForItem` returns 0
      when `ItemsTradeData` has no entry, `GetProjectedProfit` returns 0 for any stack with an item
      modifier before the lookup, and entries are written only by trading purchases.
      Limit: the record is kept per item, not per stack. Loot, production or quest rewards of an item
      the player has also bought share that item's average and are treated as having a record.
- [x] AC5 Rumours mode: a stack with a record still sells at `price >= 1.25 * P`, unless AC1
      vetoes it (only possible with a margin above 25 %).
      (unit tests `SellRulesTests.Rumours_ProfitTaking_SellsAt125PercentOfPaid`,
      `Veto_AppliesOnPricePathForAnyGood`, `LossFloorTests.Margin_RaisesFloor`; unit tests only, the rig
      scenario runs in thresholds mode)
- [x] AC6 Rumours mode: a stack with a record below `1.25 * P` is no longer blocked forever; it sells
      when `price / average > 1.2` and the veto does not hold.
      (unit tests `SellRulesTests.Rumours_BelowProfitTaking_StillSellsOnGoodMarketPrice`,
      `Trigger_IsMonotonicInPrice_SoBetterMarketAlsoSells`; unit tests only)
- [x] AC7 Thresholds mode: the veto applies the same way (today there is no purchase check).
      (unit tests `SellRulesTests.Thresholds_ComparesToAverageOnly`, `Veto_AppliesOnPricePathForAnyGood`;
      in-game scenario `autotrader.loss-floor` runs in thresholds mode, `setup.config`, `a.good-kept`,
      job `20261214-044529-7434`)
- [x] AC8 Armor and weapons released by the tier rule are vetoed under AC1's conditions; budgeted
      animal sales and food above the per-stack cap never are.
      (unit tests `SellRulesTests.Veto_AppliesToArmorAndWeaponReleasedByTierRule`,
      `Veto_NotForOtherGoodsReleasedWithoutPriceCheck` (covers food above the cap, which is `Sell` with
      `SellBudget.None` and not armor or weapon), `Veto_NeverForBudgetedAnimalSales`; unit tests only)
- [x] AC9 With "Never sell below purchase price" off, no veto is applied anywhere.
      (unit tests `SellRulesTests.Veto_NotWhenOptionOff`, `LossFloorTests.Disabled_NeverHolds`; unit tests
      only)
- [x] AC10 No Harmony patch, no savegame data written by the mod, at most one town scan per stack
      with a record, all existing unit tests stay green.
- [x] AC11 When the veto held at least one stack, the run prints one on-screen line after the trade
      summary that names each held good and the town of its best net offer, at most four entries
      and then "and N more" (same shape as the "Kept for quests" note). Nothing is printed when
      nothing was held.
      (unit tests `LossFloorTests.DescribeHeld_NamesGoodsAndTowns`, `DescribeHeld_CapsAtFourAndCountsTheRest`,
      `DescribeHeld_ReturnsNullWhenNothingHeld`; in-game, job `20261214-044529-7434`: `a.log-held-note`
      (`Held for a better market: Felt (Saneopa)`, printed right after the `AutoTrader: sold ...` summary
      line in `AutoTrader.log`), `b.log-no-held-note`; another run printed `... Sheep (Husn Fulq) and 5 more`)

## Umsetzungs-Schritte (TODOs)

1. [P] haengt ab von: - | betrifft: `tests/SpeedTradingTests/LossFloorTests.cs` (new),
   `tests/SpeedTradingTests/SpeedTradingTests.csproj`, `AutoTrader/src/Trading/LossFloor.cs` (new) |
   Tests first (red): `Hold_WhenNearbyMarketCoversCost`, `NoBetterMarket_WhenTransportEatsMargin`,
   `Overloaded_NeverHolds`, `NoBasis_WhenAveragePurchaseIsZero`, `AboveFloor_WhenPriceHereCoversCost`,
   `NoBetterMarket_WhenOffersEmpty`, `Margin_RaisesFloor`, `TransportDiscount_ScalesWithDistance`,
   `Disabled_NeverHolds`, `BestOffer_IsHighestNetOffer`. Then implement `LossFloor` as cut above and
   add the `<Compile Include>`.
2. [P] haengt ab von: - | betrifft: `AutoTrader/src/AutoTraderConfig.cs`,
   `AutoTrader/src/AutoTraderMcmSettings.cs` | Add `NoLossSalesValue` (true),
   `LossFloorMarginPercentValue` (0), `TransportPercentPer100DistanceValue` (5); the three MCM
   properties in `PricingGroup` (Order 5-7, hint texts) and their lines in `Apply()` (`:306`). The four
   presets keep the defaults.
3. [P] haengt ab von: - | betrifft: `AutoTrader/src/ILogicConnector.cs`,
   `AutoTrader/src/AutoTraderLogicConnector.Market.cs` | Add `int GetAveragePurchasePrice()` and
   `IReadOnlyList<MarketOffer> GetNearbySellOffers()` as described; reuse the distance call of
   `IsTownInRange` (`Market.cs:119-126`) and skip the current town (`IsCurrentTown`).
4. [S] haengt ab von: 1,2,3 | betrifft: `AutoTrader/src/AutoTraderLogic.cs`,
   `AutoTrader/src/AutoTrader.csproj` | In `Sell()` (`:256`) read the purchase price and, only when it
   is > 0 and the option is on, the offers, once per stack; pass both into `CanSell`. In `CanSell`:
   rewrite the rumours branch (`:836-860`) to the D2 trigger, reading the purchase price from the new
   call; apply the `LossFloor` veto after the mode trigger (CheckPrice) and on the armor/weapon
   `SellVerdict.Sell` path; `NotePriceBlocked()` on `Hold`; write the `[floor]` debug line; collect
   held good and `bestOffer` town per run and print the AC11 note after `PrintTradeSummary` (the
   list formatting lives engine-free in `LossFloor.DescribeHeld` with its own unit tests); add
   `Trading\LossFloor.cs` to the csproj.
5. [S] haengt ab von: 4 | betrifft: `tests/InGame/AutoTraderSpeed.Scenarios/LossFloorScenario.cs`
   (new), `tests/InGame/AutoTraderSpeed.Scenarios/AutoTraderSpeed.Scenarios.csproj` | Scenario
   `autotrader.loss-floor` in a town, thresholds mode, sell threshold 0 so the trigger always says
   "sell", `DebugMode` on. Put trade good X into the party. Read the local sell price L and the best
   net offer B of towns in the radius from live market data. Phase A: seed the vanilla purchase
   record of X with an average between L and B (reflection on
   `TradeSkillCampaignBehavior.ItemsTradeData`, test code only), trade, assert X kept and a
   `[floor] Hold` line. Phase B: seed the average above B, trade, assert X sold. Phase C: average
   between L and B again, fill the cargo over the quota with ballast, trade, assert X sold.
   `finally`: restore the original record entry and `TradeStateBackup`.
6. [S] haengt ab von: 5 | betrifft: - | Build, unit tests, then the in-game suite on the test rig
   (add the scenario id to suite `AT` in the rig repo, separate commit).

Welle 1 (parallel): #1, #2, #3 - Welle 2: #4 - Welle 3: #5 - Welle 4: #6

## Verification

Pre (close before the step that depends on it):

- `[OPEN]` before #5: an `ItemTradeData` entry can be created and written by reflection (internal
  struct, constructor `(float averagePrice, int numItemsPurchased)`), and the original entry restored.
  Fallback: buy X through `InventoryLogic` and confirm with `DoneLogic` inside the scenario.
- `[OPEN]` before #4: whether prices on the open trade screen change after each unit sold (affects
  only how often the veto is re-evaluated per stack, not its result for the first unit).
- `[A]` calibrate the transport default (5 % per 100 distance) in play; it is a setting, not a
  constant. Reviewed for T-0588 item 5 (2026-12-14): kept as a heuristic, no single calibrated value
  exists. The real cost of carrying a good on is travel time, i.e. the party's daily wages and food per
  day of travel, measured against the value of the cargo that waits; a 50-man party carrying 2,000
  denars of goods pays a far larger share than a lone trader carrying 20,000. A percentage of the
  offer price can only approximate this for one kind of party, so the default stays a conservative
  guess (a nearby town must clearly beat the purchase price) and the player tunes it in the settings.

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

AC1-AC3 and AC9 are proven by unit tests on `LossFloor` and in game by the scenario (phases A-C);
AC4-AC8 by unit tests plus the debug log of the scenario runs; AC10 by review and the green suite.

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577): design analysis of three trading improvements; this spec is
improvement A ("no sale below purchase price while a known market pays more").

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended).
  AC11 added the same day from the user's remark that the player often does not know where a good
  sells better: the mod already knows the best offer, so it says it.
- Mode: normal
- Welle 1: [x] #1 [x] #2 [x] #3
- Welle 2: [x] #4
- Welle 3: [x] #5 (scenario built and run in game)
- Welle 4: [x] #6
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-052222-7a3e on a59ed88: 10/10 scenarios, 232/232 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-053956-6f98 on ac16583 (after the review follow-ups a1bb79e and the fix ac16583): 10/10 scenarios, 238/238 checks; unit tests 231 passed, 2 skipped.
- AC: all ticked (AC1's last clause "recorded as price-blocked" by `autotrader.warehouse-storage`, job `20261214-052222-7a3e`).
- Notes:
  - Closed `[OPEN]` before #5 (ilspy, v1.5.7): `TradeSkillCampaignBehavior` has the private field
    `Dictionary<ItemObject, ItemTradeData> ItemsTradeData`; `ItemTradeData` is an internal struct with the
    constructor `(float averagePrice, int numItemsPurchased)`. The scenario seeds it by reflection.
  - Closed `[OPEN]` before #4: the veto is evaluated per unit with the live price of the current unit
    (`CanSell` is called once per unit), the offers are read once per stack. A falling price can start the
    veto mid-stack; the first unit's result does not depend on the answer.
  - Scenario deviation: phase C sets "Max total capacity used" to 0 % instead of adding ballast, because
    ballast the run itself may sell would end the over-quota state.
  - Found during the analysis (not in scope): in rumours mode a stack with an `ItemModifier`
    (for example a lame horse in manual mount mode) on the CheckPrice path is never sold.
    `GetProjectedProfit` returns 0 for it, so `weighted_profit` equals the price and the check at
    `AutoTraderLogic.cs:853` always blocks. Side effect of step #4: the purchase price is then read
    through `GetAveragePurchasePrice`, which returns 0 for modifier stacks, so they take the
    no-record path and are sold again when the price is good. Confirm at Gate 2 that this side
    effect is wanted; keeping the old blocking would mean re-creating a defect on purpose.
  - The vanilla record is per `ItemObject`, averaged over all purchases since the last sell-out, not
    per stack or per trade run.
  - Trigger property (unit test `SellRulesTests.Trigger_IsMonotonicInPrice_SoBetterMarketAlsoSells`): if the
    trigger says "sell" at price `p` here and another town pays `q >= p`, it says "sell" there too at the
    same market average, in both pricing modes. This is why a stack held for a better market is sold when
    the party arrives. Limit: the average depends on the location (search radius), so in border cases the
    target town can miss the trigger narrowly. Behaviour deliberately not changed.
