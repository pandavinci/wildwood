using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>What kind of block one part of a monolith becomes.</summary>
public enum MonolithPart
{
    /// <summary>A normal full block of rock.</summary>
    FullRock,

    /// <summary>A chiselled block of rock.</summary>
    ChiselledRock,

    /// <summary>A chiselled block with wood of the little tree, and sometimes some rock.</summary>
    Wood,

    /// <summary>A block of leaves.</summary>
    Leaves,
}

/// <summary>One block of a monolith.</summary>
/// <param name="X">Blocks east of the middle. Negative means west.</param>
/// <param name="Up">Height. 0 is the first block above the lowest ground, and -1 lies in the ground.</param>
/// <param name="Z">Blocks south of the middle. Negative means north.</param>
/// <param name="Boxes">What is inside a chiselled block. Empty for full rock and leaves.</param>
public sealed record MonolithBlock(int X, int Up, int Z, MonolithPart Part, List<CellBox> Boxes);

/// <summary>
/// The shape of a huge standing stone. Its outline depends on the style of its area. It leans a little and is
/// worn by the weather. Some carry a small, bent tree whose roots grip the stone.
/// The shape is made of coarse cells, see CellGrid. 4 cells are one block.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class Monolith
{
    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    // The stone and its tree never reach further than this many blocks from the middle.
    public const int Reach = 6;

    // How many blocks of the stone are hidden in the ground.
    public const int BuriedBlocks = 2;

    // Height above the ground in blocks.
    public const int SmallestHeight = 4;
    public const int LargestHeight = 18;

    // Room above the highest stone for the little tree, in blocks.
    private const int RoomForTree = 8;

    // What a cell is made of.
    public const byte Rock = 1;
    public const byte Wood = 2;

    // The first line of the name of the chiselled blocks, small and colossal. Saved with the world.
    private const string NameStart = "Standing stone\n";

    /// <summary>The name of the chiselled blocks. The game shows both lines to the player.</summary>
    public const string BlockName = NameStart + "Older than the forest around it";

    // Blocks of rock that are nearly full become completely full. They are cheaper to draw.
    private const int NearlyFull = CellGrid.CellsInFullBlock * 7 / 8;

    // Older versions used so many random numbers for things that are gone. They are still taken, or every
    // little tree of an existing world seed would change its shape.
    private const int UnusedRandomNumbers = 3456;

    /// <summary>The end of a branch, where a pad of leaves grows. The position is in cells.</summary>
    /// <param name="PadRadius">Radius of the pad in blocks.</param>
    /// <param name="HasCap">True: a smaller second layer lies on top of the pad.</param>
    private readonly record struct BranchEnd(double X, double Up, double Z, double PadRadius, bool HasCap);

    /// <summary>True for the chiselled blocks of all standing stones, also those since 0.8.0, whose second line differs.</summary>
    public static bool IsBlockName(string? name)
    {
        return name?.StartsWith(NameStart, StringComparison.Ordinal) == true;
    }

    /// <summary>Creates one monolith of a style.</summary>
    /// <param name="hasTree">True: a little tree grows on top.</param>
    /// <param name="nextRandom">Gives a new random number from 0 to 1 each time.</param>
    public static List<MonolithBlock> Create(StoneStyle style, bool hasTree, Func<float> nextRandom)
    {
        return Create(StoneOutlines.Choose(style, nextRandom), hasTree, nextRandom);
    }

    /// <summary>The same with a fixed outline.</summary>
    public static List<MonolithBlock> Create(StoneOutline outline, bool hasTree, Func<float> nextRandom)
    {
        const int blocksAcross = 2 * Reach + 1;
        CellGrid grid = new CellGrid(blocksAcross, BuriedBlocks + LargestHeight + RoomForTree, blocksAcross);
        double middle = grid.SizeX / 2.0;

        NaturalStone stone = AddStone(grid, middle, outline, hasTree, nextRandom);
        double topX = middle + stone.LeanX * CellsPerBlock;
        double topZ = middle + stone.LeanZ * CellsPerBlock;
        FillNearlyFullBlocks(grid);

        // The lowest cell in the middle always belongs to the stone.
        grid.CleanUp((int)middle, 0, (int)middle);

        // The blocks with leaves, as positions in the grid counted in blocks.
        HashSet<(int X, int Up, int Z)> leaves = new HashSet<(int X, int Up, int Z)>();
        List<BranchEnd> branchEnds = hasTree
            ? AddTree(grid, (int)topX, (int)topZ, nextRandom)
            : new List<BranchEnd>();

        RemoveTinyBitsOfWood(grid);
        grid.CleanUp((int)middle, 0, (int)middle);
        if (hasTree)
        {
            // The leaves come last, because cleaning up can remove the thin end of a branch.
            foreach (BranchEnd branchEnd in branchEnds)
            {
                AddLeafPad(grid, branchEnd, leaves);
            }

            leaves = KeepLeavesAtBranches(grid, leaves);
        }

        // The front of a planned stone always looks to the south, so turn half of them.
        List<MonolithBlock> blocks = SplitIntoBlocks(grid, leaves);
        return nextRandom() < 0.5f ? blocks.ConvertAll(ColossalMonolith.Turn) : blocks;
    }

    // ------------------------------------------------------------------ The stone

    /// <summary>Fills the cells of the stone.</summary>
    private static NaturalStone AddStone(CellGrid grid, double middle, StoneOutline outline, bool hasTree, Func<float> nextRandom)
    {
        NaturalStone stone = new NaturalStone(outline, isSmall: true, hasTree, nextRandom);
        for (int x = 0; x < grid.SizeX; x++)
        {
            for (int up = 0; up < grid.SizeUp; up++)
            {
                for (int z = 0; z < grid.SizeZ; z++)
                {
                    if (stone.IsInside((x + 0.5 - middle) / CellsPerBlock, (up + 0.5) / CellsPerBlock - BuriedBlocks, (z + 0.5 - middle) / CellsPerBlock))
                    {
                        grid.Set(x, up, z, Rock);
                    }
                }
            }
        }

        for (int number = 0; number < UnusedRandomNumbers; number++)
        {
            nextRandom();
        }

        return stone;
    }

    private static void FillNearlyFullBlocks(CellGrid grid)
    {
        foreach ((int blockX, int blockUp, int blockZ) in GetAllBlocks(grid))
        {
            if (grid.CountCells(blockX, blockUp, blockZ) >= NearlyFull)
            {
                ReplaceInBlock(grid, blockX, blockUp, blockZ, CellGrid.Empty, Rock);
            }
        }
    }

    // ------------------------------------------------------------------ The little tree

    /// <summary>The wood of a small, bent tree, like a bonsai.</summary>
    /// <returns>The ends of the trunk and its branches, where the leaves belong.</returns>
    private static List<BranchEnd> AddTree(CellGrid grid, int trunkX, int trunkZ, Func<float> nextRandom)
    {
        List<BranchEnd> branchEnds = new List<BranchEnd>();
        int topOfStone = FindTop(grid, trunkX, trunkZ);

        // Roots first. The trunk may then cover their beginnings.
        double firstRootAngle = nextRandom() * 360.0;
        int rootCount = 4 + (int)(nextRandom() * 2);
        for (int root = 0; root < rootCount; root++)
        {
            double angle = firstRootAngle + root * 360.0 / rootCount + Between(-15, 15, nextRandom);
            int length = (int)Between(11, 20, nextRandom);
            GrowRootOverStone(grid, trunkX, topOfStone + 1, trunkZ, angle, length);
        }

        // The trunk first leans far to one side, and then turns back up.
        double direction = nextRandom() * 360.0;
        double sway = nextRandom() < 0.5f ? -1.0 : 1.0;
        double trunkLength = Between(20, 24, nextRandom);
        const double stepLength = 0.5;
        int stepCount = (int)(trunkLength / stepLength);
        double x = trunkX + 0.5;
        double up = topOfStone + 1.0;
        double z = trunkZ + 0.5;
        for (int step = 0; step < stepCount; step++)
        {
            double partOfLength = (double)step / stepCount;
            double radius = 2.1 - 0.9 * partOfLength;
            grid.FillBall(x, up, z, radius, Wood, keepOtherMaterials: true);

            // The first branch goes to one side and the second one to the other side.
            bool isFirstBranch = step == (int)(stepCount * 0.35);
            bool isSecondBranch = step == (int)(stepCount * 0.6);
            if (isFirstBranch || isSecondBranch)
            {
                double side = isFirstBranch ? sway : -sway;
                double branchDirection = direction + side * Between(80, 120, nextRandom);
                double branchLength = isFirstBranch ? Between(6, 8, nextRandom) : Between(4, 6, nextRandom);
                (double endX, double endUp, double endZ) = GrowStraight(grid, x, up, z, branchDirection, 5.0, branchLength, 1.25);
                branchEnds.Add(new BranchEnd(endX, endUp, endZ, PadRadius: 1.3, HasCap: false));
            }

            // 90 degrees points straight up. The numbers make a bow shaped like the letter S.
            double steepness = 80.0 - 45.0 * Math.Sin(partOfLength * Math.PI);
            double currentDirection = direction + sway * 100.0 * partOfLength;
            (x, up, z) = MoveOn(x, up, z, currentDirection, steepness, stepLength);
        }

        branchEnds.Add(new BranchEnd(x, up, z, PadRadius: 1.9, HasCap: true));
        return branchEnds;
    }

    /// <summary>
    /// Returns only the leaves that hang on a branch, directly or through other leaves.
    /// </summary>
    private static HashSet<(int X, int Up, int Z)> KeepLeavesAtBranches(CellGrid grid, HashSet<(int X, int Up, int Z)> leaves)
    {
        // Wood wins where a branch grows through a pad.
        leaves.RemoveWhere(position => grid.CountCells(position.X, position.Up, position.Z) > 0);

        // Start at all blocks with wood, and walk on through the leaves that touch them.
        Queue<(int X, int Up, int Z)> openBlocks = new Queue<(int X, int Up, int Z)>();
        foreach ((int blockX, int blockUp, int blockZ) in GetAllBlocks(grid))
        {
            if (CountInBlock(grid, blockX, blockUp, blockZ, Wood) > 0)
            {
                openBlocks.Enqueue((blockX, blockUp, blockZ));
            }
        }

        HashSet<(int X, int Up, int Z)> connectedLeaves = new HashSet<(int X, int Up, int Z)>();
        while (openBlocks.Count > 0)
        {
            (int x, int up, int z) = openBlocks.Dequeue();
            (int X, int Up, int Z)[] neighbours =
            {
                (x + 1, up, z), (x - 1, up, z), (x, up + 1, z), (x, up - 1, z), (x, up, z + 1), (x, up, z - 1),
            };
            foreach ((int X, int Up, int Z) neighbour in neighbours)
            {
                if (leaves.Contains(neighbour) && connectedLeaves.Add(neighbour))
                {
                    openBlocks.Enqueue(neighbour);
                }
            }
        }

        return connectedLeaves;
    }

    /// <summary>The highest filled cell of a column, or -1.</summary>
    private static int FindTop(CellGrid grid, int x, int z)
    {
        int up = grid.SizeUp - 1;
        while (up >= 0 && grid.Get(x, up, z) == CellGrid.Empty)
        {
            up--;
        }

        return up;
    }

    /// <summary>
    /// Lets a root run over the stone like water: outwards while there is stone below it, and down
    /// along the side of the stone where there is none.
    /// </summary>
    private static void GrowRootOverStone(CellGrid grid, int startX, int startUp, int startZ, double angle, int length)
    {
        double angleInRadians = angle * Math.PI / 180.0;
        double directionX = Math.Cos(angleInRadians);
        double directionZ = Math.Sin(angleInRadians);
        bool runsMostlyAlongX = Math.Abs(directionX) > Math.Abs(directionZ);
        double exactX = startX + 0.5;
        double exactZ = startZ + 0.5;
        int up = startUp;
        for (int step = 0; step < length; step++)
        {
            int x = (int)Math.Floor(exactX);
            int z = (int)Math.Floor(exactZ);

            // The root is two cells wide. The second one lies beside the first, across its direction.
            SetWoodOnFreeCell(grid, x, up, z);
            SetWoodOnFreeCell(grid, runsMostlyAlongX ? x : x + 1, up, runsMostlyAlongX ? z + 1 : z);

            // Near the trunk the root is also two cells high.
            bool isThick = step < length / 3;
            if (isThick)
            {
                SetWoodOnFreeCell(grid, x, up + 1, z);
            }

            bool hasStoneBelow = grid.Get(x, up - 1, z) == Rock;
            if (!hasStoneBelow)
            {
                up--;
                continue;
            }

            exactX += directionX;
            exactZ += directionZ;

            // The stone may be higher at the next position. Then climb over the bump.
            while (grid.Get((int)Math.Floor(exactX), up, (int)Math.Floor(exactZ)) == Rock)
            {
                up++;
                SetWoodOnFreeCell(grid, x, up, z);
            }

            // A diagonal step would only touch with an edge. Fill the corner to stay connected.
            SetWoodOnFreeCell(grid, (int)Math.Floor(exactX), up, z);
        }
    }

    private static void SetWoodOnFreeCell(CellGrid grid, int x, int up, int z)
    {
        if (grid.Get(x, up, z) == CellGrid.Empty)
        {
            grid.Set(x, up, z, Wood);
        }
    }

    /// <summary>Draws a straight branch, and returns where it ends.</summary>
    private static (double X, double Up, double Z) GrowStraight(CellGrid grid, double x, double up, double z, double direction, double steepness, double length, double radius)
    {
        const double stepLength = 0.5;
        for (double grown = 0.0; grown < length; grown += stepLength)
        {
            grid.FillBall(x, up, z, radius, Wood, keepOtherMaterials: true);
            (x, up, z) = MoveOn(x, up, z, direction, steepness, stepLength);
        }

        return (x, up, z);
    }

    /// <summary>Goes one step into a direction. Both angles are in degrees.</summary>
    private static (double X, double Up, double Z) MoveOn(double x, double up, double z, double direction, double steepness, double stepLength)
    {
        double directionInRadians = direction * Math.PI / 180.0;
        double steepnessInRadians = steepness * Math.PI / 180.0;
        double sideways = Math.Cos(steepnessInRadians) * stepLength;
        double newX = x + Math.Cos(directionInRadians) * sideways;
        double newUp = up + Math.Sin(steepnessInRadians) * stepLength;
        double newZ = z + Math.Sin(directionInRadians) * sideways;
        return (newX, newUp, newZ);
    }

    /// <summary>
    /// Adds a flat, round pad of leaf blocks around the end of a branch. Leaves are real blocks and
    /// not chiselled ones, because the game can't give chiselled leaves the right colour.
    /// </summary>
    /// <param name="leaves">The positions of the leaf blocks get added here.</param>
    private static void AddLeafPad(CellGrid grid, BranchEnd branchEnd, HashSet<(int X, int Up, int Z)> leaves)
    {
        // Find the block with wood that is closest to the end of the branch. The pad grows around it.
        double endX = branchEnd.X / CellsPerBlock;
        double endUp = branchEnd.Up / CellsPerBlock;
        double endZ = branchEnd.Z / CellsPerBlock;
        double middleX = endX;
        double middleZ = endZ;
        int layer = (int)endUp;
        double shortestDistance = double.MaxValue;
        foreach ((int blockX, int blockUp, int blockZ) in GetAllBlocks(grid))
        {
            double differenceX = blockX + 0.5 - endX;
            double differenceUp = blockUp + 0.5 - endUp;
            double differenceZ = blockZ + 0.5 - endZ;
            double distance = differenceX * differenceX + differenceUp * differenceUp + differenceZ * differenceZ;
            if (distance < shortestDistance && CountInBlock(grid, blockX, blockUp, blockZ, Wood) > 0)
            {
                shortestDistance = distance;
                middleX = blockX + 0.5;
                middleZ = blockZ + 0.5;
                layer = blockUp;
            }
        }

        int layerCount = branchEnd.HasCap ? 2 : 1;
        for (int layerAbove = 0; layerAbove < layerCount; layerAbove++)
        {
            double layerRadius = branchEnd.PadRadius - layerAbove;
            for (int blockX = 0; blockX < grid.SizeX / CellsPerBlock; blockX++)
            {
                for (int blockZ = 0; blockZ < grid.SizeZ / CellsPerBlock; blockZ++)
                {
                    double distanceX = blockX + 0.5 - middleX;
                    double distanceZ = blockZ + 0.5 - middleZ;
                    bool isInside = distanceX * distanceX + distanceZ * distanceZ <= layerRadius * layerRadius;
                    bool fits = (layer + layerAbove) * CellsPerBlock < grid.SizeUp;
                    if (isInside && fits)
                    {
                        leaves.Add((blockX, layer + layerAbove, blockZ));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Every block with wood gives one log. So a block of rock should not have a tiny bit of wood in
    /// it. There, the root simply ends earlier.
    /// </summary>
    private static void RemoveTinyBitsOfWood(CellGrid grid)
    {
        const int fewestWoodCells = 6;
        foreach ((int blockX, int blockUp, int blockZ) in GetAllBlocks(grid))
        {
            int allCells = grid.CountCells(blockX, blockUp, blockZ);
            int woodCells = CountInBlock(grid, blockX, blockUp, blockZ, Wood);
            bool hasRock = allCells > woodCells;
            if (hasRock && woodCells < fewestWoodCells)
            {
                ReplaceInBlock(grid, blockX, blockUp, blockZ, Wood, CellGrid.Empty);
            }
        }
    }

    // ------------------------------------------------------------------ Working with whole blocks

    private static IEnumerable<(int X, int Up, int Z)> GetAllBlocks(CellGrid grid)
    {
        for (int blockX = 0; blockX < grid.SizeX / CellsPerBlock; blockX++)
        {
            for (int blockUp = 0; blockUp < grid.SizeUp / CellsPerBlock; blockUp++)
            {
                for (int blockZ = 0; blockZ < grid.SizeZ / CellsPerBlock; blockZ++)
                {
                    yield return (blockX, blockUp, blockZ);
                }
            }
        }
    }

    private static int CountInBlock(CellGrid grid, int blockX, int blockUp, int blockZ, byte material)
    {
        int count = 0;
        for (int x = 0; x < CellsPerBlock; x++)
        {
            for (int up = 0; up < CellsPerBlock; up++)
            {
                for (int z = 0; z < CellsPerBlock; z++)
                {
                    byte cell = grid.Get(blockX * CellsPerBlock + x, blockUp * CellsPerBlock + up, blockZ * CellsPerBlock + z);
                    count += cell == material ? 1 : 0;
                }
            }
        }

        return count;
    }

    private static void ReplaceInBlock(CellGrid grid, int blockX, int blockUp, int blockZ, byte oldMaterial, byte newMaterial)
    {
        for (int x = blockX * CellsPerBlock; x < (blockX + 1) * CellsPerBlock; x++)
        {
            for (int up = blockUp * CellsPerBlock; up < (blockUp + 1) * CellsPerBlock; up++)
            {
                for (int z = blockZ * CellsPerBlock; z < (blockZ + 1) * CellsPerBlock; z++)
                {
                    if (grid.Get(x, up, z) == oldMaterial)
                    {
                        grid.Set(x, up, z, newMaterial);
                    }
                }
            }
        }
    }

    /// <summary>Lists all blocks, from the lowest to the highest.</summary>
    private static List<MonolithBlock> SplitIntoBlocks(CellGrid grid, HashSet<(int X, int Up, int Z)> leaves)
    {
        List<MonolithBlock> blocks = new List<MonolithBlock>();
        foreach ((int blockX, int blockUp, int blockZ) in GetAllBlocks(grid))
        {
            int x = blockX - Reach;
            int up = blockUp - BuriedBlocks;
            int z = blockZ - Reach;
            int allCells = grid.CountCells(blockX, blockUp, blockZ);
            if (allCells == 0)
            {
                if (leaves.Contains((blockX, blockUp, blockZ)))
                {
                    blocks.Add(new MonolithBlock(x, up, z, MonolithPart.Leaves, new List<CellBox>()));
                }

                continue;
            }

            int rockCells = CountInBlock(grid, blockX, blockUp, blockZ, Rock);
            if (rockCells == CellGrid.CellsInFullBlock)
            {
                blocks.Add(new MonolithBlock(x, up, z, MonolithPart.FullRock, new List<CellBox>()));
                continue;
            }

            bool hasWood = CountInBlock(grid, blockX, blockUp, blockZ, Wood) > 0;
            MonolithPart part = hasWood ? MonolithPart.Wood : MonolithPart.ChiselledRock;
            blocks.Add(new MonolithBlock(x, up, z, part, grid.FindBoxes(blockX, blockUp, blockZ)));
        }

        blocks.Sort((first, second) => first.Up.CompareTo(second.Up));
        return blocks;
    }

    // ------------------------------------------------------------------ Small helpers

    private static double Between(double smallest, double largest, Func<float> nextRandom)
    {
        return smallest + (largest - smallest) * nextRandom();
    }
}
