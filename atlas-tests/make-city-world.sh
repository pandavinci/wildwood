#!/bin/bash
# Makes the world that CityScenarios needs: the debug seed with Atlas Worlds, Forgotten Cities, River Bridges and Moss On Slabs.
# Atlas (the test framework) can't make it by itself, because Atlas Worlds opens its map page for every new
# world that is not on a dedicated server. So this starts a dedicated server once and stops it when it is ready.
# Wildwood is left out, because the few chunks around the spawn are generated here already.
# Run it again when the version of one of the mods changes.
set -eu

project=$(cd "$(dirname "$0")/.." && pwd)
server=${VINTAGE_STORY:?Set VINTAGE_STORY to the folder of the game}
if pgrep -f 'VintagestoryServer|testhost' > /dev/null; then
    echo "Another server is already running."
    exit 1
fi

data=$(mktemp -d)
mkdir "$data/Mods"
cp "$project/testmods/AtlasWorlds_0.25.0.zip" \
    "$project/../atlas/data/Mods/BetterRuinsv0.6.6.zip" \
    "$project/../forgotten-cities/forgottencities-0.8.0.zip" \
    "$project/../river-bridges/riverbridges-0.2.0.zip" \
    "$project/../atlas/data/Mods/placeonslabs_1.2.0.zip" \
    "$project/../atlas/data/Mods/terrainslabs_1.0.17.zip" \
    "$project/../moss-on-slabs/mossonslabs-0.1.2.zip" \
    "$data/Mods/"

settings='{ "Port": 42499, "AdvertiseServer": false, "WorldConfig": {
  "Seed": "319151634", "WorldName": "cities", "PlayStyle": "surviveandbuild", "WorldType": "standard",
  "SaveFileLocation": "'"$data"'/Saves/cities.vcdbs",
  "WorldConfiguration": { "atlasCode": "atlas1;seed=319151634;continents=220;islands=200;meteors=300;peaks=130;biomes=400;band=50000;height=512;size=102400;sx=864;sz=6624" }
} }'

mkfifo "$data/console"
cd "$server"
dotnet VintagestoryServer.dll --dataPath "$data" --ip 127.0.0.1 --withconfig "$settings" < "$data/console" > "$data/output.txt" 2>&1 &
pid=$!
exec 3> "$data/console"

# Wait up to 10 minutes.
for _ in $(seq 300); do
    if ! kill -0 "$pid" 2> /dev/null || grep -q 'now running' "$data/output.txt"; then
        break
    fi
    sleep 2
done

if ! grep -q 'now running' "$data/output.txt"; then
    kill "$pid" 2> /dev/null || true
    echo "The server did not get ready. See $data/output.txt"
    exit 1
fi

echo '/stop' >&3
wait "$pid" || true
if ! grep -q 'Atlas: world set up from the map: atlas1;' "$data/output.txt" "$data"/Logs/server-main.log; then
    echo "Atlas Worlds did not use the debug seed. See $data"
    exit 1
fi

mkdir -p "$project/testmods"
cp "$data/Saves/cities.vcdbs" "$project/testmods/cities.vcdbs"
rm -r "$data"
echo "Done: $project/testmods/cities.vcdbs"
