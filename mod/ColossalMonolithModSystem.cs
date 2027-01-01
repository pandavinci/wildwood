using System;
using System.Collections.Generic;
using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Builds the colossal monoliths at the places that GiantSiteModSystem has chosen, and keeps the
/// trees out of their clearings. Like the small monoliths, they are built before the trees grow.
/// </summary>
public class ColossalMonolithModSystem : ModSystem
{
    // Chance for moss on the top side of each chiselled block.
    private const float TopMossAmount = 0.95f;

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private MonolithClearing clearing = null!;
    private LCGRandom random = null!;
    private LCGRandom surroundingsRandom = null!;
    private PondDigger digger = null!;
    private bool hasLoggedError;

    private Block? chiselledBlock;
    private readonly List<Block> glowworms = new List<Block>();

    // The blocks for the pieces of a vine: the middle part and the lower end, for each side.
    private readonly Dictionary<BlockFacing, (Block Section, Block End)> vineBlocks = new Dictionary<BlockFacing, (Block Section, Block End)>();

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // After MonolithModSystem (0.45), because that one first cleans up the last clearing. The game
    // grows its trees at 0.5.
    public override double ExecuteOrder()
    {
        return 0.46;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        clearing = api.ModLoader.GetModSystem<MonolithClearing>();
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.Vegetation, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 56001);
        surroundingsRandom = new LCGRandom(serverApi.WorldManager.Seed + 56002);
        digger = new PondDigger(blockAccessor, forestWorld);
        chiselledBlock = forestWorld.FindBlock("chiseledblock");

        glowworms.Clear();
        foreach (string code in new[] { "glowworms-base1-short", "glowworms-base2-short" })
        {
            Block? glowworm = forestWorld.FindBlock(code);
            if (glowworm != null)
            {
                glowworms.Add(glowworm);
            }
        }

        vineBlocks.Clear();
        foreach (BlockFacing side in BlockFacing.HORIZONTALS)
        {
            Block? section = forestWorld.FindBlock("wildvine-section-" + side.Code);
            Block? end = forestWorld.FindBlock("wildvine-end-" + side.Code);
            if (section != null && end != null)
            {
                vineBlocks[side] = (section, end);
            }
        }
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        bool isEnabled = WildwoodConfigFile.Get(serverApi).ColossalMonoliths;
        if (forestWorld == null || chiselledBlock == null || !isEnabled)
        {
            return;
        }

        try
        {
            GiantNote? note = GiantNote.Find(serverApi, GiantKind.ColossalMonolith, request.ChunkX, request.ChunkZ);
            if (note == null)
            {
                return;
            }

            blockAccessor.BeginColumn();
            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            bool isOurChunk = note.ChunkX == request.ChunkX && note.ChunkZ == request.ChunkZ;
            if (isOurChunk)
            {
                TryBuild(forestWorld, chiselledBlock, mapChunk, note);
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
                Mod.Logger.Error("Building a colossal monolith failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void TryBuild(ForestWorld world, Block chiselled, IMapChunk mapChunk, GiantNote note)
    {
        // Since the place was chosen, a neighbour chunk may have added water or a ruin. So look again.
        bool isMagical = WildwoodConfigFile.Get(serverApi).MagicalPlaces;
        world.LoadNearbyStructures(note.ChunkX, note.ChunkZ, isMagical ? ForestWorld.ChunkSize : 0, ignoreGiants: true);
        string? problem = GiantSiteModSystem.CheckGround(note.Kind, world, blockAccessor, note.X, note.Z, out int _, isMagical);
        Block? rock = problem == null
            ? MonolithModSystem.FindLocalRock(serverApi, blockAccessor, mapChunk, note.X, note.Ground, note.Z)
            : null;
        if (rock == null)
        {
            GiantSiteModSystem.LogRejection(note.Kind, Mod.Logger, serverApi, world, note.X, note.Z, problem ?? "no rock found below the soil");
            return;
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        random.InitPositionSeed(note.ChunkX, note.ChunkZ);
        Random shapeRandom = new Random(ColossalSites.GetShapeSeed(serverApi.WorldManager.Seed, note.ChunkX, note.ChunkZ));
        StoneStyle style = StoneStyles.GetStyleOfChunk(serverApi.WorldManager.Seed, note.ChunkX, note.ChunkZ);
        ColossalShape shape = ColossalMonolith.Create(style, () => (float)shapeRandom.NextDouble());

        // A place beside the stone where a player can stand and look up at it. Measure its height now,
        // because the blocks of the stone would count as ground later.
        int viewX = note.X + note.Kind.ClearingRadius - 2;
        int viewGround = Math.Max(world.GetGroundHeight(viewX, note.Z), note.Ground);
        MagicalPlaces.Save(mapChunk, MagicalKind.Colossal, note.X, note.Ground, note.Z);

        // Plan everything before the first block is placed, because all of it would count as ground.
        MagicalPlan? surroundings = isMagical ? PlanSurroundings(world, shape, note) : null;
        if (surroundings != null)
        {
            surroundingsRandom.InitPositionSeed(note.ChunkX, note.ChunkZ);
            foreach (PondShape pond in surroundings.Ponds)
            {
                (int pondX, int pondZ) = MagicalPlan.GetMiddle(pond);
                digger.Dig(mapChunk, pond, pondX, pondZ, surroundingsRandom);
            }
        }

        int chiselledBlocks = BuildStone(world, chiselled, rock, shape, note);
        HangVines(shape, note);
        HangGlowworms(shape, note);
        if (surroundings != null)
        {
            BuildSurroundings(world, chiselled, rock, mapChunk, surroundings, note);
        }

        // One line per stone, so that it can be found again in server-main.log. "=" means that the
        // numbers don't count from the world spawn.
        Mod.Logger.Notification(
            "COLOSSAL monolith placed ({0} blocks, {1} of them chiselled, {2} ms). To see it: /tp ={3} {4} ={5}",
            shape.Blocks.Count,
            chiselledBlocks,
            stopwatch.ElapsedMilliseconds,
            viewX,
            viewGround + 2,
            note.Z);
    }

    // ------------------------------------------------------------------ Water, tree, roots and stones around it

    private MagicalPlan PlanSurroundings(ForestWorld world, ColossalShape shape, GiantNote note)
    {
        Dictionary<(int X, int Z), WaterColumn?> known = new Dictionary<(int X, int Z), WaterColumn?>();
        WaterColumn? GetColumn(int x, int z)
        {
            if (!known.TryGetValue((x, z), out WaterColumn? column))
            {
                column = world.GetWaterColumn(x, z);
                known[(x, z)] = column;
            }

            return column;
        }

        HashSet<(int X, int Y, int Z)> stone = new HashSet<(int X, int Y, int Z)>();
        foreach (MonolithBlock part in shape.Blocks)
        {
            stone.Add((note.X + part.X, note.Ground + 1 + part.Up, note.Z + part.Z));
        }

        // Its own random numbers, so that the stone is the same with and without its surroundings.
        Random random = new Random(ColossalSites.GetShapeSeed(serverApi.WorldManager.Seed, note.ChunkX, note.ChunkZ) ^ 1);
        return MagicalPlan.PlanColossal(
            note.X,
            note.Z,
            shape.EntranceAngle,
            stone,
            GetColumn,
            (x, z) => digger.IsReady && digger.GetGround(x, z) >= 0,
            digger.IsSolid,
            () => (float)random.NextDouble());
    }

    private void BuildSurroundings(ForestWorld world, Block chiselled, Block rock, IMapChunk mapChunk, MagicalPlan plan, GiantNote note)
    {
        ShapePlacer placer = new ShapePlacer(blockAccessor, world, chiselled);
        string wood = ShapeLook.GetTreeWood(world.GetClimate(mapChunk, note.X, note.Ground, note.Z).Temperature);
        ShapeLook? rootLook = ShapeLook.ForAncientWood(serverApi.World, TreeRoot.AncientRootName, wood, 0.9f, 0.35f);
        ShapeLook? treeLook = ShapeLook.ForAncientWood(serverApi.World, TreeRoot.AncientTreeName, wood, 0.9f, 0.25f);
        if (rootLook != null && treeLook != null)
        {
            placer.Place(plan.Roots, rootLook, surroundingsRandom);
            if (plan.Tree != null)
            {
                placer.Place(plan.Tree.Wood, treeLook, surroundingsRandom);
                placer.PlaceLeaves(plan.Tree, wood);
            }
        }

        double mossShare = WildwoodConfigFile.Get(serverApi).ShareOfBouldersWithMoss;
        foreach (List<ShapeBlock> boulder in plan.Boulders)
        {
            placer.Place(boulder, ShapeLook.ForBoulder(rock, mossShare), surroundingsRandom);
        }

        Mod.Logger.Notification(
            "Around the COLOSSAL monolith at ={0} ={1}: {2} new ponds, {3}, {4} blocks of roots, {5} small boulders",
            note.X, note.Z, plan.Ponds.Count, plan.Tree == null ? "no tree" : $"an ancient tree at ={plan.Tree.X} ={plan.Tree.Z}", plan.Roots.Count, plan.Boulders.Count);
    }

    // ------------------------------------------------------------------ Building

    private static BlockPos GetPosition(GiantNote note, int x, int up, int z)
    {
        return new BlockPos(note.X + x, note.Ground + 1 + up, note.Z + z, 0);
    }

    /// <returns>How many chiselled blocks were placed.</returns>
    private int BuildStone(ForestWorld world, Block chiselled, Block rock, ColossalShape shape, GiantNote note)
    {
        // Measure the ground first. Later the stone itself would count as ground.
        Dictionary<(int X, int Z), int> groundByColumn = new Dictionary<(int X, int Z), int>();
        foreach (MonolithBlock part in shape.Blocks)
        {
            if (!groundByColumn.ContainsKey((part.X, part.Z)))
            {
                groundByColumn[(part.X, part.Z)] = world.GetGroundHeight(note.X + part.X, note.Z + part.Z);
            }
        }

        int chiselledBlocks = 0;
        foreach (MonolithBlock part in shape.Blocks)
        {
            BlockPos position = GetPosition(note, part.X, part.Up, part.Z);
            bool isInGround = position.Y <= groundByColumn[(part.X, part.Z)];
            if (isInGround || part.Part == MonolithPart.FullRock)
            {
                // A chiselled block would leave a hole beside it in the ground, so use full rock there.
                blockAccessor.SetBlock(rock.Id, position);
                continue;
            }

            // In a creek, the water stays around the uneven blocks.
            Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
            PlaceChiselledPart(world, chiselled, rock, part, position);
            if (fluid.Id != 0)
            {
                blockAccessor.SetBlock(fluid.Id, position, BlockLayersAccess.Fluid);
            }

            chiselledBlocks++;
        }

        return chiselledBlocks;
    }

    private void PlaceChiselledPart(ForestWorld world, Block chiselled, Block rock, MonolithBlock part, BlockPos position)
    {
        (Block[] materials, List<uint> boxes) = ShapePlacer.Pack(part.Boxes, _ => rock);
        BlockEntityMicroBlock? stone = TreeRoot.PlaceChiselled(blockAccessor, chiselled, position, materials, boxes);
        if (stone != null)
        {
            stone.BlockName = Monolith.BlockName;
            stone.DecorIds = world.ChooseMossForChiselledBlock(random, TopMossAmount, ColossalMonolith.GetSideMoss(part.Up));
        }
    }

    private void HangVines(ColossalShape shape, GiantNote note)
    {
        foreach (VinePiece piece in shape.Vines)
        {
            BlockFacing side = BlockFacing.FromNormal(new Vec3i(piece.SideX, 0, piece.SideZ));
            BlockPos position = GetPosition(note, piece.X, piece.Up, piece.Z);
            bool isFree = blockAccessor.GetBlock(position, BlockLayersAccess.Solid).Id == 0;
            if (isFree && vineBlocks.TryGetValue(side, out (Block Section, Block End) blocks))
            {
                Block vine = piece.IsEnd ? blocks.End : blocks.Section;
                blockAccessor.SetBlock(vine.Id, position);
            }
        }
    }

    /// <summary>A faint light in the niche at the foot of the stone.</summary>
    private void HangGlowworms(ColossalShape shape, GiantNote note)
    {
        foreach ((int x, int up, int z) in shape.GlowSpots)
        {
            // On uneven ground, the niche can be partly filled with soil.
            BlockPos position = GetPosition(note, x, up, z);
            bool isFree = blockAccessor.GetBlock(position, BlockLayersAccess.Solid).Id == 0;
            if (isFree && glowworms.Count > 0)
            {
                Block glowworm = glowworms[random.NextInt(glowworms.Count)];
                blockAccessor.SetBlock(glowworm.Id, position);
            }
        }
    }
}
