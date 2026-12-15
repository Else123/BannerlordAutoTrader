using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace AutoTrader.UI
{
    /// <summary>
    /// Adds the "Trade report" button (<c>GUI/PrefabExtensions/AutoTraderSpeedTradeReportButton.xml</c>) to the
    /// vanilla inventory movie (<c>SandBox/GUI/Prefabs/Inventory/Inventory.xml</c>) as the first child of the list
    /// <c>WarningsAndSwapPlacesPanel</c>. That list is anchored bottom centre (<c>MarginBottom=155</c>, directly above
    /// the trade label) and stacks bottom to top: the new button takes the bottom slot and the vanilla swap
    /// character-and-mount button and the capacity warnings move up by its height, so nothing overlaps and no click
    /// is taken from them. The first child is the first <c>Widget</c> under the panel's <c>Children</c>.
    /// </summary>
    [PrefabExtension("Inventory", "descendant::ListPanel[@Id='WarningsAndSwapPlacesPanel']/Children/Widget[1]")]
    internal sealed class TradeReportButtonPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Prepend;

        [PrefabExtensionFileName]
        public string Name => "AutoTraderSpeedTradeReportButton";
    }
}
