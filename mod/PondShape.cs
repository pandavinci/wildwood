using System;
using System.Collections.Generic;
using System.Linq;

namespace Wildwood;

/// <summary>
/// The shape of a small forest pond: an uneven outline, shallow at the edge and up to 2 blocks deep in
/// the middle. Some magical ponds are much deeper, see Deepen. All of its water has the same height and is held on every side, so nothing ever flows.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
/// <param name="Water">Height of the water blocks at the surface.</param>
/// <param name="Bottoms">For each column of the pond, the height of the ground below the water.</param>
public sealed record PondShape(int Water, Dictionary<(int X, int Z), int> Bottoms)
{
    private const double SmallestRadius = 3.2;
    private const double LargestRadius = 5.4;

    /// <summary>The pond and its rim end at this distance from the middle.</summary>
    public const int Reach = 7;

    private const int DeepestWater = 2;

    // The ground may be this much higher than the water. More would leave steep, dug-out banks.
    private const int HighestBank = 1;

    // So many blocks below the ground of the pond must be solid, or it could lie above a cave.
    private const int SolidBlocksBelow = 3;

    /// <summary>Plans a pond, and proves that it holds its water.</summary>
    /// <param name="getGround">Height of the highest ground block of a column, or a negative number
    /// if nothing may be built there.</param>
    /// <param name="isSolid">True if the block at x, height, z is full and solid.</param>
    /// <returns>Null if the ground does not fit.</returns>
    public static PondShape? TryPlan(
        int middleX,
        int middleZ,
        Func<float> nextRandom,
        Func<int, int, int> getGround,
        Func<int, int, int, bool> isSolid,
        double smallestRadius = SmallestRadius)
    {
        double radius = smallestRadius + nextRandom() * (LargestRadius - smallestRadius);
        double stretch = 0.75 + 0.25 * nextRandom();
        double turn = nextRandom() * Math.PI;
        double firstPhase = nextRandom() * 2 * Math.PI;
        double secondPhase = nextRandom() * 2 * Math.PI;

        // 0 is the middle, 1 is the edge.
        double GetPart(int offsetX, int offsetZ)
        {
            double along = offsetX * Math.Cos(turn) + offsetZ * Math.Sin(turn);
            double across = (offsetZ * Math.Cos(turn) - offsetX * Math.Sin(turn)) / stretch;
            double angle = Math.Atan2(across, along);
            double edge = radius * (1 + 0.13 * Math.Sin(2 * angle + firstPhase) + 0.1 * Math.Sin(3 * angle + secondPhase));
            return Math.Sqrt(along * along + across * across) / edge;
        }

        // The lowest ground at the rim decides how high the water can be.
        int water = int.MaxValue;
        int highest = 0;
        List<(int X, int Z, double Part)> columns = new List<(int X, int Z, double Part)>();
        for (int offsetX = -Reach; offsetX <= Reach; offsetX++)
        {
            for (int offsetZ = -Reach; offsetZ <= Reach; offsetZ++)
            {
                double part = GetPart(offsetX, offsetZ);
                bool isRim = part >= 1
                    && (GetPart(offsetX + 1, offsetZ) < 1 || GetPart(offsetX - 1, offsetZ) < 1
                        || GetPart(offsetX, offsetZ + 1) < 1 || GetPart(offsetX, offsetZ - 1) < 1);
                if (part >= 1 && !isRim)
                {
                    continue;
                }

                int ground = getGround(middleX + offsetX, middleZ + offsetZ);
                if (ground < 0)
                {
                    return null;
                }

                highest = Math.Max(highest, ground);
                if (isRim)
                {
                    water = Math.Min(water, ground);
                }
                else
                {
                    columns.Add((middleX + offsetX, middleZ + offsetZ, part));
                }
            }
        }

        if (columns.Count == 0 || highest - water > HighestBank)
        {
            return null;
        }

        Dictionary<(int X, int Z), int> bottoms = new Dictionary<(int X, int Z), int>();
        foreach ((int x, int z, double part) in columns)
        {
            int depth = part < 0.6 ? DeepestWater : 1;
            int bottom = Math.Min(getGround(x, z), water - depth);
            if (water - bottom > DeepestWater)
            {
                return null;
            }

            bottoms[(x, z)] = bottom;
        }

        PondShape pond = new PondShape(water, bottoms);
        return pond.HasWideBank(isSolid) && pond.IsClosed(isSolid) ? pond : null;
    }

    /// <summary>
    /// Digs a dark shaft with rough walls and ledges into the middle of this pond. The shallow edge stays.
    /// </summary>
    /// <param name="depth">Blocks of water in the middle.</param>
    /// <returns>Null if a cave, loose ground or other water is too close.</returns>
    public PondShape? Deepen(int depth, Func<float> nextRandom, Func<int, int, int, bool> isSolid)
    {
        const double edgeWidth = 1.9;
        const int ledgeHeight = 4;
        double phase = nextRandom() * 2 * Math.PI;
        double middleX = Bottoms.Keys.Average(column => column.X);
        double middleZ = Bottoms.Keys.Average(column => column.Z);
        Dictionary<(int X, int Z), double> toLand = Bottoms.Keys.ToDictionary(column => column, GetDistanceToLand);
        double farthest = toLand.Values.Max();
        Dictionary<(int X, int Z), int> bottoms = new Dictionary<(int X, int Z), int>();

        // Sorted, so that the random numbers always go to the same columns.
        foreach ((int x, int z) in Bottoms.Keys.OrderBy(column => column))
        {
            double angle = Math.Atan2(z - middleZ, x - middleX);
            double inside = toLand[(x, z)] + 0.45 * Math.Sin(3 * angle + phase) - edgeWidth;
            float roughness = nextRandom();
            int columnDepth = Water - Bottoms[(x, z)];
            if (toLand[(x, z)] >= edgeWidth && inside > 0)
            {
                // The wall falls steeply, and the bottom is a few blocks wide.
                double steep = Math.Min(1, 1.5 * Math.Pow(inside / (farthest - edgeWidth), 0.6));
                int wanted = (int)Math.Round(depth * steep);
                bool isLedge = steep < 1 && Math.Sin(2 * angle + 2 * phase) > 0;
                wanted = isLedge ? wanted / ledgeHeight * ledgeHeight : steep < 1 ? wanted - (int)(roughness * 4.99f) : wanted;
                columnDepth = Math.Clamp(wanted, columnDepth, depth);
            }

            bottoms[(x, z)] = Water - columnDepth;
        }

        PondShape deepPond = new PondShape(Water, bottoms);
        return deepPond.IsClosed(isSolid) && deepPond.HasThickWalls(isSolid) ? deepPond : null;
    }

    private double GetDistanceToLand((int X, int Z) column)
    {
        double nearest = double.MaxValue;
        for (int offsetX = -Reach; offsetX <= Reach; offsetX++)
        {
            for (int offsetZ = -Reach; offsetZ <= Reach; offsetZ++)
            {
                if (!Bottoms.ContainsKey((column.X + offsetX, column.Z + offsetZ)))
                {
                    nearest = Math.Min(nearest, Math.Sqrt(offsetX * offsetX + offsetZ * offsetZ));
                }
            }
        }

        return nearest;
    }

    /// <summary>
    /// True if the bank is nowhere the edge of a step down. The mod Terrain Slabs cuts such edges to half
    /// blocks later, and then the side of the water would lie open.
    /// </summary>
    private bool HasWideBank(Func<int, int, int, bool> isSolid)
    {
        (int X, int Z)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        return Bottoms.Keys
            .SelectMany(column => sides.Select(side => (X: column.X + side.X, Z: column.Z + side.Z)))
            .Where(bank => !Bottoms.ContainsKey(bank))
            .Distinct()
            .All(bank => sides.All(side =>
                Bottoms.ContainsKey((bank.X + side.X, bank.Z + side.Z)) || isSolid(bank.X + side.X, Water, bank.Z + side.Z)));
    }

    /// <summary>True if two solid blocks lie around all of the water, also at the corners. Thinner walls could end at a cave.</summary>
    private bool HasThickWalls(Func<int, int, int, bool> isSolid)
    {
        const int thickness = 2;
        const int around = 2 * thickness + 1;
        HashSet<(int X, int Y, int Z)> known = new HashSet<(int X, int Y, int Z)>();
        foreach (((int x, int z), int bottom) in Bottoms)
        {
            for (int number = 0; number < around * around; number++)
            {
                (int X, int Z) beside = (x + number % around - thickness, z + number / around - thickness);
                int highest = Math.Min(Water - 1, Bottoms.TryGetValue(beside, out int bottomBeside) ? bottomBeside : Water - 1);
                for (int y = bottom - thickness; y <= highest; y++)
                {
                    if (known.Add((beside.X, y, beside.Z)) && !isSolid(beside.X, y, beside.Z))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>True if there is solid ground below the pond and beside each of its water blocks.</summary>
    private bool IsClosed(Func<int, int, int, bool> isSolid)
    {
        foreach (((int x, int z), int bottom) in Bottoms)
        {
            for (int depth = 0; depth < SolidBlocksBelow; depth++)
            {
                if (!isSolid(x, bottom - depth, z))
                {
                    return false;
                }
            }

            foreach ((int stepX, int stepZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                bool isPond = Bottoms.TryGetValue((x + stepX, z + stepZ), out int bottomBeside);
                for (int height = bottom + 1; height <= Water; height++)
                {
                    bool isWaterBeside = isPond && height > bottomBeside;
                    if (!isWaterBeside && !isSolid(x + stepX, height, z + stepZ))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }
}
