# AutoTraderSpeed - War Sails cargo: weight fix, no separate ship hold, profiles via MCM presets

Legend for vanilla/MCM claims: `[V-SRC]` read in the decompiled v1.5.7 / War Sails 1.3.7 / MCM v5 source,
`[A]` assumption, `[OPEN]` must be checked before the step that depends on it.

## Problem

Another fork advertises two features: trading into per-ship cargo holds, and saved settings profiles. Checked
against the game, neither needs a new subsystem. (G1) Ships have no cargo roster at all: all cargo is one
`MobileParty.ItemRoster`, and the ships only add capacity. What the mod does lack is a correct weight: with
"Cargo basis = Fleet cargo only (War Sails)" it takes the capacity under sea rules but the carried weight
under land rules, so animals (which weigh 50/30/20 on a ship and 0 on land) are missing from the weight and
the mod overfills the hold. (G2) MCM v5 already offers presets, including user presets read from JSON files;
only a "save as" button is missing, and building one would couple the mod to MCM internals. This spec fixes
the weight, records why no ship-hold feature is built, and documents the profile workflow.

## Kontext

- `AutoTrader/src/Warsails/WarsailsHelper.cs:93` capacity call `CalculateInventoryCapacity` with
  `{ mobileParty, true, false, 0, 0, 0, false }` (`isCurrentlyAtSea = true`); `:130-180`
  `GetFleetTotalWeightCarried`: `:151` comment "CalculateTotalWeightCarried(mobileParty, false, false)",
  `:152` `{ mobileParty, false, false }` (`isCurrentlyAtSea = false`).
- `AutoTrader/src/AutoTraderLogicConnector.Party.cs:43-67` `TryGetFleetFigures` (capacity `:58`, weight
  `:64`), `:69-95` `GetCurrentWeight` / `GetInventoryCapacity` use it only when the option is on.
- `AutoTrader/src/AutoTraderConfig.cs:30` `UseMaxFleetCapacityValue`; `AutoTraderMcmSettings.cs:54`
  `CargoBases`, `:111-114` option "Cargo basis", `:325` mapping.
- Related, not part of this fix: `Trading/BuyGate.cs:178-181` in fleet mode compares `ItemWeight`
  (`AutoTraderLogicConnector.Items.cs:85-88`, `Item.Weight`) with the free capacity instead of the sea
  weight; `SpeedTrading/PartySpeedAdvisor.cs:23` assumes `100` capacity per pack animal, which is false at sea.
- MCM: `AutoTraderMcmSettings.cs:31` `AttributeGlobalSettings`, `:35` `Id = "AutoTraderSpeed_v3"`, `:390-442`
  four built-in presets, `:468-471` `SavePreset` returns `false`. `README.md` has no settings section.
- Tests: `tests/SpeedTradingTests` (125 tests, no change); `tests/InGame/AutoTraderSpeed.Scenarios`
  (scenario pattern `QuestGoodsScenario.cs`, `TownTradeScenario.cs`).

Vanilla / War Sails `[V-SRC]`:

| Member | Fact |
|---|---|
| `InventoryCapacityModel.CalculateTotalWeightCarried(MobileParty, bool isCurrentlyAtSea, bool includeDescriptions)` | the second argument is the sea flag |
| `NavalDLCInventoryCapacityModel.GetItemEffectiveWeight` (at sea) | `IsMount` 50, `IsPackAnimal` 30, `IsLiveStock` 20 (perks `NavalPerks.Boatswain.NavalHorde` / `Optimization` reduce them); on land `DefaultInventoryCapacityModel.GetItemEffectiveWeight` returns 0 for every `HorseComponent` item |
| `NavalDLCInventoryCapacityModel.CalculateTotalWeightCarried` (at sea) | base weight plus 50 per non-hero troop that has a horse |
| `DefaultInventoryCapacityModel.CalculateInventoryCapacity` (at sea) | base 10 + 20 per healthy troop; the spare-mount (`+20`) and pack-animal (`+100`) terms are skipped |
| `NavalDLCInventoryCapacityModel.CalculateInventoryCapacity` (at sea) | adds `Ship.InventoryCapacity` of `mobileParty.Ships` and of every attached party's ships |
| `Ship` (`TaleWorlds.CampaignSystem.Naval`) | members: `ShipHull`, `InventoryCapacity` (`float`, hull capacity times upgrade-piece multipliers), crew and combat stats, upgrade pieces; no roster, no cargo store |
| `NavalDLC.dll` types matching inventory/cargo/stash/storage/roster | only `NavalDLCInventoryCapacityModel` |

So "cargo in the hold" is the party's single item roster; a purchase already lands there. The helper's
capacity figure is right for a party that sails; its weight figure is not.

MCM v5 presets `[V-SRC]`:

- `ISettingsPreset { SettingsId, Id, Name, LoadPreset(), SavePreset(BaseSettings) }`.
- `SettingsVM.ReloadPresetList` (`:75-88`): "Custom" (not selectable) + `GetBuiltInPresets()` +
  `GetExternalPresets()`. External presets are `JsonSettingsPreset` files read by `GetPresets(settingsId)`
  from `<ModSettings directory>\Presets\<settings Id>\*.json`; file body `{ "Id", "Name", "Settings" }`.
- No UI member calls `SavePreset`/`SavePresets` (`SettingsVM` only has `SaveSettings`, `ChangePreset`,
  reset to "default"); there is no "save as preset" button.
- The current values are saved as one global file (`FormatType json2`); `AttributePerCampaignSettings`
  would store per save, which breaks "nothing in the savegame" `[A]`.
- `[OPEN]` the exact value of `<ModSettings directory>` on this install and the JSON shape of `Settings`
  (written by `BaseSettingsJsonConverter`) - both must be proven by creating a real file (step 3).

## Ansatz + Architektur

**G1 - one-literal weight fix, nothing else.**

- `WarsailsHelper.GetFleetTotalWeightCarried`: pass `isCurrentlyAtSea = true` (`:152`) and correct the
  comment (`:151`), so weight and capacity both follow sea rules, as the helper's name and the option text
  ("Fleet cargo only") promise. Consequence: under the fleet basis the mod now counts every horse, mule and
  head of livestock at 50/30/20 plus 50 per troop horse, so its free-capacity budget shrinks accordingly.
  The land basis (default) is untouched.
- **No separate ship hold.** A "load wares into ship X" feature would be pure mod-side bookkeeping: `Ship`
  has no store, `InventoryLogic`/`ItemRoster` know only the party, the game would not enforce or display it,
  and anything we store per ship would be savegame data (excluded by the project rules). Rejected.
- Rejected: replacing the reflection by a direct call of
  `Campaign.Current.Models.InventoryCapacityModel.CalculateTotalWeightCarried(party, true, false)`. It would
  work and remove reflection, but it changes the "DLC not active" fallback of `GetNavalDLCModel`; a
  separate, optional cleanup.
- Deferred to D1 (b): an animal policy under the fleet basis (no riding-mount or pack-animal buying for
  capacity, shedding ballast), `BuyGate.cs:178` using the sea weight, and `PackAnimalsToBuy` assuming 100
  capacity per pack animal.

**G2 - profiles: no code, a README section.** `README.md` gets a section "Custom profiles" (English): pick one
of the built-in presets in Mod Options; the active values persist globally for all saves; to keep your own
profile, copy a preset file into the `Presets\AutoTraderSpeed_v3` folder (verified path and a verified
example body), restart, pick it in the preset dropdown; the page has no "save as preset" button. Rejected:
an own "Save profile" button (uses MCM-internal `JsonSettingsPreset` / `IFileSystemProvider` types that can
change between MCM releases; MCM may add the button itself), per-save profiles (savegame rule).

## Decisions

- **D1 - Animal policy at sea.** (status: decided 2026-12-13 - recommended option)
  - (a) Weight correction only (**recommended**). The mod counts animals as cargo but buys and sells them
    by the land rules; a fleet-basis player may still see riding mounts bought for infantry that are ballast
    at sea.
  - (b) Also stop buying riding mounts and pack animals under the fleet basis and shed the ballast. Parties
    sail lighter, but this needs its own rules per basis (advisor, `BuyGate`, `PartySpeedAdvisor`) and its
    own spec; interacts with `SPEC-MOUNT-LOGIC-DOCS.md` D1.
  - This spec is written for (a); with (b) the weight fix stays and a follow-up spec adds the policy.
- **D2 - "Save profile" button.** (status: decided 2026-12-13 - recommended option)
  - (a) No, document the preset folder (**recommended**). Users copy a JSON file by hand once.
  - (b) Build a button over MCM's `JsonSettingsPreset`. One click, but the mod depends on MCM internals.
  - This spec is written for (a); with (b) steps 3-4 are replaced by a new spec and the README section only
    mentions the button.

## Scope

In:

- The weight flag and its comment in `WarsailsHelper.cs`.
- A rig scenario for the fix (or the manual proof, see Verification).
- The README section "Custom profiles" with a verified path and body.

Out of scope:

- A per-ship cargo feature (does not exist in the API), animal policy at sea and its `BuyGate`/advisor
  changes (D1 b), reflection cleanup, a profile button (D2 b), per-save settings, changing the four presets.

Files: 4 (`WarsailsHelper.cs`, `README.md`, `tests/InGame/AutoTraderSpeed.Scenarios/FleetWeightScenario.cs`
new, the scenarios `csproj`).

## Akzeptanzkriterien

- [x] AC1 With the fleet basis on and at least one ship, `WarsailsHelper.GetFleetTotalWeightCarried(party)`
      equals `Campaign.Current.Models.InventoryCapacityModel.CalculateTotalWeightCarried(party, true,
      false).ResultNumber`.
      (in-game scenario `autotrader.fleet-weight`, job `20261214-044529-7434`: `setup.ship`, `setup.basis`,
      `ac1.equals-sea-weight`, helper weight 10 == model sea weight 10)
- [x] AC2 After adding `N` spare mounts to the party, the helper's weight rises by `50 * N` (no sea perks in
      the scenario); before the fix it rose by `0`.
      (in-game `ac2.mounts-add-weight`, job `20261214-044529-7434`: N = 4 mounts, rise 200 = 50 * 4, 10 -> 210)
      (before the fix: `git show 450fbf8` shows the call `{ mobileParty, false, false }`, i.e. `isCurrentlyAtSea = false`.
      Decompile of `NavalDLC.dll` `NavalDLCInventoryCapacityModel.CalculateTotalWeightCarried`: the sea-only mount
      block sits under `if (isCurrentlyAtSea)`, otherwise only `BaseModel.CalculateTotalWeightCarried` runs, and
      `GetItemEffectiveWeight` with `false` delegates to `DefaultInventoryCapacityModel.GetItemEffectiveWeight`,
      which returns `0f` for every `HasHorseComponent` item. So the rise was `0`; no red run on the unfixed code.)
- [x] AC3 The capacity call (`:93`) still passes `isCurrentlyAtSea = true`; the comment at `:151` matches
      the call.
- [x] AC4 With the land basis (default) `GetCurrentWeight` and `GetInventoryCapacity` return the same values
      as before (the fleet path is not entered).
      (`git show 450fbf8` touches `AutoTrader/src` only in `WarsailsHelper.GetFleetTotalWeightCarried`;
      `AutoTraderLogicConnector.Party.cs` is unchanged since `9cd3ed4`, and `GetCurrentWeight`/`GetInventoryCapacity`
      use the fleet figures only when `TryGetFleetFigures` passes `UseMaxFleetCapacityValue`; in the rig job
      `20261214-044529-7434` every `[config]` line has `fleet=False` (12 of 12), `AutoTrader.log` has 0 lines
      `Using FleetCargoCapacity`/`Using FleetTotalWeightCarried` and 468 lines ` - InventoryCapacity:`, and
      `buy-ranking` reports `members 51, capacity 1030` = 10 + 51 * 20.)
- [x] AC5 `README.md` has an English section "Custom profiles" with the verified folder, a verified example
      file and the statement that MCM has no "save as preset" button.
      (`README.md` section "Custom profiles" names `...\Configs\ModSettings\Presets\AutoTraderSpeed_v3\`, shows the body of
      `docs/examples/example-profile.json` and says that MCM has no save button; in-game scenario
      `autotrader.custom-preset`, job `20261214-052222-7a3e`: the scenario writes that very file, embedded from
      `docs/examples/example-profile.json`, to `Configs\ModSettings\Presets\<settings id>\` (the folder of the README; the
      settings id `AutoTraderSpeed_v3` is the one of `setup.snapshot`) and MCM lists it: `setup.example-body`,
      `list.preset-listed`, `list.name`, `list.next-to-builtin`; the body works: `apply.PricingMode`, `apply.BuyThreshold`,
      `apply.SellThreshold`; "options you leave out are set to their default": `apply.omitted-falls-back-to-default`.
      The README text next to the file is a visual match with the example file, not compared by the scenario. The "no save
      button" statement rests on the MCM decompile, not on a game check.)
- [ ] AC6 A preset file made by following the README appears in the preset dropdown after a restart and
      loads its values (manual check).
      (in game, job `20261214-052222-7a3e`, `autotrader.custom-preset`: the file made as in the README is listed by MCM's
      provider API `BaseSettingsProvider.GetPresets` without a restart (`list.preset-listed`, `list.next-to-builtin`: the
      source the dropdown is built from) and applying it loads its values (`apply.*`, `restore.*` put everything back))
      Open: the look at the preset dropdown widget on the Mod Options page, after a restart of the game, and picking the preset there
      (the scenario neither restarts the game nor renders the widget nor clicks it; the API is the same call, but the widget is unseen).
- [x] AC7 No Harmony patch, no savegame data, no change to the four built-in presets; all 125 existing unit
      tests stay green.

## Umsetzungs-Schritte (TODOs)

1. [S] haengt ab von: - | betrifft: `tests/InGame/AutoTraderSpeed.Scenarios/FleetWeightScenario.cs` (new),
   `tests/InGame/AutoTraderSpeed.Scenarios/AutoTraderSpeed.Scenarios.csproj` | Scenario
   `autotrader.fleet-weight` first (red): give the main party a ship, turn the fleet basis on
   (`AutoTraderMcmSettings` value restored in `finally`), read the helper weight, add `N` spare mounts,
   read again, compare with the model (AC1, AC2); `TradeStateBackup` restores party and settings. The suite
   id is added to `BannerlordTestRig/runner/Invoke-TestRig.ps1` (separate repo). If the harness cannot give
   the party a ship `[OPEN]`, replace the scenario by the manual proof in Verification and say so in Notes.
2. [S] haengt ab von: 1 | betrifft: `AutoTrader/src/Warsails/WarsailsHelper.cs` | Change `:152` to
   `{ mobileParty, true, false }` and the comment `:151`; no other change.
3. [P] haengt ab von: - | betrifft: - | In game, create a preset JSON by hand (copy of the current settings as
   `{ "Id", "Name", "Settings" }`), record the real folder and the working body (Pre for step 4).
   (done by scenario `autotrader.custom-preset`, job `20261214-052222-7a3e`)
4. [S] haengt ab von: 3 | betrifft: `README.md` | Add "Custom profiles": steps with the verified path,
   a short example body, the limits (no save button, global not per save).
5. [S] haengt ab von: 2,4 | betrifft: - | Build, unit tests, rig suite `AT`, AC6 manual check.

Welle 1 (parallel): #1, #3 - Welle 2 (parallel): #2, #4 - Welle 3: #5

## Verification

Pre (close before the step that depends on it):

- `[V-SRC]` closed 2026-12-13: the sea/land flag semantics of both model methods, the sea weights and the
  absence of a ship roster were read from `NavalDLC.dll` and `TaleWorlds.CampaignSystem.dll`.
- `[OPEN]` before step 1: the rig can add a ship to the main party (otherwise manual proof: debug log line
  `WarsailsHelper: Fleet total weight carried = ...` against the vanilla inventory screen weight while
  sailing with known animals).
- `[OPEN]` before step 4: preset folder and JSON body (step 3).
- `[OPEN]` the numeric effect of the larger weight on trade volume under the fleet basis; expected smaller
  purchases, not measured.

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

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577 design analysis, items G1 and G2): another fork offers per-ship holds and
saved profiles; the game has no ship cargo roster, and MCM presets already cover profiles.

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended)
- Mode: normal
- Welle 1: [x] #1 (scenario written, built and run green in game; red run on the unfixed code not done) [x] #3 (folder and body proven by `autotrader.custom-preset`)
- Welle 2: [x] #2 [x] #4 (README section with folder, example body and the no-save-button statement)
- Welle 3: [ ] #5 (build, unit tests and rig suite `AT` done; AC6 look at the dropdown widget not done)
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-052222-7a3e on a59ed88: 10/10 scenarios, 232/232 checks; unit tests 230 passed, 2 skipped.
- 2026-12-14: rig suite AT job 20261214-053956-6f98 on ac16583 (after the review follow-ups a1bb79e and the fix ac16583): 10/10 scenarios, 238/238 checks; unit tests 231 passed, 2 skipped.
- AC: AC1-AC5, AC7 done; AC6 open (see the `Open:` line)
- Notes:
  - 2026-12-13 impl: flag change verified by decompile (`NavalDLCInventoryCapacityModel` and
    `DefaultInventoryCapacityModel.CalculateTotalWeightCarried`: 2nd parameter is `isCurrentlyAtSea`).
  - Step 3 (closed 2026-12-14, see AC5). MCM decompile (`MCMv5.dll`, workshop 2859238197): external presets are
    `<ModSettings dir>\Presets\<settings Id>\*.json` (`BaseSettingsContainer.GetPresets`), with
    `<ModSettings dir>` = `Documents\Mount and Blade II Bannerlord\Configs\ModSettings` (the real
    `Global\AutoTraderSpeed\` folder sits there). File body `{ "Id", "Name", "Settings" }`; `Settings` is a flat
    object keyed by setting property id, dropdowns as integer index, only listed keys override the defaults
    (`BaseSettingsJsonConverter`, `JsonSettingsPreset.LoadPreset`). On 2026-12-13 this was not confirmed on the
    install (no `Presets` folder, no `AutoTraderSpeed_v3.json`), so the README then omitted the folder and body;
    since 2026-12-14 the scenario `autotrader.custom-preset` proves folder and body in game and the README has both.
  - Scenario `autotrader.fleet-weight` runs in the `AT` suite (job `20261214-044529-7434`, 8 checks, all passed).
  - The helper is called only under the fleet basis; the land path is not touched.
  - Animal policy at sea and the advisor/`BuyGate` assumptions are listed in Kontext as follow-up work,
    decision D1 (b).
