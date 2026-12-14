using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrader;
using AutoTrader.Warsails;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.fleet-weight: under the "Fleet cargo only (War Sails)" basis the weight the mod reads
    /// (<see cref="WarsailsHelper.GetFleetTotalWeightCarried"/>) follows the sea rules, like the capacity.
    /// AC1: it equals InventoryCapacityModel.CalculateTotalWeightCarried(party, true, false). AC2: adding N
    /// spare mounts raises it by the same amount the model's sea weight rises, and by more than 0 (a
    /// sea-weighted animal; on land it would add 0, which is what the scenario shows before the fix).
    /// SPEC-SEA-ANIMALS AC3: <see cref="WarsailsHelper.GetItemSeaWeight"/> returns 50/30/20 for a riding
    /// mount, a pack animal and a livestock item (the naval model's values without the Boatswain perks). The
    /// main party gets a ship if it has none; the ship, the added mounts and the changed MCM value are
    /// removed or restored at the end. The campaign is never saved.
    /// </summary>
    public sealed class FleetWeightScenario : IScenario
    {
        private const int MountCount = 4;
        private const float Tolerance = 0.01f;

        public string Id => "autotrader.fleet-weight";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            AutoTraderMcmSettings settings = AutoTraderMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "AutoTraderMcmSettings.Instance != null", settings != null ? "ok" : "null");
            if (settings == null)
            {
                yield break;
            }

            bool dlc = WarsailsDetector.IsWarsailsDLCAvailable();
            ctx.Check("setup.dlc", dlc, "War Sails DLC available", dlc ? "ok" : "missing");
            if (!dlc)
            {
                yield break;
            }

            MobileParty party = MobileParty.MainParty;
            ItemObject mount = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .FirstOrDefault(i => i.HasHorseComponent && i.HorseComponent.IsMount && !i.HorseComponent.IsPackAnimal && !i.HorseComponent.IsLiveStock);
            ctx.Check("setup.mount", mount != null, "a riding mount item exists", mount != null ? mount.StringId : "none");
            if (mount == null)
            {
                yield break;
            }

            Ship addedShip = null;
            int originalBasis = settings.CargoBasis.SelectedIndex;
            bool mountsAdded = false;
            try
            {
                if (party.Ships.Count == 0)
                {
                    ShipHull hull = MBObjectManager.Instance.GetObjectTypeList<ShipHull>().FirstOrDefault(h => h.InventoryCapacity > 0);
                    ctx.Check("setup.hull", hull != null, "a ship hull with capacity exists", hull != null ? hull.StringId : "none");
                    if (hull == null)
                    {
                        yield break;
                    }

                    addedShip = new Ship(hull);
                    ChangeShipOwnerAction.ApplyByTransferring(party.Party, addedShip);
                }

                ctx.Check("setup.ship", party.Ships.Count > 0, "main party has a ship", party.Ships.Count.ToString());

                settings.CargoBasis.SelectedIndex = 1;
                AutoTraderMcmSettings.Apply();
                ctx.Check("setup.basis", AutoTraderConfig.UseMaxFleetCapacityValue, "fleet basis on",
                    AutoTraderConfig.UseMaxFleetCapacityValue ? "on" : "off");

                float helperBefore = WarsailsHelper.GetFleetTotalWeightCarried(party);
                float seaBefore = SeaWeight(party);
                ctx.Check("ac1.equals-sea-weight", Math.Abs(helperBefore - seaBefore) <= Tolerance,
                    "helper weight == model sea weight " + seaBefore, helperBefore.ToString());

                party.ItemRoster.AddToCounts(mount, MountCount);
                mountsAdded = true;
                float helperAfter = WarsailsHelper.GetFleetTotalWeightCarried(party);
                float seaAfter = SeaWeight(party);
                float expectedRise = seaAfter - seaBefore;
                ctx.Check("ac2.mounts-add-weight", expectedRise > 0f && Math.Abs((helperAfter - helperBefore) - expectedRise) <= Tolerance,
                    "helper weight rises by the model's sea rise " + expectedRise + " (> 0)",
                    "rise " + (helperAfter - helperBefore) + " (" + helperBefore + " -> " + helperAfter + ")");

                CheckSeaWeight(ctx, party, "ac3.sea-weight-mount", mount, 50f);
                CheckSeaWeight(ctx, party, "ac3.sea-weight-pack", MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                    .FirstOrDefault(i => i.HasHorseComponent && i.HorseComponent.IsPackAnimal), 30f);
                CheckSeaWeight(ctx, party, "ac3.sea-weight-livestock", MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                    .FirstOrDefault(i => i.HasHorseComponent && i.HorseComponent.IsLiveStock), 20f);
            }
            finally
            {
                if (mountsAdded)
                {
                    party.ItemRoster.AddToCounts(mount, -MountCount);
                }

                settings.CargoBasis.SelectedIndex = originalBasis;
                AutoTraderMcmSettings.Apply();

                if (addedShip != null)
                {
                    DestroyShipAction.ApplyByDiscard(addedShip);
                }

                ctx.Log("restored cargo basis " + originalBasis + ", removed " + (mountsAdded ? MountCount : 0) + " mounts"
                    + (addedShip != null ? " and the added ship" : ""));
            }
        }

        // Expected values without perks; a party with NavalHorde/Optimization would read less.
        private static void CheckSeaWeight(IScenarioContext ctx, MobileParty party, string id, ItemObject item, float expected)
        {
            if (item == null)
            {
                ctx.Check(id, false, "an item of this kind exists", "none");
                return;
            }

            float seaWeight = WarsailsHelper.GetItemSeaWeight(new EquipmentElement(item), party);
            ctx.Check(id, Math.Abs(seaWeight - expected) <= Tolerance,
                item.StringId + " sea weight == " + expected + " (no naval perks)", seaWeight.ToString());
        }

        private static float SeaWeight(MobileParty party)
        {
            return Campaign.Current.Models.InventoryCapacityModel.CalculateTotalWeightCarried(party, true, false).ResultNumber;
        }
    }
}
