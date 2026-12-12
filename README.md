# Armory Cleaner

A Dalamud plugin for FINAL FANTASY XIV that clears out old gear from your Armory Chest and inventory.

You choose an item level to keep. Armory Cleaner lists everything below it, and nothing is discarded until you review the list and confirm.

## Features

- Separate rules for the **Armory Chest** and the **inventory**, each with its own item-level limit.
- **Job filters:** only consider gear for certain jobs, or never touch gear that certain jobs can wear.
- **Slot filters:** for example, only clean rings and earrings.
- **Protected items:** item IDs that are never discarded. Add them from the scan results with one click.
- **Built-in safety checks:**
  - Skips anything used in a saved gearset.
  - Skips relic (purple) gear and soul crystals.
  - Re-checks each slot before discarding.
  - Only clicks a confirmation prompt that names the item.
  - Stops automatically in combat, duties, cutscenes and zone changes.
- The **Discard** button only works while you hold **Ctrl+Shift**.

## Usage

Type `/armorycleaner` or `/acleaner` in game, pick a tab, set your filters, click **Scan**, untick anything you want to keep, then hold Ctrl+Shift and click **Discard**.

## Building

Requirements: the .NET 10 SDK and XIVLauncher with Dalamud installed (the build uses Dalamud's dev files in `%APPDATA%\XIVLauncher\addon\Hooks\dev`).

```
dotnet build -c Release
```

The plugin is written to `ArmoryCleaner/bin/Release/ArmoryCleaner.dll`. In game, open `/xlsettings` → **Experimental**, add that full path under **Dev Plugin Locations**, then enable Armory Cleaner in `/xlplugins` → **Dev Tools**.

## Settings format

Settings are stored in Dalamud's `pluginConfigs/ArmoryCleaner.json`. Version 4 loads and upgrades settings saved by earlier versions. It also removes the duplicate protected-item entries that older versions added on every load.
