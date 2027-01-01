using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Notes about the monolith of one chunk. The stone is built before the trees grow, but its moss,
/// mushrooms and ferns must come in the last step, see ForestFloorModSystem.
/// </summary>
/// <param name="Ground">Height of the lowest ground below the stone.</param>
/// <param name="Top">Height of its highest block.</param>
public sealed record MonolithNote(int X, int Z, int Ground, int Top)
{
    private const string StorageKey = "wildwood-monolith";

    /// <summary>Saves the note together with the chunk.</summary>
    public void Save(IMapChunk mapChunk)
    {
        int[] numbers = { X, Z, Ground, Top };
        byte[] bytes = new byte[numbers.Length * sizeof(int)];
        Buffer.BlockCopy(numbers, 0, bytes, 0, bytes.Length);
        mapChunk.SetModdata(StorageKey, bytes);
    }

    /// <summary>Reads the note of a chunk and deletes it there. Returns null without a monolith.</summary>
    public static MonolithNote? TakeFrom(IMapChunk mapChunk)
    {
        byte[]? bytes = mapChunk.GetModdata(StorageKey);
        if (bytes == null || bytes.Length != 4 * sizeof(int))
        {
            return null;
        }

        int[] numbers = new int[4];
        Buffer.BlockCopy(bytes, 0, numbers, 0, bytes.Length);
        mapChunk.RemoveModdata(StorageKey);
        return new MonolithNote(numbers[0], numbers[1], numbers[2], numbers[3]);
    }
}

/// <summary>
/// Builds the rare monoliths: huge standing stones, some with a little tree on top.
/// It runs before the trees grow. In a dense forest there would be no room left after them. The trees
/// then grow around the stone, see MonolithClearing.
/// </summary>
public class MonolithModSystem : ModSystem
{
    // A monolith needs a rather dense forest, and either much rain or a grove.
    private const float LowestForestDensity = 0.4f;
    private const float LowestRainfall = 0.45f;

    // The stone itself stands on the columns up to this distance. It starts at the lowest of them, so
    // it never hangs in the air. Higher ground on one side only hides a bit of its foot.
    private const int FootRadius = 4;
    private const int LargestStepBelowStone = 3;

    // No tree or plant of the game grows up to this distance, so that players can walk around the
    // stone. Trees of the neighbour chunks may already stand here, and then the stone gets another spot.
    private const int ClearingRadius = 6;

    // Up to this distance there must be dry and fairly even ground.
    private const int GroundRadius = 7;
    private const int LargestStepAround = 6;

    // Why a stone can't stand somewhere. These texts appear in the log.
    private const string BadGround = "water, a cave or no ground";
    private const string BesideStructure = "a building or ruin";
    private const string TreeInTheWay = "a tree of a neighbour chunk";
    private const string UnevenGround = "uneven ground";
    private const string NoRoom = "no room for the stone";

    // Chance for moss on each chiselled block. Moss likes the top sides most.
    private const float TopMossAmount = 0.95f;
    private const float SideMossAmount = 0.5f;

    // The little tree is a pine if the game has one, or else an oak.
    private static readonly string[] TreeWoods = { "pine", "oak" };

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private MonolithClearing clearing = null!;
    private WildwoodConfig config = null!;
    private LCGRandom random = null!;
    private Block? chiselledBlock;
    private Block? treeLog;
    private Block? treeLeaves;
    private bool hasLoggedError;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // The game grows its trees at 0.5, MonolithClearing runs at 0.51 and FallenWoodModSystem at 0.55.
    public override double ExecuteOrder()
    {
        return 0.45;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        clearing = api.ModLoader.GetModSystem<MonolithClearing>();
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.Vegetation, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 55001);
        chiselledBlock = forestWorld.FindBlock("chiseledblock");
        treeLog = null;
        treeLeaves = null;
        foreach (string wood in TreeWoods)
        {
            // "Placed" leaves don't wither. The game removes "grown" ones without a living tree.
            Block? log = forestWorld.FindBlock("log-placed-" + wood + "-ud");
            Block? leaves = forestWorld.FindBlock("leaves-placed-" + wood);
            if (log != null && leaves != null)
            {
                treeLog = log;
                treeLeaves = leaves;
                break;
            }
        }
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        // Normally there is nothing to do here. It only matters if an error in another mod skipped
        // the step that puts the heights of the last clearing back.
        clearing.Restore();

        // This is false for nearly all chunks, so the rest of this file costs almost nothing.
        bool isCandidate = MonolithSites.IsCandidate(serverApi.WorldManager.Seed, request.ChunkX, request.ChunkZ);
        if (forestWorld == null || chiselledBlock == null || !isCandidate || !config.SmallMonoliths)
        {
            return;
        }

        try
        {
            TryPlaceMonolith(forestWorld, chiselledBlock, request);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Placing a monolith failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void TryPlaceMonolith(ForestWorld world, Block chiselled, IChunkColumnGenerateRequest request)
    {
        blockAccessor.BeginColumn();
        IMapChunk mapChunk = request.Chunks[0].MapChunk;
        int middleX = request.ChunkX * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        int middleZ = request.ChunkZ * ForestWorld.ChunkSize + ForestWorld.ChunkSize / 2;
        string? forestProblem = FindForestProblem(world, mapChunk, middleX, middleZ);
        if (forestProblem != null)
        {
            LogRejection(world, middleX, middleZ, forestProblem);
            return;
        }

        long worldSeed = serverApi.WorldManager.Seed;
        random.InitPositionSeed(request.ChunkX, request.ChunkZ);
        world.LoadNearbyStructures(request.ChunkX, request.ChunkZ, 0);

        // The shape has its own random numbers, so it does not depend on the ground.
        bool wantsTree = MonolithSites.HasTree(worldSeed, request.ChunkX, request.ChunkZ, config.ShareOfSmallMonolithsWithTree);
        bool hasTree = treeLog != null && treeLeaves != null && wantsTree;
        Random shapeRandom = new Random(MonolithSites.GetShapeSeed(worldSeed, request.ChunkX, request.ChunkZ));
        StoneStyle style = StoneStyles.GetStyleOfChunk(worldSeed, request.ChunkX, request.ChunkZ);
        List<MonolithBlock> shape = Monolith.Create(style, hasTree, () => (float)shapeRandom.NextDouble());

        // Counts how many spots failed for each reason.
        Dictionary<string, int> spotsByProblem = new Dictionary<string, int>();
        foreach ((int offsetX, int offsetZ) in GetShifts(MonolithSites.LargestShift))
        {
            int x = middleX + offsetX;
            int z = middleZ + offsetZ;
            string? problem = CheckGround(world, x, z, out int lowestGround);
            if (problem == null && !HasRoom(world, shape, x, lowestGround, z))
            {
                problem = NoRoom;
            }

            if (problem != null)
            {
                spotsByProblem[problem] = spotsByProblem.GetValueOrDefault(problem) + 1;
                continue;
            }

            Block? rock = FindLocalRock(serverApi, blockAccessor, mapChunk, x, lowestGround, z);
            if (rock == null)
            {
                LogRejection(world, middleX, middleZ, "no rock found below the soil");
                return;
            }

            int groundBeside = world.GetGroundHeight(x + GroundRadius, z);
            int top = Build(world, chiselled, rock, shape, x, lowestGround, z);
            new MonolithNote(x, z, lowestGround, top).Save(mapChunk);
            ForestWorld.KeepSpringsAway(mapChunk, new BlockPos(x, lowestGround, z, 0), ClearingRadius, top - lowestGround + 1);
            MagicalPlaces.Save(mapChunk, MagicalKind.Monolith, x, lowestGround, z);
            clearing.Hide(mapChunk, x % ForestWorld.ChunkSize, z % ForestWorld.ChunkSize, ClearingRadius);

            // One line per stone, so that it can be found again in server-main.log. The command puts a
            // player beside it. "=" means that the numbers don't count from the world spawn.
            string treeText = hasTree ? "with" : "without";
            Mod.Logger.Notification(
                "Monolith {0} a little tree placed. To see it: /tp ={1} {2} ={3}",
                treeText,x + GroundRadius, groundBeside + 1, z);
            return;
        }

        List<string> problems = new List<string>();
        foreach ((string problem, int spots) in spotsByProblem)
        {
            problems.Add(problem + " (" + spots + " spots)");
        }

        LogRejection(world, middleX, middleZ, string.Join(", ", problems));
    }

    /// <summary>
    /// Writes one line about a candidate without a stone. There is only one candidate per 1120 x 1120
    /// blocks, so this can't fill the log.
    /// </summary>
    private void LogRejection(ForestWorld world, int x, int z, string reason)
    {
        int ground = world.GetGroundHeight(x, z);
        int heightForPlayer = ground == ForestWorld.UnknownHeight ? serverApi.World.SeaLevel : ground + 1;
        Mod.Logger.Notification("No monolith at the candidate /tp ={0} {1} ={2} because of: {3}", x, heightForPlayer, z, reason);
    }

    // ------------------------------------------------------------------ Finding a place

    /// <summary>Checks the climate and the forest around a position.</summary>
    /// <returns>Null in rather dense forest where it rains much, or in a grove. Otherwise the reason
    /// why no monolith fits here.</returns>
    private static string? FindForestProblem(ForestWorld world, IMapChunk mapChunk, int x, int z)
    {
        int ground = world.GetGroundHeight(x, z);
        if (ground == ForestWorld.UnknownHeight)
        {
            return BadGround;
        }

        (float temperature, float rainfall) = world.GetClimate(mapChunk, x, ground, z);
        bool isWetOrGrove = rainfall >= LowestRainfall || world.GetGroveStrength(x, z) > 0f;
        if (!isWetOrGrove || !ForestWorld.IsForestClimate(temperature, rainfall))
        {
            return $"the climate ({temperature:0.0} degrees, rain {rainfall:0.00})";
        }

        float forestDensity = world.GetForestDensity(mapChunk, x, ground, z);
        return forestDensity >= LowestForestDensity ? null : $"too few trees (density {forestDensity:0.00})";
    }

    /// <summary>Lists all shifts from the middle of the chunk to try, the smallest first.</summary>
    public static List<(int X, int Z)> GetShifts(int largestShift)
    {
        List<(int X, int Z)> shifts = new List<(int X, int Z)>();
        for (int offsetX = -largestShift; offsetX <= largestShift; offsetX++)
        {
            for (int offsetZ = -largestShift; offsetZ <= largestShift; offsetZ++)
            {
                shifts.Add((offsetX, offsetZ));
            }
        }

        // Shifts of the same length need a fixed order too, or the result could differ between runs.
        shifts.Sort((first, second) =>
        {
            int firstLength = first.X * first.X + first.Z * first.Z;
            int secondLength = second.X * second.X + second.Z * second.Z;
            return (firstLength, first.X, first.Z).CompareTo((secondLength, second.X, second.Z));
        });
        return shifts;
    }

    /// <summary>
    /// Checks the ground around a position.
    /// </summary>
    /// <param name="lowestGround">Receives the lowest ground below the stone, or UnknownHeight.</param>
    /// <returns>Null if the stone can stand here, otherwise the reason why not.</returns>
    private string? CheckGround(ForestWorld world, int middleX, int middleZ, out int lowestGround)
    {
        lowestGround = ForestWorld.UnknownHeight;
        int lowestBelow = int.MaxValue;
        int highestBelow = 0;
        int lowestAround = int.MaxValue;
        int highestAround = 0;
        for (int offsetX = -GroundRadius; offsetX <= GroundRadius; offsetX++)
        {
            for (int offsetZ = -GroundRadius; offsetZ <= GroundRadius; offsetZ++)
            {
                int squaredDistance = offsetX * offsetX + offsetZ * offsetZ;
                if (squaredDistance > GroundRadius * GroundRadius)
                {
                    continue;
                }

                int x = middleX + offsetX;
                int z = middleZ + offsetZ;
                int ground = world.GetGroundHeight(x, z);
                bool isUsable = ground != ForestWorld.UnknownHeight
                    && !world.HasFluid(x, ground + 1, z)
                    && !world.HasFluid(x, ground, z)
                    && world.HasSolidGround(x, ground, z);
                if (!isUsable)
                {
                    return BadGround;
                }

                if (!world.IsFreeOfStructures(x, ground, z))
                {
                    return BesideStructure;
                }

                // Two blocks above the ground is safely inside a trunk.
                Block blockAbove = blockAccessor.GetBlock(new BlockPos(x, ground + 2, z, 0), BlockLayersAccess.Solid);
                bool isTrunk = blockAbove.BlockMaterial == EnumBlockMaterial.Wood;
                if (isTrunk && squaredDistance <= ClearingRadius * ClearingRadius)
                {
                    return TreeInTheWay;
                }

                lowestAround = Math.Min(lowestAround, ground);
                highestAround = Math.Max(highestAround, ground);
                if (squaredDistance <= FootRadius * FootRadius)
                {
                    lowestBelow = Math.Min(lowestBelow, ground);
                    highestBelow = Math.Max(highestBelow, ground);
                }
            }
        }

        bool isEven = highestBelow - lowestBelow <= LargestStepBelowStone
            && highestAround - lowestAround <= LargestStepAround;
        if (!isEven)
        {
            return UnevenGround;
        }

        lowestGround = lowestBelow;
        return null;
    }

    /// <summary>True if every block of the stone and its tree finds only air, plants, leaves or ground.</summary>
    private bool HasRoom(ForestWorld world, List<MonolithBlock> shape, int middleX, int lowestGround, int middleZ)
    {
        foreach (MonolithBlock part in shape)
        {
            BlockPos position = new BlockPos(middleX + part.X, lowestGround + 1 + part.Up, middleZ + part.Z, 0);
            bool isBelowWorldTop = position.Y < blockAccessor.MapSizeY - 1;
            bool hasRoom = isBelowWorldTop && (world.CanPlaceAt(position) || world.CanDigAt(position, allowRock: true));
            if (!hasRoom || !world.IsFreeOfStructures(position.X, position.Y, position.Z))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns the rock that lies under this spot, for example granite, or null.</summary>
    public static Block? FindLocalRock(ICoreServerAPI serverApi, IBlockAccessor blockAccessor, IMapChunk mapChunk, int x, int ground, int z)
    {
        int indexInChunk = (z % ForestWorld.ChunkSize) * ForestWorld.ChunkSize + (x % ForestWorld.ChunkSize);
        Block? topRock = serverApi.World.GetBlock(mapChunk.TopRockIdMap[indexInChunk]);
        if (topRock?.Code != null && topRock.FirstCodePart() == "rock")
        {
            return topRock;
        }

        // Some terrain mods may not fill that map. Then look below the soil instead.
        for (int depth = 1; depth <= 12 && ground - depth > 0; depth++)
        {
            Block block = blockAccessor.GetBlock(new BlockPos(x, ground - depth, z, 0), BlockLayersAccess.Solid);
            if (block.Code != null && block.FirstCodePart() == "rock")
            {
                return block;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ Building

    /// <summary>Places all blocks of the stone and its tree.</summary>
    /// <returns>The height of the highest block.</returns>
    private int Build(ForestWorld world, Block chiselled, Block rock, List<MonolithBlock> shape, int middleX, int lowestGround, int middleZ)
    {
        // Measure the ground first. Later the stone itself would count as ground.
        Dictionary<(int X, int Z), int> groundByColumn = new Dictionary<(int X, int Z), int>();
        foreach (MonolithBlock part in shape)
        {
            groundByColumn[(part.X, part.Z)] = world.GetGroundHeight(middleX + part.X, middleZ + part.Z);
        }

        int top = lowestGround;
        foreach (MonolithBlock part in shape)
        {
            BlockPos position = new BlockPos(middleX + part.X, lowestGround + 1 + part.Up, middleZ + part.Z, 0);
            bool isInGround = position.Y <= groundByColumn[(part.X, part.Z)];
            if (isInGround)
            {
                // A chiselled block would leave a hole beside it in the ground, so use full rock.
                blockAccessor.SetBlock(rock.Id, position);
            }
            else
            {
                PlacePart(world, chiselled, rock, part, position);
                world.RemovePlant(position.X, position.Y + 1, position.Z);
            }

            top = Math.Max(top, position.Y);
        }

        return top;
    }

    private void PlacePart(ForestWorld world, Block chiselled, Block rock, MonolithBlock part, BlockPos position)
    {
        if (part.Part == MonolithPart.FullRock)
        {
            blockAccessor.SetBlock(rock.Id, position);
            return;
        }

        if (part.Part == MonolithPart.Leaves)
        {
            blockAccessor.SetBlock(treeLeaves!.Id, position);
            TreeFelling.Mark(blockAccessor, position);
            return;
        }

        // The game asks the first material how the block behaves, so wood comes first.
        (Block[] materials, List<uint> boxes) = ShapePlacer.Pack(
            part.Boxes.OrderByDescending(box => box.Material == Monolith.Wood),
            material => material == Monolith.Wood ? treeLog! : rock);
        if (part.Part == MonolithPart.Wood)
        {
            // Wood of the little tree, and maybe some rock. It counts as a tree root, so it gives a log.
            TreeRoot.TryPlace(blockAccessor, chiselled, position, materials, boxes);
            return;
        }

        BlockEntityMicroBlock? stone = TreeRoot.PlaceChiselled(blockAccessor, chiselled, position, materials, boxes);
        if (stone != null)
        {
            stone.BlockName = Monolith.BlockName;
            stone.DecorIds = world.ChooseMossForChiselledBlock(random, TopMossAmount, SideMossAmount);
        }
    }
}
