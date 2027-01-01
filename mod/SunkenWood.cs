using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>One column at a pond, lake or slow river.</summary>
/// <param name="Ground">Height of the highest ground block, below the water if there is any.</param>
/// <param name="Water">Height of the highest water block, or -1 on land.</param>
public readonly record struct WaterColumn(int Ground, int Water)
{
    public bool IsWet => Water >= 0;
}

/// <summary>
/// The shapes of wood that lies in still water: a log that slid in from the bank, a stump that was flooded,
/// and a thin, forked branch. All stand on the ground, and most reach out of the water. They are made of coarse cells,
/// see CellGrid. This file only does the math, so that it can be tested without the game.
/// </summary>
public static class SunkenWood
{
    /// <summary>The wood reaches at most this far from the column where it starts.</summary>
    public const int Reach = 8;

    private const byte Wood = 1;
    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    // The grid begins this many blocks below the surface of the water, and has this many layers.
    private const int LayersBelowWater = 5;
    private const int Layers = 10;

    // The far end of a log lies on the bottom, at most this deep.
    private const int DeepestEnd = 3;
    private const double SteepestLog = 0.55;

    // A log keeps this many columns of open water before its end. So it never reaches the other bank.
    private const int OpenWaterBeforeEnd = 2;
    private const int ShortestLog = 3;
    private const int LongestLog = 6;

    private const int DeepestStump = 2;

    // A branch fits into this many blocks around its foot, and above the layer below it.
    private const int BranchReach = 5;
    private const int BranchLayers = 7;
    private const int DeepestBranch = 3;

    /// <summary>A log with one end on the bank and the other one on the bottom.</summary>
    /// <param name="bankX">A dry column beside the water.</param>
    /// <param name="bankZ">A dry column beside the water.</param>
    /// <param name="angle">The direction from the bank to the water, seen from above.</param>
    /// <param name="getColumn">Returns null where nothing may be built.</param>
    /// <returns>Null if there is no room.</returns>
    public static List<ShapeBlock>? PlanLog(int bankX, int bankZ, double angle, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom)
    {
        WaterColumn? GetStep(double distance)
        {
            return getColumn(
                bankX + (int)Math.Round(distance * Math.Cos(angle)),
                bankZ + (int)Math.Round(distance * Math.Sin(angle)));
        }

        // The bank must be level with the surface. From a higher one, the log would hang in the air.
        if (GetStep(0) is not { IsWet: false } bank || GetStep(-1) is not { IsWet: false } behind || GetStep(1.5) is not { IsWet: true } first)
        {
            return null;
        }

        int water = first.Water;
        if (bank.Ground != water || behind.Ground != water)
        {
            return null;
        }

        double edge = 0;
        while (GetStep(edge + 0.1) is { IsWet: false } dry)
        {
            if (dry.Ground != water)
            {
                return null;
            }

            edge += 0.1;
        }

        int openWater = 1;
        while (openWater < LongestLog + OpenWaterBeforeEnd && GetStep(openWater + 1) is { } next && next.Water == water)
        {
            openWater++;
        }

        int longest = Math.Min(LongestLog, openWater - OpenWaterBeforeEnd);
        if (longest < ShortestLog)
        {
            return null;
        }

        int length = ShortestLog + (int)(nextRandom() * (longest - ShortestLog + 0.99f));
        WaterColumn end = GetStep(length)!.Value;
        if (water - end.Ground > DeepestEnd)
        {
            return null;
        }

        // The log is a line with balls along it. It rests on the edge of the bank and on the bottom.
        const double overhang = 0.4;
        double radius = 0.5 + 0.12 * nextRandom();
        double endUp = end.Ground + 1 + 0.8 * radius;
        double slope = (water + 1 + 0.8 * radius - endUp) / (length - edge);
        if (slope > SteepestLog)
        {
            // Its upper end would stick up into the air.
            return null;
        }

        double startUp = endUp + slope * (length + overhang);
        double stubAt = 0.35 + 0.3 * nextRandom();
        double stubSide = nextRandom() < 0.5f ? 0.5 : -0.5;
        CellGrid grid = CreateGrid();
        for (double part = 0; part <= 1; part += 0.02)
        {
            double along = -overhang + part * (length + overhang);
            double up = startUp + part * (endUp - startUp);
            FillBall(grid, water, along * Math.Cos(angle), up, along * Math.Sin(angle), radius * (1 - 0.2 * part));
        }

        // What is left of a branch.
        for (double part = 0; part <= 1; part += 0.1)
        {
            double along = -overhang + (stubAt + 0.06 * part) * (length + overhang);
            double up = startUp + stubAt * (endUp - startUp) + part * (radius + 0.35);
            double across = part * stubSide;
            FillBall(grid, water, along * Math.Cos(angle) - across * Math.Sin(angle), up, along * Math.Sin(angle) + across * Math.Cos(angle), 0.24);
        }

        int middle = CellsPerBlock * Reach + CellsPerBlock / 2;
        List<ShapeBlock>? blocks = Finish(grid, bankX, water, bankZ, getColumn, (middle, ToCellUp(endUp + slope * length, water), middle));

        // A stone or a high spot under water can cut the log in two. Then its far end is gone.
        int endX = bankX + (int)Math.Round(length * Math.Cos(angle));
        int endZ = bankZ + (int)Math.Round(length * Math.Sin(angle));
        return blocks != null && blocks.Exists(block => block.X == endX && block.Z == endZ) ? blocks : null;
    }

    /// <summary>A log that the water has washed here. It lies on the bottom, and one end sticks up a little.</summary>
    /// <param name="angle">Its direction, seen from above.</param>
    /// <returns>Null if there is no room.</returns>
    public static List<ShapeBlock>? PlanDriftLog(int x, int z, double angle, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom)
    {
        if (getColumn(x, z) is not { IsWet: true } foot)
        {
            return null;
        }

        double length = WoodShape.GetBetween(nextRandom, 3, 5.5);
        double radius = WoodShape.GetBetween(nextRandom, 0.42, 0.55);
        double rise = WoodShape.GetBetween(nextRandom, 0.1, 1.1);
        double startUp = foot.Ground + 1 + 0.6 * radius;
        CellGrid grid = CreateGrid();
        for (double part = 0; part <= 1; part += 0.02)
        {
            double along = part * length;
            WaterColumn? column = getColumn(x + (int)Math.Round(along * Math.Cos(angle)), z + (int)Math.Round(along * Math.Sin(angle)));
            if (column is not { IsWet: true } wet || wet.Water != foot.Water || wet.Water - wet.Ground > DeepestEnd)
            {
                return null;
            }

            FillBall(grid, foot.Water, along * Math.Cos(angle), startUp + part * rise, along * Math.Sin(angle), radius * (1 - 0.25 * part));
        }

        int middle = CellsPerBlock * Reach + CellsPerBlock / 2;
        return Finish(grid, x, foot.Water, z, getColumn, (middle, ToCellUp(startUp, foot.Water), middle));
    }

    /// <summary>A hollow, broken stump in shallow water near the bank.</summary>
    /// <returns>Null if there is no room.</returns>
    public static List<ShapeBlock>? PlanStump(int x, int z, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom)
    {
        if (getColumn(x, z) is not { IsWet: true } middle || middle.Water - middle.Ground > DeepestStump)
        {
            return null;
        }

        for (int column = 0; column < 9; column++)
        {
            if (getColumn(x + column % 3 - 1, z + column / 3 - 1) is not { } beside || (beside.IsWet && beside.Water != middle.Water))
            {
                return null;
            }
        }

        double radius = 0.7 + 0.25 * nextRandom();
        double top = middle.Water + 1 + 0.9 + 0.8 * nextRandom();
        double firstPhase = nextRandom() * 2 * Math.PI;
        double secondPhase = nextRandom() * 2 * Math.PI;
        CellGrid grid = CreateGrid();
        for (int cellX = 0; cellX < grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < grid.SizeZ; cellZ++)
            {
                double offsetX = (cellX + 0.5) / CellsPerBlock - Reach - 0.5;
                double offsetZ = (cellZ + 0.5) / CellsPerBlock - Reach - 0.5;
                double distance = Math.Sqrt(offsetX * offsetX + offsetZ * offsetZ);
                if (distance > radius + 1)
                {
                    // Further out than the longest root.
                    continue;
                }

                double direction = Math.Atan2(offsetZ, offsetX);

                // Three to four roots spread out at the foot.
                double roots = Math.Max(0, Math.Sin(3 * direction + firstPhase) + 0.5 * Math.Sin(4 * direction + secondPhase));
                double brokenTop = top + 0.45 * Math.Sin(2 * direction + secondPhase) + 0.2 * Math.Sin(5 * direction + firstPhase);
                for (int cellUp = 0; cellUp < grid.SizeUp; cellUp++)
                {
                    double y = (cellUp + 0.5) / CellsPerBlock + middle.Water - LayersBelowWater;
                    double aboveGround = Math.Max(0, y - middle.Ground - 1);
                    double radiusHere = radius + (0.1 + 0.55 * roots) * Math.Exp(-1.6 * aboveGround);
                    bool isHollow = distance < 0.45 * radius && y > top - 0.9;
                    if (distance < radiusHere && y < brokenTop && !isHollow)
                    {
                        grid.Set(cellX, cellUp, cellZ, Wood);
                    }
                }
            }
        }

        int foot = CellsPerBlock * Reach + CellsPerBlock / 2;
        return Finish(grid, x, middle.Water, z, getColumn, (foot, ToCellUp(middle.Ground + 1, middle.Water), foot));
    }

    /// <summary>
    /// A thin, forked branch that sticks in the bottom. Most reach out of the water, some lie below it.
    /// It is only one or two cells thick, so it never closes the water.
    /// </summary>
    /// <param name="along">The direction in which the water has pushed it, or null for any direction.</param>
    /// <returns>Null if there is no room.</returns>
    public static List<ShapeBlock>? PlanBranch(int x, int z, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom, double? along = null)
    {
        if (getColumn(x, z) is not { IsWet: true } foot || foot.Water - foot.Ground > DeepestBranch)
        {
            return null;
        }

        // The grid starts with the block of the ground, so that the foot is stuck in it.
        CellGrid grid = new CellGrid(2 * BranchReach + 1, BranchLayers, 2 * BranchReach + 1);
        (int X, int Up, int Z) start = ((int)((BranchReach + 0.5) * CellsPerBlock), CellsPerBlock, (int)((BranchReach + 0.5) * CellsPerBlock));
        double direction = along == null ? nextRandom() * 2 * Math.PI : along.Value + WoodShape.GetBetween(nextRandom, -0.25, 0.25);
        double length = WoodShape.GetBetween(nextRandom, 3, 4.8);
        double rise = foot.Water - foot.Ground + WoodShape.GetBetween(nextRandom, -0.6, 1.7);

        // Never straight up like a pole.
        rise = Math.Clamp(rise, 0.3, 0.8 * length);
        double reach = Math.Sqrt(length * length - rise * rise);
        double bend = WoodShape.GetBetween(nextRandom, -0.5, 0.5);
        (double X, double Up, double Z) GetPoint(double part)
        {
            double turned = direction + bend * part;
            return (part * reach * Math.Cos(turned), 1 + rise * Math.Pow(part, 0.85), part * reach * Math.Sin(turned));
        }

        const int steps = 5;
        for (int step = 0; step < steps; step++)
        {
            DrawTwig(grid, GetPoint((double)step / steps), GetPoint((step + 1.0) / steps), isThick: step == 0);
        }

        int forks = 2 + (int)(nextRandom() * 2.99f);
        double side = nextRandom() < 0.5f ? 1 : -1;
        for (int fork = 0; fork < forks; fork++)
        {
            double part = WoodShape.GetBetween(nextRandom, 0.3, 0.85);
            double forkDirection = direction + side * WoodShape.GetBetween(nextRandom, 0.6, 1.2);
            double forkLength = (1 - 0.6 * part) * WoodShape.GetBetween(nextRandom, 1.3, 2.3);
            (double fromX, double fromUp, double fromZ) = GetPoint(part);
            (double X, double Up, double Z) end = (
                fromX + forkLength * Math.Cos(forkDirection),
                fromUp + forkLength * WoodShape.GetBetween(nextRandom, 0.1, 0.8),
                fromZ + forkLength * Math.Sin(forkDirection));
            DrawTwig(grid, (fromX, fromUp, fromZ), end, isThick: false);
            side = -side;
        }

        // Where the ground rises, the branch is cut off. Then only the part at the foot stays.
        for (int number = 0; number < (2 * BranchReach + 1) * (2 * BranchReach + 1); number++)
        {
            (int blockX, int blockZ) = (number / (2 * BranchReach + 1), number % (2 * BranchReach + 1));
            WaterColumn? column = null;
            for (int blockUp = 0; blockUp < BranchLayers; blockUp++)
            {
                if (grid.CountCells(blockX, blockUp, blockZ) == 0)
                {
                    continue;
                }

                column ??= getColumn(x + blockX - BranchReach, z + blockZ - BranchReach);
                if (column == null || (column.Value.IsWet && column.Value.Water != foot.Water))
                {
                    return null;
                }

                if (foot.Ground + blockUp <= column.Value.Ground)
                {
                    grid.ClearBlock(blockX, blockUp, blockZ);
                }
            }
        }

        grid.RemoveLooseCells(start.X, start.Up, start.Z);
        List<ShapeBlock> blocks = new List<ShapeBlock>();
        for (int blockX = 0; blockX <= 2 * BranchReach; blockX++)
        {
            for (int blockZ = 0; blockZ <= 2 * BranchReach; blockZ++)
            {
                for (int blockUp = 1; blockUp < BranchLayers; blockUp++)
                {
                    if (grid.CountCells(blockX, blockUp, blockZ) > 0)
                    {
                        blocks.Add(new ShapeBlock(
                            x + blockX - BranchReach, foot.Ground + blockUp, z + blockZ - BranchReach, grid.FindBoxes(blockX, blockUp, blockZ)));
                    }
                }
            }
        }

        // One or two blocks are only a splinter.
        return blocks.Count < 3 ? null : blocks;
    }

    /// <summary>Draws a line of cells that touch each other with whole sides.</summary>
    /// <param name="from">In blocks from the middle of the foot. Height 1 is the ground.</param>
    /// <param name="isThick">Two cells wide and high instead of one.</param>
    private static void DrawTwig(CellGrid grid, (double X, double Up, double Z) from, (double X, double Up, double Z) to, bool isThick)
    {
        (int X, int Up, int Z)? last = null;
        for (int step = 0; step <= 60; step++)
        {
            double part = step / 60.0;
            (int X, int Up, int Z) cell = (
                (int)Math.Floor((from.X + part * (to.X - from.X) + BranchReach + 0.5) * CellsPerBlock),
                (int)Math.Floor((from.Up + part * (to.Up - from.Up)) * CellsPerBlock),
                (int)Math.Floor((from.Z + part * (to.Z - from.Z) + BranchReach + 0.5) * CellsPerBlock));
            (int X, int Up, int Z) before = last ?? cell;
            grid.Set(cell.X, cell.Up, cell.Z, Wood);
            grid.Set(cell.X, before.Up, before.Z, Wood);
            grid.Set(cell.X, cell.Up, before.Z, Wood);
            for (int extra = 1; extra < 8 && isThick; extra++)
            {
                grid.Set(cell.X + (extra & 1), cell.Up + (extra >> 1 & 1), cell.Z + (extra >> 2), Wood);
            }

            last = cell;
        }
    }

    // ------------------------------------------------------------------ Shared by logs and stumps

    private static CellGrid CreateGrid()
    {
        return new CellGrid(2 * Reach + 1, Layers, 2 * Reach + 1);
    }

    private static int ToCellUp(double y, int water)
    {
        return (int)((y - water + LayersBelowWater) * CellsPerBlock);
    }

    /// <param name="offsetX">Blocks from the middle of the start column.</param>
    private static void FillBall(CellGrid grid, int water, double offsetX, double y, double offsetZ, double radius)
    {
        grid.FillBall(
            (offsetX + Reach + 0.5) * CellsPerBlock,
            (y - water + LayersBelowWater) * CellsPerBlock,
            (offsetZ + Reach + 0.5) * CellsPerBlock,
            radius * CellsPerBlock,
            Wood);
    }

    /// <summary>Leaves out what is inside of the ground, and lists the other blocks.</summary>
    private static List<ShapeBlock>? Finish(CellGrid grid, int x, int water, int z, Func<int, int, WaterColumn?> getColumn, (int X, int Up, int Z) start)
    {
        List<(int X, int Up, int Z)> used = new List<(int X, int Up, int Z)>();
        for (int blockX = 0; blockX <= 2 * Reach; blockX++)
        {
            for (int blockZ = 0; blockZ <= 2 * Reach; blockZ++)
            {
                WaterColumn? column = null;
                for (int blockUp = 0; blockUp < Layers; blockUp++)
                {
                    if (grid.CountCells(blockX, blockUp, blockZ) == 0)
                    {
                        continue;
                    }

                    column ??= getColumn(x + blockX - Reach, z + blockZ - Reach);
                    if (column == null)
                    {
                        return null;
                    }

                    if (water - LayersBelowWater + blockUp <= column.Value.Ground)
                    {
                        grid.ClearBlock(blockX, blockUp, blockZ);
                    }
                    else
                    {
                        used.Add((blockX, blockUp, blockZ));
                    }
                }
            }
        }

        grid.CleanUp(start.X, start.Up, start.Z);
        List<ShapeBlock> blocks = new List<ShapeBlock>();
        foreach ((int blockX, int blockUp, int blockZ) in used)
        {
            if (grid.CountCells(blockX, blockUp, blockZ) > 0)
            {
                blocks.Add(new ShapeBlock(
                    x + blockX - Reach, water - LayersBelowWater + blockUp, z + blockZ - Reach, grid.FindBoxes(blockX, blockUp, blockZ)));
            }
        }

        return blocks.Count == 0 ? null : blocks;
    }
}
