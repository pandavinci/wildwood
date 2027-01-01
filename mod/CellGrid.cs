using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// One box inside a chiselled block. A chiselled block is made of 16 x 16 x 16 small cubes, and all
/// positions here count those cubes, from 0 to 16.
/// </summary>
/// <param name="Material">What the box is made of. The shape that filled the grid decides what the
/// numbers mean.</param>
public readonly record struct CellBox(int X1, int Up1, int Z1, int X2, int Up2, int Z2, byte Material);

/// <summary>
/// A sculpture made of coarse cells, for example the roots of a tree or a standing stone. One block
/// is only 4 x 4 x 4 cells, so the shapes look chunky and need few boxes.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public sealed class CellGrid
{
    // One cell is 4 x 4 x 4 small cubes, and one block is 4 x 4 x 4 cells.
    public const int CubesPerCell = 4;
    public const int CellsPerBlock = 16 / CubesPerCell;
    public const int CellsInFullBlock = CellsPerBlock * CellsPerBlock * CellsPerBlock;

    // A block with fewer cells than this is hardly visible, but still takes up a whole block and
    // still gives a whole log. So it is either filled up to this number (a quarter) or left out.
    public const int FewestCellsInBlock = CellsInFullBlock / 4;

    // A block with at least this many cells gets filled up. One with fewer gets removed.
    private const int FewestCellsToKeep = FewestCellsInBlock / 2;

    // The material number of a cell with nothing in it.
    public const byte Empty = 0;

    // The 6 cells that touch a cell with a whole side.
    private static readonly (int X, int Up, int Z)[] Directions =
    {
        (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1),
    };

    private readonly byte[,,] cells;

    /// <summary>The size of the grid in cells.</summary>
    public int SizeX { get; }
    public int SizeUp { get; }
    public int SizeZ { get; }

    /// <summary>Creates an empty grid. Its size is given in whole blocks.</summary>
    public CellGrid(int blocksX, int blocksUp, int blocksZ)
    {
        SizeX = blocksX * CellsPerBlock;
        SizeUp = blocksUp * CellsPerBlock;
        SizeZ = blocksZ * CellsPerBlock;
        cells = new byte[SizeX, SizeUp, SizeZ];
    }

    // ------------------------------------------------------------------ Reading and filling cells

    public bool IsInside(int x, int up, int z)
    {
        return x >= 0 && x < SizeX
            && up >= 0 && up < SizeUp
            && z >= 0 && z < SizeZ;
    }

    /// <summary>The material of a cell. Everything outside of the grid counts as empty.</summary>
    public byte Get(int x, int up, int z)
    {
        return IsInside(x, up, z) ? cells[x, up, z] : Empty;
    }

    /// <summary>Fills a cell. Outside of the grid, nothing happens.</summary>
    public void Set(int x, int up, int z, byte material)
    {
        if (IsInside(x, up, z))
        {
            cells[x, up, z] = material;
        }
    }

    /// <summary>Fills all cells whose middle lies inside a ball.</summary>
    /// <param name="keepOtherMaterials">True: only fill cells that are still empty.</param>
    public void FillBall(double middleX, double middleUp, double middleZ, double radius, byte material, bool keepOtherMaterials = false)
    {
        int reach = (int)Math.Ceiling(radius);
        for (int x = (int)middleX - reach; x <= (int)middleX + reach; x++)
        {
            for (int up = (int)middleUp - reach; up <= (int)middleUp + reach; up++)
            {
                for (int z = (int)middleZ - reach; z <= (int)middleZ + reach; z++)
                {
                    double distanceX = x + 0.5 - middleX;
                    double distanceUp = up + 0.5 - middleUp;
                    double distanceZ = z + 0.5 - middleZ;
                    double squaredDistance = distanceX * distanceX + distanceUp * distanceUp + distanceZ * distanceZ;
                    bool mayFill = !keepOtherMaterials || Get(x, up, z) == Empty;
                    if (squaredDistance <= radius * radius && mayFill)
                    {
                        Set(x, up, z, material);
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ Cleaning up

    /// <summary>
    /// Makes sure that nothing floats and that no block is nearly empty. Blocks with very little in
    /// them are removed, and the others are filled up to a quarter.
    /// </summary>
    /// <param name="startX">A cell that certainly belongs to the shape, for example in its middle.
    /// Everything that is not connected to it gets removed.</param>
    public void CleanUp(int startX, int startUp, int startZ)
    {
        // Removing a block can cut off others behind it. So repeat this until nothing changes.
        // It always ends: every round that is not the last one removes or completes a block.
        bool hasChanged = true;
        while (hasChanged)
        {
            RemoveLooseCells(startX, startUp, startZ);
            hasChanged = false;
            for (int blockX = 0; blockX < SizeX / CellsPerBlock; blockX++)
            {
                for (int blockUp = 0; blockUp < SizeUp / CellsPerBlock; blockUp++)
                {
                    for (int blockZ = 0; blockZ < SizeZ / CellsPerBlock; blockZ++)
                    {
                        int filledCells = CountCells(blockX, blockUp, blockZ);
                        if (filledCells == 0 || filledCells >= FewestCellsInBlock)
                        {
                            continue;
                        }

                        hasChanged = true;
                        if (filledCells < FewestCellsToKeep)
                        {
                            ClearBlock(blockX, blockUp, blockZ);
                        }
                        else
                        {
                            FillUpBlock(blockX, blockUp, blockZ, filledCells);
                        }
                    }
                }
            }
        }
    }

    /// <summary>Counts the filled cells of one block.</summary>
    public int CountCells(int blockX, int blockUp, int blockZ)
    {
        int filledCells = 0;
        foreach ((int x, int up, int z) in GetCellsOfBlock(blockX, blockUp, blockZ))
        {
            if (cells[x, up, z] != Empty)
            {
                filledCells++;
            }
        }

        return filledCells;
    }

    /// <summary>Lists the positions of all cells of one block.</summary>
    private static IEnumerable<(int X, int Up, int Z)> GetCellsOfBlock(int blockX, int blockUp, int blockZ)
    {
        for (int x = 0; x < CellsPerBlock; x++)
        {
            for (int up = 0; up < CellsPerBlock; up++)
            {
                for (int z = 0; z < CellsPerBlock; z++)
                {
                    yield return (blockX * CellsPerBlock + x, blockUp * CellsPerBlock + up, blockZ * CellsPerBlock + z);
                }
            }
        }
    }

    public void ClearBlock(int blockX, int blockUp, int blockZ)
    {
        foreach ((int x, int up, int z) in GetCellsOfBlock(blockX, blockUp, blockZ))
        {
            cells[x, up, z] = Empty;
        }
    }

    /// <summary>
    /// Adds cells to a block until it holds enough. Each new cell goes where it touches the most
    /// filled cells. So the shape gets thicker and rounder, and no new cell can float.
    /// </summary>
    private void FillUpBlock(int blockX, int blockUp, int blockZ, int filledCells)
    {
        while (filledCells < FewestCellsInBlock)
        {
            int mostNeighbours = 0;
            (int X, int Up, int Z) bestCell = (0, 0, 0);
            byte bestMaterial = Empty;
            foreach ((int x, int up, int z) in GetCellsOfBlock(blockX, blockUp, blockZ))
            {
                if (cells[x, up, z] != Empty)
                {
                    continue;
                }

                int neighbours = 0;
                byte material = Empty;
                foreach ((int stepX, int stepUp, int stepZ) in Directions)
                {
                    byte neighbour = Get(x + stepX, up + stepUp, z + stepZ);
                    if (neighbour != Empty)
                    {
                        neighbours++;
                        material = neighbour;
                    }
                }

                if (neighbours > mostNeighbours)
                {
                    mostNeighbours = neighbours;
                    bestCell = (x, up, z);
                    bestMaterial = material;
                }
            }

            cells[bestCell.X, bestCell.Up, bestCell.Z] = bestMaterial;
            filledCells++;
        }
    }

    /// <summary>Removes everything that is not connected to the start cell.</summary>
    public void RemoveLooseCells(int startX, int startUp, int startZ)
    {
        bool[,,] isConnected = new bool[SizeX, SizeUp, SizeZ];
        Queue<(int X, int Up, int Z)> openCells = new Queue<(int X, int Up, int Z)>();
        if (Get(startX, startUp, startZ) != Empty)
        {
            isConnected[startX, startUp, startZ] = true;
            openCells.Enqueue((startX, startUp, startZ));
        }

        // Walk from cell to cell, and remember every cell that can be reached.
        while (openCells.Count > 0)
        {
            (int x, int up, int z) = openCells.Dequeue();
            foreach ((int stepX, int stepUp, int stepZ) in Directions)
            {
                int nextX = x + stepX;
                int nextUp = up + stepUp;
                int nextZ = z + stepZ;
                bool isNew = Get(nextX, nextUp, nextZ) != Empty && !isConnected[nextX, nextUp, nextZ];
                if (isNew)
                {
                    isConnected[nextX, nextUp, nextZ] = true;
                    openCells.Enqueue((nextX, nextUp, nextZ));
                }
            }
        }

        for (int x = 0; x < SizeX; x++)
        {
            for (int up = 0; up < SizeUp; up++)
            {
                for (int z = 0; z < SizeZ; z++)
                {
                    if (!isConnected[x, up, z])
                    {
                        cells[x, up, z] = Empty;
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ Cutting the shape into boxes

    /// <summary>
    /// Joins the cells of one block into as few boxes as possible. Each box starts as one cell and
    /// grows in all three directions as long as it only covers free cells of the same material.
    /// </summary>
    public List<CellBox> FindBoxes(int blockX, int blockUp, int blockZ)
    {
        int firstX = blockX * CellsPerBlock;
        int firstUp = blockUp * CellsPerBlock;
        int firstZ = blockZ * CellsPerBlock;
        List<CellBox> boxes = new List<CellBox>();
        bool[,,] isUsed = new bool[CellsPerBlock, CellsPerBlock, CellsPerBlock];

        // True if all cells of this box have the material and don't belong to another box.
        bool IsFree(int x1, int up1, int z1, int x2, int up2, int z2, byte material)
        {
            if (x2 > CellsPerBlock || up2 > CellsPerBlock || z2 > CellsPerBlock)
            {
                return false;
            }

            for (int x = x1; x < x2; x++)
            {
                for (int up = up1; up < up2; up++)
                {
                    for (int z = z1; z < z2; z++)
                    {
                        if (isUsed[x, up, z] || cells[firstX + x, firstUp + up, firstZ + z] != material)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        for (int x = 0; x < CellsPerBlock; x++)
        {
            for (int up = 0; up < CellsPerBlock; up++)
            {
                for (int z = 0; z < CellsPerBlock; z++)
                {
                    byte material = cells[firstX + x, firstUp + up, firstZ + z];
                    if (material == Empty || isUsed[x, up, z])
                    {
                        continue;
                    }

                    int endX = x + 1;
                    int endUp = up + 1;
                    int endZ = z + 1;
                    bool hasGrown = true;
                    while (hasGrown)
                    {
                        hasGrown = false;
                        if (IsFree(endX, up, z, endX + 1, endUp, endZ, material))
                        {
                            endX++;
                            hasGrown = true;
                        }

                        if (IsFree(x, endUp, z, endX, endUp + 1, endZ, material))
                        {
                            endUp++;
                            hasGrown = true;
                        }

                        if (IsFree(x, up, endZ, endX, endUp, endZ + 1, material))
                        {
                            endZ++;
                            hasGrown = true;
                        }
                    }

                    MarkAsUsed(isUsed, x, up, z, endX, endUp, endZ);
                    boxes.Add(new CellBox(
                        x * CubesPerCell,
                        up * CubesPerCell,
                        z * CubesPerCell,
                        endX * CubesPerCell,
                        endUp * CubesPerCell,
                        endZ * CubesPerCell,
                        material));
                }
            }
        }

        return boxes;
    }

    private static void MarkAsUsed(bool[,,] isUsed, int x1, int up1, int z1, int x2, int up2, int z2)
    {
        for (int x = x1; x < x2; x++)
        {
            for (int up = up1; up < up2; up++)
            {
                for (int z = z1; z < z2; z++)
                {
                    isUsed[x, up, z] = true;
                }
            }
        }
    }
}
