# Speed- & Upgrade-Aware Animal Trading

Branch `feature/speed-aware-mounts`. Trades animals so the party stays **fast**, still has
the **mounts its troop upgrades need**, and keeps enough **carriers for its cargo**.

## Status: implemented and verified in-game

All of it is built, unit tested and confirmed working from a playthrough log
(`AutoTrader.log`, one run shed 1356 surplus animals for +83k gold).

## The rule it follows

The mod does **not** compute a map speed. It applies one heuristic, **"spare ridable mounts ==
foot soldiers"** (`PartyBase.NumberOfMenWithoutHorse`), on **land only**. The MCM option is
called "Mount infantry (land only)". The heuristic was checked against the decompiled vanilla
v1.5.7 speed rules:

| Vanilla member | Rule |
|----------------|------|
| `DefaultPartySpeedCalculatingModel.CalculateLandBaseSpeed` | `mounted = min(foot soldiers, spare mounts)`; `herd = pack animals + livestock + max(0, mounts - mounted)` |
| `GetMountedFootmenRatioModifier` | speed bonus `0.15 * mounted / men` |
| `GetHerdingModifier` | `0` while `herd <= men`; above that `max(-0.8, -0.3 * (herd - men) / men)` |
| `GetOverburdenedEffect` | `-0.4 * excess / capacity` when the cargo exceeds the capacity |
| `DefaultInventoryCapacityModel` | spare mount `+20` capacity, pack animal `+100`; animals themselves weigh `0` |

What follows for the two directions:

- **Buying is exact.** A mount for a foot soldier never counts toward the herd and adds
  `0.15 / men` of speed, so buying up to the foot-soldier count is right.
- **Selling is more aggressive than the speed model, softened by a buffer.** A mount beyond the
  foot-soldier count is herd, but herd costs nothing while `pack + livestock + excess mounts <= men`.
  The advisor keeps a band of `ceil(foot soldiers * buffer / 100)` such spares, never more than fit in
  that room, and sheds the rest (see "Buy-back buffer" below). With the buffer at 0 it sheds all.
- **Pack animals and livestock** cause the herd penalty independently, once the herd exceeds the
  party size. Selling mounts cannot offset that.
- Capacity matters both ways: a pack animal carries 100, a spare mount 20.

### Worked examples

1. **Selling for no speed gain.** 100 men, 70 on foot, 10 pack animals, 10 livestock, 90 spare
   regular horses. Vanilla: `mounted = 70`, bonus `0.15 * 70 / 100 = +0.105`, `herd = 20 + (90 - 70)
   = 40 < 100`, herding `0`. With the buffer at 0 the advisor sells 20 horses: speed unchanged,
   `-400` capacity (20 x 20), plus the merchant spread. With the default 10 % buffer the band is
   `ceil(70 * 10 / 100) = 7`, so it sells 13 and keeps 7 (`pack + livestock + 7 = 27 <= 100`).
2. **Selling is right.** 100 men, 70 on foot, 60 pack animals, 50 livestock, 90 horses.
   `herd = 110 + 20 = 130`, herding `-0.3 * 30 / 100 = -0.09`. After selling 20: `herd = 110`,
   `-0.03`. Gain `+0.06` of base speed.

Both are pinned by `PartySpeedAdvisorTests` (`BufferZero_MountsMatchOldBehaviour`,
`BufferTen_KeepsSomeSparesOfTheDocumentedExample`, `Recommend_SparesAboveHerdLimit_AreSold`). In
example 2 the herd already fills the party, so the buffer keeps nothing and the 20 horses still go.

### War Sails (at sea)

With the War Sails DLC the rule above describes land travel only. At sea
(`NavalDLCPartySpeedCalculationModel`, `IsCurrentlyAtSea`) the speed comes from ship speeds,
crew, overburden and fleet size: there is no mounted-footmen and no herd term. Mounts are plain
cargo weight there (`NavalDLCInventoryCapacityModel`): 50 per mount, 30 per pack animal, 20 per
livestock animal, and the pack-animal and spare-mount capacity bonuses do not apply. This mod does
not look at ships; the setting does not change its behaviour at sea.

## What that means per category

| Category | Buy | Sell |
|----------|-----|------|
| Regular riding | up to the foot-soldier count | surplus above it plus the buffer band |
| War mounts | not for speed | only above the pending-upgrade reserve |
| Noble mounts | not for speed | only above the reserve, and only if explicitly allowed |
| Pack animals | only when the cargo does not fit, capped by herd headroom | herd surplus, but never into overburden |
| Livestock | with "Buy livestock": up to `members - buffer band - pack - kept spare mounts` | herd surplus first (carries nothing), keeping a food reserve |

Upgrade demand comes from `CharacterObject.UpgradeRequiresItemFromCategory`; categories
from `DefaultItemCategories` (`horse`, `war_horse`, `noble_horse`, `sumpter_horse`) plus
`HorseComponent.IsPackAnimal`, which covers mules and sumpters alike. Mounts priced at or
above "Keep mounts worth at least" are never sold, which protects unique and named mounts
whose category is just `horse`.

## Deliberate design decisions

- **Ridable surplus is never capacity-guarded.** It adds only 20 capacity and contributes to
  the herd (a penalty once the herd exceeds the party size), and guarding it deadlocked an
  overburdened party into never recovering. Pack animals, the actual carriers, are guarded.
- **Surplus mounts beyond the buffer band are sold even below the herd limit** (example 1). The
  band keeps only as many spares as fit in the herd room (`members - pack - livestock`), so a
  kept spare never pushes the herd over the party size.
- **Pack buying is need-based**, not "buy whenever affordable". The inherited rule compared
  the party size against the *livestock* count and so bought hundreds of mules.
- When the herd is too big but the cargo needs its carriers, the log says exactly that
  instead of claiming everything is balanced.

## Structure

- `PartySnapshot`, `MountRecommendation`, `PartySpeedAdvisor` are engine-free and unit
  tested (`tests/SpeedTradingTests`) - no game install needed to run them:
  `dotnet test tests\SpeedTradingTests\SpeedTradingTests.csproj`.
- `AutoTraderLogicConnector` holds the TaleWorlds calls; `AutoTraderLogic` turns the
  advisor's plan into per-item buy/sell budgets.
- Settings live in MCM under "5. Animals"; `AutoTraderConfig` is the internal effective
  configuration the logic reads.

## Buy-back buffer (SPEC-BUDGET-DAMPING)

One stateless percentage (MCM "Buy-back buffer (%)", default 10, `TradeBuffer.Band`) turns the
targets that used to meet at one number into a band computed from each run's snapshot; nothing is
saved. It applies to three budgets:

- **Livestock:** bought only to `members - band(members) - pack - livestock - kept spares`, sold
  only above `members`. The old buy rule stopped at `members + 1` and ignored pack animals, so the
  herd sell side sold the excess again every run.
- **Spare riding mounts:** `keepSpare = min(band(foot soldiers), members - pack - livestock)` stay
  unsold; buying still fills up to the foot-soldier count.
- **Hardwood** (`SellGate`): kept below `target + band(target)` on either supply route; buying stops
  at the target.

Pack animals and food do not oscillate (disjoint buy and sell conditions) and have no band.
