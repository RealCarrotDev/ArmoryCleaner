# Armory Cleaner

A Dalamud plugin for FINAL FANTASY XIV that clears out old gear from your Armory Chest and inventory.

You choose an item level to keep. Armory Cleaner lists the gear below it that isn't in any of your gearsets. Nothing is discarded automatically: each discard opens the game's own confirmation, and you press Yes yourself.

## Features

- **Clean-up view:** gear in the **Armory Chest** or the **inventory** that is in no gearset and below your item level. Each location has its own limit.
- **Browse view:** every piece of gear in that location, and why each is kept.
- **Job filter:** checkboxes grouped by role, base classes included.
- **Columns:** item, level, item level, slot, jobs, location, Protect and Discard.
- **Protected items:** one click keeps an item off the discard list for good.
- **Safety:**
  - Gearset items, relic (purple) gear and soul crystals are always kept.
  - Each slot is re-checked before the game is asked to discard.
  - Discarding is refused in combat, duties, cutscenes and zone changes.

## Usage

Type `/armorycleaner` or `/acleaner` in game. Set your item level, click **Scan armory**, then use **Discard next item** or a row's **Discard** button. Confirm in the game's prompt.
## Building

Requirements: the .NET 10 SDK and XIVLauncher with Dalamud installed (the build uses Dalamud's dev files in `%APPDATA%\XIVLauncher\addon\Hooks\dev`).

```
dotnet build -c Release
```

The plugin is written to `ArmoryCleaner/bin/Release/ArmoryCleaner.dll`. In game, open `/xlsettings` → **Experimental**, add that full path under **Dev Plugin Locations**, then enable Armory Cleaner in `/xlplugins` → **Dev Tools**.

## Settings format

Settings are stored in Dalamud's `pluginConfigs/ArmoryCleaner.json`. Version 4 loads and upgrades settings saved by earlier versions. It also removes the duplicate protected-item entries that older versions added on every load.
