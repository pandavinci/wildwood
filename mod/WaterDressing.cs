using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Puts the stones and the wood of WaterPlan into all fresh water, inside and outside of forests.
/// FallenWoodModSystem calls it. The plants come much later, see WaterBanks.
/// </summary>
public sealed class WaterDressing
{
    // Drier land has hardly any wood, and its stones have no moss.
    private const float LowestRainfallForWood = 0.25f;
    private const float LowestRainfallForMoss = 0.4f;
    private const double WoodInDryLand = 0.3;

    private const float WoodMossAmount = 0.65f;

    // One entry in the note: the smallest and largest x and z of a pond, and the number of its character.
    private const string NoteKey = "wildwood-waters";
    private const int NumbersPerPond = 5;

    private readonly ICoreServerAPI serverApi;
    private readonly IWorldGenBlockAccessor blockAccessor;
    private readonly ForestWorld world;
    private readonly WildwoodConfig config;
    private readonly Block? chiselled;
    private readonly Block? branchWood;
    private readonly LCGRandom mossRandom;

    public WaterDressing(ICoreServerAPI serverApi, IWorldGenBlockAccessor blockAccessor, ForestWorld world, WildwoodConfig config)
    {
        this.serverApi = serverApi;
        this.blockAccessor = blockAccessor;
        this.world = world;
        this.config = config;
        chiselled = world.FindBlock("chiseledblock");

        // Without bark, because a cut log is bright at its ends, and a branch is mostly ends.
        branchWood = world.FindBlock("debarkedlog-veryaged-ud");
        mossRandom = new LCGRandom(serverApi.WorldManager.Seed + 58005);
    }

    /// <param name="chooseLog">Gives the upright, north-south or west-east log of a local tree. Null without any wood.</param>
    public void Dress(IMapChunk mapChunk, int startX, int startZ, List<WaterBody> waters, System.Func<BlockFacing, Block?> chooseLog)
    {
        if (!config.CreekBanks || waters.Count == 0)
        {
            return;
        }

        long worldSeed = serverApi.WorldManager.Seed;
        SaveCharacters(mapChunk, waters, worldSeed);
        if (chiselled == null)
        {
            return;
        }

        Random random = new Random(MonolithSites.GetShapeSeed(worldSeed, startX, startZ));
        mossRandom.InitPositionSeed(startX, startZ);
        (_, float rainfall) = world.GetClimate(mapChunk, startX + 16, world.GetMapHeight(startX + 16, startZ + 16), startZ + 16);
        List<int[]> magicalPonds = FindMagicalPonds(startX, startZ);
        ShapePlacer placer = new ShapePlacer(blockAccessor, world, chiselled);

        // The same columns for everything in this chunk. So a new stone does not count as ground for the next one.
        Dictionary<(int X, int Z), WaterColumn?> known = new Dictionary<(int X, int Z), WaterColumn?>();
        WaterColumn? GetColumn(int x, int z)
        {
            if (!known.TryGetValue((x, z), out WaterColumn? column))
            {
                // Only the 8 chunks around this one are ready to be changed.
                bool isInReach = x >= startX - ForestWorld.ChunkSize && x < startX + 2 * ForestWorld.ChunkSize
                    && z >= startZ - ForestWorld.ChunkSize && z < startZ + 2 * ForestWorld.ChunkSize;
                column = isInReach ? world.GetWaterColumn(x, z) : null;
                known[(x, z)] = column;
            }

            return column;
        }

        foreach (WaterBody water in waters)
        {
            if (!IsFreshWater(water))
            {
                continue;
            }

            // A magical pond already has its own stones. Its middle can be an island by now, so look for any
            // column near it. No other water lies so close to one of Wildwood's ponds.
            bool isMagical = magicalPonds.Exists(note => water.Columns.Any(column =>
                Math.Abs(column.X - note[0]) <= PondShape.Reach && Math.Abs(column.Z - note[2]) <= PondShape.Reach));
            WaterCharacter character = WaterCharacter.All[GetCharacter(water, worldSeed, startX, startZ)];
            WaterPlan plan = WaterPlan.Create(
                water,
                character,
                startX,
                startZ,
                isMagical ? 0 : config.BoulderAmount,
                config.SunkenWoodAmount * (rainfall < LowestRainfallForWood ? WoodInDryLand : 1),
                GetColumn,
                placer.IsFree,
                () => (float)random.NextDouble());
            Place(plan, placer, mapChunk, water, rainfall, chooseLog);
            if (plan.Boulders.Count + plan.FlatRocks.Count + plan.Branches.Count + plan.Wood.Count > 0)
            {
                (int x, int z) = water.FirstColumn;
                LogDebug($"{water.Kind} ({character.Name}) at ={x} ={z}: {plan.Boulders.Count} stones, {plan.FlatRocks.Count} flat rocks, "
                    + $"{plan.Branches.Count} branches, {plan.Wood.Count} logs and stumps{(plan.HasJumble ? ", stuck in a ravine" : "")}");
            }

            if (plan.Formation.Count > 0)
            {
                ShapeBlock first = plan.Formation[0][0];
                LogDebug($"Rock formation at a {water.Kind}. To see it: /tp ={first.X} {first.Y + 8} ={first.Z}");
            }
        }
    }

    private void LogDebug(string message)
    {
        serverApi.Logger.Debug("[wildwood] {0}", message);
    }

    private void Place(WaterPlan plan, ShapePlacer placer, IMapChunk mapChunk, WaterBody water, float rainfall, System.Func<BlockFacing, Block?> chooseLog)
    {
        foreach (WoodInWater wood in plan.Wood)
        {
            Block? log = chooseLog(wood.IsStump ? BlockFacing.UP : wood.AlongX ? BlockFacing.EAST : BlockFacing.NORTH);
            if (log != null)
            {
                wood.Shape.ForEach(block => PlaceInWater(block, log, TreeRoot.RootName));
                ShapeBlock first = wood.Shape[0];
                LogDebug($"Sunken {(wood.IsStump ? "stump" : "log")} at ={first.X} {first.Y + 3} ={first.Z}");
            }
        }

        Block? twig = branchWood ?? chooseLog(BlockFacing.UP);
        foreach (List<ShapeBlock> branch in plan.Branches)
        {
            if (twig != null)
            {
                branch.ForEach(block => PlaceInWater(block, twig, TreeRoot.BranchName));
            }
        }

        (int x, int z) = water.FirstColumn;
        List<List<ShapeBlock>> stones = plan.Boulders.Concat(plan.FlatRocks).Concat(plan.Formation).ToList();
        Block? rock = stones.Count == 0
            ? null
            : MonolithModSystem.FindLocalRock(serverApi, blockAccessor, mapChunk, x, world.GetGroundHeight(x, z), z);
        if (rock != null)
        {
            ShapeLook look = ShapeLook.ForBoulder(rock, rainfall < LowestRainfallForMoss ? 0 : config.ShareOfBouldersWithMoss);
            stones.ForEach(boulder => placer.Place(boulder, look, mossRandom));
        }
    }

    /// <summary>False for the sea and for lava. Lakes of ice get stones on their banks only.</summary>
    private bool IsFreshWater(WaterBody water)
    {
        (int x, int z) = water.FirstColumn;
        int ground = world.GetGroundHeight(x, z);
        for (int y = ground + 1; y > ground - 4 && y > 0; y--)
        {
            Block fluid = blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Fluid);
            if (fluid.Id != 0)
            {
                return fluid.LiquidCode == "water" || fluid.Code.Path == "lakeice";
            }
        }

        return false;
    }

    /// <summary>The first material of a chiselled block, or null for all other blocks. For the tests.</summary>
    public static Block? GetChiselledMaterial(IWorldAccessor game, BlockPos position)
    {
        return game.BlockAccessor.GetBlockEntity(position) is BlockEntityMicroBlock { BlockIds.Length: > 0 } part
            ? game.GetBlock(part.BlockIds[0])
            : null;
    }

    /// <summary>True for the half blocks at the rim of a flat rock. For the tests.</summary>
    public static bool IsHalfRock(IWorldAccessor game, BlockPos position)
    {
        return game.BlockAccessor.GetBlockEntity(position) is BlockEntityMicroBlock { VoxelCuboids.Count: 1 } part
            && part.VoxelCuboids[0] == BlockEntityMicroBlock.ToUint(0, 0, 0, 16, 8, 16, 0)
            && GetChiselledMaterial(game, position)?.BlockMaterial == EnumBlockMaterial.Stone;
    }

    private void PlaceInWater(ShapeBlock block, Block log, string name)
    {
        BlockPos position = new BlockPos(block.X, block.Y, block.Z, 0);
        Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
        if (block.IsFull)
        {
            blockAccessor.SetBlock(log.Id, position);
        }
        else
        {
            List<uint> boxes = block.Boxes.ConvertAll(box => BlockEntityMicroBlock.ToUint(box.X1, box.Up1, box.Z1, box.X2, box.Up2, box.Z2, 0));
            TreeRoot.TryPlace(blockAccessor, chiselled!, position, new[] { log }, boxes, name);
        }

        world.RemovePlant(position.X, position.Y + 1, position.Z);
        world.RemovePlantBelow(position);
        if (fluid.Id != 0)
        {
            // The water stays in the same place as the wood. Otherwise there would be a hole in the pond.
            blockAccessor.SetBlock(fluid.Id, position, BlockLayersAccess.Fluid);
        }
        else if (block.IsFull)
        {
            world.AddMoss(position, mossRandom, WoodMossAmount);
        }
        else if (log != branchWood && blockAccessor.GetBlockEntity(position) is BlockEntityMicroBlock wood)
        {
            wood.DecorIds = world.ChooseMossForChiselledBlock(mossRandom, topAmount: 0.95f, sideAmount: 0.5f);
        }
    }

    // ------------------------------------------------------------------ Notes for the plants

    private static int GetCharacter(WaterBody water, long worldSeed, int startX, int startZ)
    {
        return water.Kind == WaterKind.Pond
            ? WaterCharacter.ChooseForPond(worldSeed, water.FirstColumn)
            : WaterCharacter.ChooseForArea(worldSeed, startX, startZ);
    }

    /// <summary>Saves where the ponds of this chunk are. Looking for them again would take longer.</summary>
    private static void SaveCharacters(IMapChunk mapChunk, List<WaterBody> waters, long worldSeed)
    {
        List<int> note = new List<int>();
        foreach (WaterBody water in waters)
        {
            if (water.Kind != WaterKind.Pond)
            {
                continue;
            }

            (int smallestX, int smallestZ) = (int.MaxValue, int.MaxValue);
            (int largestX, int largestZ) = (0, 0);
            foreach ((int x, int z) in water.Columns)
            {
                (smallestX, smallestZ) = (Math.Min(smallestX, x), Math.Min(smallestZ, z));
                (largestX, largestZ) = (Math.Max(largestX, x), Math.Max(largestZ, z));
            }

            note.AddRange(new[] { smallestX, smallestZ, largestX, largestZ, WaterCharacter.ChooseForPond(worldSeed, water.FirstColumn) });
        }

        if (note.Count > 0)
        {
            mapChunk.SetModdata(NoteKey, note.ToArray());
        }
    }

    /// <summary>Gives the character of the water at a column. The notes of the chunks around count too.</summary>
    /// <param name="margin">A column belongs to a pond up to this far from it.</param>
    public static System.Func<int, int, WaterCharacter> LoadCharacters(IBlockAccessor blockAccessor, long worldSeed, int startX, int startZ, int margin)
    {
        List<int[]> notes = LoadNotes(blockAccessor, startX, startZ, NoteKey);
        return (x, z) =>
        {
            foreach (int[] note in notes)
            {
                for (int first = 0; first + NumbersPerPond <= note.Length; first += NumbersPerPond)
                {
                    bool isInside = x >= note[first] - margin && z >= note[first + 1] - margin && x <= note[first + 2] + margin && z <= note[first + 3] + margin;
                    if (isInside && note[first + 4] >= 0 && note[first + 4] < WaterCharacter.All.Length)
                    {
                        return WaterCharacter.All[note[first + 4]];
                    }
                }
            }

            return WaterCharacter.All[WaterCharacter.ChooseForArea(worldSeed, startX, startZ)];
        };
    }

    private List<int[]> FindMagicalPonds(int startX, int startZ)
    {
        return config.MagicalPlaces
            ? LoadNotes(blockAccessor, startX, startZ, PondModSystem.MagicalNoteKey).FindAll(note => note.Length == 3)
            : new List<int[]>();
    }

    /// <summary>The notes of a chunk and its 8 neighbours.</summary>
    private static List<int[]> LoadNotes(IBlockAccessor blockAccessor, int startX, int startZ, string key)
    {
        List<int[]> notes = new List<int[]>();
        for (int number = 0; number < 9; number++)
        {
            int chunkX = startX / ForestWorld.ChunkSize + number % 3 - 1;
            int chunkZ = startZ / ForestWorld.ChunkSize + number / 3 - 1;
            bool isInsideWorld = chunkX >= 0
                && chunkZ >= 0
                && chunkX < blockAccessor.MapSizeX / ForestWorld.ChunkSize
                && chunkZ < blockAccessor.MapSizeZ / ForestWorld.ChunkSize;
            IMapChunk? mapChunk = isInsideWorld ? blockAccessor.GetMapChunk(chunkX, chunkZ) : null;
            if (mapChunk?.GetModdata<int[]>(key) is { } note)
            {
                notes.Add(note);
            }
        }

        return notes;
    }
}
