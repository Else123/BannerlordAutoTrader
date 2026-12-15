using System;
using System.Runtime.CompilerServices;
using Bannerlord.UIExtenderEx;

namespace AutoTrader.UI
{
    /// <summary>
    /// Registers the vanilla-UI extension (the "Trade report" button of the trade screen) with UIExtenderEx.
    /// All contact with that library sits behind a guarded, non-inlined boundary: a missing or incompatible
    /// UIExtenderEx costs only the button, everything else keeps working.
    /// </summary>
    public static class UiExtensionBridge
    {
        private const string ModuleName = "AutoTraderSpeed";

        public static void Register()
        {
            try
            {
                RegisterCore();
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("UiExtensionBridge.Register", e);
                // Not PrintDebugMessage: the debug setting is not read yet at module load, so it would always be silent.
                TaleWorlds.Library.Debug.Print("AutoTraderSpeed: UIExtenderEx unavailable (" + e.GetType().Name + ": " + e.Message
                    + "): the trade report button is disabled, everything else is unaffected");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterCore()
        {
            UIExtender extender = UIExtender.Create(ModuleName);
            extender.Register(typeof(UiExtensionBridge).Assembly);
            extender.Enable();
            TaleWorlds.Library.Debug.Print("AutoTraderSpeed: UIExtenderEx registered, the trade report button is enabled");
        }
    }
}
