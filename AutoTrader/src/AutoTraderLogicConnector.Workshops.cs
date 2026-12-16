using AutoTrader.Trading;
using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace AutoTrader
{
    // Part of AutoTraderLogicConnector: Workshops (T-0629 slice 1). Everything here only READS the game; no setter of the
    // warehouse behaviour is called anywhere in the mod.
    partial class AutoTraderLogicConnector
    {
        private const string NeutralCulture = "neutral_culture";
        private const int MaxCreditPerUnit = 1000;

        private bool _workshopProbeDone;

        // Representative item per town and category, once per session ("townId|categoryId"); null = the category has no item.
        private readonly Dictionary<string, ItemObject> _workshopItems = new Dictionary<string, ItemObject>();

        public string ProbeWorkshops()
        {
            if (_workshopProbeDone)
            {
                return null;
            }
            try
            {
                if (Campaign.Current == null || Hero.MainHero == null)
                {
                    return null;
                }
                IWorkshopWarehouseCampaignBehavior behavior = Campaign.Current.GetCampaignBehavior<IWorkshopWarehouseCampaignBehavior>();
                if (behavior == null)
                {
                    return "IWorkshopWarehouseCampaignBehavior is not registered";
                }
                MBReadOnlyList<Workshop> owned = Hero.MainHero.OwnedWorkshops;
                if (owned == null || owned.Count == 0)
                {
                    return null;
                }
                Workshop first = owned[0];
                behavior.GetStockProductionInWarehouseRatio(first);
                behavior.IsGettingInputsFromWarehouse(first);
                behavior.GetWarehouseItemRosterWeight(first.Settlement);
                _workshopProbeDone = true;
                return null;
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        public string GetCurrentTownId()
        {
            if (_isCaravan)
            {
                return null;
            }
            Settlement settlement = Settlement.CurrentSettlement;
            return settlement != null && settlement.IsTown ? settlement.StringId : null;
        }

        public IReadOnlyList<WorkshopSnapshot> ReadWorkshops()
        {
            var result = new List<WorkshopSnapshot>();
            MBReadOnlyList<Workshop> owned = Hero.MainHero.OwnedWorkshops;
            if (owned == null || owned.Count == 0)
            {
                return result;
            }

            IWorkshopWarehouseCampaignBehavior behavior = Campaign.Current.GetCampaignBehavior<IWorkshopWarehouseCampaignBehavior>();
            WorkshopModel model = Campaign.Current.Models.WorkshopModel;
            IFaction playerFaction = Clan.PlayerClan.MapFaction;
            // N_c per town and item, shared by the player's workshops in one town; a failing town is logged once per read.
            var bestElsewhere = new Dictionary<string, double>();
            bool townFailureLogged = false;

            foreach (Workshop workshop in owned)
            {
                Settlement settlement = workshop.Settlement;
                Town town = settlement != null ? settlement.Town : null;
                if (town == null || workshop.WorkshopType == null)
                {
                    continue;
                }

                var unitsPerDay = new Dictionary<ItemCategory, double>();
                double inputCost = 0.0;
                foreach (WorkshopType.Production production in workshop.WorkshopType.Productions)
                {
                    double speed = model.GetEffectiveConversionSpeedOfProduction(workshop, production.ConversionSpeed, false).ResultNumber;
                    bool paid = true;
                    foreach ((ItemCategory category, int count) in production.Outputs)
                    {
                        if (category == null || !category.IsTradeGood)
                        {
                            paid = false;
                            continue;
                        }
                        double sum;
                        unitsPerDay.TryGetValue(category, out sum);
                        unitsPerDay[category] = sum + speed * count;
                    }
                    foreach ((ItemCategory category, int count) in production.Inputs)
                    {
                        if (category == null || !category.IsTradeGood)
                        {
                            paid = false;
                        }
                    }
                    if (!paid)
                    {
                        continue;
                    }
                    foreach ((ItemCategory category, int count) in production.Inputs)
                    {
                        ItemObject item = RepresentativeItem(town, category);
                        if (item != null)
                        {
                            inputCost += speed * count * town.GetItemPrice(item);
                        }
                    }
                }

                var outputs = new List<WorkshopOutput>();
                foreach (KeyValuePair<ItemCategory, double> pair in unitsPerDay)
                {
                    ItemObject item = RepresentativeItem(town, pair.Key);
                    if (item == null)
                    {
                        continue;
                    }
                    double credit = Math.Min(MaxCreditPerUnit, town.GetItemPrice(item));
                    string key = settlement.StringId + "|" + item.StringId;
                    double net;
                    if (!bestElsewhere.TryGetValue(key, out net))
                    {
                        net = BestNetElsewhere(town, item, ref townFailureLogged);
                        bestElsewhere[key] = net;
                    }
                    outputs.Add(new WorkshopOutput(pair.Value, credit, net, item.Weight));
                }

                result.Add(new WorkshopSnapshot
                {
                    SettlementId = settlement.StringId,
                    Tag = workshop.Tag,
                    TypeName = workshop.WorkshopType.Name.ToString(),
                    TownName = settlement.Name.ToString(),
                    Capital = workshop.Capital,
                    CurrentShare = behavior.GetStockProductionInWarehouseRatio(workshop),
                    InputsFromWarehouse = behavior.IsGettingInputsFromWarehouse(workshop),
                    FreeWarehouseWeight = Math.Max(0.0, model.WarehouseCapacity - behavior.GetWarehouseItemRosterWeight(settlement)),
                    Foreign = town.MapFaction != playerFaction,
                    DailyInputCost = inputCost,
                    Outputs = outputs
                });
            }
            return result;
        }

        // N_c: the best sale price of the item in another town within the search radius of this one, after transport
        // (as LossFloor.NetPrice); 0 when no town qualifies.
        private double BestNetElsewhere(Town from, ItemObject item, ref bool failureLogged)
        {
            bool unlimitedRadius = AutoTraderConfig.SearchRadiusValue > 999;
            double best = 0.0;
            foreach (Town other in Town.AllTowns)
            {
                if (other == null || other == from)
                {
                    continue;
                }
                try
                {
                    float distance = Campaign.Current.Models.MapDistanceModel.GetDistance(
                        from.Settlement, other.Settlement, false, false, MobileParty.NavigationType.Default);
                    if (!unlimitedRadius && distance >= AutoTraderConfig.SearchRadiusValue)
                    {
                        continue;
                    }
                    double net = other.GetItemPrice(item, MobileParty.MainParty, true)
                        * WorkshopMath.TransportFactor(AutoTraderConfig.TransportPercentPer100DistanceValue, distance);
                    if (net > best)
                    {
                        best = net;
                    }
                }
                catch (Exception e)
                {
                    if (!failureLogged)
                    {
                        failureLogged = true;
                        AutoTraderHelpers.LogError("AutoTraderLogicConnector.Workshops.BestNetElsewhere", e);
                    }
                }
            }
            return best;
        }

        // The item a category stands for in a town: the cheapest item of the category that vanilla would produce there (no
        // culture, neutral, or the town's culture), else the cheapest of the category. Cached per session.
        private ItemObject RepresentativeItem(Town town, ItemCategory category)
        {
            if (category == null)
            {
                return null;
            }
            string key = town.Settlement.StringId + "|" + category.StringId;
            ItemObject cached;
            if (_workshopItems.TryGetValue(key, out cached))
            {
                return cached;
            }

            ItemObject cheapestPreferred = null;
            ItemObject cheapest = null;
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (item == null || item.ItemCategory != category)
                {
                    continue;
                }
                if (IsCheaper(item, cheapest))
                {
                    cheapest = item;
                }
                bool preferred = item.Culture == null || item.Culture.StringId == NeutralCulture || item.Culture == town.Culture;
                if (preferred && IsCheaper(item, cheapestPreferred))
                {
                    cheapestPreferred = item;
                }
            }
            ItemObject chosen = cheapestPreferred ?? cheapest;
            _workshopItems[key] = chosen;
            return chosen;
        }

        private static bool IsCheaper(ItemObject item, ItemObject than)
        {
            return than == null || item.Value < than.Value
                || (item.Value == than.Value && string.CompareOrdinal(item.StringId, than.StringId) < 0);
        }
    }
}
