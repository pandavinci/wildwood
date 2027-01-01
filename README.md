# Wildwood

Wildwood makes forests and waters look old, overgrown and a little magical, with mossy boulders, fallen giants, wild ponds and forgotten standing stones. Its aim is to enhance and celebrate nature.

- **Version:** 0.12.1
- **Game:** Vintage Story 1.22.0 or newer, tested on 1.22.8
- **Side:** server only. Players who join don't need to install anything. In single player, install it as usual.
- **Land:** it only changes newly generated land. Existing land stays as it is.

Everything is made from blocks of the base game.

## Dependencies

Only the base game, with its normal survival content. Wildwood needs no other mod.

## Optional integrations

Wildwood notices these mods on its own. Without them, everything else works the same.

| Mod | What happens with it |
| --- | --- |
| Fireflies | Swarms gather at magical places at night, when it is 10 °C or warmer and a player is near: up to 4 at a colossal monolith, 3 at a magical pond, and sometimes 1 at a small monolith or giant stump. Fireflies is a separate mod by another author and is not included. Get it at https://mods.vintagestory.at/fireflies |
| Terrain Slabs | Its half blocks soften the edges of bumps, large boulders and fallen logs. New ponds avoid places where it would cut open the bank. |
| Moss On Slabs | Moss also grows on half blocks. Without this mod, half blocks in a moss carpet are grassy instead. |
| Forgotten Cities | Inside cities there are no rock walls, giant stumps or colossal monoliths, and only a quarter of the logs across rivers and ravines. In cities and fields there are no dens or new ponds, only a few boulders are left, and the water is not decorated. |
| River Bridges | No log lies across water or a ravine within 15 blocks of a bridge that people built. The water beside a bridge is not decorated either. |

**Tested together:**
- Wildwood 0.12.1 with Atlas Worlds 0.25.0, Better Ruins 0.6.6, Forgotten Cities 0.8.0, River Bridges 0.2.0, Terrain Slabs 1.0.17, Place On Slabs 1.2.0 and Moss On Slabs 0.1.2, on a test server, without warnings about Wildwood
- Wildwood 0.11.0 with Fireflies 2.0, on a test server

## Features

Most things appear in forests with enough rain. Houses, ruins and story places are left alone. The same world seed and settings give the same places.

### Forest floor and rocks

- Low bumps in the ground of forests.
- Moss carpets in the shade, with mushrooms that suit the climate. Conifer forests get large carpets, leafy forests only small patches.
- Groves, about 15% of the area, with more of everything.
- Mossy boulders of the local rock, half buried, with ferns and flowers around them.
- Rare rock walls to climb, up to 14 blocks high.

### Fallen wood and stumps

- Fallen logs, most of them with a stump nearby. About a third were torn out with their roots.
- Stumps with roots, dead standing trunks and rotten logs.
- Fallen logs across rivers and ravines that you can walk over.
- An axe cuts a whole normal stump with its roots at once, like a tree.

### Giant stumps and hollow trunks

- **Giant stump:** the dead trunk of a giant tree, about 15 blocks wide, hollow and open to the sky. A crack in the side lets you in, and there is room for a home. At most one per 1536 x 1536 blocks, and by default only about half of the possible places are used.
- **Giant hollow trunk:** a fallen giant, 25 to 38 blocks long. You can walk through it, over a floor of ridges, crumbled wood, mushrooms and ferns. About as rare as giant stumps, and sometimes beside one. By default, about half of the possible places are used here too.
- **Medium hollow trunk:** 10 to 16 blocks long and more common.
- An axe takes these apart one block at a time.

### Water

- All fresh water gets mossy stones, low flat rocks, branches, lilies, reeds, ferns and flowers, also outside of forests. Each pond has its own character, for example stony, woody or full of lilies.
- Most stones are sunk into the bottom. About 1 in 8 has a flat top to step on.
- Narrow rivers and creeks stay open: no stumps, and only now and then a branch. Wide rivers, ponds and lakes also have sunken logs and flooded stumps.
- A ravine that is wider at the bottom sometimes catches a pile of branches and logs.
- New small forest ponds, 6 to 12 blocks across. Their water never flows out.

### Magical ponds

About 900 blocks apart, overgrown, with mossy boulders in and around the water. Each has something special to discover. Take your time, and look closely.

### Monoliths

- **Small monoliths:** mossy standing stones, about 4 to 18 blocks high. About half carry a small bent pine. At most one per 1120 x 1120 blocks.
- **Colossal monoliths:** 18 to 32 blocks high with a broad foot, mossy roots around it, and a pond, a creek or an ancient tree beside it. At most one per 10240 x 10240 blocks, and by default only about half of the possible places are used.
- All stones of an area, about 4000 blocks wide, have similar shapes.

### Animal dens

Burrows, wolf dens and bear dens, dug into the ground. They are untidy, with thrown-out earth, hanging roots, a bed of dry grass and some bones. Moss only grows on them in a forest. They have no animals and no extra loot. Burrows are common, bear dens rare.

### Drops

- Wildwood's chiselled boulders and monoliths drop loose stones.
- Chiselled roots, stumps and hollow trunks drop normal logs. The thin branches in the water drop sticks.
- The dug earth of a den drops normal soil.
- Chiselled blocks made by players are not changed.

## Commands

You need the privilege `controlserver`.

| Command | Finds the nearest |
| --- | --- |
| `/wildwood locate monolith` | small monolith |
| `/wildwood locate colossal` | colossal monolith |
| `/wildwood locate stump` | giant stump |
| `/wildwood locate den` | animal den |
| `/wildwood locate pond` | forest pond made by Wildwood |
| `/wildwood locate magicpond` | magical pond |
| `/wildwood locate trunk` | hollow trunk of either size |
| `/wildwood locate gianttrunk` | giant hollow trunk |

The answer has the distance, the position and a `/tp` command. **A search can generate new land**, so it may take some minutes, and the save file grows. Only one search runs at a time. In the server console, it starts from the world spawn, and the answer is in the server log.

## Settings

The file is `ModConfig/wildwood.json` in the game's data folder. Wildwood creates it at the first start. An update adds new settings and keeps your values. Restart the game or server after a change. It affects only land that is generated afterwards.

**Before you create a world to play in, make sure that `FrequentColossalMonolithsForTesting` is `false`.**

Turn things on or off:

| Setting | Default | Meaning |
| --- | --- | --- |
| `RollingGround` | `true` | Low bumps in the ground of forests |
| `MossCarpets` | `true` | Moss carpets with their mushrooms. Moss around boulders and monoliths stays. |
| `RockWalls` | `true` | Large rock walls |
| `SmallMonoliths` | `true` | Small monoliths |
| `ColossalMonoliths` | `true` | Colossal monoliths |
| `GiantStumps` | `true` | Giant stumps |
| `HollowTrunks` | `true` | Giant and medium hollow trunks |
| `AnimalDens` | `true` | Burrows, wolf dens and bear dens |
| `ForestPonds` | `true` | New small ponds |
| `CreekBanks` | `true` | Stones, wood and plants in and around all fresh water |
| `MagicalPlaces` | `true` | Magical ponds, and the water, ancient trees, roots and plants around colossal monoliths |
| `Fireflies` | `true` | Fireflies at magical places. Needs the mod Fireflies. |
| `LogsAcrossRivers` | `true` | Logs across any water |
| `LogsAcrossRavines` | `true` | Logs across ravines |
| `FrequentColossalMonolithsForTesting` | `false` | Only for testing: about one colossal monolith per 1000 x 1000 blocks. Ignores `ShareOfColossalMonoliths`. |

**Amounts** say how many of a thing Wildwood tries to place, compared with normal:

- `0` places none.
- `1` is the normal amount.
- Numbers below 1 give fewer, and numbers above 1 give more. `0.5` is about half as many, and `2` about twice as many.
- `5` is the maximum. A larger number counts as 5, and one below 0 counts as 0.

For example, `"StumpAmount": 0.5` gives about half as many normal stumps, and `"BoulderAmount": 2` about twice as many boulders. It can be fewer than that, because each thing still needs a place that fits. More things also make new land a little slower to generate.

| Setting | Default | Meaning |
| --- | --- | --- |
| `BoulderAmount` | `1` | Boulders, also at the water |
| `FallenLogAmount` | `1` | Fallen logs |
| `StumpAmount` | `1` | Normal stumps |
| `DeadTrunkAmount` | `1` | Standing dead trunks |
| `RottenLogAmount` | `1` | Rotten logs |
| `LogAcrossRiverAmount` | `1` | Logs across rivers |
| `LogAcrossStillWaterAmount` | `1` | Logs across ponds and creeks, which are very rare |
| `SunkenWoodAmount` | `1` | Branches, logs and flooded stumps in the water |

**Shares** say which part of the things gets something, or is placed at all: `0` is none of them, `0.5` is half, and `1` is all.

| Setting | Default | Meaning |
| --- | --- | --- |
| `ShareOfFallenLogsWithRoots` | `0.35` | Fallen logs that were torn out with their roots |
| `ShareOfBouldersWithMoss` | `1` | Boulders with moss on the rock |
| `ShareOfBouldersWithMossyGround` | `0.3333` | Boulders in open land with moss on the ground around them |
| `ShareOfBouldersWithMushrooms` | `0.1666` | Boulders with a group of mushrooms |
| `ShareOfSmallMonolithsWithTree` | `0.5` | Small monoliths with a little tree |
| `ShareOfGiantStumps` | `0.5` | Possible places for giant stumps that are used |
| `ShareOfGiantTrunks` | `0.5` | The same for giant hollow trunks. Medium ones don't change. |
| `ShareOfColossalMonoliths` | `0.5` | The same for colossal monoliths |

## Installation

1. Close the game or stop the server.
2. Put `wildwood-0.12.1.zip` into the `Mods` folder of the game's data folder. Don't unpack it.
3. Remove older Wildwood zips from that folder.
4. Start the game or server and explore new land.

**SHA-256 of `wildwood-0.12.1.zip`:**

```
41a818dc04bcdab6c997f101dbeca57c158532b0023fca355244e8b348769c1b
```

To check that your file is the original, compare this with the output of `sha256sum wildwood-0.12.1.zip` on Linux, or `Get-FileHash wildwood-0.12.1.zip` in Windows PowerShell. Upper and lower case don't matter.

## Reporting a problem

Open an issue in this repository, or write a comment on the page of the mod. Tell me what happened and what you expected. The rest helps me to find it, so add what you can:

- **Versions:** of the game and of Wildwood.
- **Other mods:** the list is in `server-main.log`, after "Mods, sorted by dependency".
- **Position:** the game shows it in its coordinate overlay (`Ctrl+V` by default, or "Coordinate overlay" in the settings).
- **World seed:** in `server-main.log`, after "Using world seed".
- **World settings:** what you changed when you created the world, for example the world size or the climate.
- **Settings of Wildwood:** the file `ModConfig/wildwood.json`.
- **Logs:** `server-main.log`, and for crashes and things that look wrong also `client-main.log`. Both are in the `Logs` folder of the game's data folder. The game starts new logs each time, so copy them before you start it again. Logs can contain player names and the address of a server. Remove what you don't want to share.
- **A screenshot,** if there is something to see.

With the seed, the settings and the position, I can often look at the same place myself.

## Building from source

You need the .NET 10 SDK and the files of the game. `VINTAGE_STORY` must be the folder of the game, the one with `VintagestoryAPI.dll`.

```
VINTAGE_STORY=/path/to/game dotnet build mod -c Release
zip -j wildwood-0.12.1.zip mod/modinfo.json mod/bin/Release/Wildwood.dll LICENSE
```

Tests that don't start the game (about 4 minutes):

```
dotnet run --project tests -c Release
```

Tested automatically with [Atlas](https://github.com/Pixnop/Atlas).

To run these tests, close the game first:

```
VINTAGE_STORY=/path/to/game dotnet test atlas-tests -c Release --filter WorldScenarios
VINTAGE_STORY=/path/to/game dotnet test atlas-tests -c Release --filter FireflyScenarios
```

The second one needs `Fireflies-2.0.zip` in `testmods/`, and is skipped without it. The tests in `CityScenarios` need several other mods and a world from `atlas-tests/make-city-world.sh`, and are skipped without them.

## Known limits

- Some areas have no colossal monolith or giant stump, because the forest or the ground does not fit.
- A colossal monolith is not placed where the world has fewer than 77 free blocks above the ground.
- If you dig away everything around a whole block of rock, it drops as a block, like every rock in the game.
- Rocks from before version 0.8.0 don't drop loose stones, and roots from before 0.3.2 don't drop logs.
- Mushrooms don't grow back after picking.
- Logs across rivers may block boats.

## Licence

Copyright (C) 2026 maneater_buddha

Wildwood is free software under the GNU Affero General Public License, version 3. The full text is in [LICENSE](LICENSE).

You may use, change and share it. If you share a **changed version**, or run one on a server for others, you must offer them its source code under the same licence.
