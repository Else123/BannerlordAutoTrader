using System;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace AutoTrader.Warsails
{
    /// <summary>
    /// Helper class to interact with Warsails DLC features using reflection.
    /// Dynamically loads and calls Warsails DLC methods when the DLC is available.
    /// </summary>
    public static class WarsailsHelper
    {
        /// <summary>
        /// Gets the NavalDLCInventoryCapacityModel instance if available and active.
        /// </summary>
        /// <param name="modelType">Output parameter for the model type</param>
        /// <returns>The current inventory capacity model instance, or null if not available</returns>
        private static object GetNavalDLCModel(out Type modelType)
        {
            modelType = null;

            if (!WarsailsDetector.IsWarsailsDLCAvailable())
            {
                AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: Warsails DLC not available");
                return null;
            }

            // Get the Warsails DLC assembly
            var warsailsAssembly = WarsailsDetector.GetWarsailsDLCAssembly();
            if (warsailsAssembly == null)
            {
                AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: Failed to get Warsails DLC assembly");
                return null;
            }

            // Get the NavalDLCInventoryCapacityModel type
            modelType = warsailsAssembly.GetType("NavalDLC.GameComponents.NavalDLCInventoryCapacityModel");
            if (modelType == null)
            {
                AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: NavalDLCInventoryCapacityModel type not found");
                return null;
            }

            // Get the current inventory capacity model from Campaign
            var currentModel = Campaign.Current?.Models?.InventoryCapacityModel;
            if (currentModel == null)
            {
                AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: Campaign.Current.Models.InventoryCapacityModel is null");
                return null;
            }

            // Check if the current model is a NavalDLCInventoryCapacityModel
            // NOTE: E.g. if you have Warsails installed but not enabled, the model will not be of the correct type
            if (!modelType.IsInstanceOfType(currentModel))
            {
                AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: Current model is not NavalDLCInventoryCapacityModel");
                return null;
            }

            return currentModel;
        }

        /// <summary>
        /// Calculates the fleet cargo capacity for the given mobile party.
        /// Uses reflection to call NavalDLC.GameComponents.NavalDLCInventoryCapacityModel.CalculateInventoryCapacity().
        /// </summary>
        /// <param name="mobileParty">The mobile party to calculate capacity for</param>
        /// <returns>Fleet cargo capacity, or 0 if Warsails DLC is not available</returns>
        public static int GetFleetCargoCapacity(MobileParty mobileParty)
        {
            try
            {
                // NOTE: It follows some very defensive programming to really make sure this doesn't break anything
                Type modelType;
                var currentModel = GetNavalDLCModel(out modelType);
                if (currentModel == null)
                {
                    return 0;
                }

                // Get the CalculateInventoryCapacity method
                var calculateMethod = modelType.GetMethod("CalculateInventoryCapacity", 
                    BindingFlags.Public | BindingFlags.Instance);
                
                if (calculateMethod == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: CalculateInventoryCapacity method not found");
                    return 0;
                }

                // Call the method with default values (second arg is specifying that we want the value for fleets)
                var parameters = new object[] { mobileParty, true, false, 0, 0, 0, false };
                var result = calculateMethod.Invoke(currentModel, parameters);
                
                if (result == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: CalculateInventoryCapacity returned null");
                    return 0;
                }

                // Get the ResultNumber property from the result
                var resultNumberProperty = result.GetType().GetProperty("ResultNumber");
                if (resultNumberProperty == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: ResultNumber property not found");
                    return 0;
                }

                var resultNumber = resultNumberProperty.GetValue(result);
                int capacity = (int)Convert.ToSingle(resultNumber);
                
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Fleet cargo capacity = {capacity}");
                return capacity;
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.LogError("WarsailsHelper.GetFleetCargoCapacity", ex);
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Error getting fleet capacity: {ex.Message}");
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Stack trace: {ex.StackTrace}");
                return 0;
            }
        }

        /// <summary>
        /// Calculates the total weight carried by the given mobile party including fleet cargo.
        /// Uses reflection to call NavalDLC.GameComponents.NavalDLCInventoryCapacityModel.CalculateTotalWeightCarried().
        /// </summary>
        /// <param name="mobileParty">The mobile party to calculate weight for</param>
        /// <returns>Total weight carried including fleet cargo, or 0 if Warsails DLC is not available</returns>
        public static float GetFleetTotalWeightCarried(MobileParty mobileParty)
        {
            try
            {
                Type modelType;
                var currentModel = GetNavalDLCModel(out modelType);
                if (currentModel == null)
                {
                    return 0;
                }

                // Get the CalculateTotalWeightCarried method
                var calculateMethod = modelType.GetMethod("CalculateTotalWeightCarried", 
                    BindingFlags.Public | BindingFlags.Instance);
                
                if (calculateMethod == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: CalculateTotalWeightCarried method not found");
                    return 0;
                }

                // Call the method: CalculateTotalWeightCarried(mobileParty, true, false); the second argument is
                // isCurrentlyAtSea, so the weight follows the same sea rules as the capacity above (animals count).
                var parameters = new object[] { mobileParty, true, false };
                var result = calculateMethod.Invoke(currentModel, parameters);
                
                if (result == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: CalculateTotalWeightCarried returned null");
                    return 0;
                }

                var resultNumberProperty = result.GetType().GetProperty("ResultNumber");
                if (resultNumberProperty == null)
                {
                    AutoTraderHelpers.PrintDebugMessage("WarsailsHelper: ResultNumber property not found");
                    return 0;
                }

                var resultNumber = resultNumberProperty.GetValue(result);
                float totalWeight = Convert.ToSingle(resultNumber);
                
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Fleet total weight carried = {totalWeight}");
                return totalWeight;
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.LogError("WarsailsHelper.GetFleetTotalWeightCarried", ex);
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Error getting fleet total weight: {ex.Message}");
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Stack trace: {ex.StackTrace}");
                return 0;
            }
        }

        /// <summary>
        /// The weight one unit of an item takes up in the fleet's hold: mount 50, pack animal 30,
        /// livestock 20, reduced by the party's naval perks; other items weigh their own weight.
        /// Asks NavalDLCInventoryCapacityModel.GetItemEffectiveWeight(element, party, isCurrentlyAtSea: true, out description).
        /// That method overrides an abstract member of the vanilla InventoryCapacityModel, so it is
        /// called through the base type; only the check that the naval model is active needs reflection.
        /// </summary>
        /// <returns>The sea weight, or -1 when the naval model is not active or the call fails.</returns>
        public static float GetItemSeaWeight(EquipmentElement element, MobileParty mobileParty)
        {
            try
            {
                Type modelType;
                InventoryCapacityModel currentModel = GetNavalDLCModel(out modelType) as InventoryCapacityModel;
                if (currentModel == null || element.Item == null)
                {
                    return -1f;
                }

                TextObject description;
                return currentModel.GetItemEffectiveWeight(element, mobileParty, true, out description);
            }
            catch (Exception ex)
            {
                AutoTraderHelpers.LogError("WarsailsHelper.GetItemSeaWeight", ex);
                AutoTraderHelpers.PrintDebugMessage($"WarsailsHelper: Error getting the sea weight: {ex.Message}");
                return -1f;
            }
        }
    }
}
