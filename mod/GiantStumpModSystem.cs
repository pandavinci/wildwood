using System;
using System.Collections.Generic;
using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Builds the giant stumps at the places that GiantSiteModSystem has chosen, prepares the ground inside,
/// and keeps the trees out of their clearings. They are built before the trees grow.
/// </summary>
public class GiantStumpModSystem : ModSystem
{
    // Chance for moss on the upper sides of roots and of the broken edge.
    private const float TopMossAmount = 0.8f;

    // The ground may be this many blocks higher or lower than the floor before the way in is changed.
    // This starts at the wall and grows by one per block, so there is never a step of two blocks.
    private const int WayStartsAt = 7;

    // This many blocks above the ground are cleared inside. Only plants and rocks can be there.
    private const int FreeHeight = 4;

    // The ground inside: some of it is rotten wood, and some pieces of wood lie around.
    private const float RottenGroundChance = 0.12f;
    private const float DebrisChance = 0.05f;
    private const float GroundMossAmount = 0.3f;

    // Up to this distance from the middle, the trunk is always wood. Further out, natural ground stays.
    private const double WoodInsideOf = 6.3;

    // How many directions are compared for the crack.
    private const int Directions = 24;

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private MonolithClearing clearing = null!;
    private LCGRandom random = null!;
    private bool isEnabled;
    private bool hasLoggedError;

    private Block? chiselledBlock;
    private Block? soil;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // After ColossalMonolithModSystem (0.46). The game grows its trees at 0.5.
    public override double ExecuteOrder()
    {
        return 0.47;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        isEnabled = WildwoodConfigFile.Get(api).GiantStumps;
        clearing = api.ModLoader.GetModSystem<MonolithClearing>();
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.Vegetation, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 57001);
        chiselledBlock = forestWorld.FindBlock("chiseledblock");
        soil = forestWorld.FindBlock("soil-medium-none");
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        if (forestWorld == null || chiselledBlock == null || soil == null || !isEnabled)
        {
            return;
        }

        try
        {
            GiantNote? note = GiantNote.Find(serverApi, GiantKind.Stump, request.ChunkX, request.ChunkZ);
            if (note == null)
            {
                return;
            }

            blockAccessor.BeginColumn();
            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            if (note.ChunkX == request.ChunkX && note.ChunkZ == request.ChunkZ)
            {
                TryBuild(forestWorld, chiselledBlock, soil, mapChunk, note);
            }

            // The middle may lie outside of this chunk. Then only a part of the circle is in here.
            int localX = note.X - request.ChunkX * ForestWorld.ChunkSize;
            int localZ = note.Z - request.ChunkZ * ForestWorld.ChunkSize;
            clearing.Hide(mapChunk, localX, localZ, note.Kind.ClearingRadius);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Building a giant stump failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void TryBuild(ForestWorld world, Block chiselled, Block soilBlock, IMapChunk mapChunk, GiantNote note)
    {
        // Since the place was chosen, a neighbour chunk may have added water or a ruin. So look again.
        world.LoadNearbyStructures(note.ChunkX, note.ChunkZ, 0, ignoreGiants: true);
        string? problem = GiantSiteModSystem.CheckGround(note.Kind, world, blockAccessor, note.X, note.Z, out int _);
        Dictionary<byte, Block>? wood = problem == null ? FindWood() : null;
        if (wood == null)
        {
            GiantSiteModSystem.LogRejection(note.Kind, Mod.Logger, serverApi, world, note.X, note.Z, problem ?? "no log blocks found");
            return;
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        random.InitPositionSeed(note.ChunkX, note.ChunkZ);
        Random shapeRandom = new Random(StumpSites.GetShapeSeed(serverApi.WorldManager.Seed, note.ChunkX, note.ChunkZ));
        double crackAngle = ChooseCrackAngle(world, note, shapeRandom.NextDouble());
        StumpShape shape = GiantStump.Create(crackAngle, () => (float)shapeRandom.NextDouble());

        MagicalPlaces.Save(mapChunk, MagicalKind.Stump, note.X, note.Ground, note.Z);
        PrepareGround(world, soilBlock, note, shape, crackAngle);
        int chiselledBlocks = PlaceWood(world, chiselled, wood, shape, note);
        AddMoss(world, shape, note);
        CoverGround(world, wood, note, shape, crackAngle);

        // One line per stump, so that it can be found again in server-main.log. The command puts a
        // player in front of the crack. "=" means that the numbers don't count from the world spawn.
        int viewX = note.X + (int)Math.Round(Math.Cos(crackAngle) * GiantStump.Reach);
        int viewZ = note.Z + (int)Math.Round(Math.Sin(crackAngle) * GiantStump.Reach);
        Mod.Logger.Notification(
            "GIANT stump placed ({0} blocks, {1} of them chiselled, {2} ms). To see it: /tp ={3} {4} ={5}",
            shape.Blocks.Count,
            chiselledBlocks,
            stopwatch.ElapsedMilliseconds,
            viewX,
            world.GetGroundHeight(viewX, viewZ) + 1,
            viewZ);
    }

    // ------------------------------------------------------------------ Choosing

    /// <summary>
    /// Finds the blocks for dead wood without bark. Every material has a fallback, in case an update of
    /// the game renames a block.
    /// </summary>
    private Dictionary<byte, Block>? FindWood()
    {
        Block? outside = FindBlock("debarkedlog-aged-ud") ?? FindBlock("log-placed-aged-ud") ?? FindBlock("log-placed-oak-ud");
        if (outside == null)
        {
            return null;
        }

        Block inside = FindBlock("debarkedlog-veryaged-ud") ?? outside;
        return new Dictionary<byte, Block>
        {
            [GiantStump.Outside] = outside,
            [GiantStump.OutsideNorthSouth] = FindBlock("debarkedlog-aged-ns") ?? outside,
            [GiantStump.OutsideWestEast] = FindBlock("debarkedlog-aged-we") ?? outside,
            [GiantStump.Inside] = inside,
            [GiantStump.Rotten] = FindBlock("debarkedlog-rotten-ud") ?? inside,
        };
    }

    /// <summary>Like ForestWorld.FindBlock, but without a warning, because there is always a fallback.</summary>
    private Block? FindBlock(string code)
    {
        return serverApi.World.GetBlock(new AssetLocation(code));
    }

    /// <summary>The crack faces the side where the ground outside is closest to the height of the floor.</summary>
    /// <param name="start">From 0 to 1. Turns all directions a little, and decides between equal ones.</param>
    private static double ChooseCrackAngle(ForestWorld world, GiantNote note, double start)
    {
        double bestAngle = 0;
        double smallestDifference = double.MaxValue;
        for (int direction = 0; direction < Directions; direction++)
        {
            double angle = (start + (double)direction / Directions) * 2 * Math.PI;
            int columns = 0;
            double difference = 0;
            foreach ((int x, int z) in GetWay(angle))
            {
                columns++;
                difference += Math.Abs(world.GetGroundHeight(note.X + x, note.Z + z) - note.Ground);
            }

            // The ways differ in their number of columns, so compare the average.
            if (difference / columns < smallestDifference)
            {
                smallestDifference = difference / columns;
                bestAngle = angle;
            }
        }

        return bestAngle;
    }

    /// <summary>All columns of the crack and of the way to it.</summary>
    private static IEnumerable<(int X, int Z)> GetWay(double crackAngle)
    {
        for (int x = -GiantStump.Reach; x <= GiantStump.Reach; x++)
        {
            for (int z = -GiantStump.Reach; z <= GiantStump.Reach; z++)
            {
                if (GiantStump.IsWay(crackAngle, x, z))
                {
                    yield return (x, z);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Building

    /// <summary>Makes the ground inside, and removes high steps on the way in.</summary>
    private void PrepareGround(ForestWorld world, Block soilBlock, GiantNote note, StumpShape shape, double crackAngle)
    {
        foreach ((int x, int z, int floor) in shape.HollowColumns)
        {
            world.SetGround(soilBlock, soilBlock, note.X + x, note.Z + z, note.Ground + floor, FreeHeight);
        }

        HashSet<(int X, int Z)> hollow = new HashSet<(int X, int Z)>();
        foreach ((int x, int z, _) in shape.HollowColumns)
        {
            hollow.Add((x, z));
        }

        foreach ((int x, int z) in GetWay(crackAngle))
        {
            if (hollow.Contains((x, z)))
            {
                continue;
            }

            int natural = world.GetGroundHeight(note.X + x, note.Z + z);
            int largestStep = Math.Max(0, (int)Math.Sqrt(x * x + z * z) - WayStartsAt);
            int height = Math.Clamp(natural, note.Ground - largestStep, note.Ground + largestStep);

            // Keep the grass of the place on the way. Half blocks would leave a gap below the wood.
            Block surface = blockAccessor.GetBlock(new BlockPos(note.X + x, natural, note.Z + z, 0), BlockLayersAccess.Solid);
            bool isFullSoil = surface.BlockMaterial == EnumBlockMaterial.Soil && ForestWorld.HasFullTop(surface);
            world.SetGround(soilBlock, isFullSoil ? surface : soilBlock, note.X + x, note.Z + z, height, FreeHeight);
        }
    }

    private static BlockPos GetPosition(GiantNote note, StumpBlock part)
    {
        return new BlockPos(note.X + part.X, note.Ground + 1 + part.Up, note.Z + part.Z, 0);
    }

    /// <returns>How many chiselled blocks were placed.</returns>
    private int PlaceWood(ForestWorld world, Block chiselled, Dictionary<byte, Block> wood, StumpShape shape, GiantNote note)
    {
        int chiselledBlocks = 0;
        foreach (StumpBlock part in shape.Blocks)
        {
            // Outside, the ground stays as it is. But above the floor the inner wall is always wood, so
            // that the player looks at wood and not at soil.
            BlockPos position = GetPosition(note, part);
            Block oldBlock = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
            bool isGround = ForestWorld.IsGroundMaterial(oldBlock) && ForestWorld.HasFullTop(oldBlock);
            bool isInnerWall = part.Up >= 0 && part.X * part.X + part.Z * part.Z <= WoodInsideOf * WoodInsideOf;
            if (isGround && !isInnerWall)
            {
                continue;
            }

            if (part.IsFull)
            {
                blockAccessor.SetBlock(wood[part.Boxes[0].Material].Id, position);
                continue;
            }

            PlaceChiselledPart(world, chiselled, wood, part, position);
            chiselledBlocks++;
        }

        return chiselledBlocks;
    }

    private void PlaceChiselledPart(ForestWorld world, Block chiselled, Dictionary<byte, Block> wood, StumpBlock part, BlockPos position)
    {
        // List only the materials that this block really uses. Every block needs at least one.
        List<Block> materials = new List<Block>();
        List<uint> boxes = new List<uint>();
        foreach (CellBox box in part.Boxes)
        {
            Block material = wood[box.Material];
            if (!materials.Contains(material))
            {
                materials.Add(material);
            }

            int materialNumber = materials.IndexOf(material);
            boxes.Add(BlockEntityMicroBlock.ToUint(box.X1, box.Up1, box.Z1, box.X2, box.Up2, box.Z2, materialNumber));
        }

        BlockEntityMicroBlock? stumpPart = TreeRoot.PlaceChiselled(blockAccessor, chiselled, position, materials.ToArray(), boxes);
        if (stumpPart != null)
        {
            stumpPart.BlockName = TreeRoot.GiantStumpName;
            stumpPart.DecorIds = world.ChooseMossForChiselledBlock(random, TopMossAmount, GiantStump.GetSideMoss(part.Up));
        }
    }

    /// <summary>Moss on the whole blocks. The chiselled ones already got theirs.</summary>
    private void AddMoss(ForestWorld world, StumpShape shape, GiantNote note)
    {
        foreach (StumpBlock part in shape.Blocks)
        {
            if (part.IsFull && part.Up >= 0)
            {
                world.AddMoss(GetPosition(note, part), random, GiantStump.GetSideMoss(part.Up));
            }
        }
    }

    /// <summary>
    /// Puts rotten wood into the ground of the hollow, and moss and broken pieces of wood on it. The
    /// mushrooms and ferns come later, see ForestFloorModSystem.
    /// </summary>
    private void CoverGround(ForestWorld world, Dictionary<byte, Block> wood, GiantNote note, StumpShape shape, double crackAngle)
    {
        Block? debris = FindBlock("rottenlog-mid");
        foreach ((int x, int z, int floor) in shape.HollowColumns)
        {
            // Always draw all numbers, so that the result of one column does not change the next one.
            bool isRotten = random.NextFloat() < RottenGroundChance;
            bool hasDebris = random.NextFloat() < DebrisChance;
            BlockPos ground = new BlockPos(note.X + x, note.Ground + floor, note.Z + z, 0);
            if (isRotten)
            {
                blockAccessor.SetBlock(wood[GiantStump.Rotten].Id, ground);
            }

            world.AddMoss(ground, random, GroundMossAmount, fullMossChance: 0.3f);

            // Nothing may lie in the middle or in front of the crack, or the way in could be blocked.
            bool isAtWall = x * x + z * z > 9 && blockAccessor.GetBlock(ground.UpCopy(), BlockLayersAccess.Solid).Id == 0;
            if (hasDebris && isAtWall && debris != null && !GiantStump.IsWay(crackAngle, x, z))
            {
                blockAccessor.SetBlock(debris.Id, ground.UpCopy());
            }
        }
    }
}
