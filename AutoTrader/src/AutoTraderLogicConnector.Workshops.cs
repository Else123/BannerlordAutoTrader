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
        private const int MaxCreditPerUnit = 1000;

        private bool _workshopProbeDone;

        // Once per session: one unreadable town price, one unreadable workshop.
        private bool _townFailureLogged;
        private bool _workshopReadFailureLogged;

        // Representative item per town and category, per campaign ("townId|categoryId"); null = the category has no item.
        private readonly Dictionary<string, ItemObject> _workshopItems = new Dictionary<string, ItemObject>();

        public bool WorkshopsEnabled
        {
            get { return AutoTraderConfig.ManageWorkshopsValue; }
        }

        public void ResetWorkshopSession()
        {
            _workshopItems.Clear();
        }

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
            // N_c per town and item, shared by the player's workshops in one town (with the towns skipped while reading it).
            var bestElsewhere = new Dictionary<string, KeyValuePair<double, int>>();

            foreach (Workshop workshop in owned)
            {
                try
                {
                    WorkshopSnapshot snapshot = ReadWorkshop(workshop, behavior, model, playerFaction, bestElsewhere);
                    if (snapshot != null)
                    {
                        result.Add(snapshot);
                    }
                }
                catch (Exception e)
                {
                    // One bad workshop is skipped; its ledger entry stays (ReadFailed) and the feature keeps running.
                    if (!_workshopReadFailureLogged)
                    {
                        _workshopReadFailureLogged = true;
                        AutoTraderHelpers.LogError("AutoTraderLogicConnector.Workshops.ReadWorkshops", e);
                    }
                    AddFailedSnapshot(result, workshop);
                }
            }
            return result;
        }

        private static void AddFailedSnapshot(List<WorkshopSnapshot> result, Workshop workshop)
        {
            try
            {
                if (workshop.Settlement != null)
                {
                    result.Add(new WorkshopSnapshot { SettlementId = workshop.Settlement.StringId, Tag = workshop.Tag, ReadFailed = true });
                }
            }
            catch (Exception)
            {
                // Without a key there is nothing to keep.
            }
        }

        private WorkshopSnapshot ReadWorkshop(Workshop workshop, IWorkshopWarehouseCampaignBehavior behavior, WorkshopModel model,
            IFaction playerFaction, Dictionary<string, KeyValuePair<double, int>> bestElsewhere)
        {
            Settlement settlement = workshop.Settlement;
            Town town = settlement != null ? settlement.Town : null;
            if (town == null || workshop.WorkshopType == null)
            {
                return null;
            }

            var plains = new List<ProductionPlain>();
            var categories = new Dictionary<string, ItemCategory>();
            foreach (WorkshopType.Production production in workshop.WorkshopType.Productions)
            {
                double speed = model.GetEffectiveConversionSpeedOfProduction(workshop, production.ConversionSpeed, false).ResultNumber;
                plains.Add(new ProductionPlain
                {
                    Speed = speed,
                    Inputs = ToEntries(production.Inputs, categories),
                    Outputs = ToEntries(production.Outputs, categories)
                });
            }
            ProductionTotals totals = WorkshopRules.Aggregate(plains);

            // I: every input entry of a paid production costs its price once per cycle.
            double inputCost = 0.0;
            foreach (KeyValuePair<string, double> input in totals.InputPaymentsPerDay)
            {
                ItemObject item = RepresentativeItem(town, categories[input.Key]);
                if (item != null)
                {
                    inputCost += input.Value * town.GetItemPrice(item);
                }
            }

            var outputs = new List<WorkshopOutput>();
            int skippedTowns = 0;
            foreach (KeyValuePair<string, double> output in totals.OutputUnitsPerDay)
            {
                ItemObject item = RepresentativeItem(town, categories[output.Key]);
                if (item == null)
                {
                    continue;
                }
                double credit = Math.Min(MaxCreditPerUnit, town.GetItemPrice(item));
                string key = settlement.StringId + "|" + item.StringId;
                KeyValuePair<double, int> net;
                if (!bestElsewhere.TryGetValue(key, out net))
                {
                    int skipped = 0;
                    net = new KeyValuePair<double, int>(BestNetElsewhere(town, item, ref skipped), skipped);
                    bestElsewhere[key] = net;
                }
                skippedTowns = Math.Max(skippedTowns, net.Value);
                outputs.Add(new WorkshopOutput(output.Value, credit, net.Key, item.Weight));
            }

            return new WorkshopSnapshot
            {
                SettlementId = settlement.StringId,
                Tag = workshop.Tag,
                TypeId = workshop.WorkshopType.StringId,
                TypeName = workshop.WorkshopType.Name.ToString(),
                TownName = settlement.Name.ToString(),
                Capital = workshop.Capital,
                InitialCapital = workshop.InitialCapital,
                DailyExpense = model.DailyExpense,
                CurrentShare = behavior.GetStockProductionInWarehouseRatio(workshop),
                InputsFromWarehouse = behavior.IsGettingInputsFromWarehouse(workshop),
                FreeWarehouseWeight = Math.Max(0.0, model.WarehouseCapacity - behavior.GetWarehouseItemRosterWeight(settlement)),
                Foreign = town.MapFaction != playerFaction,
                DailyInputCost = inputCost,
                Outputs = outputs,
                SkippedTowns = skippedTowns
            };
        }

        private static List<ProductionEntry> ToEntries(IEnumerable<(ItemCategory, int)> entries, Dictionary<string, ItemCategory> categories)
        {
            var list = new List<ProductionEntry>();
            foreach ((ItemCategory category, int count) in entries)
            {
                if (category != null)
                {
                    categories[category.StringId] = category;
                }
                list.Add(new ProductionEntry(category != null ? category.StringId : null, category != null && category.IsTradeGood, count));
            }
            return list;
        }

        // N_c: the best sale price of the item in another town within the search radius of this one, after transport
        // (as LossFloor.NetPrice); 0 when no town qualifies. Towns whose price cannot be read are counted in skipped.
        private double BestNetElsewhere(Town from, ItemObject item, ref int skipped)
        {
            // The same condition as the other market scans (GetNearbySellOffers).
            bool unlimitedRadius = AutoTraderConfig.UseWeightedValue || AutoTraderConfig.SearchRadiusValue > 999;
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
                    skipped++;
                    if (!_townFailureLogged)
                    {
                        _townFailureLogged = true;
                        AutoTraderHelpers.LogError("AutoTraderLogicConnector.Workshops.BestNetElsewhere", e);
                    }
                }
            }
            return best;
        }

        // The item a category stands for in a town (WorkshopRules.PickRepresentative over the items vanilla may produce).
        // Cached per campaign.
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

            var items = new List<ItemObject>();
            var candidates = new List<ItemCandidate>();
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (item == null || item.ItemCategory != category)
                {
                    continue;
                }
                // Vanilla IsProducable (WorkshopsCampaignBehavior).
                bool producible = !item.MultiplayerItem && !item.NotMerchandise && !item.IsCraftedByPlayer;
                items.Add(item);
                candidates.Add(new ItemCandidate(item.Value, item.StringId, item.Culture != null ? item.Culture.StringId : null, producible));
            }
            int index = WorkshopRules.PickRepresentative(candidates, town.Culture != null ? town.Culture.StringId : null);
            ItemObject chosen = index >= 0 ? items[index] : null;
            _workshopItems[key] = chosen;
            return chosen;
        }
    }

    /// <summary>Writes the workshop shadow's proof lines and errors to the mod log.</summary>
    internal sealed class WorkshopLog : IWorkshopLog
    {
        public void ProofLine(string line)
        {
            AutoTraderHelpers.ProofLine(line);
        }

        public void Proof(string tag, string text)
        {
            AutoTraderHelpers.Proof(tag, text);
        }

        public void Error(string where, Exception e)
        {
            AutoTraderHelpers.LogError(where, e);
        }

        public void ErrorText(string text)
        {
            AutoTraderHelpers.LogErrorText(text);
        }
    }
}
