namespace AutoTrader.Report
{
    /// <summary>
    /// Every player-facing text of the trade report window as a raw <c>{=key}English</c> literal, the way the
    /// rest of the mod writes localisable text. Engine-free: the view model turns them into TextObjects
    /// and fills the {VARIABLES}. German texts live in std_autotrader_strings_de.xml.
    /// </summary>
    public static class ReportTexts
    {
        public const string Title = "{=AutoTrader_Report_Title}Trade report";
        public const string TabBought = "{=AutoTrader_Report_TabBought}Bought ({N})";
        public const string TabSold = "{=AutoTrader_Report_TabSold}Sold ({N})";
        public const string TabKept = "{=AutoTrader_Report_TabKept}Kept ({N})";

        public const string ColumnItem = "{=AutoTrader_Report_ColItem}Item";
        public const string ColumnQuantity = "{=AutoTrader_Report_ColQty}Qty";
        public const string ColumnPrice = "{=AutoTrader_Report_ColPrice}Price";
        public const string ColumnTotal = "{=AutoTrader_Report_ColTotal}Total";
        public const string ColumnProfit = "{=AutoTrader_Report_ColProfit}Profit";
        public const string ColumnReason = "{=AutoTrader_Report_ColReason}Reason";

        public const string LabelNetGold = "{=AutoTrader_Report_NetGold}Net gold";
        public const string LabelRealisedProfit = "{=AutoTrader_Report_RealisedProfit}Realised profit";
        public const string LabelCargo = "{=AutoTrader_Report_Cargo}Cargo";
        public const string LabelSpeed = "{=AutoTrader_Report_Speed}Speed";
        public const string LabelCashFloor = "{=AutoTrader_Report_CashFloor}Cash floor";
        public const string LabelGrainReserve = "{=AutoTrader_Report_GrainReserve}Grain reserve (days)";

        public const string SectionSummary = "{=AutoTrader_Report_SectionSummary}Summary";
        public const string SectionGoods = "{=AutoTrader_Report_SectionGoods}Goods";
        public const string HintNewerRun = "{=AutoTrader_Report_HintNewerRun}Newer run";
        public const string HintOlderRun = "{=AutoTrader_Report_HintOlderRun}Older run";

        public const string RunOf = "{=AutoTrader_Report_RunOf}Run {I} of {N}";
        public const string TownAndDay = "{=AutoTrader_Report_TownAndDay}{TOWN}, {DATE}";

        public const string EmptyState = "{=AutoTrader_Report_Empty}No trade yet. Use 'Automatically trade wares' in a town or port.";
        public const string TabEmpty = "{=AutoTrader_Report_TabEmpty}Nothing to show in this list.";
        public const string AbortedNote = "{=AutoTrader_Report_Aborted}Run aborted - only the booked part is shown.";

        public const string HintCargo = "{=AutoTrader_Report_HintCargo}Weight carried before and after the run, against the capacity. At sea the whole fleet counts.";
        public const string HintSpeed = "{=AutoTrader_Report_HintSpeed}Map speed of your party before and after the run.";
        public const string HintCashFloor = "{=AutoTrader_Report_HintCashFloor}Gold the trader keeps back: wages for the days you set, plus the grain missing for the grain reserve. Below it, held goods are sold; at twice this amount it stops.";
        public const string HintGrainReserve = "{=AutoTrader_Report_HintGrainReserve}Days the grain in your inventory lasts after the run, against the grain reserve. Food is based on grain; other food does not count.";
        public const string HintNetGold = "{=AutoTrader_Report_HintNetGold}Gold gained or spent by this run, from the trades it booked.";
        public const string HintRealisedProfit = "{=AutoTrader_Report_HintRealisedProfit}Sale price minus your average purchase price, summed over the sold lines that have a purchase record.";
        public const string HintNoProfit = "{=AutoTrader_Report_HintNoProfit}No purchase record (bought before this save, found, or with a quality modifier).";
        public const string HintNearby = "{=AutoTrader_Report_HintNearby}Best nearby: {LIST}";

        public const string OpenButton = "{=AutoTrader_Report_OpenButton}Trade report";
        public const string McmShowAfterRunName = "{=AutoTrader_Mcm_ShowTradeReport_Name}Show the trade report after each run";
        public const string McmShowAfterRunHint = "{=AutoTrader_Mcm_ShowTradeReport_Hint}Opens the trade report window when 'Automatically trade wares' is done. Off: the chat line only; open the report with the Trade report button in the trade screen.";
        public const string ChatSuffix = "{=AutoTrader_Report_ChatSuffix}Details: Trade report button in the trade screen.";
        public const string PendingNote = "{=AutoTrader_Report_Pending}Applied when you press Done in the trade screen. Cancel there discards it.";
        public const string OpenFailed = "{=AutoTrader_Msg_ReportFailed}The trade report could not be opened.";
        public const string Done = "{=AutoTrader_Report_Done}Done";

        /// <summary>
        /// The wording of a reason, or null for <see cref="ReportReason.None"/> and for reasons that never reach
        /// a report line (kept by a setting or a market outcome).
        /// </summary>
        public static string ReasonText(ReportReason reason)
        {
            switch (reason)
            {
                // Bought
                case ReportReason.ResaleProfit: return "{=AutoTrader_Report_Reason_ResaleProfit}Resale profit";
                case ReportReason.FoodReserveRestock: return "{=AutoTrader_Report_Reason_FoodReserveRestock}Food top-up";
                case ReportReason.GrainReserve: return "{=AutoTrader_Report_Reason_GrainReserve}Grain reserve";
                case ReportReason.FoodStopgap: return "{=AutoTrader_Report_Reason_FoodStopgap}Food stopgap, no grain";
                case ReportReason.RidingMountForSpeed: return "{=AutoTrader_Report_Reason_RidingMountForSpeed}Riding mount for speed";
                case ReportReason.PackAnimalForCargo: return "{=AutoTrader_Report_Reason_PackAnimalForCargo}Pack animal for cargo";
                case ReportReason.LivestockForHerd: return "{=AutoTrader_Report_Reason_LivestockForHerd}Livestock for the herd";
                case ReportReason.LivestockForTrade: return "{=AutoTrader_Report_Reason_LivestockForTrade}Livestock for resale";
                case ReportReason.HardwoodForSmithing: return "{=AutoTrader_Report_Reason_HardwoodForSmithing}Hardwood or smelt fodder for smithing";

                // Sold
                case ReportReason.ProfitTargetReached: return "{=AutoTrader_Report_Reason_ProfitTargetReached}Profit target reached";
                case ReportReason.BetterPriceHere: return "{=AutoTrader_Report_Reason_BetterPriceHere}Better price here than nearby";
                case ReportReason.HerdSurplus: return "{=AutoTrader_Report_Reason_HerdSurplus}Herd surplus";
                case ReportReason.SpareMount: return "{=AutoTrader_Report_Reason_SpareMount}Spare mount";
                case ReportReason.GearWithinTierLimit: return "{=AutoTrader_Report_Reason_GearWithinTierLimit}Within the gear tier limit";
                case ReportReason.FoodAboveStackLimit: return "{=AutoTrader_Report_Reason_FoodAboveStackLimit}Food above the stack limit";
                case ReportReason.LivestockAsJunk: return "{=AutoTrader_Report_Reason_LivestockAsJunk}Livestock sold as surplus";
                case ReportReason.SoldToCoverWages: return "{=AutoTrader_Report_Reason_SoldToCoverWages}Sold to cover wages";

                // Kept
                case ReportReason.BetterMarketNearby: return "{=AutoTrader_Report_Reason_BetterMarketNearby}Better market nearby";
                case ReportReason.BelowPurchasePrice: return "{=AutoTrader_Report_Reason_BelowPurchasePrice}Below purchase price";
                case ReportReason.QuestGoods: return "{=AutoTrader_Report_Reason_QuestGoods}Quest goods";
                case ReportReason.FoodReserve: return "{=AutoTrader_Report_Reason_FoodReserve}Needed for grain reserve";
                case ReportReason.NeededForUpgradesOrSpeed: return "{=AutoTrader_Report_Reason_NeededForUpgradesOrSpeed}Needed for upgrades or speed";
                case ReportReason.NeededForCargo: return "{=AutoTrader_Report_Reason_NeededForCargo}Needed for cargo";
                case ReportReason.NeededForHerd: return "{=AutoTrader_Report_Reason_NeededForHerd}Needed for the herd";
                case ReportReason.Locked: return "{=AutoTrader_Report_Reason_Locked}Locked in inventory";
                case ReportReason.PlayerCrafted: return "{=AutoTrader_Report_Reason_PlayerCrafted}Player-crafted";
                case ReportReason.SmeltFodder: return "{=AutoTrader_Report_Reason_SmeltFodder}Smelt fodder for hardwood";
                case ReportReason.HardwoodReserve: return "{=AutoTrader_Report_Reason_HardwoodReserve}Hardwood reserve";

                // Stored
                case ReportReason.MerchantOutOfGold: return "{=AutoTrader_Report_Reason_MerchantOutOfGold}Merchant out of gold";
                case ReportReason.OverCargoQuota: return "{=AutoTrader_Report_Reason_OverCargoQuota}Over the cargo quota";

                default: return null;
            }
        }
    }
}
