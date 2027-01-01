using System;
using System.Collections.Generic;
using System.Linq;

namespace Wildwood;

/// <summary>
/// Small rounded stones, from the size of a bucket to the size of a cart. They lie sunk into the ground, in
/// loose groups at the water and around large stones. This file only does the math, so that it can be tested
/// without the game.
/// </summary>
public static class SmallBoulder
{
    public const byte Rock = 1;

    public const double SmallestRadius = 0.5;
    public const double LargestRadius = 1.6;

    // On steeper ground, one side would hang over.
    private const int LargestStep = 1;

    // Stones in the water that stand out and have a flat top.
    private const float SteppingShare = 0.125f;
    private const double SmallestSteppingRadius = 0.7;
    private const int DeepestStepping = 2;

    // The flat rocks: how deep the ground below them may lie, and where the lower rim begins.
    private const int ThickestFlatRock = 3;
    private const double FlatRockRim = 0.62;
    private static readonly CellBox FullBox = new CellBox(0, 0, 0, 16, 16, 16, Rock);
    private static readonly CellBox HalfBox = new CellBox(0, 0, 0, 16, 8, 16, Rock);

    /// <summary>
    /// Plans a low, flat rock of whole and half blocks, like the boulders in the forest. It fills the water
    /// below it down to the ground, so there is no gap under it.
    /// </summary>
    /// <param name="top">The height of its highest block.</param>
    /// <param name="isLow">True if it has only half blocks on top.</param>
    /// <returns>Null if there is no room.</returns>
    public static List<ShapeBlock>? TryPlanFlat(
        double x, double z, double radius, int top, bool isLow, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom)
    {
        double stretch = WoodShape.GetBetween(nextRandom, 0.65, 1);
        double phase = nextRandom() * 2 * Math.PI;
        (double turnSin, double turnCos) = Math.SinCos(nextRandom() * Math.PI);
        List<ShapeBlock> blocks = new List<ShapeBlock>();
        int reach = (int)Math.Ceiling(1.2 * radius);
        for (int blockX = (int)Math.Floor(x) - reach; blockX <= x + reach; blockX++)
        {
            for (int blockZ = (int)Math.Floor(z) - reach; blockZ <= z + reach; blockZ++)
            {
                double along = (blockX + 0.5 - x) * turnCos + (blockZ + 0.5 - z) * turnSin;
                double across = ((blockZ + 0.5 - z) * turnCos - (blockX + 0.5 - x) * turnSin) / stretch;
                double part = Math.Sqrt(along * along + across * across) / (radius * (1 + 0.16 * Math.Sin(3 * Math.Atan2(across, along) + phase)));
                if (part > 1)
                {
                    continue;
                }

                // On higher ground, it would look dug in.
                if (getColumn(blockX, blockZ) is not { } column || column.Ground > top || top - column.Ground > ThickestFlatRock)
                {
                    return null;
                }

                for (int y = column.Ground + 1; y <= top; y++)
                {
                    bool isHalf = y == top && (isLow || part > FlatRockRim);
                    blocks.Add(new ShapeBlock(blockX, y, blockZ, new List<CellBox> { isHalf ? HalfBox : FullBox }));
                }
            }
        }

        // Two blocks are no rock, and a step in the ground can cut one into pieces.
        HashSet<(int X, int Z)> columns = blocks.Select(block => (block.X, block.Z)).ToHashSet();
        if (columns.Count < 3)
        {
            return null;
        }

        Queue<(int X, int Z)> next = new Queue<(int X, int Z)>(new[] { (blocks[0].X, blocks[0].Z) });
        columns.Remove(next.Peek());
        while (next.TryDequeue(out (int X, int Z) column))
        {
            foreach ((int stepX, int stepZ) in WaterBody.Sides)
            {
                (int X, int Z) beside = (column.X + stepX, column.Z + stepZ);
                if (columns.Remove(beside))
                {
                    next.Enqueue(beside);
                }
            }
        }

        return columns.Count == 0 ? blocks : null;
    }

    /// <summary>Plans one stone.</summary>
    /// <param name="x">Its middle in the world. Block 7 goes from 7 to 8.</param>
    /// <param name="getColumn">Returns null where nothing may be built.</param>
    /// <param name="isTaken">True for blocks that something else already uses.</param>
    /// <returns>Null if there is no room.</returns>
    public static List<ShapeBlock>? TryPlan(
        double x,
        double z,
        double radius,
        Func<int, int, WaterColumn?> getColumn,
        Func<int, int, int, bool> isTaken,
        Func<float> nextRandom)
    {
        int blockX = (int)Math.Floor(x);
        int blockZ = (int)Math.Floor(z);
        double stretch = WoodShape.GetBetween(nextRandom, 0.7, 1);
        double turn = nextRandom() * Math.PI;
        double flatness = WoodShape.GetBetween(nextRandom, 0.7, 0.95);
        double tilt = WoodShape.GetBetween(nextRandom, -0.25, 0.25);
        double firstPhase = nextRandom() * 2 * Math.PI;
        double secondPhase = nextRandom() * 2 * Math.PI;
        if (getColumn(blockX, blockZ) is not { } middle)
        {
            return null;
        }

        // The widest part of the edge below. Most cells are further away, and need no slow math.
        double outermost = 1.17 * radius;
        int reach = (int)Math.Ceiling(outermost);
        (double turnSin, double turnCos) = Math.SinCos(turn);

        // On land, about a quarter of the stone is in the ground. In water it is a third to a half, and the
        // stone hardly reaches out. Only a few stand out with a flat top, and a player can step on them.
        double halfHeight = radius * flatness;
        double middleY = middle.Ground + 1 + 0.45 * halfHeight;
        double top = double.MaxValue;
        if (middle.IsWet)
        {
            bool isForStepping = nextRandom() < SteppingShare && radius >= SmallestSteppingRadius && middle.Water - middle.Ground <= DeepestStepping;
            top = middle.Water + 1 + (isForStepping ? 0.5 : 0.25);
            middleY = isForStepping
                ? top - 0.75 * halfHeight
                : Math.Min(middle.Ground + 1 + WoodShape.GetBetween(nextRandom, 0, 0.33) * halfHeight, top - halfHeight);
        }

        Sculpture stone = new Sculpture(blockX - reach, middle.Ground - LargestStep, blockZ - reach, 2 * reach + 1, 5, 2 * reach + 1);
        for (int cellX = 0; cellX < stone.Grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < stone.Grid.SizeZ; cellZ++)
            {
                for (int cellUp = 0; cellUp < stone.Grid.SizeUp; cellUp++)
                {
                    (double cellWorldX, double y, double cellWorldZ) = stone.GetPosition(cellX, cellUp, cellZ);
                    double offsetX = cellWorldX - x;
                    double offsetZ = cellWorldZ - z;
                    double along = offsetX * turnCos + offsetZ * turnSin;
                    double across = (offsetZ * turnCos - offsetX * turnSin) / stretch;
                    double up = (y - middleY - tilt * along) / flatness;
                    if (y > top || Math.Abs(along) > outermost || Math.Abs(across) > outermost || Math.Abs(up) > outermost)
                    {
                        continue;
                    }

                    double angle = Math.Atan2(across, along);
                    double edge = radius * (1 + 0.1 * Math.Sin(2 * angle + firstPhase) + 0.07 * Math.Sin(3 * angle + secondPhase + 2 * up));

                    // Between a ball and a box, so that it looks like a worn block and not like a balloon.
                    double distance = Math.Pow(
                        Math.Pow(Math.Abs(along), 2.6) + Math.Pow(Math.Abs(across), 2.6) + Math.Pow(Math.Abs(up), 2.6), 1 / 2.6);
                    if (distance <= edge)
                    {
                        stone.Grid.Set(cellX, cellUp, cellZ, Rock);
                    }
                }
            }
        }

        stone.FillDown((_, _) => middleY);
        List<ShapeBlock> blocks = stone.Finish((solidX, y, solidZ) => y <= (getColumn(solidX, solidZ)?.Ground ?? middle.Ground), Rock);
        bool fits = blocks.Count > 0 && blocks.TrueForAll(block =>
            getColumn(block.X, block.Z) is { } column
            && Math.Abs(column.Ground - middle.Ground) <= LargestStep
            && !isTaken(block.X, block.Y, block.Z));
        return fits ? blocks : null;
    }

    /// <summary>A loose group: a larger stone and smaller ones around it. Those without room are left out.</summary>
    public static List<List<ShapeBlock>> PlanGroup(
        double x,
        double z,
        int count,
        double largestRadius,
        Func<int, int, WaterColumn?> getColumn,
        HashSet<(int X, int Y, int Z)> taken,
        Func<float> nextRandom)
    {
        List<List<ShapeBlock>> stones = new List<List<ShapeBlock>>();
        double angle = nextRandom() * 2 * Math.PI;
        double radius = largestRadius;
        double distance = 0;
        for (int number = 0; number < count; number++)
        {
            List<ShapeBlock>? stone = TryPlan(
                x + distance * Math.Cos(angle),
                z + distance * Math.Sin(angle),
                radius,
                getColumn,
                (blockX, y, blockZ) => taken.Contains((blockX, y, blockZ)),
                nextRandom);
            if (stone != null)
            {
                stones.Add(stone);
                taken.UnionWith(stone.ConvertAll(block => (block.X, block.Y, block.Z)));
            }

            angle += WoodShape.GetBetween(nextRandom, 1.2, 3.2);
            radius = Math.Max(SmallestRadius, largestRadius * WoodShape.GetBetween(nextRandom, 0.35, 0.75));
            distance = largestRadius + radius + WoodShape.GetBetween(nextRandom, 0.2, 1.6);
        }

        return stones;
    }
}
