# SPEC: Trade report window

> Update T-0622: the menu option and the auto-open default described below were replaced by an on-demand button in the
> trade screen, see [SPEC-REPORT-ON-DEMAND](SPEC-REPORT-ON-DEMAND.md). The window itself is unchanged.

Status: **approved 2026-12-14: The maintainer approved all recommendations (D1 b, D2 b, D3 b, D4 b, D5 a)** (T-0594). Later recommendations in this spec are adopted per standing approval. Rubric: [docs/design/PRINZIPIEN.md](design/PRINZIPIEN.md).
Legend: `[V-BIN]` present in the v1.5.7 DLL, `[V-SRC]` read in this repo, `[A]` assumption, `[OPEN]` to check first.

## Problem

After "Automatically trade wares" the player sees one chat line ("sold 14, bought 9 items, net +1,240 gold") and
maybe "Held for a better market: ...". What was bought, what was sold, what was kept, and why, is only in
`AutoTrader.log`. The player cannot check the trader's decisions in the game, so they cannot trust or tune it.
This is the pilot for the shared UI rubric: the first window of our mods built to Workshop standard and proven
on screen.

## Goal

A window that answers within ten seconds: *What did the trader do in this town, why, what did it earn, and how
full and fast is my party now?*

## What exists (as of `894445e`)

- One run = `AutoTraderLogic.PerformAutoTrade` (`AutoTraderLogic.cs:87`): restock, buy, sell, buy, deposit, then
  `PrintTradeSummary`. Units are booked one by one in `ProcessTransaction` (`:628`), which knows item name, price,
  buy/sell. `[V-SRC]`
- Decisions carry an English reason string, not a code: `BuyDecision.Reason` (`Trading/BuyGate.cs`),
  `SellDecision.Reason` (`Trading/SellGate.cs`), `ItemFilter.IsFiltered(.., out reason)`, and `LossFloorVerdict`
  (real enum, `HeldGood{Name, TownName}`). Price-rule outcomes exist only as debug log text. `[V-SRC]`
- Purchase price: vanilla's average paid price per stack via `IPlayerTradeBehavior.GetProjectedProfit`
  (`AutoTraderLogicConnector.Market.cs:71-78`); 0 when unknown or for items with a modifier. No realised profit is
  computed. Nothing is saved (`TradeBehavior.SyncData` is empty). `[V-SRC]`
- Cargo: `GetCurrentWeight()` / `GetInventoryCapacity()` (fleet figures at sea, `...Party.cs:76-100`). Speed:
  `MobileParty.Speed` `[V-BIN]`; the mod does not read it today.
- Neighbour prices: `GetNearbySellOffers()` (`...Market.cs:81-105`) returns `MarketOffer(price, distance, town)`
  per item in the search radius; only used lazily by the loss floor. `[V-SRC]`
- UI: none. Gauntlet assemblies are referenced (`AutoTrader.csproj:78-90`), UIExtenderEx is not. `[V-SRC]`

## Design

### Model (engine-free, `src/Report/`, unit-tested)

```text
TradeRunReport
  Town, Day (campaign day), AtSea (bool)
  GoldBefore, GoldAfter, NetGold
  WeightBefore, WeightAfter, Capacity          (fleet figures at sea, same source as the trade logic)
  SpeedBefore, SpeedAfter                       (D4)
  Lines: List<ReportLine>
ReportLine
  ItemId, ItemName, Action (Bought | Sold | Kept | Stored)
  Quantity, UnitPrice (average over the units of this run), Total
  Profit (Sold only: (unit price - vanilla average purchase price) x quantity; null when vanilla has no record)
  Reason (ReportReason enum) + ReasonDetail (e.g. quest name, town of the better market)
  NearbyBest: up to 3 (town, price, distance in days) (D3)
```

`ReportReason` replaces nothing; it is set next to the existing reason strings at the points where the decision
is made, so logs and rig scenarios that parse them stay unchanged:

| Action | Reasons (player-facing wording, EN) |
|---|---|
| Bought | Resale profit · Food reserve · Riding mount for speed · Pack animal for cargo · Livestock for the herd · Hardwood/smelt fodder for smithing |
| Sold | Profit target reached · Better price here than nearby · Herd surplus · Spare mount · Armour/weapon above tier limit · Merchant fallback (warehouse full) |
| Kept | Better market nearby (town) · Below purchase price · Quest goods (quest) · Food reserve · Needed for upgrades/speed · Locked in inventory · Player-crafted · Category not traded (setting) |
| Stored | Merchant out of gold |

A `TradeReportRecorder` collects lines during the run (aggregates units per item and action) and closes the
report at the end of `PerformAutoTrade`; on an aborted run (`AutoTrader_Msg_RunFailed`) it closes the report
with what was booked and a "Run aborted" note.

"Kept" lists only items the trader *considered* and declined (filter, gate or loss floor said no), not the whole
inventory, and at most once per item.

### Window

A mid-size popup on its own `GauntletLayer` over the town menu (no UIExtenderEx needed), built from the vanilla
popup canvas like SmithingSuite's `AdvisorPopup`. Movie `AutoTraderSpeedTradeReport`.

```text
+--------------------------------------------------------------------------------+
|                           Trade report                                    [X]  |
|              Ortysia, day 412  ·  run 1 of 5   [<] [>]                         |
|--------------------------------------------------------------------------------|
|  Net gold        +1,240 (o)      Realised profit   +860 (o)                   |
|  Cargo   [##############------]  412 -> 538 / 600       Speed  5.6 -> 5.3      |
|--------------------------------------------------------------------------------|
|  [ Bought (9) ]  [ Sold (14) ]  [ Kept (4) ]                                   |
|--------------------------------------------------------------------------------|
|  Item              Qty   Price    Total     Profit   Reason                    |
|  [ic] Velvet         6     212   1,272     +312     Profit target reached      |
|  [ic] Grain         10      18     180        -     Better price here           |
|  [ic] Sumpter Horse  1     140     140      -12     Spare mount                 |
|  ...                                                         (scrolls)        |
|--------------------------------------------------------------------------------|
|                                                              [   Done   ]     |
+--------------------------------------------------------------------------------+
  Hover a row: "Best nearby: Varcheg 245 (1.2 days) · Rhotae 230 (2.0 days)"
  Hover profit "-": "No purchase record (bought before this save or found)."
```

Building blocks (all vanilla, see the rubric table): popup canvas + `Popup.Frame`, `Popup.Title.Text`,
`Clan.Stat.Name.Text`/`Clan.Stat.Value.Text`, `InventoryGoldFontBrush` + `General\Icons\Coin@2x`, `FillBarWidget`
with `Clan\progress_bar*` (over 100 %: `Inventory.Encumbered.Font`), `Header.Tab.*`, `Standard.ScrollablePanel`,
item icons as in `InventoryItemTuple.xml`, `HintWidget` per row, `Popup.Done.Button`, `Popup.CloseButton`.
Profit uses the rubric colours (green `#61BF55` with `+`, red `#F44242` with `-`).

Empty state (no run yet in this save/session): "No trade yet. Use 'Automatically trade wares' in a town or port."

### How it opens (D1)

- New menu option **"Trade report"** right behind "Automatically trade wares" in the same menus (town, village, port,
  naval port), placed with the existing `MenuOptionAnchors`/`MenuPlacement`.
- After a run: the existing summary chat line stays and gets " Details: Trade report." (printed at staging time).
- The run's report stays pending while the vanilla trade screen is open (A8): Done adds it to the history, Cancel
  discards it. Nothing is reported for a cancelled trade.
- Optional auto-open after a menu-started run: MCM switch "Show the trade report after each run", default per D1.
  It opens only after Done and only once the trade screen is gone (`TradeReportScreen.RequestOpen`, opened from `Tick`).
- Esc, `[X]` and Done close it; input is restricted while open; the town menu has focus again afterwards.

### Persistence (D2)

The last 5 reports are kept in `TradeBehavior.SyncData` as one serialised string (no custom saveable types, so
removing the mod does not break a save). Older saves simply start empty.

### MCM (rubric principle 8)

Only one new global switch (auto-open, D1). Nothing else goes to MCM.

### Localisation

All strings `{=AutoTrader_Report_*}` with German text in `ModuleData/Languages/DE/std_autotrader_strings_de.xml`;
`LocalizationKeysTests` covers them. German column widths are planned with 30 % extra room.

## Decisions for the maintainer

| # | Question | Options | Recommendation |
|---|---|---|---|
| D1 | How does the window open? | a) menu option only · b) a) + auto-open after each run (MCM, default on) · c) a) + auto-open, default off | **b**: the run is what the player wants to check; the chat line stays short |
| D2 | How many runs are kept? | a) last run, memory only (lost on load) · b) last 5, saved in the savegame · c) last 20, saved | **b**: enough to compare towns, small, safe to remove |
| D3 | Neighbour prices? | a) none · b) best 3 nearby sell prices per sold/kept item, as row hint · c) own "Market" tab with a price table | **b**: answers "was selling here right?" without a second screen; c later if wanted |
| D4 | Speed in the header? | a) no, cargo only · b) map speed before -> after | **b**: speed is what this fork is about; one number, read from `MobileParty.Speed` |
| D5 | Kept items: which ones? | a) only items held by a rule (loss floor, quest, reserve, upgrades) · b) a) + every considered-but-declined item incl. "category not traded" | **a**: b floods the tab with things the player switched off on purpose |

## Acceptance criteria

- AC1 After a menu-started run the report holds one line per item and action with quantity, average price, total,
  reason; totals match the gold change of the run (unit test on the recorder; rig check against the log summary).
- AC2 Realised profit per sold line = (unit price - vanilla average purchase price) x quantity; "-" with hint
  when vanilla has no record (unit tests).
- AC3 Cargo before/after and capacity use the same source as the trade logic (fleet figures at sea); speed
  before/after per D4 (rig check).
- AC4 Window opens from the menu option (and per D1 after a run), closes by Esc, `[X]` and Done; map/menu focus
  back (rig scenario `autotrader.trade-report-ui`).
- AC5 Last N reports survive save and load per D2; a save without data loads with the empty state (rig scenario).
- AC6 Rubric: prefab uses only vanilla brushes/sprites and the rubric colours (repo test scans
  `GUI/Prefabs/*.xml` for colours, `Brush.GlobalColor`, `Brush.FontSize` outside the allowlist); every row and
  computed value has a hint.
- AC7 EN and DE complete (`LocalizationKeysTests` green); German screenshot shows no cut text.
- AC8 Screenshots: filled and empty state in English, filled in German, from the rig (concept
  `Modding/docs/design/RIG-SCREENSHOTS.md`) or, until the rig can capture, from the maintainer; `design-reviewer`
  report PASS on all applicable principles.
- AC9 No behaviour change of the trading itself: all existing unit tests and the AT rig suite stay green.

## Slices

1. Model + recorder + reason codes + persistence (engine-free, unit tests). Wiring in `AutoTraderLogic`.
2. Window: VM, prefab, layer, menu option, MCM switch, DE strings, prefab rubric test.
3. Rig scenario `autotrader.trade-report-ui` (checks AC1, AC3-AC5 + widget tree; screenshots when the rig supports
   them).

Out of scope: changing any trade decision, a history across more than D2 runs, a market tab (D3c), the
CompanionSuite/SmithingSuite/CoherentWarAI windows.

## Decisions after slice 1 (adopted per standing approval, 2026-12-14)

- A1 "Kept" also lists the smithing reserves (`SmeltFodder`, `HardwoodReserve`), like the food reserve. Gear above the
  tier limit stays hidden: it is a player setting, like "category not traded" (D5 a).
- A2 A run that booked nothing and kept nothing (and did not abort) is not added to the history, so repeated clicks
  do not push real runs out of the five slots.
- A3 The reason table follows the decisions the code really makes: Sold "Within the gear tier limit" (not "above"),
  plus "Food above the stack limit", "Livestock sold as surplus" and Stored "Over the cargo quota". The
  unused "Merchant fallback" code is removed.
- A4 Nearby prices show "town price" ordered by distance; "(n days)" only where the travel-time formula is
  verified against vanilla code, otherwise no distance figure.
- A5 "Gold after" is the run's own ledger (same figure as the chat summary), not a re-read of live gold.
- A6 Auto-open (D1 b) applies to runs started from the town/village/port MENU only. Caravan dialog runs do not open the window: they leave the encounter right after the run. Their report is in the history and opens from the menu option.

- A7 A run without lines is never added to the history, aborted or not (supersedes the aborted exception of A2):
  the chat message already says the run failed, and an empty window would only push a real run out of the five slots.

- A8 (adopted per standing approval, 2026-12-15) The report is committed on Done, not at the end of the run. The
  run's report is held in `Report.PendingTradeReport` (token per run: a second run before Done replaces it, a late or
  duplicate close is ignored). Done/Cancel signal, `[V-BIN]` ilspy v1.5.7: `InventoryScreenHelper.CloseInventoryPresentation`
  runs `DoneLogicExtrasDelegate` after Done and after Cancel; Cancel calls `InventoryLogic.Reset(true)` first, which clears
  the transaction history, `DoneLogic` does not. So inside the delegate `GetBoughtItems().Count + GetSoldItems().Count > 0`
  means Done with bookings, else Cancel (or a Done that booked nothing: nothing to report either). The caravan overload has
  no delegate parameter, so the connector sets `InventoryState.DoneLogicExtrasDelegate` itself. Runs where no trade screen
  opens commit at once (A7 still applies). Auto-open (menu runs only, A6) waits until `GameStateManager.ActiveState` is
  not an `InventoryState` and the top screen was unchanged for 3 frames; a new run or the end of the campaign drops the
  request. Only the game can prove the real Done/Cancel behaviour and the screen hand-over (rig/manual check).

## Open points

- `[V-BIN]` closed: `StdAssets\Popup\canvas` and `General\Icons\Coin@2x` are in `ui_group1` (always loaded);
  `Clan\progress_bar*` needs `ui_clan`, `Inventory\WeightIcon` needs `ui_inventory`
  (`UIResourceManager.LoadSpriteCategory`, unload on close).
- `[V-BIN]` closed: item icons use `ItemImageIdentifierVM(ItemObject, string bannerCode = "")` with
  `ImageIdentifierWidget` as in `InventoryItemTuple.xml:114`.
- `[A]` `MobileParty.Speed` while in a settlement reflects the party's map speed with the current cargo (rig check).

## Design review 2026-12-15 (adopted per standing approval)

Fixes to the window after the design review; the rubric (`docs/design/PRINZIPIEN.md`) needed no change.

- Run arrows: they follow the vanilla encyclopedia back/forward buttons (`SandBox/GUI/Prefabs/Encyclopedia/EncyclopediaBar.xml`):
  the "newer" (left) button uses `ButtonRightBigArrowBrush1` (unflipped `arrow_large_pointing_left`, points left), "older"
  uses `ButtonLeftBigArrowBrush1` (flipped, points right), so each glyph points outward. Both brushes have a Disabled style
  (`[V-SRC]` Native `GUI/Brushes/Main.xml`), so `IsEnabled=false` dims an inactive arrow. A widget `AlphaFactor` on the small
  arrow brushes did not dim them on the rig (job 20261215-103423-2938), hence the switch. Each arrow has a hint
  ("Newer run" / "Older run").
- Context line shows the game date: `CampaignTime.Days(day).ToString()` (`[V-BIN]` v1.5.7: season, day, year) instead of
  the raw day number; text `{TOWN}, {DATE}`. The stored int is unchanged (savegame format).
- Section subtitles (`Clan.Subtitle.Text`): "Summary" above the summary block, "Goods" above the tabs and table.
- Price, Total and Profit column headers carry the coin sprite (`General\Icons\Coin@2x`), not every cell.
- Summary values sit right-aligned in a fixed 170 px cell, labels left.
- Columns: icon 80, qty 70, price 90, total 105, profit 100, reason 370 (was 300), so the longest German reason fits on one line.
