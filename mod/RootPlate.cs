using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// One box of root or soil inside a block. A chiselled block is made of 16 x 16 x 16 small cubes,
/// and all numbers here count those cubes, from 0 to 16.
/// </summary>
/// <param name="IsSoil">True for soil, false for wood.</param>
public readonly record struct PlateBox(int Across1, int Up1, int Back1, int Across2, int Up2, int Back2, bool IsSoil);

/// <summary>One block of the root plate, with everything that is inside it.</summary>
/// <param name="Across">Position across the trunk. The trunk goes from 0 to its thickness - 1.</param>
/// <param name="Up">Height above the ground. 0 is the first block above it.</param>
/// <param name="Back">Distance from the trunk. 0 touches the end of the trunk.</param>
public sealed record PlateBlock(int Across, int Up, int Back, List<PlateBox> Boxes);

/// <summary>
/// The shape of the roots of a tree that a storm tore out of the ground. There is a thick lump of
/// wood at the end of the trunk, the crown. A few thick, bent roots grow out of it to all sides, and
/// get thinner towards their blunt ends. A little soil still hangs between them.
/// The shape is made of coarse cells, see CellGrid. In this file, the x direction of the grid is
/// "across" the trunk, and its z direction points "back", away from the trunk.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class RootPlate
{
    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    // The plate is two blocks deep: one at the trunk, and one behind it where only the roots reach.
    public const int DepthInBlocks = 2;

    // What a cell is made of.
    private const byte Wood = 1;
    private const byte Soil = 2;

    // Roots never get thinner than this radius, in cells. So their ends stay blunt.
    private const double SmallestRadius = 0.9;

    /// <summary>How many blocks the longest roots can reach past the trunk on each side.</summary>
    public static int GetReach(int trunkThickness)
    {
        return trunkThickness > 1 ? 3 : 2;
    }

    /// <summary>The largest height of the plate in blocks.</summary>
    public static int GetHeight(int trunkThickness)
    {
        return trunkThickness > 1 ? 5 : 3;
    }

    /// <summary>Creates the roots of one tree.</summary>
    /// <param name="trunkBottom">Lowest block of the trunk, compared to the first block above the
    /// ground. It is 0 for a trunk on the ground and -1 for one that is sunk in.</param>
    /// <param name="nextRandom">Gives a new random number from 0 to 1 each time.</param>
    public static List<PlateBlock> Create(int trunkThickness, int trunkBottom, Func<float> nextRandom)
    {
        int widthInBlocks = trunkThickness + 2 * GetReach(trunkThickness);
        CellGrid grid = new CellGrid(widthInBlocks, GetHeight(trunkThickness), DepthInBlocks);

        // The middle of the trunk, in cells.
        double halfTrunk = trunkThickness * CellsPerBlock / 2.0;
        double middleAcross = grid.SizeX / 2.0;
        double middleUp = trunkBottom * CellsPerBlock + halfTrunk;

        AddCrown(grid, middleAcross, middleUp, halfTrunk);
        AddTrunkEnd(grid, trunkThickness, trunkBottom);
        AddRoots(grid, middleAcross, middleUp, halfTrunk, trunkThickness, nextRandom);
        AddSoil(grid, middleAcross, middleUp, halfTrunk, nextRandom);

        // The lowest cell in the middle always belongs to the crown.
        grid.CleanUp((int)middleAcross, 0, 0);
        return SplitIntoBlocks(grid, GetReach(trunkThickness));
    }

    // ------------------------------------------------------------------ Wood

    /// <summary>The lump of wood that all roots grow out of. It gets narrower away from the trunk.</summary>
    private static void AddCrown(CellGrid grid, double middleAcross, double middleUp, double halfTrunk)
    {
        // It stays inside the first block behind the trunk. Even one more layer would make a flat wall,
        // because CleanUp fills up blocks that have only a little in them.
        double crownDepth = Math.Min(CellsPerBlock, halfTrunk + 1.0);
        for (int back = 0; back < crownDepth; back++)
        {
            double partOfDepth = back / crownDepth;
            double radius = halfTrunk * (1.15 - 0.8 * partOfDepth * partOfDepth);
            FillDisc(grid, middleAcross, middleUp, back, radius);
        }
    }

    /// <summary>
    /// Fills the layer that touches the trunk over the whole square end of the trunk. The crown is
    /// round, so on its own it would leave a notch at each corner of a thick trunk.
    /// </summary>
    private static void AddTrunkEnd(CellGrid grid, int trunkThickness, int trunkBottom)
    {
        int trunkCells = trunkThickness * CellsPerBlock;
        int firstAcross = (grid.SizeX - trunkCells) / 2;
        int firstUp = trunkBottom * CellsPerBlock;
        for (int across = firstAcross; across < firstAcross + trunkCells; across++)
        {
            for (int up = firstUp; up < firstUp + trunkCells; up++)
            {
                // The part of a sunk trunk below the ground is outside of the grid. Set ignores it.
                grid.Set(across, up, 0, Wood);
            }
        }
    }

    private static void FillDisc(CellGrid grid, double middleAcross, double middleUp, int back, double radius)
    {
        for (int across = 0; across < grid.SizeX; across++)
        {
            for (int up = 0; up < grid.SizeUp; up++)
            {
                double distanceAcross = across + 0.5 - middleAcross;
                double distanceUp = up + 0.5 - middleUp;
                bool isInside = distanceAcross * distanceAcross + distanceUp * distanceUp <= radius * radius;
                if (isInside)
                {
                    grid.Set(across, up, back, Wood);
                }
            }
        }
    }

    private static void AddRoots(CellGrid grid, double middleAcross, double middleUp, double halfTrunk, int trunkThickness, Func<float> nextRandom)
    {
        bool isThick = trunkThickness > 1;
        int rootCount = isThick ? 5 + (int)(nextRandom() * 2) : 4 + (int)(nextRandom() * 2);

        // The roots spread like a fan. 0 degrees points to one side, 90 up and 180 to the other side.
        // The first and the last one point a little down, so they reach the ground.
        const double firstAngle = -12.0;
        const double lastAngle = 192.0;
        double angleBetweenRoots = (lastAngle - firstAngle) / (rootCount - 1);
        for (int root = 0; root < rootCount; root++)
        {
            // Lengths and radii are in cells. 4 cells are one block.
            double angle = firstAngle + root * angleBetweenRoots + Between(-10, 10, nextRandom);
            double length = isThick ? Between(8, 14, nextRandom) : Between(5, 8.5, nextRandom);
            double radius = isThick ? Between(1.6, 2.1, nextRandom) : Between(1.1, 1.4, nextRandom);
            double angleInRadians = angle * Math.PI / 180.0;

            // Start inside the crown, so that every root is connected to it.
            double across = middleAcross + Math.Cos(angleInRadians) * halfTrunk * 0.6;
            double up = middleUp + Math.Sin(angleInRadians) * halfTrunk * 0.6;
            double back = Between(1.0, halfTrunk * 0.7, nextRandom);

            // A thin tree has no room for side roots. They would grow together into a wall.
            GrowRoot(grid, across, up, back, angle, length, radius, canBranch: isThick, nextRandom);
        }
    }

    /// <summary>Draws one bent root that gets thinner towards its end, and at most one side root.</summary>
    private static void GrowRoot(CellGrid grid, double across, double up, double back, double angle, double length, double startRadius, bool canBranch, Func<float> nextRandom)
    {
        const double stepLength = 0.5;
        int stepCount = (int)(length / stepLength);

        // How much the root turns over its whole length, in degrees, and how far it leans backwards.
        // Roots lean back more and more towards the end, like the ribs of an umbrella in the wind.
        double bend = Between(-55, 55, nextRandom);
        double lean = Between(0.1, 0.5, nextRandom);
        int branchStep = canBranch ? (int)(stepCount * Between(0.35, 0.6, nextRandom)) : -1;

        for (int step = 0; step < stepCount; step++)
        {
            double partOfLength = (double)step / stepCount;
            double radius = Math.Max(SmallestRadius, startRadius * (1.0 - 0.6 * partOfLength));
            grid.FillBall(across, up, back, radius, Wood);

            if (step == branchStep)
            {
                double side = nextRandom() < 0.5f ? -1.0 : 1.0;
                double branchAngle = angle + side * Between(35, 65, nextRandom);
                double branchLength = length * Between(0.35, 0.5, nextRandom);
                GrowRoot(grid, across, up, back, branchAngle, branchLength, radius * 0.8, canBranch: false, nextRandom);
            }

            angle += bend / stepCount;
            double angleInRadians = angle * Math.PI / 180.0;
            across += Math.Cos(angleInRadians) * stepLength;
            up += Math.Sin(angleInRadians) * stepLength;
            back += lean * partOfLength * stepLength * 2.0;
        }
    }

    // ------------------------------------------------------------------ Soil

    /// <summary>
    /// Fills some of the gaps between the roots with flat lumps of soil. There is more of it near the
    /// middle and none at the rim.
    /// </summary>
    private static void AddSoil(CellGrid grid, double middleAcross, double middleUp, double halfTrunk, Func<float> nextRandom)
    {
        // One random number for every 2 x 2 cells makes lumps. One per cell would look like dust.
        const int lumpSize = 2;
        float[,] lumps = new float[grid.SizeX / lumpSize, grid.SizeUp / lumpSize];
        for (int column = 0; column < lumps.GetLength(0); column++)
        {
            for (int row = 0; row < lumps.GetLength(1); row++)
            {
                lumps[column, row] = nextRandom();
            }
        }

        // The soil is one cell thick, and lies behind the first layer of roots.
        const int soilBack = 1;
        double soilReach = halfTrunk * 2.4;
        for (int across = 0; across < grid.SizeX; across++)
        {
            for (int up = 0; up < grid.SizeUp; up++)
            {
                double distanceAcross = across + 0.5 - middleAcross;
                double distanceUp = up + 0.5 - middleUp;
                double distance = Math.Sqrt(distanceAcross * distanceAcross + distanceUp * distanceUp);
                double strength = 0.75 * (1.0 - distance / soilReach) - 0.5 * lumps[across / lumpSize, up / lumpSize];
                bool isFree = grid.Get(across, up, soilBack) == CellGrid.Empty;
                if (strength > 0.0 && isFree)
                {
                    grid.Set(across, up, soilBack, Soil);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Cutting the shape into blocks

    private static List<PlateBlock> SplitIntoBlocks(CellGrid grid, int reach)
    {
        List<PlateBlock> blocks = new List<PlateBlock>();
        for (int column = 0; column < grid.SizeX / CellsPerBlock; column++)
        {
            for (int up = 0; up < grid.SizeUp / CellsPerBlock; up++)
            {
                for (int back = 0; back < DepthInBlocks; back++)
                {
                    List<PlateBox> boxes = new List<PlateBox>();
                    foreach (CellBox box in grid.FindBoxes(column, up, back))
                    {
                        bool isSoil = box.Material == Soil;
                        boxes.Add(new PlateBox(box.X1, box.Up1, box.Z1, box.X2, box.Up2, box.Z2, isSoil));
                    }

                    if (boxes.Count > 0)
                    {
                        blocks.Add(new PlateBlock(column - reach, up, back, boxes));
                    }
                }
            }
        }

        return blocks;
    }

    private static double Between(double smallest, double largest, Func<float> nextRandom)
    {
        return smallest + (largest - smallest) * nextRandom();
    }
}
