# AutoTraderSpeed - Quest amounts, quest buying, ship-hold trading, profile button (draft)

Legend: `[V-SRC]` read in the decompiled source, `[V-BIN]` present in the binary, `[A]` assumption,
`[OPEN]` must be checked first. Origin: T-0588 item 15.

Status: **draft for decisions whether to build - not commissioned, not built.** Each part was looked at in
an earlier spec; this draft collects what changed since and gives one recommendation per part.

## Q1 - Protect only the demanded amount of a quest good (E3)

Today a good a running quest asks for is protected as a whole stack (`SPEC-QUEST-GOODS.md` D1). E3 in
`SPEC-QUEST-EXCLUSIONS.md` deferred the amount-only variant: small benefit (the surplus of one stack for
18-30 days), ten differently named amount fields and six progress fields with different meanings, and a
dangerous failure mode (a field that keeps its name but changes meaning makes the mod sell what the quest
needs). Its re-open condition - loss floor in, drift guard in place - is now met (T-0577).

- **D1** (a) **[recommended]** Keep deferred. The benefit has not grown; the failure mode is unchanged and
  hits the player (failed quest) instead of costing a few sales. (b) Build with an adapter table per quest
  and the drift guard extended to the amount fields; about 11 adapters, a scenario per quest family.

## Q2 - Buy quest goods when the stock is short (E2)

Rejected in `SPEC-QUEST-EXCLUSIONS.md`: needs the E3 table, a "must buy" override of price and budgets that
the buy pipeline does not have, and spends gold on quests the player may have dropped.

- **D2** (a) **[recommended]** Stay rejected; buying by hand in the same town menu is cheap. (b) Build after
  Q1 (b), with a per-quest gold cap.

## Q3 - Trading into a ship hold

Rejected in `SPEC-WARSAILS-CARGO.md`: ships have no item store in the game API; a per-ship hold would be
mod bookkeeping the game neither enforces nor shows, and per-save data the project rules exclude. Nothing
has changed.

- **D3** (a) **[recommended]** Stay rejected. (b) None worth listing - any build is bookkeeping without
  effect in the game.

## Q4 - A "Save profile" button

Rejected in `SPEC-WARSAILS-CARGO.md` G2 because MCM offers no "save as preset" and writing one through
MCM's internal preset types couples the mod to MCM internals. Two facts since then:

- `MCMv5.dll` contains `SettingPropertyButtonAttribute` `[V-BIN]` (workshop item 2859238197), so a button
  on the mod's own settings page is possible `[OPEN]`: its constructor and how the action is bound.
- The preset file format and folder are verified (`autotrader.custom-preset` scenario: MCM lists and loads
  a file written to `Configs\ModSettings\Presets\<settings id>\` with body `{ "Id", "Name", "Settings" }`).

So a button can write the current values as a preset file with the mod's own code, without MCM internals.

- **D4** (a) **[recommended]** Build it as a small spec: one button "Save current settings as profile"
  that writes `autotrader-profile-<timestamp>.json` with the verified body (all options, own serializer),
  shows the file name, and the README explains that it appears in the preset list after a restart. In play,
  players keep their tuned settings across MCM resets and can switch between them. About 3 files plus
  the custom-preset scenario extended by one check. (b) Stay rejected; the README workflow (copy the example
  file) is enough.
