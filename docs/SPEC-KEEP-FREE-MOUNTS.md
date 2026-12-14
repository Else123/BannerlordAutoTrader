# AutoTraderSpeed - Keep every spare mount that fits the herd room (draft)

Legend: `[V-SRC]` read in the decompiled source, `[A]` assumption, `[OPEN]` must be checked first.
Origin: T-0588 item 14 ("full version" left out of `docs/SPEC-BUDGET-DAMPING.md`).

Status: **draft for a decision whether to build at all - not commissioned, not built.**

## Problem

The sell side keeps a band of spare riding mounts beyond the foot-soldier count: `min(Band(target),
herdRoom)` (`PartySpeedAdvisor.cs:111-115`, buffer 10 % by default). Every further spare mount is sold.
Vanilla charges no speed for spare mounts while the herd stays within the party size
(`GetHerdingModifier`, `SPEC-BUDGET-DAMPING.md` Kontext), and on land each spare mount adds 20 cargo
capacity. The "full version" would keep all spare mounts that fit the herd room instead of only the band.

## What a build needs

- A priority for the herd room, which is shared: pack animals (100 capacity each, bought only for a cargo
  shortfall), livestock (food reserve, bought up to `members - band`), spare mounts (20 capacity each).
  Today the band is small, so the order hardly matters; keeping all spare mounts would fill the room and
  block the other two. Proposed order: pack animals needed for the cargo, then livestock up to its target,
  then spare mounts.
- The sell rule must then sell spare mounts when a pack animal is to be bought and the room is full, which
  is a new interaction between buy plan and sell plan in one run.
- `LivestockToBuy` subtracts kept spare mounts today (`:155`); with the order above it would not.

## Decisions

- **D1 - Build it?**
  - (a) **[recommended]** No, keep the band. In play, horses beyond the band keep turning into gold, which
    early in a campaign is worth more than 20 capacity each; the band already stops the sell/buy-back
    pendulum; the herd-room logic stays as simple as it is now. Re-open if a player reports a full cargo
    hold while the trader sells horses.
  - (b) Yes, with the order pack animals > livestock > spare mounts. In play, a large party carries more
    without pack animals and keeps more horses for new recruits; capital is tied up in horses; one more
    interaction to test.
  - (c) Make the band size the knob: allow "Buy-back buffer" values up to 100 % for spare mounts only.
    In play, the player chooses how many spare horses stay; no new priority rule while the band stays
    below the room the other animals leave.

## Effort if built (b)

`PartySpeedAdvisor.Recommend` (keep/sell rule and priority), `PartySpeedAdvisorTests` (new cases for the
order), `autotrader.budget-damping` expectations, MCM hint of the buffer. About 4 files, one rig run.
