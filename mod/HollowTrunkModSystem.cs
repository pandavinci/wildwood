using System;
using System.Collections.Generic;
using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>A place that was chosen for a hollow trunk, saved with the chunk that builds it.</summary>
/// <param name="X">The middle of the trunk in tenths of a block. It can lie in a neighbour chunk.</param>
/// <param name="Angle">In thousandths. 0 is east, and a quarter circle is south.</param>
/// <param name="Length">In tenths of a block.</param>
public sealed record HollowTrunkNote(TrunkSize Size, int X, int Z, int Angle, int Length)
{
    private const string NoteKey = "wildwood-hollowtrunk";

    public double MiddleX => X / 10.0;
    public double MiddleZ => Z / 10.0;
    public double Direction => Angle / 1000.0;
    public double LengthInBlocks => Length / 10.0;

    public void Save(IMapChunk mapChunk)
    {
        mapChunk.SetModdata(NoteKey, new[] { Array.IndexOf(TrunkSize.All, Size), X, Z, Angle, Length });
    }

    public static HollowTrunkNote? Find(IMapChunk? mapChunk)
    {
        return mapChunk?.GetModdata<int[]>(NoteKey) is { Length: 5 } numbers
            ? new HollowTrunkNote(TrunkSize.All[numbers[0]], numbers[1], numbers[2], numbers[3], numbers[4])
            : null;
    }

    public static void Remove(IMapChunk mapChunk)
    {
        mapChunk.RemoveModdata(NoteKey);
    }
}

/// <summary>
/// Lays the fallen hollow trunks. Like the giant stumps, their places are chosen one generation pass before the
/// trees, so that all chunks around already know them, and they are built before the trees grow.
/// </summary>
public class HollowTrunkModSystem : ModSystem
{
    /// <summary>The name of the trunks in the game's list of structures. Saved with the world, so never change it.</summary>
    public const string StructureCode = "wildwood:hollowtrunk";

    private const float LowestForestDensity = 0.4f;

    private const int MediumAttempts = 24;
    private const int GiantAttempts = 60;

    // One end of the trunk lies this far from the middle of the giant stump that it broke off from.
    private const int DistanceToStump = 13;
    private const int LongestBesideStump = 26;

    // The trunk is saved as a row of squares, because a single one would keep too many trees away.
    private const int BlocksPerSquare = 6;
    private const int DepthBelowGround = 6;

    // Blocks that are cleared above the floor of the way.
    private const int FreeHeight = 3;

    private const float TopMossAmount = 0.8f;
    private const float SideMossAmount = 0.25f;

    // Below the roof it is dark, so only a little moss grows there.
    private const float InnerMossAmount = 0.15f;

    // The chances per block of bare ground in the trunk. Light only falls in where the trunk has a hole.
    private const float PlantChanceInLight = 0.55f;
    private const float FernShare = 0.4f;
    private const float MushroomChance = 0.16f;
    private const float StickChance = 0.1f;
    private const float StoneChance = 0.07f;

    // The coldest and warmest place of each kind, like in the base game (worldgen/blockpatches).
    private static readonly (string Code, float Coldest, float Warmest)[] MushroomKinds =
    {
        ("mushroom-witchhat-normal", -15f, 20f),
        ("mushroom-violetwebcap-normal", -20f, 12f),
        ("mushroom-blacktrumpet-normal", -4f, 21f),
        ("mushroom-indigomilkcap-normal", 3f, 30f),
        ("mushroom-lobster-normal", -20f, 30f),
    };

    private ICoreServerAPI serverApi = null!;
    private WildwoodConfig config = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private MonolithClearing clearing = null!;
    private LCGRandom random = null!;
    private Block? chiselledBlock;
    private Block? soil;
    private bool hasLoggedError;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // In the first pass after GiantSiteModSystem (0.65), and in the second one after GiantStumpModSystem (0.47)
    // and before the trees of the game (0.5). The two passes don't share any order, so one number has to fit
    // both, and the second step is registered by HollowTrunkBuilder.
    public override double ExecuteOrder()
    {
        return 0.66;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        if (!config.HollowTrunks)
        {
            return;
        }

        clearing = api.ModLoader.GetModSystem<MonolithClearing>();
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(request => Run(request, ChoosePlaces), EnumWorldGenPass.TerrainFeatures, "standard");
    }

    /// <summary>Called by HollowTrunkBuilder, which has the right order for the pass of the trees.</summary>
    internal void RegisterBuilding(ICoreServerAPI api)
    {
        api.Event.ChunkColumnGeneration(request => Run(request, Build), EnumWorldGenPass.Vegetation, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 60001);
        chiselledBlock = forestWorld.FindBlock("chiseledblock");
        soil = forestWorld.FindBlock("soil-medium-none");
    }

    private void Run(IChunkColumnGenerateRequest request, Action<ForestWorld, IMapChunk, int, int> step)
    {
        if (forestWorld == null || chiselledBlock == null || soil == null)
        {
            return;
        }

        try
        {
            blockAccessor.BeginColumn();
            step(forestWorld, request.Chunks[0].MapChunk, request.ChunkX, request.ChunkZ);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Laying a hollow trunk failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    // ------------------------------------------------------------------ Choosing a place

    private void ChoosePlaces(ForestWorld world, IMapChunk mapChunk, int chunkX, int chunkZ)
    {
        long worldSeed = serverApi.WorldManager.Seed;
        GiantSiteModSystem sites = serverApi.ModLoader.GetModSystem<GiantSiteModSystem>();
        int regionX = chunkX / ColossalSites.RegionSize;
        int regionZ = chunkZ / ColossalSites.RegionSize;
        bool isMedium = HollowTrunkSites.IsMediumCandidate(worldSeed, chunkX, chunkZ);
        double share = GiantKind.HollowTrunk.GetShare(config);
        bool isGiant = GiantKind.HollowTrunk.IsChosenRegion(worldSeed, regionX, regionZ, config.FrequentColossalMonolithsForTesting, share)
            && sites.FindCandidate(GiantKind.HollowTrunk, mapChunk, regionX, regionZ) == (chunkX, chunkZ);

        // An unused stump has no note, so it gets no trunk either.
        GiantNote? stump = config.GiantStumps && HollowTrunkSites.HasStumpWithTrunk(worldSeed, chunkX, chunkZ, share)
            ? GiantNote.Find(serverApi, GiantKind.Stump, chunkX, chunkZ)
            : null;
        bool isAtStump = stump != null && stump.ChunkX == chunkX && stump.ChunkZ == chunkZ;

        // Another mod may generate a chunk twice. Then keep the first choice.
        if ((!isMedium && !isGiant && !isAtStump) || HollowTrunkNote.Find(mapChunk) != null)
        {
            return;
        }

        int middleX = chunkX * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        int middleZ = chunkZ * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        if (world.GetForestDensity(mapChunk, middleX, serverApi.World.SeaLevel, middleZ) < LowestForestDensity)
        {
            return;
        }

        Random placeRandom = new Random(HollowTrunkSites.GetSeed(worldSeed, chunkX, chunkZ));
        HollowTrunkNote? note = null;
        if (isAtStump)
        {
            // The clearing of its own stump does not count, but everything else does.
            world.LoadNearbyStructures(chunkX, chunkZ, ForestWorld.ChunkSize, ignoreGiants: true);
            note = FindPlace(world, TrunkSize.Giant, GiantAttempts, placeRandom, () => ChooseBesideStump(stump!, placeRandom));
        }
        else if (!sites.IsReserved(mapChunk, chunkX, chunkZ))
        {
            world.LoadNearbyStructures(chunkX, chunkZ, ForestWorld.ChunkSize);
            note = isGiant ? FindPlace(world, TrunkSize.Giant, GiantAttempts, placeRandom, () => ChooseInChunk(TrunkSize.Giant, middleX, middleZ, 5, placeRandom)) : null;

            // A medium trunk stays inside of its own chunk.
            note ??= isMedium ? FindPlace(world, TrunkSize.Medium, MediumAttempts, placeRandom, () => ChooseInChunk(TrunkSize.Medium, middleX, middleZ, 4, placeRandom)) : null;
        }

        if (note != null)
        {
            note.Save(mapChunk);
            SaveStructures(world, mapChunk.MapRegion, note);
        }
    }

    private static HollowTrunkNote ChooseInChunk(TrunkSize size, int middleX, int middleZ, int largestShift, Random placeRandom)
    {
        double GetShift() => (2 * placeRandom.NextDouble() - 1) * largestShift;
        return CreateNote(
            size,
            middleX + GetShift(),
            middleZ + GetShift(),
            placeRandom.NextDouble() * 2 * Math.PI,
            size.ShortestLength + placeRandom.NextDouble() * (size.LongestLength - size.ShortestLength));
    }

    /// <summary>The trunk points away from the stump. Its lower end, which is the thicker one, lies at the stump.</summary>
    private static HollowTrunkNote ChooseBesideStump(GiantNote stump, Random placeRandom)
    {
        double angle = placeRandom.NextDouble() * 2 * Math.PI;
        double length = TrunkSize.Giant.ShortestLength + placeRandom.NextDouble() * (LongestBesideStump - TrunkSize.Giant.ShortestLength);
        double distance = DistanceToStump + length / 2;
        return CreateNote(TrunkSize.Giant, stump.X + 0.5 + distance * Math.Cos(angle), stump.Z + 0.5 + distance * Math.Sin(angle), angle, length);
    }

    private static HollowTrunkNote CreateNote(TrunkSize size, double x, double z, double angle, double length)
    {
        return new HollowTrunkNote(size, (int)Math.Round(10 * x), (int)Math.Round(10 * z), (int)Math.Round(1000 * angle), (int)Math.Round(10 * length));
    }

    private HollowTrunkNote? FindPlace(ForestWorld world, TrunkSize size, int attempts, Random placeRandom, Func<HollowTrunkNote> choose)
    {
        Dictionary<(int X, int Z), int?> known = new Dictionary<(int X, int Z), int?>();
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            HollowTrunkNote note = choose();
            if (HollowTrunk.Fits(size, note.MiddleX, note.MiddleZ, note.Direction, note.LengthInBlocks, (x, z) => GetGround(world, known, x, z)))
            {
                return note;
            }
        }

        return null;
    }

    /// <summary>The height of dry, natural and solid ground, or null.</summary>
    private static int? GetGround(ForestWorld world, Dictionary<(int X, int Z), int?> known, int x, int z)
    {
        if (!known.TryGetValue((x, z), out int? ground))
        {
            ground = world.GetWaterColumn(x, z) is { IsWet: false } column ? column.Ground : null;
            known[(x, z)] = ground;
        }

        return ground;
    }

    private static List<(int X, int Z)> GetSquares(HollowTrunkNote note)
    {
        List<(int X, int Z)> middles = new List<(int X, int Z)>();
        int count = (int)Math.Ceiling(note.LengthInBlocks / BlocksPerSquare) + 1;
        for (int number = 0; number < count; number++)
        {
            double along = ((double)number / (count - 1) - 0.5) * note.LengthInBlocks;
            middles.Add(((int)Math.Floor(note.MiddleX + along * Math.Cos(note.Direction)), (int)Math.Floor(note.MiddleZ + along * Math.Sin(note.Direction))));
        }

        return middles;
    }

    private static int GetSquareRadius(TrunkSize size)
    {
        return (int)Math.Ceiling(size.OuterRadius) + 1;
    }

    private static void SaveStructures(ForestWorld world, IMapRegion mapRegion, HollowTrunkNote note)
    {
        int radius = GetSquareRadius(note.Size);
        foreach ((int x, int z) in GetSquares(note))
        {
            int ground = world.GetGroundHeight(x, z);
            mapRegion.AddGeneratedStructure(new GeneratedStructure
            {
                Code = StructureCode,
                Group = StructureCode,
                Location = new Cuboidi(
                    x - radius, ground - DepthBelowGround, z - radius, x + radius, ground + (int)Math.Ceiling(2 * note.Size.OuterRadius) + 2, z + radius),
                SuppressTreesAndShrubs = true,

                // The game takes every chiselled block for stone, also one of wood. See ForestWorld.KeepSpringsAway.
                SuppressRivulets = true,
            });
        }
    }

    // ------------------------------------------------------------------ Building

    private void Build(ForestWorld world, IMapChunk mapChunk, int chunkX, int chunkZ)
    {
        HollowTrunkNote? note = HollowTrunkNote.Find(mapChunk);
        if (note != null && !TryBuild(world, chiselledBlock!, soil!, note, chunkX, chunkZ))
        {
            HollowTrunkNote.Remove(mapChunk);
        }

        // Nothing of the forest grows in or on a trunk, also in the neighbour chunks that it reaches.
        BlockPos from = new BlockPos(chunkX * ForestWorld.ChunkSize, 0, chunkZ * ForestWorld.ChunkSize, 0);
        BlockPos to = from.AddCopy(ForestWorld.ChunkSize - 1, serverApi.WorldManager.MapSizeY, ForestWorld.ChunkSize - 1);
        serverApi.World.BlockAccessor.WalkStructures(from, to, structure =>
        {
            if (structure.Code == StructureCode)
            {
                Cuboidi area = structure.Location;
                int radius = (area.X2 - area.X1) / 2;
                clearing.Hide(mapChunk, area.X1 + radius - from.X, area.Z1 + radius - from.Z, radius);
            }
        });
    }

    private bool TryBuild(ForestWorld world, Block chiselled, Block soilBlock, HollowTrunkNote note, int chunkX, int chunkZ)
    {
        // Since the place was chosen, a neighbour chunk may have added water or a ruin. So look again.
        Stopwatch stopwatch = Stopwatch.StartNew();
        world.LoadNearbyStructures(chunkX, chunkZ, ForestWorld.ChunkSize, ignoreGiants: true);
        Dictionary<(int X, int Z), int?> known = new Dictionary<(int X, int Z), int?>();
        Random shapeRandom = new Random(HollowTrunkSites.GetSeed(serverApi.WorldManager.Seed, chunkX, chunkZ) + 1);
        HollowTrunk? trunk = HollowTrunk.TryPlan(
            note.Size,
            note.MiddleX,
            note.MiddleZ,
            note.Direction,
            note.LengthInBlocks,
            (x, z) => GetGround(world, known, x, z),
            () => (float)shapeRandom.NextDouble());
        ShapeLook? look = ShapeLook.ForHollowTrunk(serverApi.World, WoodShape.GetLying(note.Direction), TopMossAmount, SideMossAmount);
        if (trunk == null || look == null)
        {
            Mod.Logger.Notification("No {0} at the candidate /tp ={1} 200 ={2} because the ground has changed.", note.Size.Name, (int)note.MiddleX, (int)note.MiddleZ);
            return false;
        }

        random.InitPositionSeed(chunkX, chunkZ);
        HashSet<(int X, int Z)> darkColumns = trunk.FindDarkColumns();
        foreach (((int x, int z), int floor) in trunk.Floors)
        {
            int natural = world.GetGroundHeight(x, z);
            bool isDark = darkColumns.Contains((x, z));
            if ((natural == floor && !isDark) || natural == ForestWorld.UnknownHeight)
            {
                continue;
            }

            // Keep the grass of the place. Half blocks would leave a gap below the wood.
            Block surface = blockAccessor.GetBlock(new BlockPos(x, natural, z, 0), BlockLayersAccess.Solid);
            bool isFullSoil = surface.BlockMaterial == EnumBlockMaterial.Soil && ForestWorld.HasFullTop(surface);
            Block newSurface = isFullSoil ? surface : soilBlock;
            if (isDark)
            {
                // No grass grows in the dark. Old leaves and needles lie here and there.
                newSurface = (random.NextFloat() < 0.6f ? world.FindBlock("forestfloor-" + random.NextInt(3)) : null) ?? soilBlock;
            }

            world.SetGround(soilBlock, newSurface, x, z, floor, FreeHeight);
        }

        ShapePlacer placer = new ShapePlacer(blockAccessor, world, chiselled);
        ShapeLook innerLook = look with { TopMoss = InnerMossAmount, SideMoss = InnerMossAmount };
        int blocks = placer.Place(trunk.Wood.FindAll(block => !trunk.IsBelowRoof(block, darkColumns)), look, random)
            + placer.Place(trunk.Wood.FindAll(block => trunk.IsBelowRoof(block, darkColumns)), innerLook, random);
        DecorateFloor(world, placer, trunk, darkColumns);

        // The command puts a player in front of the lower end. "=" means that the numbers don't count from the
        // world spawn.
        (int viewX, int viewZ) = GetPlaceInFront(note);
        Mod.Logger.Notification(
            "{0} placed ({1} blocks, {2:F0} blocks long, {3} ms). To see it: /tp ={4} {5} ={6}",
            note.Size.Name, blocks, note.LengthInBlocks, stopwatch.ElapsedMilliseconds, viewX, world.GetGroundHeight(viewX, viewZ) + 1, viewZ);
        return true;
    }

    /// <summary>Puts plants, mushrooms, sticks and stones on the bare ground between the wood of the floor.</summary>
    private void DecorateFloor(ForestWorld world, ShapePlacer placer, HollowTrunk trunk, HashSet<(int X, int Z)> darkColumns)
    {
        IMapChunk mapChunk = blockAccessor.GetMapChunk((int)trunk.X / ForestWorld.ChunkSize, (int)trunk.Z / ForestWorld.ChunkSize);
        string? rock = serverApi.World.GetBlock(mapChunk.TopRockIdMap[0])?.Variant["rock"];
        float temperature = world.GetClimate(mapChunk, (int)trunk.X, (int)trunk.Ground, (int)trunk.Z).Temperature;
        List<Block> mushrooms = new List<Block>();
        foreach ((string code, float coldest, float warmest) in MushroomKinds)
        {
            if (temperature >= coldest && temperature <= warmest && world.FindBlock(code) is { } kind)
            {
                mushrooms.Add(kind);
            }
        }

        // One trunk has one kind.
        Block? mushroom = mushrooms.Count == 0 ? null : mushrooms[random.NextInt(mushrooms.Count)];
        foreach (((int x, int z), int floor) in trunk.Floors)
        {
            BlockPos ground = new BlockPos(x, floor, z, 0);
            if (!trunk.IsInside(x, z)
                || blockAccessor.GetBlock(ground.UpCopy(), BlockLayersAccess.Solid).Id != 0
                || !ForestWorld.HasFullTop(blockAccessor.GetBlock(ground, BlockLayersAccess.Solid)))
            {
                continue;
            }

            float roll = random.NextFloat();
            Block? thing;
            if (!darkColumns.Contains((x, z)))
            {
                thing = roll < PlantChanceInLight * FernShare ? world.FindBlock("fern-deerfern")
                    : roll < PlantChanceInLight ? world.FindBlock("tallgrass-short-free") : null;
            }
            else
            {
                thing = roll < MushroomChance ? mushroom
                    : roll < MushroomChance + StickChance ? world.FindBlock("loosestick-free")
                    : roll < MushroomChance + StickChance + StoneChance && rock != null ? world.FindBlock($"loosestones-{rock}-free") : null;
            }

            if (thing != null)
            {
                blockAccessor.SetBlock(thing.Id, ground.UpCopy());
            }
        }
    }

    /// <summary>A place on the way in, two blocks before the lower end.</summary>
    public static (int X, int Z) GetPlaceInFront(HollowTrunkNote note)
    {
        double along = -note.LengthInBlocks / 2 - 2;
        return ((int)Math.Floor(note.MiddleX + along * Math.Cos(note.Direction)), (int)Math.Floor(note.MiddleZ + along * Math.Sin(note.Direction)));
    }
}

/// <summary>Only gives the second step of HollowTrunkModSystem its place in the order: before the trees (0.5).</summary>
public class HollowTrunkBuilder : ModSystem
{
    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    public override double ExecuteOrder()
    {
        return 0.49;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (WildwoodConfigFile.Get(api).HollowTrunks)
        {
            api.ModLoader.GetModSystem<HollowTrunkModSystem>().RegisterBuilding(api);
        }
    }
}
