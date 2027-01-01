using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>One block of a sculpture, at a position in the world.</summary>
public sealed record ShapeBlock(int X, int Y, int Z, List<CellBox> Boxes)
{
    public bool IsFull => Boxes.Count == 1
        && Boxes[0] == new CellBox(0, 0, 0, 16, 16, 16, Boxes[0].Material);
}

/// <summary>
/// A CellGrid with a place in the world. All lengths are in blocks, and the block 7 goes from 7 to 8.
/// What is not connected to the ground or to another solid block gets removed, so nothing ever floats.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public sealed class Sculpture
{
    // Marks blocks that are already there. They only carry the sculpture and are not part of it.
    private const byte Solid = 255;
    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    private readonly int firstX;
    private readonly int firstY;
    private readonly int firstZ;
    private readonly int sizeX;
    private readonly int sizeY;
    private readonly int sizeZ;

    public CellGrid Grid { get; }

    /// <param name="firstY">This layer must lie completely in the ground.</param>
    public Sculpture(int firstX, int firstY, int firstZ, int sizeX, int sizeY, int sizeZ)
    {
        this.firstX = firstX;
        this.firstY = firstY;
        this.firstZ = firstZ;
        this.sizeX = sizeX;
        this.sizeY = sizeY;
        this.sizeZ = sizeZ;
        Grid = new CellGrid(sizeX, sizeY, sizeZ);
    }

    /// <summary>The middle of a cell in the world.</summary>
    public (double X, double Y, double Z) GetPosition(int cellX, int cellUp, int cellZ)
    {
        return (
            firstX + (cellX + 0.5) / CellsPerBlock,
            firstY + (cellUp + 0.5) / CellsPerBlock,
            firstZ + (cellZ + 0.5) / CellsPerBlock);
    }

    public void FillBall(double x, double y, double z, double radius, byte material)
    {
        Grid.FillBall(
            (x - firstX) * CellsPerBlock,
            (y - firstY) * CellsPerBlock,
            (z - firstZ) * CellsPerBlock,
            radius * CellsPerBlock,
            material,
            keepOtherMaterials: true);
    }

    /// <summary>Whatever has its lower side below a height goes on straight down into the ground.</summary>
    /// <param name="getHighest">The highest lower side that still gets a foot, for a column of cells.</param>
    public void FillDown(Func<double, double, double> getHighest)
    {
        for (int x = 0; x < Grid.SizeX; x++)
        {
            for (int z = 0; z < Grid.SizeZ; z++)
            {
                int lowest = 0;
                while (lowest < Grid.SizeUp && Grid.Get(x, lowest, z) == CellGrid.Empty)
                {
                    lowest++;
                }

                (double worldX, double worldY, double worldZ) = GetPosition(x, lowest, z);
                if (lowest == Grid.SizeUp || worldY > getHighest(worldX, worldZ))
                {
                    continue;
                }

                byte material = Grid.Get(x, lowest, z);
                for (int up = 0; up < lowest; up++)
                {
                    Grid.Set(x, up, z, material);
                }
            }
        }
    }

    /// <summary>Empties whole blocks. Finish adds nothing to an empty block, so they stay empty.</summary>
    public void Cut(Func<int, int, int, bool> isUnwanted)
    {
        for (int blockX = 0; blockX < sizeX; blockX++)
        {
            for (int blockY = 0; blockY < sizeY; blockY++)
            {
                for (int blockZ = 0; blockZ < sizeZ; blockZ++)
                {
                    if (isUnwanted(firstX + blockX, firstY + blockY, firstZ + blockZ))
                    {
                        Grid.ClearBlock(blockX, blockY, blockZ);
                    }
                }
            }
        }
    }

    /// <summary>Cleans the sculpture up and cuts it into blocks.</summary>
    /// <param name="isSolid">True for the blocks of the ground, and for others that carry the sculpture.</param>
    /// <param name="mainMaterial">For cells that are added to nearly empty blocks.</param>
    public List<ShapeBlock> Finish(Func<int, int, int, bool> isSolid, byte mainMaterial)
    {
        bool[,,] isTaken = new bool[sizeX, sizeY, sizeZ];
        for (int blockX = 0; blockX < sizeX; blockX++)
        {
            for (int blockY = 0; blockY < sizeY; blockY++)
            {
                for (int blockZ = 0; blockZ < sizeZ; blockZ++)
                {
                    // The lowest layer connects all of the ground.
                    isTaken[blockX, blockY, blockZ] = blockY == 0 || isSolid(firstX + blockX, firstY + blockY, firstZ + blockZ);
                    if (isTaken[blockX, blockY, blockZ])
                    {
                        FillBlock(blockX, blockY, blockZ);
                    }
                }
            }
        }

        Grid.CleanUp(0, 0, 0);
        List<ShapeBlock> blocks = new List<ShapeBlock>();
        for (int blockX = 0; blockX < sizeX; blockX++)
        {
            for (int blockY = 0; blockY < sizeY; blockY++)
            {
                for (int blockZ = 0; blockZ < sizeZ; blockZ++)
                {
                    if (isTaken[blockX, blockY, blockZ] || Grid.CountCells(blockX, blockY, blockZ) == 0)
                    {
                        continue;
                    }

                    List<CellBox> boxes = Grid.FindBoxes(blockX, blockY, blockZ)
                        .ConvertAll(box => box.Material == Solid ? box with { Material = mainMaterial } : box);
                    blocks.Add(new ShapeBlock(firstX + blockX, firstY + blockY, firstZ + blockZ, boxes));
                }
            }
        }

        return blocks;
    }

    private void FillBlock(int blockX, int blockY, int blockZ)
    {
        for (int cell = 0; cell < CellGrid.CellsInFullBlock; cell++)
        {
            Grid.Set(
                blockX * CellsPerBlock + cell % CellsPerBlock,
                blockY * CellsPerBlock + cell / CellsPerBlock % CellsPerBlock,
                blockZ * CellsPerBlock + cell / CellsPerBlock / CellsPerBlock,
                Solid);
        }
    }
}

/// <summary>The materials of all sculptures made of wood, and the helpers that they share.</summary>
public static class WoodShape
{
    // Bark, with the grain in one of three directions.
    public const byte Upright = 1;
    public const byte NorthSouth = 2;
    public const byte WestEast = 3;

    // Wood without bark: outside, inside and rotten.
    public const byte Bare = 4;
    public const byte Inside = 5;
    public const byte Rotten = 6;

    /// <summary>The bark for wood that runs in this direction, seen from above.</summary>
    public static byte GetLying(double angle)
    {
        return Math.Abs(Math.Cos(angle)) > Math.Abs(Math.Sin(angle)) ? WestEast : NorthSouth;
    }

    /// <summary>The smallest difference between two directions, from 0 to half a circle.</summary>
    public static double GetAngleBetween(double first, double second)
    {
        return Math.Abs(Math.IEEERemainder(first - second, 2 * Math.PI));
    }

    public static double GetBetween(Func<float> nextRandom, double smallest, double largest)
    {
        return smallest + nextRandom() * (largest - smallest);
    }
}
