# SE2WelderHighlight

Space Engineers 2 prototype plugin. When a welder (hand welder or area welder) hits an obstruction, the blocked block and whatever is in its way are outlined in red for a few seconds.

> **Status:** untested prototype. It builds and loads, but the outlines have not been confirmed in game yet.

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust the person who gave you this zip, and back up any
save you care about first.

## Try it

1. Unzip anywhere.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
3. Load a world. Put something in the way of a projected (hologram) block, such as a loose item, your character or another ship, then weld that block. When "Obstruction Detected" appears, the blocks and items involved are outlined.

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2WelderHighlight.dll"`

## What it does

- Welding a projected block that is blocked: the projected block and every body in its way (blocks on other grids, characters, loose items) get a red outline.
- Repairing a damaged block that is blocked (hand welder): the block and whatever overlaps it get a red outline.
- Works as a guest on someone else's server: everything runs on your own PC.
- Outlines last `HighlightSeconds` (default 10). Re-welding refreshes them.

## Settings

`settings.json` next to `SE2WelderHighlight.dll` (created on first run). Edit it while the game runs; changes apply within a second.

```json
{
  "HighlightSeconds": 10,
  "ObstructingColor": "#FF2020",
  "ObstructedColor": "#FF2020",
  "ThicknessScale": 1.5,
  "Enabled": true
}
```

- `HighlightSeconds`: how long outlines stay (0.5 to 600).
- `ObstructingColor`: colour of the things in the way (`#RRGGBB` or `#RRGGBBAA`).
- `ObstructedColor`: colour of the block that could not be welded.
- `ThicknessScale`: outline thickness relative to the game's own block outline.
- `Enabled`: `false` turns the plugin off without uninstalling it.

## Keys

None. The plugin reacts to the welder on its own.

To rebind, create `keys.json` next to `SE2WelderHighlight.dll`, e.g. `{"toggle": "Keyboard::F6"}`.

## Known limits

- The area welder's *repair* obstructions are not highlighted (the game doesn't say which block it was repairing). Its *build* obstructions are.
- A projected block blocked only by another block on the same grid (an occupied grid cell, not a physics overlap) is not highlighted yet.
- Built against Space Engineers 2 4.1.1.97 (Steam). A game update can break it.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\WelderHighlight\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded" if nothing happens)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence - see
`0Harmony-LICENSE.txt`.

`SE2Core\`, the project template and the scripts it came with are from Keen Software House's
[SE2 Prototype Hub and Skill](https://github.com/KeenSoftwareHouse/Se2PrototypeHubandSkill), MIT licence - see
`SE2Core\LICENSE.txt`.

## Build from source

`run-game.ps1` builds, deploys a copy to `C:\SE2Plugins\WelderHighlight` (change with `-DeployDir`) and launches the game.
`package.ps1` makes the shareable zip in `dist\`.

### Harmony version

Plugins running in the same game can end up sharing one Harmony, so this one should match the rest.
Both scripts use the version of the SE2Online enabled in the SE2 Plugin Loader, or 2.4.2 if there is
none, and print which one they picked. If the game crashes next to another plugin, build with that
plugin's version (right-click its `0Harmony.dll` > Properties > Details):

- One build: `.\run-game.ps1 -HarmonyVersion 2.3.6` (`package.ps1` takes it too)
- Always, on this PC: `.\tools\harmony-version.ps1 -Save 2.3.6`. Undo with `-Save auto`.
- Environment variable: `$env:HarmonyVersion = "2.3.6"`
- Plain build: `dotnet build -p:HarmonyVersion=2.3.6`. Without it, `dotnet build` uses the saved
  version or 2.4.2; it does not look at SE2Online.
