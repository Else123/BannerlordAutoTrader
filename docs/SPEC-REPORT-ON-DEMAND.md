# SPEC: Trade report on demand, fewer menu entries and popups

Status: approved by the maintainer (T-0622, V2 and V3 of the AutoTraderSpeed part). Decisions marked "adopted per standing approval" are the recommendation.
Legend: `[V-SRC]` read in decompiled game or library source, `[A]` assumption, `[RIG]` only a rig run can show.

## Problem

After T-0594 each trade menu had two entries ("Automatically trade wares" and "Trade report"), the report window opened
by itself after every run, and a welcome chat line was printed on every game load. That is more clutter than the trade
needs: one entry per menu is enough, the report is a look-up, not a notification.

## Decisions

1. **Menus**: town, village, port and naval story port menus get only "Automatically trade wares". The option
   `<id>_report` and its condition and consequence are gone.
2. **No auto-open by default**: the MCM switch stays ("Show the trade report after each run", group "Trade report")
   but defaults to off.
3. **Migration of saved MCM values** (adopted per standing approval): the property `ShowTradeReport` was renamed to
   `OpenTradeReportAfterRun`; the settings id `AutoTraderSpeed_v3` is unchanged.
   Evidence `[V-SRC]`, decompiled `MCMv5.dll` (`ilspycmd`):
   - `MCM.Abstractions.SettingsPropertyDefinition` sets `Id = propertyRef.PropertyInfo.Name`; it is replaced only by
     `IPropertyDefinitionWithId`, which none of the attribute classes (`MCM.Abstractions.Attributes*`) implements.
     The `[SettingPropertyBool]` attributes of this mod carry no id, so the JSON key is the property name.
   - `BaseSettingsJsonConverter.ReadJson` loops over the *current* property definitions and reads
     `val.TryGetValue(definition.Id, ...)`. A key in the file that no property has (the old `ShowTradeReport`) is never
     looked at; a property without a key in the file (the new one) keeps the value of the freshly built object, i.e. its
     default. Nothing else is touched, and a rewrite of the file on the next save drops the old key.
   - Custom presets (`JsonSettingsPreset`) deserialize through the same converter, so a preset file with the old key behaves the
     same. The built-in presets (`GetBuiltInPresets`) never set this property and `CustomPresetScenario` does not
     mention it.
   - Rejected: a new settings id would start a new file and reset all of the player's settings.
   Effect: players who had the old default `true` saved get `false` after the update; players who had switched it on on
   purpose lose that one choice once (it is one click to switch it on again).
4. **Report on demand**: a "Trade report" button inside the vanilla trade screen, injected with UIExtenderEx
   (pattern of CompanionManagementSuite: `UiExtensionBridge`, `ViewModelMixin`, `PrefabExtensionInsertPatch`).
   - Movie `Inventory` (`SandBox/GUI/Prefabs/Inventory/Inventory.xml`, the only file of that name in the game modules `[V-SRC]`),
     view model `TaleWorlds.CampaignSystem.ViewModelCollection.Inventory.SPInventoryVM` (loaded by
     `SandBox.GauntletUI.GauntletInventoryScreen` with `LoadMovie("Inventory", ...)` `[V-SRC]`).
   - Anchor (revised after the first rig run, finding C1): the first draft sat bottom centre with `MarginBottom=160` and covered
     the vanilla `WarningsAndSwapPlacesPanel` (`Inventory.xml:355`, `MarginBottom=155`, hides the swap character-and-mount
     button and the capacity warnings and took their clicks). Now the button is the first child of that very list:
     `descendant::ListPanel[@Id='WarningsAndSwapPlacesPanel']/Children/Widget[1]`, InsertType `Prepend`. The list is
     `StackLayout.LayoutMethod="VerticalBottomToTop"` and hides invisible children, so the button takes the bottom slot above the
     trade label and the swap button and the warnings stack above it: the layout engine, not a margin, keeps them apart.
     No `GamepadNavigationIndex`: that list has no navigation scope and its vanilla children carry no index.
   - Visible while the vanilla property `IsTrading` is true (trade mode). Look: the vanilla secondary button brush
     `Popup.Cancel.Button.NineGrid` with `Popup.Button.Text` (not the green Done brush, the vanilla Done sits right below); no own art or colours.
   - Text "Trade report" (`AutoTrader_Report_OpenButton`, DE string in the DE XML). Click calls the mixin command
     `ExecuteAtOpenTradeReport`, which runs `TradeReportScreen.Open(history)` on top of the inventory screen.
   - Extension file `AutoTrader/GUI/PrefabExtensions/AutoTraderSpeedTradeReportButton.xml` (UIExtenderEx searches the
     whole module `GUI` folder for the name `[V-SRC]`; a separate folder keeps `GUI/Prefabs` for movies, which the
     prefab tests require to have a `<Prefab>` root). Copied by the existing GUI copy item of `AutoTrader.csproj`.
   - Registration in `AutoTraderSubModule.OnSubModuleLoad` through a guarded, non-inlined bridge: a missing or broken
     UIExtenderEx costs only the button. `SubModule.xml` lists `Bannerlord.UIExtenderEx` as an optional dependency (load order;
     as in CompanionManagementSuite), `AutoTrader.csproj` references the workshop DLL (`UixBinPath` in `Directory.Build.props`).
   - Focus and input `[V-SRC]`: the report layer (order 4100, input restrictions "all", focus layer) is added to the top
     screen, here the inventory screen (`GauntletLayer` "InventoryScreen", order 15, also a focus layer). On close
     `ScreenManager.TryLoseFocus` hands the focus to the topmost active focus layer, the inventory layer. Esc is read in
     `TradeReportScreen.Tick` as before.
   - The bridge logs a failed registration unconditionally (`Debug.Print`; `DebugMode` is not read yet at module load). A missing
     trade behavior or a failed `TradeReportScreen.Open` prints a chat line and writes it to the mod log (`AutoTrader_Msg_ReportFailed`),
     because the button is the only way to open the report.
5. **The pending run is visible** (coordinator decision): a run reaches the history only with Done, so the button used to show
   "No trade yet" right after a run. `TradeBehavior.ReportsForDisplay` puts the run held by `PendingTradeReport` in front of the
   history for the window (`TradeReportVM` `firstIsPending`); the first run then shows the note "Applied when you press Done in the trade screen.
   Cancel there discards it." (`AutoTrader_Report_Pending`, DE in the DE XML). The pending run is
   never added to `TradeReports`: Cancel still discards it, Done still books it. A run whose trade screen was reset since it staged
   (`WasTradeScreenReset`, the same state that makes Done discard it) is left out of the list (`PendingTradeReport.Display`).
6. **Chat line** after a run ends with "Details: Trade report button in the trade screen." (`AutoTrader_Report_ChatSuffix`, same key, new
   wording, DE changed too); the old text pointed to the removed menu option.
7. **Welcome line removed** (V3): `AutoTrader_Msg_Welcome` and its DE string are gone; the version mismatch, debug and error
   lines stay.
8. When the auto-trade runs does not change.

## Scope not covered

Caravan dialog runs never opened the window and still do not. The button exists in every trade-mode inventory screen, also vanilla ones.

## Acceptance criteria

| AC | Criterion | Evidence |
|---|---|---|
| AC1 | The four menus hold only the trade option | code: `AutoTraderBehavior.AddMenuOption`; rig `menu.report-option-absent`, `menu.one-option-<menu id>` (exactly one `autotrader` option per built menu), screenshot `town-menu-after` (taken 180 ticks after entering, past the fade-in) `[RIG]` |
| AC2 | Default of the switch is off, saved `ShowTradeReport: true` is ignored, other values stay | decompile evidence above; rig `setup.default-off` checks the default only. Feeding MCM's converter a JSON with the old key was not done: its format classes need MCM's service container and file system provider, and the only other route reads the player's `Configs` folder, which is off limits |
| AC3 | The button exists in the trade screen, overlaps nothing, opens the report on top | rig in a plain trade screen with a mount and an overweight party: `button.widget-present` (widget in the inventory layer's tree, visible), `button.trade-mode`, `button.text`, `button.neighbours-visible` (swap button and a capacity warning shown), `button.no-overlap`, `button.widget-click` (`ButtonWidget.HandleClick` of the real widget), `empty.opened`, `button.double-open`; screenshot `trade-screen-button` `[RIG]` |
| AC4 | X/Done and Esc close it and the trade screen works again | rig `empty.closed`, `empty.time-restored`, `empty.trade-screen-active` (Esc is not simulated: a human check) `[RIG]` |
| AC5 | No report window after a run by default | rig `done.not-auto-opened` `[RIG]` |
| AC6 | No welcome line | code; `LocalizationKeysTests` green (code and DE XML agree) |
| AC7 | German texts | `AutoTrader_Report_OpenButton`, `_Pending`, `_ChatSuffix`, `_Msg_ReportFailed`, hint of `AutoTrader_Mcm_ShowTradeReport_Hint` in the DE XML |
| AC8 | The staged run is listed with the note; Cancel discards it, Done keeps it | rig `pending.in-display-list`, `pending.opened`, `pending.has-rows`, `pending.listed` (rows equal the run's sold lines), `pending.note-shown`, `pending.not-in-history`, then `cancel.discarded`; screenshot `trade-report-from-button` `[RIG]` |
| AC9 | The chat line names the button | rig `chat.points-to-button` (the summary line in the mod log ends with the suffix, no "menu", not the old text) `[RIG]` |
| AC10 | Bindings of the injected XML match the mixin | `PrefabExtensionBindingsTests` (unit) |

## Verification done (2026-12-15)

- `dotnet test tests/SpeedTradingTests/SpeedTradingTests.csproj`: exit 0, 413 passed, 2 skipped, 0 failed.
- Probe build of `AutoTrader.csproj` and of `AutoTraderSpeed.Scenarios.csproj` against a stage folder: exit 0 each; the stage output contained `GUI/PrefabExtensions/AutoTraderSpeedTradeReportButton.xml` and `GUI/Prefabs/AutoTraderSpeedTradeReport.xml`.
- Rig job `20261215-131031-a6d2` (first version): 13/13 green, but its screenshots showed the overlap (C1), the empty report right after a run and the cut-off menu; the revision above answers those.
- Not verified, needs a rig run: that the new `Prepend` anchor applies and the layout (`button.*`, `trade-screen-button`), the real-widget click, the pending note on screen, Esc not closing the inventory too.
- Esc (W2, `[V-SRC]` decompile): `GauntletInventoryScreen.OnFrameTick` reads `IsHotKeyReleased("Exit")` on its own layer's `Input`; `InputContext` returns false while `IsKeysAllowed` is false, which `ScreenManager.Update` sets for layers below a layer with input restrictions. That protects the inventory only while the report layer exists in the frame; whether `OnApplicationTick` runs before or after `ScreenManager.Tick` is decided by the native loop and not visible in managed code, so `TradeReportScreen.Tick` closes one frame after the Exit release (`_closeRequested`). Still to confirm in a rig run: Esc closes only the report.
