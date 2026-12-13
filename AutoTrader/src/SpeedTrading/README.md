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
- **Selling is deliberately more aggressive than the speed model.** A mount beyond the foot-soldier
  count is herd, but herd costs nothing while `pack + livestock + excess mounts <= men`. The advisor
  sheds those mounts anyway (one rule, one number).
- **Pack animals and livestock** cause the herd penalty independently, once the herd exceeds the
  party size. Selling mounts cannot offset that.
- Capacity matters both ways: a pack animal carries 100, a spare mount 20.

### Worked examples

1. **Selling for no speed gain.** 100 men, 70 on foot, 10 pack animals, 10 livestock, 90 spare
   regular horses. Vanilla: `mounted = 70`, bonus `0.15 * 70 / 100 = +0.105`, `herd = 20 + (90 - 70)
   = 40 < 100`, herding `0`. The advisor sells 20 horses: speed unchanged, `-400` capacity
   (20 x 20), plus the merchant spread.
2. **Selling is right.** 100 men, 70 on foot, 60 pack animals, 50 livestock, 90 horses.
   `herd = 110 + 20 = 130`, herding `-0.3 * 30 / 100 = -0.09`. After selling 20: `herd = 110`,
   `-0.03`. Gain `+0.06` of base speed.

Both are pinned by `PartySpeedAdvisorTests` (`Recommend_SparesWithinHerdLimit_AreStillSold_Documented`,
`Recommend_SparesAboveHerdLimit_AreSold`).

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
| Regular riding | up to the foot-soldier count | surplus above it |
| War mounts | not for speed | only above the pending-upgrade reserve |
| Noble mounts | not for speed | only above the reserve, and only if explicitly allowed |
| Pack animals | only when the cargo does not fit, capped by herd headroom | herd surplus, but never into overburden |
| Livestock | manual toggle | herd surplus first (carries nothing), keeping a food reserve |

Upgrade demand comes from `CharacterObject.UpgradeRequiresItemFromCategory`; categories
from `DefaultItemCategories` (`horse`, `war_horse`, `noble_horse`, `sumpter_horse`) plus
`HorseComponent.IsPackAnimal`, which covers mules and sumpters alike. Mounts priced at or
above "Keep mounts worth at least" are never sold, which protects unique and named mounts
whose category is just `horse`.

## Deliberate design decisions

- **Ridable surplus is never capacity-guarded.** It adds only 20 capacity and contributes to
  the herd (a penalty once the herd exceeds the party size), and guarding it deadlocked an
  overburdened party into never recovering. Pack animals, the actual carriers, are guarded.
- **Surplus mounts are sold even below the herd limit** (example 1). Keeping them while the herd
  stays within the party size would need pack-animal buying to share that headroom; that is a
  separate change, not done here.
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

## Open

- Optional hysteresis (a deadband around the target) to avoid buying and re-selling around
  the optimum, which costs the merchant spread. Not built - the churn seen so far came
  from real party changes, not from the logic oscillating.
