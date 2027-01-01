using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// Digs rare, small ponds of still water in damp and nearly level forest. They come before all other
/// props and before the trees, so everything later sees them as water, like the ponds of the game.
/// Some of them become magical ponds. MagicalPondModSystem puts stones and an old tree there.
/// </summary>
public class PondModSystem : ModSystem
{
    // One in this many chunks of forest looks for a place, and tries so many spots.
    private const int OneInChunks = 45;
    private const int Attempts = 12;

    // Magical ponds are rare, so their chunks try harder. And they are larger than most others.
    private const int MagicalAttempts = 80;
    private const double SmallestMagicalRadius = 4.4;

    // See MonolithSites.GetRandomNumber.
    private const int PondQuestion = 700;

    private const float LowestRainfall = 0.45f;
    private const float LowestForestDensity = 0.4f;

    // No pond this close to other water, or a thin wall of earth would stand between them.
    private const int DistanceToWater = 2;
    private const int DistanceToChunkEdge = PondShape.Reach + DistanceToWater;

    /// <summary>The middle and the water height of the pond, saved with its chunk.</summary>
    public const string NoteKey = "wildwood-pond";

    /// <summary>The same once more, if it is a magical pond.</summary>
    public const string MagicalNoteKey = "wildwood-magicpond";

    /// <summary>What is special about the magical pond, see PondFeatures. Older ponds have no such note.</summary>
    public const string FeaturesNoteKey = "wildwood-magicpond-features";

    private ICoreServerAPI serverApi = null!;
    private WildwoodConfig config = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private PondDigger digger = null!;
    private LCGRandom random = null!;
    private bool hasLoggedError;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // After the structures and ponds of the game, before ForestGroundModSystem (0.6).
    public override double ExecuteOrder()
    {
        return 0.58;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        if (!config.ForestPonds && !config.MagicalPlaces)
        {
            return;
        }

        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.TerrainFeatures, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 58001);
        digger = new PondDigger(blockAccessor, forestWorld);
    }

    /// <summary>True if this chunk looks for a place for a pond.</summary>
    public static bool IsCandidate(long worldSeed, int chunkX, int chunkZ)
    {
        return MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, PondQuestion) % OneInChunks == 0;
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        long worldSeed = serverApi.WorldManager.Seed;
        bool isMagical = config.MagicalPlaces && MagicalPondSites.IsCandidate(worldSeed, request.ChunkX, request.ChunkZ);
        bool isNormal = config.ForestPonds && IsCandidate(worldSeed, request.ChunkX, request.ChunkZ);
        if (forestWorld == null || !digger.IsReady || (!isMagical && !isNormal))
        {
            return;
        }

        try
        {
            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            bool hasPond = isMagical && TryDig(forestWorld, mapChunk, request.ChunkX, request.ChunkZ, isMagical: true);
            if (!hasPond && isNormal)
            {
                TryDig(forestWorld, mapChunk, request.ChunkX, request.ChunkZ, isMagical: false);
            }
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Digging a pond failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private bool TryDig(ForestWorld world, IMapChunk mapChunk, int chunkX, int chunkZ, bool isMagical)
    {
        if (serverApi.ModLoader.GetModSystem<GiantSiteModSystem>().IsReserved(mapChunk, chunkX, chunkZ))
        {
            return false;
        }

        blockAccessor.BeginColumn();
        random.InitPositionSeed(chunkX, chunkZ);
        world.LoadNearbyStructures(chunkX, chunkZ, 0, ignoreGiants: true);
        for (int attempt = 0; attempt < (isMagical ? MagicalAttempts : Attempts); attempt++)
        {
            int freeRange = ForestWorld.ChunkSize - 2 * DistanceToChunkEdge;
            int x = chunkX * ForestWorld.ChunkSize + DistanceToChunkEdge + random.NextInt(freeRange);
            int z = chunkZ * ForestWorld.ChunkSize + DistanceToChunkEdge + random.NextInt(freeRange);
            int ground = digger.GetGround(x, z);
            if (ground < 0
                || world.GetForestDensity(mapChunk, x, ground, z) < LowestForestDensity
                || world.GetClimate(mapChunk, x, ground, z).Rainfall < LowestRainfall)
            {
                continue;
            }

            PondShape? pond = isMagical
                ? PondShape.TryPlan(x, z, random.NextFloat, digger.GetGround, digger.IsSolid, SmallestMagicalRadius)
                : PondShape.TryPlan(x, z, random.NextFloat, digger.GetGround, digger.IsSolid);
            if (pond == null || IsNearWater(world, x, z))
            {
                continue;
            }

            PondFeatures? features = null;
            if (isMagical)
            {
                (pond, features) = AddFeatures(pond, chunkX, chunkZ);
                mapChunk.SetModdata(MagicalNoteKey, new[] { x, pond.Water, z });
                mapChunk.SetModdata(FeaturesNoteKey, features.ToNote());
            }

            digger.Dig(mapChunk, pond, x, z, random);
            mapChunk.SetModdata(NoteKey, new[] { x, pond.Water, z });
            Mod.Logger.Debug(
                "{0} with {1} columns, {2} blocks deep. To see it: /tp ={3} {4} ={5}",
                isMagical ? "Magical pond" : "Pond", pond.Bottoms.Count, features?.Depth ?? 0, x, pond.Water + 2, z);
            return true;
        }

        return false;
    }

    /// <summary>Makes a magical pond very deep, if it should be and if the rock below allows it.</summary>
    private (PondShape Pond, PondFeatures Features) AddFeatures(PondShape pond, int chunkX, int chunkZ)
    {
        long worldSeed = serverApi.WorldManager.Seed;
        PondFeatures features = PondFeatures.Choose(worldSeed, chunkX, chunkZ);
        if (features.Depth == 0)
        {
            return (pond, features);
        }

        // Above a cave, a less deep one may still fit.
        for (int depth = features.Depth; depth >= PondFeatures.SmallestDepth; depth -= 3)
        {
            if (pond.Deepen(depth, random.NextFloat, digger.IsSolid) is { } deepPond)
            {
                return (deepPond, features with { Depth = depth });
            }
        }

        return (pond, PondFeatures.Choose(worldSeed, chunkX, chunkZ, mayBeDeep: false));
    }

    private static bool IsNearWater(ForestWorld world, int middleX, int middleZ)
    {
        for (int x = middleX - DistanceToChunkEdge; x <= middleX + DistanceToChunkEdge; x++)
        {
            for (int z = middleZ - DistanceToChunkEdge; z <= middleZ + DistanceToChunkEdge; z++)
            {
                int ground = world.GetGroundHeight(x, z);
                if (ground == ForestWorld.UnknownHeight || world.HasFluid(x, ground + 1, z))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
