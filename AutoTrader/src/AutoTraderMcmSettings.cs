using System;
using System.Collections.Generic;
using AutoTrader.Report;
using MCM.Abstractions;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base;
using MCM.Abstractions.Base.Global;
using MCM.Common;

namespace AutoTrader
{
    /// <summary>
    /// Mod Configuration Menu (MCM) settings page for AutoTrader - the single configuration
    /// surface. This is the user-facing model; <see cref="AutoTraderConfig"/> stays the internal
    /// effective configuration that the trading logic reads, and <see cref="Apply"/> translates
    /// between them.
    ///
    /// Design rules for this page:
    ///  - One decision has exactly one owner. Where several flags used to govern the same thing
    ///    (livestock, hardwood supply, pack animals) there is now a single mode selector, so no
    ///    setting can silently cancel another.
    ///  - Mode selectors instead of booleans that quietly disable other settings. Where a value
    ///    only applies in one mode, the hint says so.
    ///  - All animal decisions live in the Animals section, not spread across Buy and Sell.
    ///
    /// While this fork is being tested, the defaults deliberately switch every feature ON
    /// (warehouse including caravan pickup, both hardwood supply routes) so that a
    /// playthrough exercises everything without hunting through the menu. Revisit these before a
    /// public release, where quieter defaults would make the better first impression.
    /// </summary>
    public sealed class AutoTraderMcmSettings : AttributeGlobalSettings<AutoTraderMcmSettings>
    {
        // Bumped when the defaults below change in a way that must reach existing installs: MCM
        // keeps stored values for keys it already knows, so a new default alone would not apply.
        public override string Id => "AutoTraderSpeed_v3";

        public override string DisplayName => "AutoTrader Speed";

        public override string FolderName => "AutoTraderSpeed";

        public override string FormatType => "json2";

        // Localization: every text on this page is "{=AutoTrader_...}English text". English in the code is
        // the fallback, the German text lives in ModuleData/Languages/DE (LocalizationKeysTests keeps both in step).
        //  - A new text needs a new key here and an entry in std_autotrader_strings_de.xml.
        //  - "/" in a group name is MCM's sub-group delimiter; no "{", "}" or "\" inside a text except the "{=key}"
        //    prefix; the group constants are the groups' identity, so each is used unchanged everywhere.
        //  - The language switch applies after a restart. DisplayName above stays a plain literal (MCM does not localize it).
        private const string PricingGroup = "{=AutoTrader_Mcm_Group_Pricing}1. Pricing";
        private const string BudgetGroup = "{=AutoTrader_Mcm_Group_Budget}2. Budget & Capacity";
        private const string GoodsGroup = "{=AutoTrader_Mcm_Group_Goods}3. Goods & Equipment";
        private const string SuppliesGroup = "{=AutoTrader_Mcm_Group_Supplies}4. Supplies";
        private const string AnimalsGroup = "{=AutoTrader_Mcm_Group_Animals}5. Animals";
        private const string WarehouseGroup = "{=AutoTrader_Mcm_Group_Warehouse}6. Warehouse";
        private const string DiagnosticsGroup = "{=AutoTrader_Mcm_Group_Diagnostics}7. Diagnostics";
        private const string ReportGroup = "{=AutoTrader_Mcm_Group_Report}8. Trade report";

        // Mode option lists. Mapping uses SelectedIndex, so the labels can be reworded freely.
        private static readonly string[] PricingModes = { "{=AutoTrader_Mcm_PricingMode_Opt0}Trade rumours (smart)", "{=AutoTrader_Mcm_PricingMode_Opt1}Fixed thresholds" };
        private static readonly string[] ScanModes = { "{=AutoTrader_Mcm_ScanMode_Opt0}Nearby towns only", "{=AutoTrader_Mcm_ScanMode_Opt1}All towns (weighted)" };
        private static readonly string[] CargoBases = { "{=AutoTrader_Mcm_CargoBasis_Opt0}Party inventory", "{=AutoTrader_Mcm_CargoBasis_Opt1}Fleet cargo only (War Sails)" };
        private static readonly string[] MountModes = { "{=AutoTrader_Mcm_MountManagement_Opt0}Off (manual toggles)", "{=AutoTrader_Mcm_MountManagement_Opt1}Mount infantry (land only)" };
        private static readonly string[] PackPolicies = { "{=AutoTrader_Mcm_PackAnimalPolicy_Opt0}Keep all", "{=AutoTrader_Mcm_PackAnimalPolicy_Opt1}Sell surplus" };
        private static readonly string[] LivestockPolicies = { "{=AutoTrader_Mcm_LivestockPolicy_Opt0}Keep", "{=AutoTrader_Mcm_LivestockPolicy_Opt1}Sell surplus", "{=AutoTrader_Mcm_LivestockPolicy_Opt2}Sell all (junk)" };
        private static readonly string[] HardwoodSupplies = { "{=AutoTrader_Mcm_HardwoodSupply_Opt0}Off", "{=AutoTrader_Mcm_HardwoodSupply_Opt1}Buy hardwood", "{=AutoTrader_Mcm_HardwoodSupply_Opt2}Buy smeltable weapons", "{=AutoTrader_Mcm_HardwoodSupply_Opt3}Both" };
        private static readonly string[] WeaponSellPolicies = { "{=AutoTrader_Mcm_WeaponSellPolicy_Opt0}Never", "{=AutoTrader_Mcm_WeaponSellPolicy_Opt1}Looted only (keep crafted)", "{=AutoTrader_Mcm_WeaponSellPolicy_Opt2}All (including crafted)" };
        private static readonly string[] WarehouseModes = { "{=AutoTrader_Mcm_WarehouseMode_Opt0}Off", "{=AutoTrader_Mcm_WarehouseMode_Opt1}Store what the merchant cannot afford", "{=AutoTrader_Mcm_WarehouseMode_Opt2}Store and sell locally each day", "{=AutoTrader_Mcm_WarehouseMode_Opt3}Store, sell locally and let caravans haul it away" };

        private static Dropdown<string> Choice(string[] values, int index)
        {
            return new Dropdown<string>(values, index);
        }

        // --- 1. Pricing ------------------------------------------------------

        [SettingPropertyDropdown("{=AutoTrader_Mcm_PricingMode_Name}Pricing mode", Order = 0, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_PricingMode_Hint}Trade rumours: judge prices from what your party knows. Fixed thresholds: use the two sliders below.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public Dropdown<string> PricingMode { get; set; } = Choice(PricingModes, 0);

        [SettingPropertyInteger("{=AutoTrader_Mcm_BuyThreshold_Name}Buy threshold (%)", 0, 200, "0", Order = 1, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_BuyThreshold_Hint}Only used in 'Fixed thresholds' mode: buy at or below this percent of the average price.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int BuyThreshold { get; set; } = 90;

        [SettingPropertyInteger("{=AutoTrader_Mcm_SellThreshold_Name}Sell threshold (%)", 0, 300, "0", Order = 2, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellThreshold_Hint}Only used in 'Fixed thresholds' mode: sell at or above this percent of the average price.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int SellThreshold { get; set; } = 100;

        [SettingPropertyDropdown("{=AutoTrader_Mcm_ScanMode_Name}Price scan", Order = 3, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ScanMode_Hint}Which settlements are compared for prices. 'All towns' ignores the radius below.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public Dropdown<string> ScanMode { get; set; } = Choice(ScanModes, 0);

        [SettingPropertyInteger("{=AutoTrader_Mcm_SearchRadius_Name}Search radius", 0, 999, "0", Order = 4, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SearchRadius_Hint}Only used in 'Nearby towns only' mode.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int SearchRadius { get; set; } = 300;

        [SettingPropertyBool("{=AutoTrader_Mcm_NoLossSales_Name}Never sell below purchase price", Order = 5, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_NoLossSales_Hint}Holds back a good that would fetch less than you paid while a town within the search radius pays at least your price after transport costs. Other goods sell as usual. 'Sell held goods when cash is short' can override this.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public bool NoLossSales { get; set; } = true;

        [SettingPropertyInteger("{=AutoTrader_Mcm_LossFloorMarginPercent_Name}Margin over purchase price (%)", 0, 100, "0", Order = 6, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_LossFloorMarginPercent_Hint}Only used with 'Never sell below purchase price': a good is sold here without checking other towns once the price is this many percent above what you paid.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int LossFloorMarginPercent { get; set; } = 0;

        [SettingPropertyInteger("{=AutoTrader_Mcm_TransportPercentPer100Distance_Name}Transport cost (% per 100 distance)", 0, 50, "0", Order = 7, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_TransportPercentPer100Distance_Hint}Only used with 'Never sell below purchase price': a faraway town's price is cut by this percent per 100 map distance when deciding whether waiting pays off.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int TransportPercentPer100Distance { get; set; } = 5;

        [SettingPropertyInteger("{=AutoTrader_Mcm_ProfitTakingPercent_Name}Take profit at (% of purchase price)", 101, 200, "0", Order = 8, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ProfitTakingPercent_Hint}Only used in 'Trade rumours' mode: a good you bought is sold once a town pays this percent of what it cost. 125 means 25 % profit; lower values take smaller profits sooner.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int ProfitTakingPercent { get; set; } = 125;

        [SettingPropertyInteger("{=AutoTrader_Mcm_MinResaleProfitGold_Name}Minimum resale profit (gold)", 0, 1000, "0", Order = 9, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_MinResaleProfitGold_Hint}A stack is only bought for resale if it should earn at least this much in total (price gap times the units that fit). Together with the percent setting the larger floor counts; 0 and 0 turn the rule off.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int MinResaleProfitGold { get; set; } = Trading.MinResaleProfit.DefaultMinGold;

        [SettingPropertyInteger("{=AutoTrader_Mcm_MinResaleProfitPercent_Name}Minimum resale profit (% of gold)", 0, 10, "0", Order = 10, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_MinResaleProfitPercent_Hint}The same floor as a share of your available gold, so a rich party skips small deals. Off (0) by default; the larger of the two floors counts, and 0 and 0 turn the rule off.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public int MinResaleProfitPercent { get; set; } = Trading.MinResaleProfit.DefaultMinPercent;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellHeldGoodsWhenShort_Name}Sell held goods when cash is short", Order = 11, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellHeldGoodsWhenShort_Hint}If gold is still below the cash floor (wages for the days you keep, plus the grain missing for the grain reserve) after the normal sales, goods you hold are sold, even at a loss, until you have twice the floor. The grain reserve is never sold. Off: nothing held is sold for this reason.")]
        [SettingPropertyGroup(PricingGroup, GroupOrder = 0)]
        public bool SellHeldGoodsWhenShort { get; set; } = true;

        // --- 2. Budget & Capacity -------------------------------------------

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepWages_Name}Keep wages (days)", 0, 30, "0", Order = 0, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepWages_Hint}Gold kept back for this many days of troop wages (part of the cash floor).")]
        [SettingPropertyGroup(BudgetGroup, GroupOrder = 1)]
        public int KeepWages { get; set; } = 3;

        [SettingPropertyInteger("{=AutoTrader_Mcm_MaxTotalCapacity_Name}Max total capacity used (%)", 0, 100, "0", Order = 1, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_MaxTotalCapacity_Hint}How much of the cargo capacity the trader may fill in total. The grain reserve may use the rest.")]
        [SettingPropertyGroup(BudgetGroup, GroupOrder = 1)]
        public int MaxTotalCapacity { get; set; } = 90;

        [SettingPropertyInteger("{=AutoTrader_Mcm_MaxSharePerGood_Name}Max share per good (%)", 0, 100, "0", Order = 2, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_MaxSharePerGood_Hint}Stop buying a single good once it occupies this share of the capacity.")]
        [SettingPropertyGroup(BudgetGroup, GroupOrder = 1)]
        public int MaxSharePerGood { get; set; } = 15;

        [SettingPropertyDropdown("{=AutoTrader_Mcm_CargoBasis_Name}Cargo basis", Order = 3, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_CargoBasis_Hint}Which capacity counts for weight limits. Fleet mode requires ships (War Sails). " +
                "Under the fleet basis the trader buys no riding mounts or pack animals (at sea they only add weight to the hold); livestock is still bought as food but counted at its sea weight.")]
        [SettingPropertyGroup(BudgetGroup, GroupOrder = 1)]
        public Dropdown<string> CargoBasis { get; set; } = Choice(CargoBases, 0);

        [SettingPropertyInteger("{=AutoTrader_Mcm_TradeBufferPercent_Name}Buy-back buffer (%)", 0, 50, "0", Order = 4, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_TradeBufferPercent_Hint}Stops buying a good back right after selling it. Keeps this share of slack for livestock, " +
                "spare riding mounts and hardwood, so small party changes do not trade the same goods back and forth. 0 = off.")]
        [SettingPropertyGroup(BudgetGroup, GroupOrder = 1)]
        public int TradeBufferPercent { get; set; } = 10;

        // --- 3. Goods & Equipment -------------------------------------------

        [SettingPropertyBool("{=AutoTrader_Mcm_BuyGoods_Name}Buy trade goods", Order = 0, RequireRestart = false)]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool BuyGoods { get; set; } = true;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellGoods_Name}Sell trade goods", Order = 1, RequireRestart = false)]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool SellGoods { get; set; } = true;

        [SettingPropertyBool("{=AutoTrader_Mcm_BuyWeapons_Name}Buy weapons", Order = 2, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_BuyWeapons_Hint}Buy weapons for resale. Buying smelt fodder is configured under Supplies.")]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool BuyWeapons { get; set; } = false;

        [SettingPropertyDropdown("{=AutoTrader_Mcm_WeaponSellPolicy_Name}Sell weapons", Order = 3, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_WeaponSellPolicy_Hint}Owns the whole weapon-selling decision. 'Looted only' protects your crafted weapons; " +
                "'All' is for crafting to sell. Cheap smelt fodder is kept separately while below the hardwood target.")]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public Dropdown<string> WeaponSellPolicy { get; set; } = Choice(WeaponSellPolicies, 1);

        [SettingPropertyBool("{=AutoTrader_Mcm_BuyArmor_Name}Buy armor", Order = 4, RequireRestart = false)]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool BuyArmor { get; set; } = false;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellArmor_Name}Sell armor", Order = 5, RequireRestart = false)]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool SellArmor { get; set; } = true;

        [SettingPropertyBool("{=AutoTrader_Mcm_MatchEquipmentToHeroes_Name}Match equipment to what we wear", Order = 6, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_MatchEquipmentToHeroes_Hint}Sell gear worse than the best your heroes carry, and keep anything that could still be an " +
                "upgrade. Keeps up with the campaign on its own, so the tier below is not needed.")]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool MatchEquipmentToHeroes { get; set; } = true;

        [SettingPropertyInteger("{=AutoTrader_Mcm_SellUpToTier_Name}Sell equipment up to tier", 1, 6, "0", Order = 7, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellUpToTier_Hint}Only used when the setting above is off: weapons and armor above this tier are kept.")]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public int SellUpToTier { get; set; } = 2;

        [SettingPropertyBool("{=AutoTrader_Mcm_ProtectQuestGoods_Name}Protect quest goods", Order = 8, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ProtectQuestGoods_Hint}Goods and items that a running quest asks for are never sold or stored. " +
                "Turn off only if it holds back the wrong goods.")]
        [SettingPropertyGroup(GoodsGroup, GroupOrder = 2)]
        public bool ProtectQuestGoods { get; set; } = true;

        // --- 4. Supplies -----------------------------------------------------

        [SettingPropertyBool("{=AutoTrader_Mcm_BuyConsumables_Name}Buy food", Order = 0, RequireRestart = false)]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public bool BuyConsumables { get; set; } = true;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellConsumables_Name}Sell surplus food", Order = 1, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellConsumables_Hint}Sell food above the per-stack maximums below. The grain reserve is never sold.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public bool SellConsumables { get; set; } = true;

        [SettingPropertyBool("{=AutoTrader_Mcm_Resupply_Name}Restock food automatically", Order = 2, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_Resupply_Hint}Buys grain up to the grain reserve and, while your gold is comfortable, tops food up to the food days below. Off: no food is bought for the reserve.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public bool Resupply { get; set; } = true;

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepGrainDays_Name}Grain reserve (days)", 0, 30, "0", Order = 3, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepGrainDays_Hint}Days of grain the party always keeps: a floor that is never sold, stored or sold to cover wages. With 'Restock food automatically' on, grain is bought up to this at any gold, " +
                "and the cash floor holds back the gold for it. Grain above it is an ordinary trade good. If the town has no grain, other food is bought only as a stopgap. 0 = off.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int KeepGrainDays { get; set; } = 5;

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepFoodDays_Name}Food days (top-up)", 0, 60, "0", Order = 6, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepFoodDays_Hint}Top-up target for all food together. Only while your gold is comfortable (at least twice the cash floor) and 'Restock food automatically' is on: " +
                "the cheapest food, grain first, is bought until the food lasts this many days. With less gold only the grain reserve applies.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int KeepFoodDays { get; set; } = 14;

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepGrainsMax_Name}Max grain per stack", 0, 500, "0", Order = 4, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepGrainsMax_Hint}Anti-hoarding cap for grain. With 'Restock food automatically' on it is raised to what the grain reserve needs, so it never blocks the reserve. Grain above the cap may be sold.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int KeepGrainsMax { get; set; } = 100;

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepConsumablesMax_Name}Max other food per stack", 0, 200, "0", Order = 5, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepConsumablesMax_Hint}Anti-hoarding cap per other food item (not grain). Other food is ordinary resale, not part of the grain reserve; more than this is sold, not bought.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int KeepConsumablesMax { get; set; } = 20;

        [SettingPropertyDropdown("{=AutoTrader_Mcm_HardwoodSupply_Name}Hardwood supply", Order = 7, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_HardwoodSupply_Hint}How to keep hardwood stocked for smithing: buy it directly, buy cheap weapons that smelt into it, or both.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public Dropdown<string> HardwoodSupply { get; set; } = Choice(HardwoodSupplies, 3);

        [SettingPropertyInteger("{=AutoTrader_Mcm_HardwoodTarget_Name}Hardwood target (minimum)", 0, 2000, "0", Order = 8, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_HardwoodTarget_Hint}The floor for the hardwood stock. The actual target rises with the ore and ingots you carry.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int HardwoodTarget { get; set; } = 100;

        [SettingPropertyInteger("{=AutoTrader_Mcm_HardwoodPerMaterial_Name}Hardwood per 100 ore/ingots", 0, 200, "0", Order = 9, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_HardwoodPerMaterial_Hint}Scales the target with your smithing stock, because refining and smelting burn charcoal. " +
                "At 50, holding 20000 iron aims for 10000 hardwood. Set to 0 to use the fixed minimum only.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int HardwoodPerMaterial { get; set; } = 50;

        [SettingPropertyInteger("{=AutoTrader_Mcm_HardwoodTargetMax_Name}Hardwood target (maximum)", 0, 20000, "0", Order = 10, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_HardwoodTargetMax_Hint}Ceiling for the scaled target, so a huge stockpile does not ask for more wood than you can carry. 0 removes it.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public int HardwoodTargetMax { get; set; } = 2000;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellSmithing_Name}Sell smithing materials", Order = 9, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellSmithing_Hint}Off keeps ore, ingots, charcoal and hardwood for the forge.")]
        [SettingPropertyGroup(SuppliesGroup, GroupOrder = 3)]
        public bool SellSmithing { get; set; } = false;

        // --- 5. Animals (single owner of every animal decision) --------------

        [SettingPropertyDropdown("{=AutoTrader_Mcm_MountManagement_Name}Mount management", Order = 0, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_MountManagement_Hint}Keeps one spare riding mount per foot soldier (the mounted-footmen speed bonus on land) and " +
                "sells the rest. Ignores ships: at sea mounts are only cargo weight. Off: no trading of riding mounts for speed " +
                "(selling follows 'Sell horses'); pack animals and livestock keep their own settings below.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public Dropdown<string> MountManagement { get; set; } = Choice(MountModes, 1);

        [SettingPropertyBool("{=AutoTrader_Mcm_ReserveUpgradeMounts_Name}Reserve mounts for troop upgrades", Order = 1, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ReserveUpgradeMounts_Hint}Keep war/noble mounts that pending troop upgrades need.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public bool ReserveUpgradeMounts { get; set; } = true;

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepMountsAboveValue_Name}Keep mounts worth at least", 0, 20000, "0", Order = 2, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepMountsAboveValue_Hint}Never sell a mount at or above this price - protects unique and named mounts. 0 disables.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public int KeepMountsAboveValue { get; set; } = 2000;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellNobleMounts_Name}Sell surplus noble mounts", Order = 3, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellNobleMounts_Hint}Noble mounts are the rarest upgrade material; off by default.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public bool SellNobleMounts { get; set; } = false;

        [SettingPropertyBool("{=AutoTrader_Mcm_SellHorses_Name}Sell horses (manual mode)", Order = 4, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_SellHorses_Hint}Only used when Mount management is Off.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public bool SellHorses { get; set; } = false;

        [SettingPropertyBool("{=AutoTrader_Mcm_BuyPackAnimals_Name}Buy pack animals", Order = 5, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_BuyPackAnimals_Hint}Buy mules/sumpters for cargo capacity.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public bool BuyPackAnimals { get; set; } = true;

        [SettingPropertyDropdown("{=AutoTrader_Mcm_PackAnimalPolicy_Name}Pack animals", Order = 6, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_PackAnimalPolicy_Hint}Surplus pack animals slow the party down, but each one also carries a lot of cargo - sales stop before the party would be overburdened.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public Dropdown<string> PackAnimalPolicy { get; set; } = Choice(PackPolicies, 1);

        [SettingPropertyBool("{=AutoTrader_Mcm_BuyLivestock_Name}Buy livestock", Order = 7, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_BuyLivestock_Hint}Buys cattle and sheep up to the herd target as food. Animals up to the herd target are kept, not sold for price, and trading livestock uses the room that is left; only animals above the party size are sold as surplus.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public bool BuyLivestock { get; set; } = false;

        [SettingPropertyDropdown("{=AutoTrader_Mcm_LivestockPolicy_Name}Livestock", Order = 8, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_LivestockPolicy_Hint}Cattle/sheep add to the herd penalty and carry nothing. 'Keep' sells no livestock. 'Sell surplus' sells animals above the party size and keeps the amount set below; with 'Buy livestock' on it keeps the rest of the herd too. Trading livestock needs 'Sell surplus'.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public Dropdown<string> LivestockPolicy { get; set; } = Choice(LivestockPolicies, 1);

        [SettingPropertyInteger("{=AutoTrader_Mcm_KeepLivestockReserve_Name}Keep livestock (as food)", 0, 200, "0", Order = 9, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_KeepLivestockReserve_Hint}Animals that are never sold for price, also not traded.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public int KeepLivestockReserve { get; set; } = 5;

        [SettingPropertyBool("{=AutoTrader_Mcm_TradeLivestock_Name}Trade livestock", Order = 10, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_TradeLivestock_Hint}Buys cattle and sheep where a nearby town pays enough more after the price drop of selling several, and sells them there. The herd (animals plus pack animals) never exceeds the number of men, so the party keeps its speed. Needs the livestock policy 'Sell surplus'.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public bool TradeLivestock { get; set; } = true;

        [SettingPropertyInteger("{=AutoTrader_Mcm_LivestockMinMargin_Name}Minimum livestock margin (%)", 0, 200, "0", Order = 11, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_LivestockMinMargin_Hint}Profit a livestock purchase must promise after the price drop of selling several animals and after the cost of tying up gold while travelling; also the least profit a traded animal is sold at.")]
        [SettingPropertyGroup(AnimalsGroup, GroupOrder = 4)]
        public int LivestockMinMargin { get; set; } = 10;

        // --- 6. Warehouse ----------------------------------------------------

        [SettingPropertyDropdown("{=AutoTrader_Mcm_WarehouseMode_Name}Warehouse", Order = 0, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_WarehouseMode_Hint}In towns your clan owns, store goods the merchant ran out of gold for in the town stash, " +
                "instead of hauling them on. Consignment then sells a slice into that market every day.")]
        [SettingPropertyGroup(WarehouseGroup, GroupOrder = 5)]
        public Dropdown<string> WarehouseMode { get; set; } = Choice(WarehouseModes, 3);

        [SettingPropertyInteger("{=AutoTrader_Mcm_ConsignmentShare_Name}Daily share of town gold (%)", 0, 100, "0", Order = 1, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ConsignmentShare_Hint}How much of the town's gold may go into warehouse sales per day. Lower means slower but gentler on prices.")]
        [SettingPropertyGroup(WarehouseGroup, GroupOrder = 5)]
        public int ConsignmentShare { get; set; } = 25;

        [SettingPropertyInteger("{=AutoTrader_Mcm_ConsignmentMinPrice_Name}Minimum price to consign", 0, 1000, "0", Order = 2, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ConsignmentMinPrice_Hint}Items worth less than this per unit stay in the warehouse.")]
        [SettingPropertyGroup(WarehouseGroup, GroupOrder = 5)]
        public int ConsignmentMinPrice { get; set; } = 0;

        [SettingPropertyInteger("{=AutoTrader_Mcm_CaravanCommission_Name}Caravan commission (%)", 0, 50, "0", Order = 3, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_CaravanCommission_Hint}The cut your own caravans take for buying warehouse goods and hauling them to other towns.")]
        [SettingPropertyGroup(WarehouseGroup, GroupOrder = 5)]
        public int CaravanCommission { get; set; } = 15;

        [SettingPropertyBool("{=AutoTrader_Mcm_ManageWorkshops_Name}Manage my workshops", Order = 4, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ManageWorkshops_Hint}AutoTrader plans the output share of your workshops by profit. In this version it only logs the plan (proof log) and changes nothing. Turning it off stops the planning.")]
        [SettingPropertyGroup(WarehouseGroup, GroupOrder = 5)]
        public bool ManageWorkshops { get; set; } = true;

        // --- 7. Diagnostics --------------------------------------------------

        [SettingPropertyBool("{=AutoTrader_Mcm_DebugMode_Name}Debug logging", Order = 0, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_DebugMode_Hint}Off by default. Adds the full decision trace to AutoTrader.log " +
                "(Configs folder); the previous session is kept as AutoTrader.previous.log. Slows trading down.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 6)]
        public bool DebugMode { get; set; } = false;

        [SettingPropertyBool("{=AutoTrader_Mcm_ProofLog_Name}Proof log", Order = 1, RequireRestart = false,
            HintText = "{=AutoTrader_Mcm_ProofLog_Hint}On by default. Writes one short line per run, trade, held good, cash floor decision and trade report click " +
                "to AutoTrader.log (Configs folder), so a play session can be checked afterwards. No personal data, no slowdown.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 6)]
        public bool ProofLog { get; set; } = true;

        // --- 8. Trade report -------------------------------------------------

        [SettingPropertyBool(ReportTexts.McmShowAfterRunName, Order = 0, RequireRestart = false,
            HintText = ReportTexts.McmShowAfterRunHint)]
        [SettingPropertyGroup(ReportGroup, GroupOrder = 7)]
        // Renamed from ShowTradeReport (default was on): MCM stores a value under the property name, so saved
        // files with the old key keep every other setting and only this one falls back to its default (off).
        public bool OpenTradeReportAfterRun { get; set; } = false;

        /// <summary>
        /// Every setting of this page as name/value, for the proof log's session header. Read by reflection over the
        /// properties this class declares, so a new setting shows up without touching the log code; a dropdown is its selected index.
        /// </summary>
        public static IEnumerable<KeyValuePair<string, string>> DumpValues()
        {
            AutoTraderMcmSettings s = Instance;
            if (s == null)
            {
                yield break;
            }
            foreach (System.Reflection.PropertyInfo property in typeof(AutoTraderMcmSettings).GetProperties(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }
                // The two log switches are in the [session] line already.
                if (property.Name == nameof(ProofLog) || property.Name == nameof(DebugMode))
                {
                    continue;
                }
                // One bad getter must not drop the rest of the dump (a yield may not sit in a try with a catch).
                string text;
                try
                {
                    object value = property.GetValue(s, null);
                    System.Reflection.PropertyInfo selected = value == null ? null : value.GetType().GetProperty("SelectedIndex");
                    if (selected != null)
                    {
                        value = selected.GetValue(value, null);
                    }
                    text = AutoTrader.Diagnostics.ProofLines.ValueText(value);
                }
                catch (System.Exception e)
                {
                    AutoTraderHelpers.LogError("AutoTraderMcmSettings.DumpValues " + property.Name, e);
                    text = "?";
                }
                yield return new KeyValuePair<string, string>(property.Name, text);
            }
        }

        /// <summary>
        /// Translates this page into the effective <see cref="AutoTraderConfig"/> the logic reads.
        /// Safe no-op when MCM has not registered the settings yet.
        /// </summary>
        public static void Apply()
        {
            AutoTraderMcmSettings s = Instance;
            if (s == null)
            {
                return;
            }

            // Pricing: rumour mode is index 0, fixed thresholds index 1.
            AutoTraderConfig.SimpleTradingAI = s.PricingMode.SelectedIndex == 0;
            AutoTraderConfig.BuyThresholdValue = s.BuyThreshold;
            AutoTraderConfig.SellThresholdValue = s.SellThreshold;
            AutoTraderConfig.ProfitTakingPercentValue = s.ProfitTakingPercent;
            AutoTraderConfig.MinResaleProfitGoldValue = s.MinResaleProfitGold;
            AutoTraderConfig.MinResaleProfitPercentValue = s.MinResaleProfitPercent;
            AutoTraderConfig.UseWeightedValue = s.ScanMode.SelectedIndex == 1;
            AutoTraderConfig.SearchRadiusValue = s.SearchRadius;
            AutoTraderConfig.NoLossSalesValue = s.NoLossSales;
            AutoTraderConfig.LossFloorMarginPercentValue = s.LossFloorMarginPercent;
            AutoTraderConfig.TransportPercentPer100DistanceValue = s.TransportPercentPer100Distance;
            AutoTraderConfig.SellHeldGoodsWhenShortValue = s.SellHeldGoodsWhenShort;

            // Budget and capacity.
            AutoTraderConfig.KeepWagesValue = s.KeepWages;
            AutoTraderConfig.UseInventorySpaceValue = s.MaxTotalCapacity;
            AutoTraderConfig.MaxCapacityValue = s.MaxSharePerGood;
            AutoTraderConfig.UseMaxFleetCapacityValue = s.CargoBasis.SelectedIndex == 1;
            AutoTraderConfig.TradeBufferPercentValue = s.TradeBufferPercent;

            // Goods and equipment.
            AutoTraderConfig.BuyGoodsValue = s.BuyGoods;
            AutoTraderConfig.SellGoodsValue = s.SellGoods;
            AutoTraderConfig.BuyWeaponsValue = s.BuyWeapons;
            // The weapon policy owns both the sell gate and the crafted-weapon protection, so the
            // two can no longer be set to contradict each other from different sections.
            int weapons = s.WeaponSellPolicy.SelectedIndex;
            AutoTraderConfig.SellWeaponsValue = weapons != 0;
            AutoTraderConfig.KeepSmeltingValue = weapons == 1;
            AutoTraderConfig.BuyArmorValue = s.BuyArmor;
            AutoTraderConfig.SellArmorValue = s.SellArmor;
            AutoTraderConfig.WeaponsArmorTierValue = s.SellUpToTier;
            AutoTraderConfig.MatchEquipmentToHeroesValue = s.MatchEquipmentToHeroes;
            AutoTraderConfig.ProtectQuestGoodsValue = s.ProtectQuestGoods;

            // Supplies.
            AutoTraderConfig.BuyConsumablesValue = s.BuyConsumables;
            AutoTraderConfig.SellConsumablesValue = s.SellConsumables;
            AutoTraderConfig.ResupplyValue = s.Resupply;
            AutoTraderConfig.KeepFoodDaysValue = s.KeepFoodDays;
            AutoTraderConfig.KeepGrainDaysValue = s.KeepGrainDays;
            AutoTraderConfig.KeepGrainsMaxValue = s.KeepGrainsMax;
            AutoTraderConfig.KeepConsumablesMaxValue = s.KeepConsumablesMax;

            // One hardwood target, two possible acquisition routes.
            int hardwood = s.HardwoodSupply.SelectedIndex;
            AutoTraderConfig.ResupplyHardwoodValue = hardwood == 1 || hardwood == 3;
            AutoTraderConfig.BuySmeltablesForHardwoodValue = hardwood == 2 || hardwood == 3;
            AutoTraderConfig.SmeltHardwoodTargetValue = s.HardwoodTarget;
            AutoTraderConfig.HardwoodPerMaterialPercentValue = s.HardwoodPerMaterial;
            AutoTraderConfig.HardwoodTargetMaxValue = s.HardwoodTargetMax;

            // Animals.
            AutoTraderConfig.SpeedAwareMountsValue = s.MountManagement.SelectedIndex == 1;
            AutoTraderConfig.ReserveUpgradeMountsValue = s.ReserveUpgradeMounts;
            AutoTraderConfig.KeepMountsAboveValueValue = s.KeepMountsAboveValue;
            AutoTraderConfig.SellNobleMountsValue = s.SellNobleMounts;
            AutoTraderConfig.SellHorsesValue = s.SellHorses;
            AutoTraderConfig.BuyHorsesValue = s.BuyPackAnimals;
            AutoTraderConfig.ProtectPackAnimalsValue = s.PackAnimalPolicy.SelectedIndex == 0;
            AutoTraderConfig.ManagePackAnimalHerdValue = s.PackAnimalPolicy.SelectedIndex == 1;
            AutoTraderConfig.BuyLivestockValue = s.BuyLivestock;

            // The livestock policy owns both the sell gate and the herd behaviour, so neither can
            // silently cancel the other any more.
            int livestock = s.LivestockPolicy.SelectedIndex;
            AutoTraderConfig.SellLivestockValue = livestock != 0;
            AutoTraderConfig.ManageLivestockHerdValue = livestock == 1;
            AutoTraderConfig.JunkCattleValue = livestock == 2;
            AutoTraderConfig.KeepLivestockReserveValue = s.KeepLivestockReserve;
            AutoTraderConfig.TradeLivestockValue = s.TradeLivestock;
            AutoTraderConfig.LivestockMinMarginPercentValue = s.LivestockMinMargin;

            AutoTraderConfig.SellSmithingValue = s.SellSmithing;

            // Warehouse: the mode owns both storing and consigning.
            AutoTraderConfig.WarehouseModeValue = s.WarehouseMode.SelectedIndex;
            AutoTraderConfig.ConsignmentSharePercentValue = s.ConsignmentShare;
            AutoTraderConfig.ConsignmentMinPriceValue = s.ConsignmentMinPrice;
            AutoTraderConfig.CaravanCommissionPercentValue = s.CaravanCommission;
            AutoTraderConfig.ManageWorkshopsValue = s.ManageWorkshops;

            AutoTraderConfig.DebugMode = s.DebugMode;
            AutoTraderConfig.ProofLog = s.ProofLog;
            AutoTraderConfig.ShowTradeReport = s.OpenTradeReportAfterRun;
        }

        // Built-in presets tuned for common playstyles. The player picks one from the preset
        // dropdown and can fine-tune from there. Presets set only what differs from the defaults.
        public override IEnumerable<ISettingsPreset> GetBuiltInPresets()
        {
            foreach (ISettingsPreset preset in base.GetBuiltInPresets())
            {
                yield return preset;
            }

            // Merchant: maximize margin - buy clearly below and sell clearly above average, and
            // scan far for price differences. Needs the fixed-threshold mode to use the numbers.
            yield return new AutoTraderPreset(Id, "merchant", "{=AutoTrader_Mcm_Preset_merchant}Merchant (max margin)", () => new AutoTraderMcmSettings
            {
                PricingMode = Choice(PricingModes, 1),
                BuyThreshold = 80,
                SellThreshold = 120,
                SearchRadius = 900,
                MaxTotalCapacity = 100,
                MaxSharePerGood = 25,
                BuyLivestock = true,
                SellUpToTier = 4
            });

            // Warlord: keep the army fed, funded and fast; do not haul trade goods around.
            yield return new AutoTraderPreset(Id, "warlord", "{=AutoTrader_Mcm_Preset_warlord}Warlord (army first)", () => new AutoTraderMcmSettings
            {
                KeepWages = 7,
                MaxTotalCapacity = 60,
                BuyGoods = false,
                // An army on campaign should not run out of food far from a town.
                KeepFoodDays = 25,
                KeepGrainsMax = 150,
                KeepConsumablesMax = 40
            });

            // Blacksmith: feed the forge and sell the crafted output (that is where the profit is).
            yield return new AutoTraderPreset(Id, "blacksmith", "{=AutoTrader_Mcm_Preset_blacksmith}Blacksmith (craft & sell)", () => new AutoTraderMcmSettings
            {
                HardwoodSupply = Choice(HardwoodSupplies, 3),
                HardwoodTarget = 150,
                SellSmithing = false,
                // Crafting for profit: sell the crafted output too.
                WeaponSellPolicy = Choice(WeaponSellPolicies, 2),
                SellUpToTier = 6
            });

            // Minimalist: only sell battle loot, never buy for resale or restock.
            yield return new AutoTraderPreset(Id, "minimalist", "{=AutoTrader_Mcm_Preset_minimalist}Minimalist (sell loot only)", () => new AutoTraderMcmSettings
            {
                BuyGoods = false,
                BuyConsumables = false,
                Resupply = false,
                BuyPackAnimals = false
            });
        }

        // Lightweight built-in preset backed by a factory that returns a preconfigured instance.
        private sealed class AutoTraderPreset : ISettingsPreset
        {
            private readonly Func<AutoTraderMcmSettings> _factory;

            public AutoTraderPreset(string settingsId, string id, string name, Func<AutoTraderMcmSettings> factory)
            {
                SettingsId = settingsId;
                Id = id;
                Name = name;
                _factory = factory;
            }

            public string SettingsId { get; }

            public string Id { get; }

            public string Name { get; }

            public BaseSettings LoadPreset()
            {
                return _factory();
            }

            public bool SavePreset(BaseSettings settings)
            {
                return false;
            }
        }
    }
}
