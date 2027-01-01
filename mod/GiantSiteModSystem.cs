using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// One of the two giant things: a colossal monolith or a giant stump. Both find their place in the
/// same way, and only these numbers differ.
/// </summary>
/// <param name="Name">The name in the server log.</param>
/// <param name="StructureCode">The name of these entries in the game's list of structures. Saved with
/// the world, so never change it.</param>
/// <param name="ClearingRadius">No tree or plant of the game grows up to this distance from the middle.</param>
/// <param name="Reach">The shape itself ends at this distance.</param>
/// <param name="FreeHeight">So many blocks above the ground belong to the place.</param>
/// <param name="FootRadius">The ground up to this distance must be more even than the rest.</param>
/// <param name="LargestStepBelow">How much the ground may differ below the foot, in blocks.</param>
/// <param name="LargestStepAround">How much it may differ up to the reach.</param>
/// <param name="StandsOnLowestGround">True: it stands on the lowest ground around it. False: it stands
/// on the middle height, so that half of the ground is lower and half of it is higher.</param>
public sealed record GiantKind(
    string Name,
    string StructureCode,
    int ClearingRadius,
    int Reach,
    int FreeHeight,
    int FootRadius,
    int LargestStepBelow,
    int LargestStepAround,
    bool StandsOnLowestGround)
{
    public static readonly GiantKind ColossalMonolith = new GiantKind(
        "COLOSSAL monolith",
        "wildwood:colossalmonolith",
        ClearingRadius: 20,
        Reach: Wildwood.ColossalMonolith.Reach,
        FreeHeight: Wildwood.ColossalMonolith.FreeHeight,
        FootRadius: 9,
        LargestStepBelow: 7,
        LargestStepAround: 10,
        StandsOnLowestGround: true);

    // The foot of the stump goes down far enough for the largest step around it.
    public static readonly GiantKind Stump = new GiantKind(
        "GIANT stump",
        "wildwood:giantstump",
        ClearingRadius: 16,
        Reach: GiantStump.Reach,
        FreeHeight: GiantStump.LargestHeight,
        FootRadius: 7,
        LargestStepBelow: 5,
        LargestStepAround: GiantStump.BuriedBlocks,
        StandsOnLowestGround: false);

    /// <summary>The kinds that this system finds a place for.</summary>
    public static readonly GiantKind[] All = { ColossalMonolith, Stump };

    /// <summary>
    /// A giant hollow trunk only shares the search for its chunk. HollowTrunkModSystem does the rest, so the
    /// numbers for the clearing and the ground are not used.
    /// </summary>
    public static readonly GiantKind HollowTrunk = new GiantKind(
        "GIANT hollow trunk", HollowTrunkModSystem.StructureCode, 0, 0, 0, 0, 0, 0, StandsOnLowestGround: false);

    /// <summary>True if an entry in the game's list of structures is one of Wildwood's giant things.</summary>
    public static bool IsStructure(string code)
    {
        return code == HollowTrunk.StructureCode || Array.Exists(All, kind => kind.StructureCode == code);
    }

    public bool IsEnabled(WildwoodConfig config)
    {
        bool isOn = this == HollowTrunk ? config.HollowTrunks : this == Stump ? config.GiantStumps : config.ColossalMonoliths;
        return isOn && GetShare(config) > 0;
    }

    /// <summary>The share of the possible places that are used. The testing mode uses all of the colossal ones.</summary>
    public double GetShare(WildwoodConfig config)
    {
        return this == HollowTrunk
            ? config.ShareOfGiantTrunks
            : this == Stump
                ? config.ShareOfGiantStumps
                : config.FrequentColossalMonolithsForTesting ? 1 : config.ShareOfColossalMonoliths;
    }

    /// <param name="share">Normally from GetShare. With 1, unused places count too.</param>
    public bool IsChosenRegion(long worldSeed, int regionX, int regionZ, bool isTesting, double share)
    {
        return this == HollowTrunk
            ? HollowTrunkSites.IsChosenRegion(worldSeed, regionX, regionZ, isTesting, share)
            : this == Stump
                ? StumpSites.IsChosenRegion(worldSeed, regionX, regionZ, isTesting, share)
                : ColossalSites.IsChosenRegion(worldSeed, regionX, regionZ, isTesting, share);
    }

    public (int ChunkX, int ChunkZ)? FindCandidate(long worldSeed, int regionX, int regionZ, System.Func<int, int, bool> isGoodForest)
    {
        return this == HollowTrunk
            ? HollowTrunkSites.FindCandidate(worldSeed, regionX, regionZ, isGoodForest)
            : this == Stump
                ? StumpSites.FindCandidate(worldSeed, regionX, regionZ, isGoodForest)
                : ColossalSites.FindCandidate(worldSeed, regionX, regionZ, isGoodForest);
    }

    public List<(int RegionX, int RegionZ)> FindRegionsNear(long worldSeed, int x, int z, int distance, bool isTesting, double share)
    {
        return this == HollowTrunk
            ? HollowTrunkSites.FindRegionsNear(worldSeed, x, z, distance, isTesting, share)
            : this == Stump
                ? StumpSites.FindRegionsNear(worldSeed, x, z, distance, isTesting, share)
                : ColossalSites.FindRegionsNear(worldSeed, x, z, distance, isTesting, share);
    }
}

/// <summary>
/// Notes about a place that was chosen for something giant. The place is saved in the game's own
/// list of structures (houses, ruins and so on). So the ruins of the game and the logs, stumps and
/// small monoliths of this mod keep away from it, also in the neighbour chunks.
/// </summary>
/// <param name="Ground">Height of the ground it stands on.</param>
public sealed record GiantNote(GiantKind Kind, int X, int Z, int Ground)
{
    // The saved area starts this many blocks below the ground.
    private const int DepthBelowGround = 10;

    public int ChunkX => X / ForestWorld.ChunkSize;
    public int ChunkZ => Z / ForestWorld.ChunkSize;

    /// <summary>Adds this place to the game's list of structures.</summary>
    public void Save(IMapRegion mapRegion)
    {
        Cuboidi area = new Cuboidi(
            X - Kind.ClearingRadius,
            Ground - DepthBelowGround,
            Z - Kind.ClearingRadius,
            X + Kind.ClearingRadius,
            Ground + Kind.FreeHeight,
            Z + Kind.ClearingRadius);
        mapRegion.AddGeneratedStructure(new GeneratedStructure
        {
            Code = Kind.StructureCode,
            Group = Kind.StructureCode,
            Location = area,
            SuppressTreesAndShrubs = true,

            // See ForestWorld.KeepSpringsAway.
            SuppressRivulets = true,
        });
    }

    /// <summary>Finds the place whose clearing reaches into this chunk, or null.</summary>
    public static GiantNote? Find(ICoreServerAPI serverApi, GiantKind kind, int chunkX, int chunkZ)
    {
        BlockPos from = new BlockPos(chunkX * ForestWorld.ChunkSize, 0, chunkZ * ForestWorld.ChunkSize, 0);
        BlockPos to = from.AddCopy(ForestWorld.ChunkSize - 1, serverApi.WorldManager.MapSizeY, ForestWorld.ChunkSize - 1);
        GiantNote? note = null;
        serverApi.World.BlockAccessor.WalkStructures(from, to, structure =>
        {
            if (structure.Code == kind.StructureCode)
            {
                Cuboidi area = structure.Location;
                note = new GiantNote(kind, area.X1 + kind.ClearingRadius, area.Z1 + kind.ClearingRadius, area.Y1 + DepthBelowGround);
            }
        });
        return note;
    }
}

/// <summary>
/// Chooses the places for the colossal monoliths and giant stumps. This happens one generation pass
/// before the trees. When the trees start to grow in a chunk, the game has always finished this pass in
/// all chunks around it. So every neighbour already knows about the clearing, in whatever order they come.
/// They are built by ColossalMonolithModSystem and GiantStumpModSystem.
/// </summary>
public class GiantSiteModSystem : ModSystem
{
    // The forest and rain that the maps must show. Small monoliths are content with a little less.
    private const float LowestForestDensity = 0.5f;
    private const float LowestRainfall = 0.4f;

    // The middle may move this many blocks away from the middle of its chunk. With a reach of 13
    // blocks, everything still fits into the chunk.
    public const int LargestShift = 2;

    // A colossal stone may stand beside or partly in a creek that is at most this deep. Its foot covers a circle
    // with this radius at most, and only this share of it may be water.
    private const int DeepestWater = 3;
    private const int CoveredRadius = 8;
    private const double LargestShareInWater = 0.4;

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private WildwoodConfig config = null!;
    private bool hasLoggedError;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // After ForestGroundModSystem (0.6), so that its bumps and boulders already exist.
    public override double ExecuteOrder()
    {
        return 0.65;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        if (config.FrequentColossalMonolithsForTesting)
        {
            Mod.Logger.Notification("Testing mode: colossal monoliths are very frequent. To turn this off, set FrequentColossalMonolithsForTesting to false in ModConfig/wildwood.json.");
        }

        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: false));
        api.Event.InitWorldGenerator(() => forestWorld = new ForestWorld(serverApi, blockAccessor), "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.TerrainFeatures, "standard");
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        // This is false for nearly all chunks, so the rest of this file costs almost nothing.
        int regionX = request.ChunkX / ColossalSites.RegionSize;
        int regionZ = request.ChunkZ / ColossalSites.RegionSize;
        long worldSeed = serverApi.WorldManager.Seed;
        GiantKind? kind = Array.Find(
            GiantKind.All,
            giant => giant.IsEnabled(config)
                && giant.IsChosenRegion(worldSeed, regionX, regionZ, config.FrequentColossalMonolithsForTesting, giant.GetShare(config)));
        if (forestWorld == null || kind == null)
        {
            return;
        }

        try
        {
            blockAccessor.BeginColumn();
            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            (int ChunkX, int ChunkZ)? candidate = FindCandidate(kind, mapChunk, regionX, regionZ);
            if (candidate == (request.ChunkX, request.ChunkZ))
            {
                ChoosePlace(kind, forestWorld, mapChunk, request.ChunkX, request.ChunkZ);
            }
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Choosing a place for a {0} failed at chunk {1}, {2}. Further errors are not logged.", kind.Name, request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    /// <summary>
    /// Finds the chunk in a region that may get the thing, or null if there is no good forest. It only
    /// reads maps that don't change any more, so the search command may call it from another thread.
    /// </summary>
    /// <param name="mapChunkInRegion">Any chunk of the region.</param>
    public (int ChunkX, int ChunkZ)? FindCandidate(GiantKind kind, IMapChunk mapChunkInRegion, int regionX, int regionZ)
    {
        ForestWorld? world = forestWorld;
        return world == null ? null : kind.FindCandidate(
            serverApi.WorldManager.Seed, regionX, regionZ, (chunkX, chunkZ) => IsGoodForest(world, mapChunkInRegion, chunkX, chunkZ));
    }

    /// <summary>
    /// True if this chunk may get a small or colossal monolith or a giant stump. Those are rarer than
    /// dens and ponds, so the chunk stays free for them. Unused places count too, so that the shares never
    /// change where the dens and ponds are.
    /// </summary>
    public bool IsReserved(IMapChunk mapChunk, int chunkX, int chunkZ)
    {
        long worldSeed = serverApi.WorldManager.Seed;
        int regionX = chunkX / ColossalSites.RegionSize;
        int regionZ = chunkZ / ColossalSites.RegionSize;
        return MonolithSites.IsCandidate(worldSeed, chunkX, chunkZ)
            || Array.Exists(GiantKind.All, kind =>
                kind.IsChosenRegion(worldSeed, regionX, regionZ, config.FrequentColossalMonolithsForTesting, share: 1)
                && FindCandidate(kind, mapChunk, regionX, regionZ) == (chunkX, chunkZ));
    }

    /// <summary>
    /// Looks at the forest and climate maps of the region. Any chunk of the same region may ask, and
    /// all of them get the same answer. So this must not look at the real ground.
    /// </summary>
    private bool IsGoodForest(ForestWorld world, IMapChunk mapChunkInRegion, int chunkX, int chunkZ)
    {
        int x = chunkX * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        int z = chunkZ * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        int seaLevel = serverApi.World.SeaLevel;
        (_, float rainfall) = world.GetClimate(mapChunkInRegion, x, seaLevel, z);
        float forestDensity = world.GetForestDensity(mapChunkInRegion, x, seaLevel, z);
        return forestDensity >= LowestForestDensity
            && rainfall >= LowestRainfall
            && !world.IsOcean(mapChunkInRegion, x, z);
    }

    private void ChoosePlace(GiantKind kind, ForestWorld world, IMapChunk mapChunk, int chunkX, int chunkZ)
    {
        // Another mod may generate a chunk twice, for example for a preview. Keep the first choice.
        GiantNote? knownPlace = GiantNote.Find(serverApi, kind, chunkX, chunkZ);
        if (knownPlace != null)
        {
            return;
        }

        world.LoadNearbyStructures(chunkX, chunkZ, 0);
        int middleX = chunkX * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        int middleZ = chunkZ * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        string? problem = null;
        foreach ((int offsetX, int offsetZ) in MonolithModSystem.GetShifts(LargestShift))
        {
            int x = middleX + offsetX;
            int z = middleZ + offsetZ;
            bool mayTouchWater = kind == GiantKind.ColossalMonolith && config.MagicalPlaces;
            string? problemHere = CheckGround(kind, world, blockAccessor, x, z, out int ground, mayTouchWater);
            if (problemHere == null)
            {
                new GiantNote(kind, x, z, ground).Save(mapChunk.MapRegion);
                return;
            }

            // Report the problem of the first spot, which is the middle of the chunk.
            problem ??= problemHere;
        }

        LogRejection(kind, Mod.Logger, serverApi, world, middleX, middleZ, problem ?? "no spot was tried");
    }

    public static void LogRejection(GiantKind kind, ILogger logger, ICoreServerAPI serverApi, ForestWorld world, int x, int z, string reason)
    {
        int ground = world.GetGroundHeight(x, z);
        int heightForPlayer = ground == ForestWorld.UnknownHeight ? serverApi.World.SeaLevel : ground + 1;
        logger.Notification("No {0} at the candidate /tp ={1} {2} ={3} because of: {4}", kind.Name, x, heightForPlayer, z, reason);
    }

    /// <summary>Asks about the middle and 8 points around it. A city is much larger than the gaps between them.</summary>
    private static bool IsInCity(ForestWorld world, int middleX, int middleZ, int radius)
    {
        for (int offsetX = -radius; offsetX <= radius; offsetX += radius)
        {
            for (int offsetZ = -radius; offsetZ <= radius; offsetZ += radius)
            {
                if (world.Humans.GetLandUse(middleX + offsetX, middleZ + offsetZ) == HumanTraces.City)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Checks the ground around a position.</summary>
    /// <param name="chosenGround">Receives the height of the ground that it would stand on.</param>
    /// <param name="mayTouchWater">True: it may stand beside a creek or with a part of its foot in it, if the
    /// water still has a way around it.</param>
    /// <returns>Null if it can stand here, otherwise the reason why not.</returns>
    public static string? CheckGround(
        GiantKind kind,
        ForestWorld world,
        IBlockAccessor blockAccessor,
        int middleX,
        int middleZ,
        out int chosenGround,
        bool mayTouchWater = false)
    {
        int radius = kind.Reach;
        HashSet<(int X, int Z)> water = new HashSet<(int X, int Z)>();
        int lowestWater = int.MaxValue;
        int highestWater = 0;
        chosenGround = ForestWorld.UnknownHeight;
        if (IsInCity(world, middleX, middleZ, radius))
        {
            return "a city";
        }

        int lowestGround = int.MaxValue;
        int highestGround = 0;
        List<int> groundsBelow = new List<int>();
        for (int offsetX = -radius; offsetX <= radius; offsetX++)
        {
            for (int offsetZ = -radius; offsetZ <= radius; offsetZ++)
            {
                int squaredDistance = offsetX * offsetX + offsetZ * offsetZ;
                if (squaredDistance > radius * radius)
                {
                    continue;
                }

                int x = middleX + offsetX;
                int z = middleZ + offsetZ;
                int ground = world.GetGroundHeight(x, z);
                int depth = 0;
                while (ground != ForestWorld.UnknownHeight && depth <= DeepestWater && world.HasFluid(x, ground + depth + 1, z))
                {
                    depth++;
                }

                bool isUsable = ground != ForestWorld.UnknownHeight
                    && !world.HasFluid(x, ground, z)
                    && world.HasSolidGround(x, ground, z)
                    && (depth == 0 || (mayTouchWater && depth <= DeepestWater && world.IsStillWater(x, ground + depth, z)));
                if (!isUsable)
                {
                    return "water, a cave or no ground";
                }

                if (depth > 0)
                {
                    water.Add((x, z));
                    lowestWater = Math.Min(lowestWater, ground + depth);
                    highestWater = Math.Max(highestWater, ground + depth);
                }

                if (!world.IsFreeOfStructures(x, ground, z))
                {
                    return "a building or ruin";
                }

                lowestGround = Math.Min(lowestGround, ground);
                highestGround = Math.Max(highestGround, ground);
                if (squaredDistance <= kind.FootRadius * kind.FootRadius)
                {
                    groundsBelow.Add(ground);
                }
            }
        }

        groundsBelow.Sort();
        int stepBelow = groundsBelow[^1] - groundsBelow[0];
        int stepAround = highestGround - lowestGround;
        if (stepBelow > kind.LargestStepBelow || stepAround > kind.LargestStepAround)
        {
            return $"uneven ground ({stepBelow} blocks below it, {stepAround} around it)";
        }

        bool IsCovered(int x, int z)
        {
            return (x - middleX) * (x - middleX) + (z - middleZ) * (z - middleZ) <= CoveredRadius * CoveredRadius;
        }

        int waterBelow = 0;
        foreach ((int x, int z) in water)
        {
            waterBelow += IsCovered(x, z) ? 1 : 0;
        }

        bool isWaterFine = water.Count == 0
            || (highestWater - lowestWater <= 1
                && waterBelow <= LargestShareInWater * Math.PI * CoveredRadius * CoveredRadius
                && MagicalPlan.KeepsWaterConnected(water, IsCovered));
        if (!isWaterFine)
        {
            return "too much water, or it would dam a creek";
        }

        // Above the water, so that the niche at the foot stays dry. The stone reaches 4 blocks into the ground.
        chosenGround = kind.StandsOnLowestGround ? Math.Max(lowestGround, highestWater) : groundsBelow[groundsBelow.Count / 2];
        if (water.Count > 0 && chosenGround - groundsBelow[0] > Wildwood.ColossalMonolith.BuriedBlocks)
        {
            return "lower ground beside the water, so the foot would hang in the air";
        }

        bool fitsBelowWorldTop = chosenGround + kind.FreeHeight <blockAccessor.MapSizeY - 2;
        return fitsBelowWorldTop ? null : "the top of the world";
    }
}
