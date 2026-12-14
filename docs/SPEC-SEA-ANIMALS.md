# AutoTraderSpeed - Animal purchases under the fleet cargo basis

Legend: `[V-SRC]` read in the decompiled source, `[A]` assumption, `[OPEN]` must be checked first.
Origin: T-0588 items 3 and 4; the follow-up that `docs/SPEC-WARSAILS-CARGO.md` deferred ("Deferred to
D1 (b): an animal policy under the fleet basis").

Status: decided 2026-12-14 (Gate 2) - the recommended option in every decision. Built and verified
2026-12-14 (T-0588): unit tests, probe builds, rig suite AT job `20261214-183024-11ef`.

## Problem

With "Cargo basis = Fleet cargo only (War Sails)" the mod measures weight and capacity under sea rules
(since `SPEC-WARSAILS-CARGO`), but its animal purchases still follow land rules:

1. Riding mounts for the infantry are bought although at sea there is no mounted-footmen bonus and each
   mount weighs 50 in the hold (`BuyGate.cs:163-185`; `PartySpeedAdvisor` is land-only by its own header).
2. Pack animals are bought to cover a cargo shortfall at 100 capacity each, but at sea the pack-animal
   capacity term is skipped and each one weighs 30 - every purchase makes the shortfall worse.
3. The buy ranking scores animals with weight 0 (`AutoTraderLogic.cs:365-366`) and the basic buy check skips
   the capacity test for horses and livestock (`:1049-1050`), so livestock (20 at sea) is ranked and bought
   as if it weighed nothing; riding mounts are checked against `Item.Weight`, not the sea weight.

## Kontext

- Sea weights `[V-SRC]` (`SPEC-WARSAILS-CARGO.md` table): `NavalDLCInventoryCapacityModel.
  GetItemEffectiveWeight` at sea - mount 50, pack animal 30, livestock 20 (perks
  `NavalPerks.Boatswain.NavalHorde` / `Optimization` reduce them); at sea the capacity model skips the spare
  mount (+20) and pack animal (+100) terms.
- The fleet basis is a player setting (`AutoTraderConfig.UseMaxFleetCapacityValue`), not a live "at sea"
  flag; `TryGetFleetFigures` (`AutoTraderLogicConnector.Party.cs:43-67`) falls back to land figures when the
  party has no ships or the DLC is missing. Implementation note (code review 2026-12-14): the sea policy
  follows the figures actually in use, not the setting alone - `ILogicConnector.UsesFleetFigures()` is read
  once per run (`AutoTraderLogic._fleetFiguresActive`); when the connector falls back to land figures, the
  land animal rules apply as well, so sea weights are never mixed with a land capacity.
- `BuyGate.EvaluateHorse` (`Trading/BuyGate.cs:150-186`), `BuySettings.FleetCargoMode`/`ItemWeight`.
- `PartySpeedAdvisor.PackAnimalsToBuy` (`SpeedTrading/PartySpeedAdvisor.cs:58-75`), `Recommend` (`:87-183`).
- `AutoTraderLogic.cs:209-255` builds the plan; `:365-366` ranking weight; `:1049-1050` capacity check.

## Decisions

- **D1 - Riding mounts for the infantry under the fleet basis.**
  - (a) **[recommended]** Not bought. In play, a sailing party no longer spends gold and 50 cargo per horse
    on a bonus that does not exist at sea; mounts it already has are kept and sold by the land rules as
    today, so a party that lands again still has them.
  - (b) Bought as today, but checked and ranked with the sea weight. In play, fewer horses when the hold is
    full, otherwise the same purchases.
- **D2 - Pack animals under the fleet basis.**
  - (a) **[recommended]** Not bought. In play, the trader stops answering a full hold with animals that make
    it fuller.
  - (b) Bought as today.
- **D3 - Livestock under the fleet basis.**
  - (a) **[recommended]** Bought up to the herd target as today, but ranked and capacity-checked with the
    sea weight. In play, the herd still serves as food reserve; it no longer pushes trade goods out of a
    full hold unnoticed.
  - (b) Not bought under the fleet basis. In play, no livestock while sailing at all.
- **D4 - Which sea weight?**
  - (a) **[recommended]** The naval model's effective weight per item (perks included), with the constants
    50/30/20 as fallback when the reflection call fails. `[V-SRC]` (`NavalDLC.dll`, decompiled 2026-12-14):
    `public override float GetItemEffectiveWeight(EquipmentElement equipmentElement, MobileParty mobileParty,
    bool isCurrentlyAtSea, out TextObject description)`. It overrides the abstract member of the vanilla
    `TaleWorlds.CampaignSystem.ComponentInterfaces.InventoryCapacityModel`, so the mod calls it through the base
    type (`WarsailsHelper.GetItemSeaWeight`); reflection only checks that the naval model is the active one.
    With `isCurrentlyAtSea` false it returns the base model's value. At sea: `HorseComponent.IsMount`
    (rideable, not pack) -> 50 with `NavalPerks.Boatswain.NavalHorde`; `IsPackAnimal` -> 30 with
    `Boatswain.Optimization`; `IsLiveStock` (not rideable, not pack) -> 20 with `Boatswain.Optimization`; any
    other item -> `EquipmentElement.GetEquipmentElementWeight()`; trade goods additionally get
    `Boatswain.GildedPurse`. The fallback constants apply when the naval model is not active or the call throws.
  - (b) The constants 50/30/20 only. In play, slightly too cautious for a party with the naval perks.

## Scope

In: `BuyGate` horse rules (D1, D2) read the fleet flag; the plan (`AutoTraderLogic`) sets the pack and
riding budgets to 0 under the fleet basis and logs why; ranking weight and basic capacity check use the sea
weight for animals under the fleet basis (D3, D4); connector call for the sea weight; unit tests
(`BuyGateTests`, `PartySpeedAdvisorTests` if the advisor changes); MCM hint of the cargo basis and README
state the policy; `PartySpeedAdvisor` header comment.

Out of scope: selling animals as ballast at sea (would fight the land rules when the party lands; a later
spec if wanted); a live "at sea" detection; ship holds (rejected in `SPEC-WARSAILS-CARGO`).

## Akzeptanzkriterien

- [x] AC1 Fleet basis on: riding mount -> `Skip` with reason "fleet basis: no mounts for the infantry at
      sea"; pack animal -> `Skip` (unit tests). Fleet basis off: unchanged (existing tests).
      Proof: `BuyGateTests.FleetBasis_NoRidingMountsForTheInfantry`, `FleetBasis_NoPackAnimals`; land rules
      `PackAnimalsAreOnlyBoughtAgainstTheirBudget`, `RidingMountsAreBoughtUpToTheSpeedBudget` unchanged.
- [x] AC2 Fleet basis on: a livestock candidate is ranked with its sea weight, and is not bought when its
      sea weight exceeds the free capacity (unit test on the engine-free part; wiring by code review).
      Engine-free part proven by `BuyGateTests.FleetBasis_LivestockIsRankedWithItsSeaWeight`,
      `FleetBasis_LivestockIsNotBoughtWhenItsSeaWeightExceedsTheFreeCapacity`,
      `FleetBasis_AnimalsWeighTheirSeaWeight`, `FleetBasis_SeaWeightFallsBackToTheNavalConstants`; wiring
      (`AutoTraderLogic.CurrentCargoWeight` in the ranking and `CheckBasicBuyRequirements`) awaits code review.
      (unit tests `BuyGateTests` for `CargoWeight`/`FitsCargo`; wiring through `CurrentCargoWeight` checked in code review 2026-12-14; review finding K1 fixed: a weightless animal always fits, test `FitsCargo_WeightlessAnimal_FitsAnOverloadedParty`)
- [x] AC3 The sea-weight call returns 50/30/20 for mount/pack/livestock without perks (in-game check in
      `autotrader.fleet-weight`, which already sets up a ship and the fleet basis).
      (rig job `20261214-183024-11ef`: `ac3.sea-weight-mount` 50, `ac3.sea-weight-pack` 30, `ac3.sea-weight-livestock` 20)
- [x] AC4 Unit tests green, mod and scenario build exit 0, rig suite AT green.
      (rig job `20261214-183024-11ef`: 11/11 scenarios, 260/260 checks; probe builds of mod and scenarios exit 0, unit tests 259 passed / 2 skipped, 2026-12-14)

## Umsetzungs-Schritte (TODOs)

1. [S] Decompile `NavalDLCInventoryCapacityModel.GetItemEffectiveWeight` (close `[OPEN]`). Done, see D4.
2. [S] `BuyGate` D1/D2 + tests.
3. [S] Connector `GetItemSeaWeight()`; `AutoTraderLogic` ranking weight, capacity check, plan budgets.
4. [S] `autotrader.fleet-weight`: AC3 check; docs; builds; rig run together with the other T-0588 changes.

## Verification

Unit tests; rig suite AT (`autotrader.fleet-weight`).
