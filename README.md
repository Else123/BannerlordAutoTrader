# Bannerlord AutoTrader

![AutoTraderBanner](images/AutoTraderWarsails.png)

This is the repository for the AutoTrader mod for Mount & Blade II: Bannerlord.

## Installation

Download and install the mod using:
- [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2875660601)
- [Nexusmods](https://www.nexusmods.com/mountandblade2bannerlord/mods/135)

Or build from source (see [Contributing](#contributing) below).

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

Contributions are welcome! Please see [CONTRIBUTING.md](CONTRIBUTING.md) for detailed setup instructions.

**Quick Start:**

1. Clone this repository
2. Copy `AutoTrader/paths.props.user.template` to `AutoTrader/paths.props.user`
3. Edit `paths.props.user` and set your Bannerlord installation path
4. You are ready to build!

## License

MIT License - see [LICENSE.txt](LICENSE.txt) for details.