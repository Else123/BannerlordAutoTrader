# AutoTraderSpeed

![AutoTraderSpeed banner](images/AutoTraderWarsails.png)

AutoTraderSpeed (module id `AutoTraderSpeed`, display name "AutoTrader Speed") is a fork of
[AutoTrader](https://github.com/Eskalior/BannerlordAutoTrader) by Eskalior, a mod for Mount & Blade II:
Bannerlord that trades goods, food, equipment and animals for your party. The fork keeps that base and adds
safer selling rules, a ranked buy order, mount handling that follows the game's speed rules, and War Sails
cargo weight. It is MIT licensed like the original; the original author is credited in
[LICENSE.txt](LICENSE.txt). Fork maintained by GitHub user `Else123`.

## Requirements

- Mount & Blade II: Bannerlord v1.5.7 (`SubModule.xml` depends on `Native` v1.5.7).
- Mod Configuration Menu (MCM) v5, module `Bannerlord.MBOptionScreen`. All settings live there.
- UIExtenderEx, module `Bannerlord.UIExtenderEx` (MCM needs it as well): adds the "Trade report" button to the trade screen.
  Without it everything else works, only the button is missing.
- A single-player campaign (the module is single-player only).

## What this fork adds

Each item links to its spec, which has the details and the acceptance results.

- **Quest goods protection**: goods a running quest asks for are not sold or moved to the warehouse
  ("Protect quest goods" in MCM). Quest rewards and goods you are meant to sell on are excluded.
  [SPEC-QUEST-GOODS](docs/SPEC-QUEST-GOODS.md), [SPEC-QUEST-EXCLUSIONS](docs/SPEC-QUEST-EXCLUSIONS.md).
- **No sale below purchase price** while a nearby town pays more ("Never sell below purchase price",
  with a margin setting); works in both pricing modes. [SPEC-LOSS-FLOOR](docs/SPEC-LOSS-FLOOR.md).
- **Buy order by profit per scarce resource**: purpose-driven buys (riding mounts, hardwood) come first, then
  resale goods ranked by profit per gold or per cargo weight. [SPEC-BUY-RANKING](docs/SPEC-BUY-RANKING.md).
- **Buy-back buffer**: a percentage band that stops the mod from buying livestock, spare mounts or hardwood
  in one run and selling them again in the next. Nothing is stored in the savegame.
  [SPEC-BUDGET-DAMPING](docs/SPEC-BUDGET-DAMPING.md).
- **Speed- and upgrade-aware animal trading**: keeps spare mounts for foot soldiers and for pending troop
  upgrades, and enough pack animals for the cargo. Land only; at sea it has no effect.
  [Details](AutoTrader/src/SpeedTrading/README.md), [SPEC-MOUNT-LOGIC-DOCS](docs/SPEC-MOUNT-LOGIC-DOCS.md).
- **War Sails cargo weight**: with "Cargo basis = Fleet cargo only (War Sails)" the carried weight counts
  animals by their at-sea weight. Custom profiles work as MCM presets (see below).
  [SPEC-WARSAILS-CARGO](docs/SPEC-WARSAILS-CARGO.md). Under that basis the trader buys no riding mounts or
  pack animals (at sea they only add weight); livestock is ranked and checked with its sea weight.
  [SPEC-SEA-ANIMALS](docs/SPEC-SEA-ANIMALS.md).
- **Smelt fodder stops at the need**: smeltable weapons are bought only until stock plus the hardwood the
  carried weapons would yield reaches the target. [SPEC-SMELT-FODDER-CAP](docs/SPEC-SMELT-FODDER-CAP.md).
- **Adjustable profit taking**: in the trade-rumours mode a bought good sells once it fetches the set
  percentage over its purchase price ("Take profit at", default 125 %). [SPEC-PROFIT-TAKING](docs/SPEC-PROFIT-TAKING.md).
- **Minimum resale profit**: a stack is only bought for resale if it should earn at least a floor in total
  ("Minimum resale profit": 25 gold by default, plus an optional percent of your gold that is off by default;
  the larger floor counts, 0 and 0 turn the rule off), so single cheap units no longer produce a trade report.
  Upgrading players get this rule with a 25-gold floor. [SPEC-MIN-RESALE-PROFIT](docs/SPEC-MIN-RESALE-PROFIT.md).
- **The herd stays**: livestock within the herd room is not sold for price while the trader buys livestock
  or the livestock policy is "Keep". [SPEC-HERD-KEEP](docs/SPEC-HERD-KEEP.md).
- **Trade report on demand**: after "Automatically trade wares" a chat line sums up the run; the full report
  (bought, sold, kept, with reasons) opens with the "Trade report" button of the trade screen, in any town or
  village trade screen, so the town menu keeps one entry. While the run's own trade screen is still open, the
  report already lists that run with a note that it is applied with Done (Cancel discards it). MCM group "Trade report" can open it after each run
  (off by default). [SPEC-REPORT-ON-DEMAND](docs/SPEC-REPORT-ON-DEMAND.md), [SPEC-TRADE-REPORT-UI](docs/SPEC-TRADE-REPORT-UI.md).
- **Cash floor first**: each run works out a cash floor C = wages for the "Keep wages" days plus the cost of the
  grain missing for the grain reserve (shown in the trade report summary). If your gold is still below C after the normal
  sales, goods you hold (price too low, held for a better market) are sold, smallest relative loss first, until you
  have twice C; one chat line and the report ("Sold to cover wages") say what went and what it cost. With "Restock food
  automatically" on, food ranks first below three days of food (with it off, no food is bought for the cash
  floor and food buying is as before); below twice C hardwood, smelt fodder and riding mounts wait. Switch
  the selling off with "Sell held goods when cash is short" (Pricing, on by default); the food rules follow "Restock food automatically".
  Other mods can read the figure through `AutoTrader.CashFloorApi.CurrentCashFloorGold`.
  Save note: the trade report history is now saved in a new format. Older saves load fine, and removing the mod
  stays safe, but downgrading to an earlier AutoTrader Speed version empties the trade report history.
  [SPEC-CASH-FLOOR](docs/SPEC-CASH-FLOOR.md).
- **Grain is the food basis**: the party always keeps a grain reserve of a few days ("Grain reserve (days)", Supplies,
  default 5). "Restock food automatically" buys grain, the cheapest food, up to that reserve in every gold band, and while your
  gold is comfortable tops all food up to "Keep food for (days)" (cheapest first, grain first). The reserve is a floor
  that is never undercut; grain above it is an ordinary trade good. Other food is ordinary resale, but never sold if
  that would leave the party with less than the reserve days of food. A town without grain gets one exception: a small stopgap of other
  food, cheapest first, and only up to the shortfall. The cash floor holds back the gold for the missing grain days,
  the trade report summary shows "Grain reserve (days)", and one chat line says when the reserve was bought or a
  stopgap was needed. Save note: the trade report history format changed again; older saves load fine, but
  downgrading empties the history. [SPEC-GRAIN-RESERVE](docs/SPEC-GRAIN-RESERVE.md).
- **German translation** of the MCM page and the on-screen messages (the game language selects it).
  [SPEC-LOCALIZATION-DE](docs/SPEC-LOCALIZATION-DE.md).

## Installation

This fork is not on Steam Workshop or Nexus Mods; those pages belong to the original AutoTrader. To use this
fork, build it from source:

1. Install the MSBuild toolchain with the .NET Framework 4.8 targeting pack (for example Visual Studio or
   the Visual Studio Build Tools), the game, and MCM v5 and UIExtenderEx from the Steam Workshop (the build
   references `MCMv5.dll` and `Bannerlord.UIExtenderEx.dll`, see `McmBinPath` and `UixBinPath` in
   `AutoTrader/Directory.Build.props`; both can be set in `paths.props.user`, and the build stops with a
   message when the UIExtenderEx DLL is missing).
2. Clone this repository and copy `AutoTrader/paths.props.user.template` to `AutoTrader/paths.props.user`.
   Set `BannerlordPath` to your Bannerlord install folder. Without that file the build tries a few default
   Steam library locations.
3. Build `AutoTrader/src/AutoTrader.csproj` (old-style project, platform x64) with MSBuild, for example
   `msbuild AutoTrader/src/AutoTrader.csproj /p:Configuration=Release /p:Platform=x64`.
4. The post-build step copies the module into `<game>\Modules\AutoTraderSpeed` (DLL, `SubModule.xml`,
   `ModuleData`). Enable "AutoTrader Speed" in the launcher.

Further setup notes: [CONTRIBUTING.md](CONTRIBUTING.md). To get the original mod instead:
[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2875660601),
[Nexus Mods](https://www.nexusmods.com/mountandblade2bannerlord/mods/135).

## Configuration

Open Mod Options (MCM) and pick "AutoTrader Speed". The options are
grouped as Pricing, Budget & Capacity, Goods & Equipment, Supplies, Animals, Warehouse, Diagnostics and Trade report, and
there are four built-in presets (Merchant, Warlord, Blacksmith, Minimalist). A German translation is
included.

## Custom profiles

AutoTrader does not have its own profile system; its settings live in Mod Configuration Menu (MCM).

- The active values are stored globally, not in a savegame: one file per mod under
  `%USERPROFILE%\Documents\Mount and Blade II Bannerlord\Configs\ModSettings\Global\AutoTraderSpeed\`.
  They apply to every save.
- Per-save profiles are not offered, so nothing about the settings is written into your savegames.
- AutoTrader adds no "save profile" button of its own, and MCM has none either: its Mod Options page can pick
  a preset but cannot save one. A custom profile is a small JSON file you create by hand.

To make your own profile as an MCM preset:

1. Create the folder `%USERPROFILE%\Documents\Mount and Blade II Bannerlord\Configs\ModSettings\Presets\AutoTraderSpeed_v3\`
   if it does not exist (`AutoTraderSpeed_v3` is the settings id; this is not the folder with the
   active-values file above).
2. Put a `.json` file in it, for example [`example-profile.json`](docs/examples/example-profile.json):

   ```json
   {
     "Id": "example-profile",
     "Name": "Example profile",
     "Settings": {
       "PricingMode": 1,
       "BuyThreshold": 70,
       "SellThreshold": 130,
       "ProtectQuestGoods": true
     }
   }
   ```

   Give every preset file its own `Id`; `Name` is what the dropdown shows. Under `Settings` list the options
   by their property name (the keys in the active-values file `AutoTraderSpeed_v3.json`). Numbers are written
   as numbers, on/off options as `true`/`false`, a dropdown option as the position of the entry in its list,
   counted from 0 (`"PricingMode": 1` is the second entry, "Fixed thresholds"). Options you leave out are set
   to their default when the preset is chosen, not kept as they are (MCM starts from a fresh settings object).
3. MCM reads this folder for the presets of AutoTrader Speed, so the preset should show up in the preset
   dropdown of its page in Mod Options (restart the game if it does not).

## Logging

AutoTrader writes a short log so a play session can be checked afterwards: `Documents\Mount and Blade II Bannerlord\Configs\AutoTrader.log`
(the previous session stays as `AutoTrader.previous.log`; each file is capped at 20 MB).

- **Proof log** (on by default, MCM: Diagnostics -> Proof log): one short line per trade, held good, cash floor decision, daily summary and
  click in the trade report window, plus the mod version and all MCM values at the start of each game. It contains no user name and
  does not slow trading down. Errors are always logged, whatever the switches say.
- **Debug logging** (off by default, MCM: Diagnostics -> Debug logging): the verbose trace of every filter check. It slows trading down; switch it on only to track down a problem.

The line formats are listed in [docs/SPEC-GRAIN-RESERVE.md](docs/SPEC-GRAIN-RESERVE.md#proof-log).

## Tests

Unit tests for the engine-free logic need no game install: `dotnet test tests/SpeedTradingTests/SpeedTradingTests.csproj`.
Scenarios that run inside a real campaign on a separate test rig are described in
[tests/InGame/README.md](tests/InGame/README.md). A structure review snapshot is kept in
[docs/REVIEW.md](docs/REVIEW.md).

## Contributing

Contributions are welcome! Please see [CONTRIBUTING.md](CONTRIBUTING.md) for detailed setup instructions.
The build steps are under Installation above.

## License

MIT License - see [LICENSE.txt](LICENSE.txt) for details.