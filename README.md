<p align="center">
  <img src="icon.png" alt="Tireless Navigation icon" width="160">
</p>

# Tireless Navigation

Tireless Navigation is a [Dalamud](https://github.com/goatcorp/Dalamud) plugin for Final Fantasy XIV. It is based on [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm), made by [Knightmore](https://github.com/Knightmore) for [Puni.sh](https://puni.sh/). It exists so that the quest plugin [Tireless](https://github.com/Droxous/FFXIV-ADDON) can run for hours without the character staying stuck.

Please report problems with this fork here, not to Knightmore or Puni.sh.

## What this fork changes

- It notices when the character is trying to move but gets nowhere, walks back along the path it came from and plans a route around that spot.
- It keeps up to 1 yalm of space at corners and pillars, goes through the middle of doors, and checks walking routes against the loaded collision.
- It remembers places where the character got stuck and jumps that failed, also after a restart, and avoids them while there is another way. Clear them under Settings > Navigation > Movement.
- It records the last 50 times that the character got stuck or a jump failed, with the planned and the walked path and what was tried. Copy them as text under Settings > Navigation > Movement. The text has no character or account data.
- It keeps away from enemies that attacked the character on their own before, while the detour is short.
- It measures how long teleports, the aethernet and zone changes take, and prefers jumps that worked before.
- `/tln testdrive` sends the character to random places in the zone and writes a report about what went wrong.
- It has its own name, commands and settings. It does not read or change the settings of MappingTheRealm.
- It warns you if the original is running too.
- It has its own look: every page in one list on the left, and your route as a line with its stops at the top of the window and in the status bar. The other themes and your own colours are still there.

Everything else works as in MappingTheRealm: local navigation on foot, mounted and flying, world travel, housing, map tools, exploration, fishing and quest guidance. Every `MappingTheRealm.*` IPC name, signature and failure code is unchanged, because other plugins depend on them.

## Installation

1. Type `/xlsettings` in the game and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this address, click **+**, then save:
   `https://github.com/Droxous/FFXIV-NAV/releases/latest/download/repo.json`
3. Type `/xlplugins`, disable **MappingTheRealm** if you have it, then search for **Tireless Navigation** and install it.

If you loaded it as a development plugin before, remove that one first.

Do not run it together with MappingTheRealm: both answer the same calls from other plugins. If you did, disable MappingTheRealm. Consider disabling vnavmesh too.

Zone data is built again on the first visit. To skip that, copy `pluginConfigs/MappingTheRealm/Navigation/meshcache` to `pluginConfigs/TirelessNavigation/Navigation/meshcache` while the game is closed.

## Quick start

1. Enter `/tln` to open the main window. The setup wizard opens on first installation.
2. Let it build navigation data for the current zone. The first build of a zone can take a while. Later visits use the cache.
3. Place a map flag and enter `/tln flag` to travel there.
4. Enter `/tln stop` to cancel at any time.

## Commands

| Command | Action |
| --- | --- |
| `/tln`, `/tirelessnavigation` | Open or close the main window |
| `/tln find [text]` | Search destinations and saved addresses |
| `/tln flag` | Travel to the map flag |
| `/tln address <number>` | Travel to a saved address |
| `/tln interactable <base ID>` | Travel into interaction range of the nearest NPC or object with this base ID |
| `/tln <district> <ward> [plot]` | Travel to a housing ward or plot |
| `/tln <world>` | Request a World Visit |
| `/tln travelplan <territory> [X Y Z]` | Preview a route without moving |
| `/tln movetarget`, `/tln flytarget` | Walk or fly to the current target |
| `/tln moveflag`, `/tln flyflag` | Walk or fly to the map flag in the current zone |
| `/tln stop` | Stop travel and local movement |

## For plugin developers

Copy [`MappingTheRealmIpc.cs`](IPC/MappingTheRealmIpc.cs) and [`MovementOptions.cs`](IPC/MovementOptions.cs) into your plugin. The client depends only on Dalamud.

```csharp
var navigator = new MappingTheRealmIpc(pluginInterface);

if (navigator.IsAvailable)
    await navigator.PathToAsync(territoryId, position, cancellationToken);
```

## Building from source

You need Windows, the .NET 10 SDK and the Dalamud API 15 development files. Set `DALAMUD_HOME` if they are not in the default XIVLauncher folder.

```powershell
dotnet build MappingTheRealm/MappingTheRealm.csproj -c Release -p:Platform=x64
```

Load `MappingTheRealm/bin/x64/Release/TirelessNavigation.dll` as a development plugin. A rebuild can reload the plugin in a running game.

The tests need neither Windows nor the game:

```powershell
dotnet test MappingTheRealm.Tests -c Release
```

### Taking over fixes from the original

Every Monday a workflow looks for new changes in the original and lists them in an issue here. `tools/upstream-merged.txt` says how far it is merged.

The original repository uses SHA-256 object ids, which Git cannot fetch into this one. This script converts its history into a local `upstream` branch:

```bash
tools/sync-upstream.sh
git merge upstream
```

### Repository layout

| Path | Contents |
| --- | --- |
| `MappingTheRealm/` | Dalamud plugin: interface, movement, flight navigation and game integration |
| `MappingTheRealm.Core/` | Ground mesh, path search and jump generation, independent of the game |
| `MappingTheRealm.WorldTravel/` | Travel graph and bundled travel data |
| `MappingTheRealm.Tests/` | Tests that run without the game |
| `IPC/` | Client files for other plugins |
| `tools/` | Scripts that look for changes in the original and fetch them |

## Reporting a problem

Open **Travel > Overview** and choose **Save diagnostic report**. The plugin saves a local JSON file and sends nothing. Review the file, then attach it to your report with the plugin version, the zone and what you expected to happen.

## Credits

Tireless Navigation is based on [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) by Knightmore, who wrote nearly all of this code. MappingTheRealm began as a fork of [vnavmesh](https://github.com/awgil/ffxiv_navmesh) by Andrew Gilewsky (awgil) and its contributors. It has since been mostly rewritten, with many additional features. Thanks to Andrew for laying the foundation of navigation in this game.

The window uses the font [Barlow](https://github.com/jpt/barlow) by The Barlow Project Authors, under the [SIL Open Font License](MappingTheRealm/Fonts/Barlow-OFL.txt).

## License

Tireless Navigation and MappingTheRealm are licensed under the [GNU AGPL v3.0](LICENSE).

Tireless Navigation is an unofficial project and is not affiliated with Square Enix.
