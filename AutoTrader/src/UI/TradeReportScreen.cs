using System;
using System.Collections.Generic;
using AutoTrader.Report;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI;
using TaleWorlds.ScreenSystem;
using TaleWorlds.TwoDimension;

namespace AutoTrader.UI
{
    /// <summary>
    /// Opens and closes the trade report window: an own GauntletLayer on top of the current screen (the vanilla
    /// trade screen when opened with its "Trade report" button, else the map screen), the way vanilla's clan
    /// screen builds a modal layer. Everything that can fail is caught and logged; the game never sees an
    /// exception from here.
    /// </summary>
    public static class TradeReportScreen
    {
        private const string MovieName = "AutoTraderSpeedTradeReport";

        // Above every vanilla map layer, below nothing we know of.
        private const int LayerOrder = 4100;

        // Sprite categories the prefab needs that are not always loaded (ui_clan: fill bar, ui_inventory: weight icon).
        private static readonly string[] SpriteCategoryNames = { "ui_clan", "ui_inventory" };

        private static ScreenBase _screen;
        private static GauntletLayer _layer;
        private static GauntletMovieIdentifier _movie;
        private static TradeReportVM _viewModel;
        private static readonly List<SpriteCategory> _loadedCategories = new List<SpriteCategory>();

        // Esc was released: the window closes on the next tick (see Tick), not in the frame of the key.
        private static bool _closeRequested;
        private static bool _timeTouched;
        private static bool _previousTimeLock;
        private static CampaignTimeControlMode _previousTimeMode;

        public static bool IsOpen
        {
            get { return _layer != null; }
        }

        /// <summary>The view model of the open window; null while closed (read access for the in-game test rig).</summary>
        public static TradeReportVM ViewModel
        {
            get { return _viewModel; }
        }

        /// <summary>
        /// Opens the window for the given history (newest first); does nothing while it is already open.
        /// <paramref name="firstIsPending"/>: the first run still waits for Done and is shown with a note.
        /// A failure is printed (and written to the mod log, not only in debug mode): this is the only way to open the report.
        /// </summary>
        public static void Open(IReadOnlyList<TradeRunReport> history, bool firstIsPending = false)
        {
            if (IsOpen)
            {
                return;
            }
            try
            {
                ScreenBase screen = ScreenManager.TopScreen;
                if (screen == null)
                {
                    ReportOpenFailed("no top screen");
                    return;
                }

                LoadSpriteCategories();
                StopTime();

                _viewModel = new TradeReportVM(history, Close, firstIsPending);
                _layer = new GauntletLayer("AutoTraderSpeedTradeReport", LayerOrder, false);
                _screen = screen;
                _movie = _layer.LoadMovie(MovieName, _viewModel);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory(GenericPanelGameKeyCategory.CategoryId));
                // Vanilla order (e.g. ClanScreen): the layer joins the screen first, then takes focus.
                screen.AddLayer(_layer);
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
                AutoTraderHelpers.Proof("ui", "report opened runs=" + (history == null ? 0 : history.Count) + " pending=" + firstIsPending);
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("TradeReportScreen.Open", e);
                AutoTraderHelpers.PrintDebugMessage("ERROR: could not open the trade report: " + e.ToString());
                ReportOpenFailed(e.GetType().Name + ": " + e.Message);
                Cleanup();
            }
        }

        // Visible to the player and in the log whatever the debug setting is (PrintMessage always writes the log line).
        internal static void ReportOpenFailed(string reason)
        {
            AutoTraderHelpers.Proof("ui", "report open failed: " + reason);
            try
            {
                AutoTraderHelpers.PrintMessage(new TextObject(ReportTexts.OpenFailed).ToString() + " (" + reason + ")");
            }
            catch (Exception swallowed)
            {
                AutoTraderHelpers.LogError("TradeReportScreen.ReportOpenFailed", swallowed);
                // Nothing left to tell the player with.
            }
        }

        // A8: an auto-open waits here until the vanilla trade screen is gone.
        private static IReadOnlyList<TradeRunReport> _requestedHistory;
        private static Campaign _requestedCampaign;
        private static int _stableFrames;
        private static ScreenBase _stableScreen;

        // The top screen must be the same for this many frames before the window opens (the pop of the trade
        // screen and the return to the map screen need a moment).
        private const int StableFramesNeeded = 3;

        /// <summary>Asks for the window to open as soon as no trade screen is active; replaces an earlier request.</summary>
        public static void RequestOpen(IReadOnlyList<TradeRunReport> history)
        {
            _requestedHistory = history;
            _requestedCampaign = Campaign.Current;
            _stableFrames = 0;
            _stableScreen = null;
        }

        /// <summary>Drops a pending request (a new run starts).</summary>
        public static void CancelRequest()
        {
            _requestedHistory = null;
            _requestedCampaign = null;
            _stableFrames = 0;
            _stableScreen = null;
        }

        private static void TickRequest()
        {
            if (_requestedHistory == null)
            {
                return;
            }
            if (Campaign.Current == null || Campaign.Current != _requestedCampaign || Game.Current == null)
            {
                CancelRequest();
                return;
            }
            ScreenBase top = ScreenManager.TopScreen;
            if (Game.Current.GameStateManager.ActiveState is InventoryState || !(Game.Current.GameStateManager.ActiveState is MapState) || top == null)
            {
                _stableFrames = 0;
                _stableScreen = null;
                return;
            }
            if (top != _stableScreen)
            {
                _stableScreen = top;
                _stableFrames = 0;
                return;
            }
            if (++_stableFrames < StableFramesNeeded)
            {
                return;
            }
            IReadOnlyList<TradeRunReport> history = _requestedHistory;
            CancelRequest();
            Open(history);
        }

        public static void Close()
        {
            if (!IsOpen)
            {
                return;
            }
            Cleanup();
        }

        /// <summary>Per frame, from the sub module: Esc closes the window; a changed top screen closes it too.</summary>
        public static void Tick()
        {
            if (!IsOpen)
            {
                try
                {
                    TickRequest();
                }
                catch (Exception e)
                {
                    AutoTraderHelpers.LogError("TradeReportScreen.Tick", e);
                    AutoTraderHelpers.PrintDebugMessage("ERROR: trade report open request failed: " + e.ToString());
                    CancelRequest();
                }
                return;
            }
            try
            {
                if (Campaign.Current == null || ScreenManager.TopScreen != _screen || _closeRequested)
                {
                    Cleanup();
                }
                else if (_layer.Input.IsHotKeyReleased(GenericPanelGameKeyCategory.Exit))
                {
                    // The inventory layer below reads the same Exit release in its screen tick. Whether this tick runs
                    // before or after ScreenManager.Tick of the frame is not known from managed code, so the layer (and
                    // with it the input restriction that blocks the inventory) stays until the next frame, when the
                    // release is over.
                    _closeRequested = true;
                }
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("TradeReportScreen.Tick", e);
                AutoTraderHelpers.PrintDebugMessage("ERROR: trade report tick failed: " + e.ToString());
                Cleanup();
            }
        }

        // Each step on its own try, so one failure does not leave the layer or the time lock behind.
        private static void Cleanup()
        {
            GauntletLayer layer = _layer;
            ScreenBase screen = _screen;
            GauntletMovieIdentifier movie = _movie;
            TradeReportVM viewModel = _viewModel;
            if (layer != null)
            {
                AutoTraderHelpers.Proof("ui", "report closed");
            }
            _closeRequested = false;
            _layer = null;
            _screen = null;
            _movie = null;
            _viewModel = null;

            // The movie goes first: RemoveLayer finalizes the layer, which asserts "Movie was not released
            // before finalizing layer". Then lose focus, leave the screen, finalize the VM.
            Guard(() => { if (layer != null && movie != null) { layer.ReleaseMovie(movie); } });
            Guard(() => { if (layer != null) { layer.IsFocusLayer = false; ScreenManager.TryLoseFocus(layer); } });
            Guard(() => { if (layer != null && screen != null) { screen.RemoveLayer(layer); } });
            Guard(() => { if (viewModel != null) { viewModel.OnFinalize(); } });
            Guard(RestoreTime);
            // The sprite categories are shared with whichever screen is on top now; only unload them while
            // our screen still is the top one (otherwise a new screen may already draw from them). Deliberate:
            // after a screen change they stay loaded once (a small, bounded leak) rather than risk pulling
            // sprites from under the new screen.
            bool screenStillOnTop = screen != null && ScreenManager.TopScreen == screen;
            Guard(() => UnloadSpriteCategories(screenStillOnTop));
        }

        private static void Guard(Action step)
        {
            try
            {
                step();
            }
            catch (Exception e)
            {
                AutoTraderHelpers.LogError("TradeReportScreen.Guard", e);
                AutoTraderHelpers.PrintDebugMessage("ERROR: closing the trade report: " + e.ToString());
            }
        }

        private static void LoadSpriteCategories()
        {
            foreach (string name in SpriteCategoryNames)
            {
                SpriteCategory category = UIResourceManager.GetSpriteCategory(name);
                if (category != null && !category.IsLoaded)
                {
                    UIResourceManager.LoadSpriteCategory(name);
                    _loadedCategories.Add(category);
                }
            }
        }

        // Only what this window loaded is unloaded again.
        private static void UnloadSpriteCategories(bool screenStillOnTop)
        {
            if (!screenStillOnTop)
            {
                AutoTraderHelpers.PrintDebugMessage("Trade report: another screen is on top, sprite categories stay loaded");
                _loadedCategories.Clear();
                return;
            }
            foreach (SpriteCategory category in _loadedCategories)
            {
                category.Unload();
            }
            _loadedCategories.Clear();
        }

        private static void StopTime()
        {
            Campaign campaign = Campaign.Current;
            if (campaign == null)
            {
                return;
            }
            _previousTimeLock = campaign.TimeControlModeLock;
            _previousTimeMode = campaign.TimeControlMode;
            campaign.TimeControlMode = CampaignTimeControlMode.Stop;
            campaign.SetTimeControlModeLock(true);
            _timeTouched = true;
        }

        private static void RestoreTime()
        {
            if (!_timeTouched)
            {
                return;
            }
            _timeTouched = false;
            Campaign campaign = Campaign.Current;
            if (campaign == null)
            {
                return;
            }
            campaign.SetTimeControlModeLock(_previousTimeLock);
            campaign.TimeControlMode = _previousTimeMode;
        }
    }
}
