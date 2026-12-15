# AutoTraderSpeed - German localization (DE)

Legend for vanilla/MCM claims: `[V-SRC]` read in the decompiled v1.5.7 / MCM v5 source, `[A]` assumption,
`[OPEN]` must be checked before the step that depends on it.

## Problem

Every player-facing text of the mod is hard-coded English: the whole MCM page (124 texts) and the
on-screen messages and menu options (17 more). German players cannot read the hints that explain what
each option does, and the trade messages are English. The existing `ModuleData/Languages/module_strings.xml`
looks like a translation base but is never loaded by the game, so nothing can be translated today. The
mod needs a key scheme, a German language file, a loader-correct file layout, and a test that stops keys
and translations from drifting apart.

## Kontext

Counts, re-counted at `9cd3ed4` (the first draft said 116 + 16 = 132; the trading-core work added options and messages):

| Group | Where | Count |
|---|---|---|
| MCM option names | `AutoTrader/src/AutoTraderMcmSettings.cs` (48 `[SettingPropertyBool/Integer/Dropdown]`) | 48 |
| MCM hints | same file (41 `HintText`) | 41 |
| MCM group names | the seven `*Group` constants | 7 |
| MCM dropdown values | the nine arrays | 24 |
| MCM preset names | the four `AutoTraderPreset` entries | 4 |
| On-screen messages and menu texts | table below (15 messages + 2 menu texts) | 17 |
| Total | | 141 |

Update T-0588 (2026-12-14): three more texts - name and hint of "Take profit at (% of purchase price)"
(`docs/SPEC-PROFIT-TAKING.md`) and a hint for "Buy livestock" (`docs/SPEC-HERD-KEEP.md`): 49 names, 43 hints,
127 MCM texts, 17 messages and menu texts, 144 in total (`<string>` entries in the DE XML).

Update T-0623: name and hint of the two "Minimum resale profit" sliders (`docs/SPEC-MIN-RESALE-PROFIT.md`) add
2 names and 2 hints, 4 `<string>` entries in the DE XML (the counts above are not re-counted).
Update T-0622 (2026-12-15): the welcome line (`Msg_Welcome`) is gone and the report menu option became the
button text (`AutoTrader_Report_MenuOption` -> `AutoTrader_Report_OpenButton`, same words); the chat suffix points to the
button (same key, new wording) and two texts were added (`AutoTrader_Report_Pending`, `AutoTrader_Msg_ReportFailed`): 211 `<string>`
entries in the DE XML now, the 4 of T-0623 included (`docs/SPEC-REPORT-ON-DEMAND.md`).

Update T-0628 (2026-12-15): the cash floor (`docs/SPEC-CASH-FLOOR.md`) adds 7 texts: the MCM switch "Sell held goods when cash is
short" (1 name, 1 hint), two chat lines (`AutoTrader_Msg_SoldToCoverWages`, `AutoTrader_Msg_SoldToCoverWagesNoLoss`), the report reason
`AutoTrader_Report_Reason_SoldToCoverWages`, the summary label `AutoTrader_Report_CashFloor` and its hint: 218 `<string>` entries in the DE XML now.

Update T-0647 (grain reserve, `docs/SPEC-GRAIN-RESERVE.md`): 8 more `<string>` entries (name and hint of "Grain reserve (days)",
two chat lines `Msg_GrainReserve` and `Msg_FoodStopgap`, the reasons `Report_Reason_GrainReserve` and `Report_Reason_FoodStopgap`,
the summary label `Report_GrainReserve` and its hint) and five reworded hints (`KeepFoodDays`, `KeepGrainsMax`, `KeepConsumablesMax`,
`SellHeldGoodsWhenShort`, `Report_HintCashFloor`): 226 `<string>` entries in the DE XML now.

Update T-0647 (proof log): 2 more `<string>` entries (name and hint of the MCM switch "Proof log"): 228 `<string>` entries in the DE XML now.

`DisplayName` (`:37`, "AutoTrader Speed") is a proper name and is not localized by MCM (see below).

Messages and menu texts (current literals; keys and variables are fixed in the design section):

- `AutoTraderSubModule.cs:26` welcome; `:36-40` version mismatch built from three fragments
  (`ATVersionMismatch01-03`); `:45` debug-mode warning.
  (Line numbers in this list are from the first draft and have moved.)
- `AutoTraderLogic.cs:115` run failed (prefix, exception text appended); `:135-143` `ATNoFleet` (key
  exists); `:466` warehouse stored; `:484-501` `PrintTradeSummary` (summary, mounts part, stored part);
  `:111` prints the quest note and the "Held for a better market" note
  (`LossFloor.DescribeHeld`, engine-free under `Trading/`).
- `AutoTraderLogicConnector.Quests.cs:54` quest read failure; `:122-135` `GetQuestKeptNote`
  ("Kept for quests: ...", " and N more").
- `Warehouse/WarehouseBehavior.cs:151` loaded, `:215` consigned.
- `AutoTraderBehavior.cs:78` caravan dialogue option (`ATCaravan`), `:114` menu option (`ATTrade`).
- Stay English (diagnostics): everything through `PrintDebugMessage`, exception texts (the
  "GetItemAmount crashed" catch in `AutoTraderLogicConnector.Items.cs` was removed, T-0588 item 7), the quest reason strings (`QuestItemNote`, `needed for
  quest: ...`), log files.

How the game loads texts `[V-SRC]` (`TaleWorlds.Localization.dll`):

- `LocalizedTextManager.LoadLocalizationXmls` (`:738-757`) and `AddLocalizationXml` (`:767-790`) load
  every `<module>/ModuleData/Languages/**/language_data.xml` (`SearchOption.AllDirectories`); `xml_path`
  entries are relative to `ModuleData/Languages`. A string file that no `language_data.xml` lists is never
  read. `module_strings.xml` is listed nowhere, so it is dead; the code only ever used `ATTrade`,
  `ATCaravan`, `ATNoFleet` and `ATVersionMismatch01-03` and always got the English fallback.
- `MBTextManager.GetLocalizedText` (`:1395`) only treats text that starts with `{=id}`; a missing id falls
  back to the text after the `}`.
- Precedents: `BannerlordSmithingSuite/src/ModuleData/Languages/language_data.xml` (keys `SmithingSuite_*`);
  MCM ships `ModuleData/Languages/DE/language_data.xml` (`id="Deutsch"`, `xml_path="DE/sta_strings.xml"`).

How MCM v5 resolves texts `[V-SRC]` (`Bannerlord.MBOptionScreen.v1.5.5.dll`, `MCMv5.dll`):

- `SettingsPropertyVM` `:500` `Name = new TextObject(SettingPropertyDefinition.DisplayName).ToString()`;
  hint `:94`; dropdown values `:199` `new TextObject(x.ToString())`; `SettingsPropertyGroupVM` `:207`
  `new TextObject(GroupName)`; `PresetKey.Name => new TextObject(_name)`. So `{=key}English` works in
  option names, hints, group names, dropdown values and preset names.
- `SettingsVM:113` `DisplayName = SettingsInstance.DisplayName` - plain, not localized.
- The dropdown stores the selected index (`Apply()` maps `SelectedIndex`), so translated labels never
  touch saved settings.

Build and docs: `AutoTrader/src/AutoTrader.csproj:209-212` links `module_strings.xml`; `:237-239` copies
the whole `ModuleData` tree into the module, so a new `DE` folder deploys without a project change;
`CONTRIBUTING.md` (deploy tree, "Languages" lines) still lists `module_strings.xml`. Tests:
`tests/SpeedTradingTests` (net10, xUnit 2.9.2, 125 tests).

## Ansatz + Architektur

**English in code is the source of truth, the German XML is the translation.** No English XML file: the
fallback text lives next to the key in the code, so a missing translation can never show a bare id.

Key scheme (prefix `AutoTrader_` because text ids are global across all modules):

| Kind | Key | Example |
|---|---|---|
| option name / hint | `AutoTrader_Mcm_<Property>_Name` / `_Hint` | `AutoTrader_Mcm_PricingMode_Name` |
| group | `AutoTrader_Mcm_Group_<Name>` | `AutoTrader_Mcm_Group_Pricing` |
| dropdown value | `AutoTrader_Mcm_<Property>_Opt<i>` | `AutoTrader_Mcm_PricingMode_Opt0` |
| preset | `AutoTrader_Mcm_Preset_<id>` | `AutoTrader_Mcm_Preset_merchant` |
| message / menu | `AutoTrader_Msg_<Name>` / `AutoTrader_Menu_<Name>` | see table |

Message keys (English fallback, variables in capitals; variables are set with `SetTextVariable`, `[A]`
string and int overloads exist, verified at build; no `$"..."` interpolation, no plural forms - phrase
neutrally):

| Key | English fallback |
|---|---|
| `Msg_VersionMismatch` | You are using AutoTrader for {MOD_VERSION} with Bannerlord {GAME_VERSION}. If you encounter issues please check the mod page for a fitting version. |
| `Msg_DebugActive` | WARNING: AutoTrader debug mode is active. This will make autotrading drastically slower. |
| `Msg_NoFleet` | (existing `ATNoFleet` text, unchanged) |
| `Msg_HeldForMarket` | Held for a better market: {WHAT} (the list inside {WHAT} is built engine-free by `LossFloor.DescribeHeld`) |
| `Msg_RunFailed` | My Lord! Something terrible happened to our autotraders! The last we heard of them is: (exception text appended outside the TextObject) |
| `Msg_TradeSummary` | AutoTrader: sold {SOLD}, bought {BOUGHT} items, net {NET} gold. |
| `Msg_TradeSummaryMounts` | Mounts +{BOUGHT}/-{SOLD}. |
| `Msg_TradeSummaryStored` | Stored {COUNT} in the warehouse (merchant out of gold). |
| `Msg_QuestKept` | Kept for quests: {WHAT} |
| `Msg_AndMore` | and {COUNT} more (shared by the quest note and the warehouse line) |
| `Msg_QuestReadFailed` | Quest goods are not protected this run, the quests could not be read: (the reason is appended outside the TextObject, after a space) |
| `Msg_WarehouseStored` | Warehouse: stored {WHAT}. It now holds {COUNT} items - see them under Keep, Open stash. |
| `Msg_WarehouseLoaded` | Warehouse ({TOWN}): {PARTY} loaded {COUNT} items for {GOLD} gold, {LEFT} left. |
| `Msg_WarehouseConsigned` | Warehouse ({TOWN}): consigned {COUNT} items for {GOLD} gold, {LEFT} left. |
| `Msg_WarehouseUndoFailed` | Warehouse: {COUNT} stored items could not be taken back out of the warehouse after the reset, so they may now be in your party and in the warehouse. Check them under Keep, Open stash. (T-0609) |
| `Menu_TradeOption` | Automatically trade wares |
| `Menu_CaravanOption` | I'd like to inspect your wares. (Autotrade) |

Files and code shape:

- New `AutoTrader/ModuleData/Languages/DE/language_data.xml` (`<LanguageData id="Deutsch">` and one
  `<LanguageFile xml_path="DE/std_autotrader_strings_de.xml" />` - the minimal shape of the vanilla CustomBattle
  module `Modules/CustomBattle/ModuleData/Languages/DE/language_data.xml`; the extra attributes of the Native
  file such as `text_processor` stay with Native) and
  `AutoTrader/ModuleData/Languages/DE/std_autotrader_strings_de.xml` (`<tag language="Deutsch" />`, 141
  `<string id= text=>` entries, UTF-8, same shape as the CustomBattle string file). Another language later = another folder, no code change.
- `AutoTraderMcmSettings.cs`: every attribute string, the seven group constants, the nine arrays and the
  four preset names get the `{=key}` prefix. All are compile-time constants (concatenated `HintText`
  literals stay constant expressions; the id sits in the first fragment). The group constant is the group's
  identity in MCM, so the same constant is used everywhere, as today.
- Messages: `new TextObject("{=key}English {VAR}").SetTextVariable("VAR", value).ToString()` passed to
  `AutoTraderHelpers.PrintMessage`; a message that carries variables is one single literal. Numbers are passed
  as `x.ToString()` strings, so the English text stays character-identical to the old interpolation.
- Engine-free text builders take the wording as parameters: `LossFloor.DescribeHeld(held, headline, andMore)`
  gets the localized headline and "and N more" from the connector side; the one-argument overload keeps the
  English text for the unit tests. `QuestDemands.Describe` is debug-only and stays English.
- Delete `ModuleData/Languages/module_strings.xml` and its `None Include` in `AutoTrader.csproj:209-212`;
  update the `Languages` lines of the `CONTRIBUTING.md` deploy tree. The old `AT*` ids disappear with the
  file; nothing ever read them from XML.
- Traps (go into a comment block in the settings file): `/` in a group name is MCM's sub-group delimiter;
  no `{`, `}` or `\` inside texts except `{=key}` and `{VARIABLE}`; the language switch applies after a
  restart; MCM `DisplayName` stays a literal.

Orphan/missing-key test (`tests/SpeedTradingTests/LocalizationKeysTests.cs`, engine-free, no csproj change):
find the repo root by walking up from `AppContext.BaseDirectory` to the folder that contains
`AutoTrader/src/AutoTrader.csproj` (fail, not skip, when not found), then check:

1. Every `{=AutoTrader_...}` id in `AutoTrader/src/**/*.cs` (outside `obj`/`bin`) has an entry in the DE XML.
2. Every id in the DE XML is used in the code (no orphans); no duplicate ids in the XML.
3. One id never has two different English fallbacks in the code.
4. The `{VARIABLE}` set of the DE text equals that of the English literal (the literal that carries the id).
5. Every `{=` id starts with `AutoTrader_`.
6. No interpolated literal (`$"..."`) contains `{=`.
7. The first argument of every `SettingProperty*` attribute, every `HintText = "..."`, the group constants,
   the dropdown arrays and the preset names start with `{=AutoTrader_` (nothing left un-keyed).
8. XML is well formed and every `<string>` has a non-empty `text`.

Rejected alternatives:

- **Keep and extend `module_strings.xml` at `ModuleData/Languages/` root:** never loaded without a
  `language_data.xml` entry; the legacy ids belong to the deleted Gauntlet UI.
- **English XML plus German XML:** a second copy of every English text that can drift from the code
  fallback; the fallback is already needed in code.
- **Translate by mapping `SelectedIndex`/labels in code (own lookup):** MCM already localizes through
  `TextObject`; an own table would duplicate it.
- **Test that loads the game's `TextObject`:** needs the engine; the source/XML comparison catches the
  real failure modes (missing, orphaned, mismatched placeholders) on the host.

## Decisions

- **D1 - Scope of the translation.** (status: decided 2026-12-13 - recommended option)
  - (a) MCM page and messages, 132 texts at the time of the decision (**recommended**). One scheme, one
    test; cost is the 16 extra strings. (Counts at `9cd3ed4`: 141 texts, 17 messages; see Kontext.)
  - (b) MCM page only, 116 texts at the time of the decision. German players read the settings in German but still get English
    on-screen messages.
  - The spec is written for (a); with (b) steps 4 and 5 shrink to nothing, the message table and
    `Msg_*` keys are dropped from the XML and from test rule 1-2, `module_strings.xml` is still deleted.
- **D2 - Order relative to `SPEC-MOUNT-LOGIC-DOCS.md`.** (status: decided 2026-12-13 - recommended option)
  - (a) Mount docs first, localization second (**recommended**): the new label `Mount infantry (land only)`
    is keyed and translated once.
  - (b) Localization first: the label text changes afterwards and its key and German text are touched twice.
  - The spec assumes (a); with (b) the label keys are created for the old text and updated by the mount spec.

## Scope

In:

- Keys and fallbacks for the 141 texts, the DE language files, deletion of `module_strings.xml` and its
  project entry, the `CONTRIBUTING.md` deploy-tree lines, the key test.
- A manual check list for the German UI (Verification).

Out of scope:

- Other languages (the layout supports them), translating `DisplayName`, quest titles or item names (they
  come from the game), the debug log and diagnostics, plural forms, number/date formats, bumping the MCM
  `Id` (`AutoTraderSpeed_v3`: texts only, no default changes).

Files: 12 (`AutoTraderMcmSettings.cs`, `AutoTraderLogic.cs`, `AutoTraderSubModule.cs`,
`AutoTraderLogicConnector.Quests.cs`, `Warehouse/WarehouseBehavior.cs`, `AutoTraderBehavior.cs`,
`AutoTrader.csproj`, `CONTRIBUTING.md`, 2 new DE files, 1 deleted file, 1 new test). Above the ~10 target
because eight of them are small touches of existing strings; D1 (b) removes five of them.

## Akzeptanzkriterien

- [x] AC1 All 124 MCM texts (48 names, 41 hints, 7 groups, 24 dropdown values, 4 presets) carry a
      `{=AutoTrader_...}` key; `DisplayName` stays literal.
- [x] AC2 All 17 message and menu texts are keyed and built through `TextObject` with variables, no `$"..."`
      interpolation of keyed text (D1 a).
- [x] AC3 `DE/language_data.xml` and `DE/std_autotrader_strings_de.xml` exist; the XML holds exactly one
      entry per key used in the code.
- [x] AC4 `LocalizationKeysTests` rules 1-8 pass; adding a key in code without an XML entry (or the reverse)
      turns the test red (shown once during development).
- [x] AC5 `module_strings.xml`, its `csproj` entry and its `CONTRIBUTING.md` line are gone; no `ATxxx` id
      is referenced in the code.
- [ ] AC6 With the game language set to Deutsch, the MCM page shows German option names, hints, group
      names, dropdown values and preset names, and each of the 17 messages/menu texts appears in German
      (manual check list below).
      (in game, job `20261214-052222-7a3e`, `autotrader.localization-de`, game language switched at runtime with
      `MBTextManager.ChangeLanguage("Deutsch")`: `setup.german-installed`, `setup.xml-read` (141 texts),
      `setup.switch-to-german`; 11 keys resolve to the German text of the deployed XML and not to the English literal:
      `de.AutoTrader_Mcm_PricingMode_Name`, `de.AutoTrader_Mcm_BuyThreshold_Name`, `de.AutoTrader_Mcm_SearchRadius_Name`
      (names), `de.AutoTrader_Mcm_PricingMode_Hint` (hint), `de.AutoTrader_Mcm_Group_Pricing` (group),
      `de.AutoTrader_Mcm_PricingMode_Opt1` (dropdown value), `de.AutoTrader_Mcm_Preset_merchant` (preset),
      `de.AutoTrader_Menu_TradeOption`, `de.AutoTrader_Msg_RunFailed`, `de.AutoTrader_Msg_HeldForMarket`,
      `de.AutoTrader_Msg_TradeSummary` (menu/messages, the last with variables); `restore.language` and `en.<key>` for the
      same 11 keys: English returns afterwards. This shows that the folder, `language_data.xml`, language id and string ids
      are wired and that the mod's file is merged into `Deutsch`.)
      Open: the look at the screen in German, which the scenario does not cover: (1) how the MCM page renders the labels
      (names, hints, groups, dropdown values, preset names) and whether layout/text length fit; (2) the other 130 of the
      141 texts, among them 13 of the 17 messages/menu texts (only `Menu_TradeOption`, `Msg_RunFailed`, `Msg_HeldForMarket`,
      `Msg_TradeSummary` were resolved); (3) the messages as they appear in a real run (summary, mounts, stored, warehouse
      lines, version mismatch, no fleet, debug warning) per the manual check list; (4) a language switch through the
      options screen and a restart, not the runtime call.
- [x] AC7 With the game language English, every text reads exactly as before (diff review: the English
      literals changed only by the added `{=key}` prefix).
      (mechanical diff review `9cd3ed4` -> `HEAD`: all string literals of the 9 touched `AutoTrader/src` files
      (378 before) extracted via `git show`, leading `{=key}` stripped, multiset compared. No literal changed
      its words. `AutoTraderMcmSettings.cs`: 167 literals all identical, only 5 new literals in an added code
      comment. Known, intended exceptions, all rendering the same English text: (1) `{n}`/`$"{x}"` interpolations
      became `{NAME}` text variables (`AutoTraderLogic.cs`, `WarehouseBehavior.cs`, `AutoTraderSubModule.cs`
      version warning, merged from 3 parts into one with `{MOD_VERSION}`/`{GAME_VERSION}`); (2) `\n` after
      "...is:" and the space before the quest read-failure message are now concatenated outside the
      `TextObject`; (3) the list tails " and N more" come from `AutoTraderHelpers.AndMore`; (4) the key
      `ATNoFleet` was renamed `AutoTrader_Msg_NoFleet`, text identical; (5) `TextSafe` replaces `{`/`}` in
      item, town and party names with `(`/`)` inside these messages. The welcome message text did not change
      (`Options -> Mod Options (MCM)` was already there). The rig (English UI, job `20261214-044529-7434`)
      shows `Kept for quests: ...`, `Held for a better market: ...`, `Performing AutoTrade` as expected.)
- [x] AC8 Debug log and diagnostic output are unchanged and English.
      Note (T-0588 item 8, 2026-12-14): `AutoTraderHelpers.PrintMessage` also appends every on-screen
      message to `AutoTrader.log`, so with German active those lines are German among the English debug
      lines. Kept on purpose: the log records what the player saw; the debug lines around them stay English.
- [x] AC9 Saved settings are unaffected by the label change (same `Id`, same indices); all 219 existing unit
      tests stay green (228 with the 9 new ones).

## Umsetzungs-Schritte (TODOs)

1. [S] haengt ab von: - | betrifft: `tests/SpeedTradingTests/LocalizationKeysTests.cs` (new) | Tests first
   (red, no DE file yet): repo-root finder plus rules 1-8 as listed. Re-count the texts and compare with the
   table in Kontext before writing the expected numbers.
2. [P] haengt ab von: 1 | betrifft: `AutoTrader/ModuleData/Languages/DE/language_data.xml` (new),
   `AutoTrader/ModuleData/Languages/DE/std_autotrader_strings_de.xml` (new) | Write both files; translate
   all texts (132 when the step was written, 141 at `9cd3ed4`); keep every `{VARIABLE}` verbatim.
3. [P] haengt ab von: 1 | betrifft: `AutoTrader/src/AutoTraderMcmSettings.cs` | Prefix every attribute string,
   group constant, array value and preset name with its key; add the trap comment block. After
   `SPEC-MOUNT-LOGIC-DOCS.md` step 4 (D2 a).
4. [P] haengt ab von: 1 | betrifft: `AutoTrader/src/AutoTraderSubModule.cs`, `AutoTrader/src/AutoTraderBehavior.cs`,
   `AutoTrader/src/AutoTraderLogicConnector.Quests.cs`, `AutoTrader/src/Warehouse/WarehouseBehavior.cs` |
   Convert the messages to `TextObject` with variables; merge the three version fragments into
   `Msg_VersionMismatch`; use `Msg_AndMore` for the "and N more" suffix; rename the menu ids.
5. [P] haengt ab von: 1 | betrifft: `AutoTrader/src/AutoTraderLogic.cs` | Convert the messages at the lines
   listed in Kontext (`:115`, `:135-143`, `:466`, `PrintTradeSummary`). Re-read the file first; it changes
   in parallel.
6. [P] haengt ab von: 1 | betrifft: `AutoTrader/src/AutoTrader.csproj`, `AutoTrader/ModuleData/Languages/module_strings.xml`
   (delete), `CONTRIBUTING.md` | Remove the `None Include` (`:209-212`), delete the file, fix the deploy-tree
   lines.
7. [S] haengt ab von: 2,3,4,5,6 | betrifft: - | Test green, build, manual German check.

Welle 1: #1 - Welle 2 (parallel): #2, #3, #4, #5, #6 - Welle 3: #7

## Verification

Pre (close before the step that depends on it):

- `[V-SRC]` closed 2026-12-13: loader (`LocalizedTextManager`), fallback (`GetLocalizedText`) and MCM
  resolution (`SettingsPropertyVM`, `SettingsPropertyGroupVM`, `PresetKey`) read as cited.
- `[V-BUILD]` closed: `TextObject.SetTextVariable(string, string)` exists in `TaleWorlds.Localization.dll` v1.5.7 (the
  stage build compiles; the code passes strings only).
- `[V-SRC]` closed (review, decompile): `LanguageData.LoadFromXml` adds the mod's files to the existing
  `Deutsch` language instead of replacing it. The German check in game still confirms it.

Post:

```powershell
dotnet test tests\SpeedTradingTests\SpeedTradingTests.csproj
```

```powershell
& "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe" AutoTrader\src\AutoTrader.csproj /p:Configuration=Debug /p:Platform=x64
```

Manual German check (once, language switch needs a restart; the rig switches the language at runtime for 11 sample keys only, `autotrader.localization-de`, see AC6; the rest stays a look at the screen):

- Options -> Language -> Deutsch, restart, load a campaign: welcome line, MCM page (name, hint, group,
  one dropdown, preset dropdown), town menu option "Automatically trade wares", a trade run (summary,
  mounts, stored), a warehouse town (stored/loaded/consigned line), the version-mismatch and no-fleet
  lines (set "Cargo basis" to fleet without ships), debug warning (debug mode on).

## Original request

*Translated from the user's original German - not verbatim English utterances.*

> Clean up, then implement all improvements.

Finding that led here (T-0577 design analysis, item F): the MCM texts are literals, the only language
file is never loaded, and a German translation needs a key scheme and a test.

## Status

- Gate1: 2026-12-13 - problem confirmed by design analysis (T-0577)
- Gate2: 2026-12-13 - "Gerne alle deine vorschlaege uebernehmen" (all decisions as recommended)
- Mode: normal
- Welle 1: [x] #1
- Welle 2: [x] #2 [x] #3 [x] #4 [x] #5 [x] #6
- Welle 3: [~] #7 (test green, build green; manual German check open)
- 2026-12-14: rig suite AT job 20261214-044529-7434 on 556864e: 7/7 scenarios, 143/143 checks; unit tests 230 passed, 2 skipped. The rig runs in English and cannot cover AC6.
- 2026-12-14: rig suite AT job 20261214-052222-7a3e on a59ed88: 10/10 scenarios, 232/232 checks; unit tests 230 passed, 2 skipped. `autotrader.localization-de` covers 11 sample keys in German and back in English (26 checks); the rest of AC6 stays a look at the screen.
- 2026-12-14: rig suite AT job 20261214-053956-6f98 on ac16583 (after the review follow-ups a1bb79e and the fix ac16583): 10/10 scenarios, 238/238 checks; unit tests 231 passed, 2 skipped.
- AC: AC1-5, AC7-AC9 done; AC6 open (German UI on screen, see the `Open:` line and Verification)
- Notes:
  - `DE/language_data.xml` deliberately carries no `name` and no `text_processor` attribute: `LanguageData.Deserialize`
    would otherwise overwrite the German text processor that Native defines.
  - Texts passed to `SetTextVariable` are parsed again as templates: free text (exception messages) is appended
    outside the `TextObject`, names go through `AutoTraderHelpers.TextSafe`. Test rules 9 and 10 guard the placeholders.
  - Runs after `SPEC-MOUNT-LOGIC-DOCS.md` (shared `AutoTraderMcmSettings.cs`, new label).
  - Step 5 touches `AutoTraderLogic.cs`, which is edited in parallel for the trading core: schedule it after
    that work is merged and re-read the current line numbers.
  - The count of 16 messages (17 at `9cd3ed4`) counts the three trade-summary parts and the shared "and N more" once each.
