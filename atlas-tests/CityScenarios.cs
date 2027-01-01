using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Atlas.XUnit;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Xunit.Abstractions;

namespace Wildwood.AtlasTests;

/// <summary>
/// Tests Wildwood together with Forgotten Cities, River Bridges and Moss On Slabs on the debug seed of Atlas Worlds.
/// make-city-world.sh must have made the world first. All paths start at the folder of the built test.
/// </summary>
[AtlasWorld(
    SaveFile = Project + "testmods/cities.vcdbs",
    Mods = new[]
    {
        Project + "testmods/AtlasWorlds_0.25.0.zip",
        Project + "../atlas/data/Mods/BetterRuinsv0.6.6.zip",
        Project + "../forgotten-cities/forgottencities-0.8.0.zip",
        Project + "../river-bridges/riverbridges-0.2.0.zip",
        Project + "../atlas/data/Mods/placeonslabs_1.2.0.zip",
        Project + "../atlas/data/Mods/terrainslabs_1.0.17.zip",
        Project + "../moss-on-slabs/mossonslabs-0.1.2.zip",
    })]
public class CityScenarios : WildwoodScenarioBase
{
    private const string Project = "../../../../";

#if CITY_FILES_MISSING
    private const string? SkipReason = "The world or one of the mods is missing. Run atlas-tests/make-city-world.sh, and compare the file names in AtlasTrial.csproj.";
#else
    private const string? SkipReason = null;
#endif

    // The first city is near the spawn. It is about 500 blocks wide.
    private const int LargestDistance = 3000;
    private const int SearchStep = 32;

    // Monasteries also count as a city. Only places this close to the middle of all places are used, so that
    // a monastery far away does not make the area huge.
    private const int LargestCityRadius = 480;

    // Around the city the test also loads this many chunks of fields and wild land.
    private const int ChunksAround = 4;

    public CityScenarios(ITestOutputHelper output)
        : base(output)
    {
    }

    [AtlasScenario(Skip = SkipReason, TimeoutMs = 2_400_000)]
    public async Task Wildwood_respects_a_city_and_its_bridges()
    {
        const int chunkSize = GlobalConstants.ChunkSize;

        // The game has its own type with the same name, and Wildwood would not recognise that one.
        System.Func<int, int, int> getLandUse = Assert.IsType<System.Func<int, int, int>>(World.Api.ObjectCache["forgottencities:landuse"]);
        System.Func<int, int, int, bool> isNearBridge = Assert.IsType<System.Func<int, int, int, bool>>(World.Api.ObjectCache["riverbridges:near"]);

        List<(int X, int Z)> cityPlaces = new List<(int X, int Z)>();
        for (int x = World.Spawn.X - LargestDistance; x <= World.Spawn.X + LargestDistance; x += SearchStep)
        {
            for (int z = World.Spawn.Z - LargestDistance; z <= World.Spawn.Z + LargestDistance; z += SearchStep)
            {
                if (getLandUse(x, z) == HumanTraces.City)
                {
                    cityPlaces.Add((x, z));
                }
            }
        }

        Assert.True(cityPlaces.Count > 0, "There is no city near the spawn.");

        // The city has far more places than a monastery, so the median lies in the city.
        int middleX = cityPlaces.Select(place => place.X).Order().ElementAt(cityPlaces.Count / 2);
        int middleZ = cityPlaces.Select(place => place.Z).Order().ElementAt(cityPlaces.Count / 2);
        cityPlaces.RemoveAll(place => Math.Abs(place.X - middleX) > LargestCityRadius || Math.Abs(place.Z - middleZ) > LargestCityRadius);
        int firstChunkX = cityPlaces.Min(place => place.X) / chunkSize - ChunksAround;
        int firstChunkZ = cityPlaces.Min(place => place.Z) / chunkSize - ChunksAround;
        int lastChunkX = cityPlaces.Max(place => place.X) / chunkSize + ChunksAround;
        int lastChunkZ = cityPlaces.Max(place => place.Z) / chunkSize + ChunksAround;

        // Wildwood notes its boulders in each chunk and deletes the notes one pass later. This step runs
        // after Wildwood in the same pass, so it can still count them.
        int[] columnsByLandUse = new int[3];
        int[] boulderColumnsByLandUse = new int[3];
        World.Api.Event.ChunkColumnGeneration(
            request =>
            {
                IMapChunk mapChunk = request.Chunks[0].MapChunk;
                RockNotes notes = RockNotes.TakeFrom(mapChunk);
                notes.Save(mapChunk);
                HashSet<int> boulderColumns = notes.Columns.Where(column => !column.IsWall).Select(column => column.ColumnIndex).ToHashSet();
                lock (columnsByLandUse)
                {
                    for (int column = 0; column < chunkSize * chunkSize; column++)
                    {
                        int landUse = getLandUse(request.ChunkX * chunkSize + column % chunkSize, request.ChunkZ * chunkSize + column / chunkSize);
                        columnsByLandUse[landUse]++;
                        boulderColumnsByLandUse[landUse] += boulderColumns.Contains(column) ? 1 : 0;
                    }
                }
            },
            EnumWorldGenPass.TerrainFeatures,
            "standard");

        await LoadLand(firstChunkX, firstChunkZ, lastChunkX, lastChunkZ);

        // This only shows the numbers. Fields have fewer rocks than forests anyway, so they prove nothing.
        lock (columnsByLandUse)
        {
            for (int landUse = 0; landUse < columnsByLandUse.Length; landUse++)
            {
                output.WriteLine(
                    "{0}: {1} columns, {2} of them with a boulder ({3:F2} per 1000).",
                    new[] { "Wilderness", "City", "Farmland" }[landUse],
                    columnsByLandUse[landUse],
                    boulderColumnsByLandUse[landUse],
                    1000.0 * boulderColumnsByLandUse[landUse] / Math.Max(1, columnsByLandUse[landUse]));
            }
        }

        int bridgeParts = 0;
        List<Cuboidi> giants = new List<Cuboidi>();
        BlockPos from = new BlockPos(firstChunkX * chunkSize, 0, firstChunkZ * chunkSize, 0);
        BlockPos to = new BlockPos((lastChunkX + 1) * chunkSize, World.Api.WorldManager.MapSizeY, (lastChunkZ + 1) * chunkSize, 0);
        World.Api.World.BlockAccessor.WalkStructures(from, to, structure =>
        {
            bridgeParts += structure.Code == "riverbridges:bridge" ? 1 : 0;
            if (GiantKind.IsStructure(structure.Code))
            {
                giants.Add(structure.Location);
            }
        });

        // Wildwood remembers one column of each log bridge. The rest of the log is not checked here.
        (int X, int Z)[] logBridges = GetLogBridges("riverBridges").Concat(GetLogBridges("ravineBridges")).ToArray();
        output.WriteLine(
            "City with its middle at {0}, {1}. Parts of bridges: {2}. Log bridges: {3}, {4} of them in the city. Giant things: {5}.",
            (from.X + to.X) / 2, (from.Z + to.Z) / 2, bridgeParts, logBridges.Length,
            logBridges.Count(log => getLandUse(log.X, log.Z) == HumanTraces.City), giants.Count);

        // This only shows the numbers. Terrain Slabs decides where half blocks lie.
        int halfBlocks = 0;
        int mossyHalfBlocks = 0;
        BlockPos position = new BlockPos(0);
        for (int x = from.X; x < to.X; x++)
        {
            for (int z = from.Z; z < to.Z; z++)
            {
                position.Set(x, 0, z);
                position.Y = World.Api.World.BlockAccessor.GetTerrainMapheightAt(position);

                // The height map may stop at the full block below a half block.
                for (int step = 0; step < 2; step++, position.Y++)
                {
                    if (World.Api.World.BlockAccessor.GetBlock(position).Code?.Domain == "terrainslabs")
                    {
                        halfBlocks++;
                        Dictionary<int, Block>? decors = World.Api.World.BlockAccessor.GetSubDecors(position);
                        mossyHalfBlocks += decors?.Values.Any(decor => decor?.Code?.Path.StartsWith("mosslayer") == true) == true ? 1 : 0;
                    }
                }
            }
        }

        output.WriteLine("Half blocks on the ground: {0}, {1} of them with moss.", halfBlocks, mossyHalfBlocks);

        Assert.All(giants, area => Assert.NotEqual(HumanTraces.City, getLandUse(area.CenterX, area.CenterZ)));
        Assert.All(logBridges, log => Assert.False(isNearBridge(log.X, log.Z, HumanTraces.DistanceToBridges), $"The log at {log.X}, {log.Z} is too close to a bridge."));
        CheckLog();
    }

    private (int X, int Z)[] GetLogBridges(string fieldName)
    {
        FallenWoodModSystem fallenWood = World.Api.ModLoader.GetModSystem<FallenWoodModSystem>();
        object memory = GetPrivateField(fallenWood, fieldName);
        return ((Queue<(int X, int Z)>)GetPrivateField(memory, "bridges")).ToArray();
    }

    private static object GetPrivateField(object owner, string name)
    {
        FieldInfo? field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.True(field != null, $"{owner.GetType().Name} has no field '{name}' any more.");
        return field!.GetValue(owner)!;
    }
}
