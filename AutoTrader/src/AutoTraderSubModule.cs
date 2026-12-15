using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Localization;
using TaleWorlds.Library;

namespace AutoTrader
{
    public class AutoTraderSubModule : MBSubModuleBase
    {
		private AutoTraderLogic _autoTraderLogic;

		protected override void OnSubModuleLoad()
		{
			base.OnSubModuleLoad();
			AutoTraderHelpers.Initialize();
			// The "Trade report" button in the vanilla trade screen: mixins must be registered before any screen is built.
			AutoTrader.UI.UiExtensionBridge.Register();
			_autoTraderLogic = new AutoTraderLogic(new AutoTraderLogicConnector());
		}

		public override void OnGameInitializationFinished(Game game)
		{
			// Pull the settings in once the game is up, so startup messages and the first trade
			// run already reflect what the player configured rather than the bare defaults.
			AutoTraderMcmSettings.Apply();

			string fullVersion = ApplicationVersion.FromParametersFile(null).ToString();
			string[] versionParts = fullVersion.Split('.');
			string version = versionParts.Length >= 3
				? $"{versionParts[0]}.{versionParts[1]}.{versionParts[2]}"
				: fullVersion;

			try
			{
				AutoTraderHelpers.LogSessionHeader(fullVersion);
			}
			catch (System.Exception e)
			{
				AutoTraderHelpers.LogError("AutoTraderSubModule.LogSessionHeader", e);
			}

			if (!version.Equals(AutoTraderConfig.AutoTraderGameVersion))
			{
				AutoTraderHelpers.PrintMessage(new TextObject("{=AutoTrader_Msg_VersionMismatch}You are using AutoTrader for {MOD_VERSION} with Bannerlord {GAME_VERSION}. If you encounter issues please check the mod page for a fitting version.")
					.SetTextVariable("MOD_VERSION", AutoTraderConfig.AutoTraderGameVersion)
					.SetTextVariable("GAME_VERSION", version).ToString());
			}

			if (AutoTraderConfig.DebugMode)
			{
				AutoTraderHelpers.PrintMessage(new TextObject("{=AutoTrader_Msg_DebugActive}WARNING: AutoTrader debug mode is active. This will make autotrading drastically slower.").ToString());
			}
		}

		public override void OnAfterGameInitializationFinished(Game game, object starterObject)
		{
			// Runs once per game after all OnSessionLaunched/OnAfterSessionLaunched listeners, see TradeBehavior.AddMenuOptions.
			if (game.GameType is Campaign && starterObject is CampaignGameStarter starter)
			{
				Campaign.Current.GetCampaignBehavior<TradeBehavior>()?.AddMenuOptions(starter);
			}
		}

		public override void OnGameEnd(Game game)
		{
			AutoTrader.UI.TradeReportScreen.CancelRequest();
		}

		protected override void OnApplicationTick(float dt)
		{
			if (Game.Current != null)
			{
				_autoTraderLogic.OnApplicationTick();
				AutoTrader.UI.TradeReportScreen.Tick();
			}
		}

		protected override void InitializeGameStarter(Game game, IGameStarter gameStarterObject)
		{
			if (game.GameType is Campaign)
			{
				CampaignGameStarter gameInitializer = (CampaignGameStarter)gameStarterObject;
				this.AddBehaviors(gameInitializer);
			}
		}

		private void AddBehaviors(CampaignGameStarter gameStarterObject)
		{
			gameStarterObject.AddBehavior(new TradeBehavior(_autoTraderLogic));
			gameStarterObject.AddBehavior(new AutoTrader.Warehouse.WarehouseBehavior());
		}
	}
}
